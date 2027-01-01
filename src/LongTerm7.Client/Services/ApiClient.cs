using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LongTerm7.Shared;

namespace LongTerm7.Client.Services;

/// <summary>사용자에게 그대로 보여줄 수 있는 메시지를 담은 API 오류.</summary>
public sealed class ApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>
/// docs/design.md §5의 엔드포인트를 감싼다. 401이면 로그인 상태를 지우고 <see cref="ApiException"/>을 던진다.
/// </summary>
public sealed class ApiClient(HttpClient http, CookieAuthStateProvider auth)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // 인증

    public Task<AuthProvidersDto> GetProvidersAsync() => GetAsync<AuthProvidersDto>("api/auth/providers");

    public async Task DevLoginAsync(DevLoginRequest request)
    {
        using var response = await SendRawAsync(RequestOf(HttpMethod.Post, "api/auth/dev-login", request));
        auth.Refresh();
    }

    public async Task LogoutAsync()
    {
        try
        {
            using var response = await http.PostAsync("api/auth/logout", content: null);
        }
        catch (HttpRequestException)
        {
            // 서버에 닿지 않아도 화면은 로그아웃 상태로 둔다
        }
        finally
        {
            auth.MarkSignedOut();
        }
    }

    public Task<MeDto> GetMeAsync() => GetAsync<MeDto>("api/auth/me");

    public async Task<MeDto> UpdateSettingsAsync(UpdateSettingsRequest request)
    {
        var me = await SendAsync<MeDto>(HttpMethod.Put, "api/me/settings", request);
        auth.Update(me);
        return me;
    }

    // Course

    public Task<List<CourseDto>> GetCoursesAsync() => GetAsync<List<CourseDto>>("api/courses");

    public Task<CourseDto> GetCourseAsync(long id) => GetAsync<CourseDto>($"api/courses/{id}");

    public Task<CourseDto> CreateCourseAsync(UpsertCourseRequest request) =>
        SendAsync<CourseDto>(HttpMethod.Post, "api/courses", request);

    public Task<CourseDto> UpdateCourseAsync(long id, UpsertCourseRequest request) =>
        SendAsync<CourseDto>(HttpMethod.Put, $"api/courses/{id}", request);

    public Task DeleteCourseAsync(long id) => SendAsync(HttpMethod.Delete, $"api/courses/{id}");

    public Task<CourseDto> ActivateCourseAsync(long id, int startProgress) =>
        SendAsync<CourseDto>(HttpMethod.Post, $"api/courses/{id}/activate", new ActivateCourseRequest(startProgress));

    public Task<CourseDto> DeactivateCourseAsync(long id) =>
        SendAsync<CourseDto>(HttpMethod.Post, $"api/courses/{id}/deactivate", body: null);

    /// <summary>멈춤 예약: 이번 회차 끝까지 하고 멈추기.</summary>
    public Task<CourseDto> StopAfterRoundAsync(long id) =>
        SendAsync<CourseDto>(HttpMethod.Post, $"api/courses/{id}/stop-after-round", body: null);

    /// <summary>멈춤 예약 취소.</summary>
    public Task<CourseDto> CancelStopAsync(long id) =>
        SendAsync<CourseDto>(HttpMethod.Delete, $"api/courses/{id}/stop-after-round", body: null);

    public Task<CourseDto> SetProgressAsync(long id, int progress) =>
        SendAsync<CourseDto>(HttpMethod.Put, $"api/courses/{id}/progress", new SetProgressRequest(progress));

    // Card

    public Task<List<CardDto>> GetCardsAsync(long courseId) => GetAsync<List<CardDto>>($"api/courses/{courseId}/cards");

    public Task<CardDto> GetCardAsync(long id) => GetAsync<CardDto>($"api/cards/{id}");

    public Task<CardDto> CreateCardAsync(long courseId, UpsertCardRequest request) =>
        SendAsync<CardDto>(HttpMethod.Post, $"api/courses/{courseId}/cards", request);

    public Task<CardDto> UpdateCardAsync(long id, UpsertCardRequest request) =>
        SendAsync<CardDto>(HttpMethod.Put, $"api/cards/{id}", request);

    public Task DeleteCardAsync(long id) => SendAsync(HttpMethod.Delete, $"api/cards/{id}");

    // 오늘 복습과 제출

    public Task<TodayDto> GetTodayAsync() => GetAsync<TodayDto>("api/today");

    public Task<TodayCourseDto> GetCourseTodayAsync(long courseId) => GetAsync<TodayCourseDto>($"api/courses/{courseId}/today");

    /// <summary>제출 하나와 그 채점을 보낸다. 같은 ClientId로 다시 보내면 채점만 바뀐다.</summary>
    public Task<SubmissionDto> SyncAsync(SyncRequest item) => SendAsync<SubmissionDto>(HttpMethod.Post, "api/sync", item);

    public Task<SubmissionPageDto> GetSubmissionsAsync(long cardId, long? before, int limit = SubmissionPaging.DefaultLimit)
    {
        var query = before is null ? $"limit={limit}" : $"before={before}&limit={limit}";
        return GetAsync<SubmissionPageDto>($"api/cards/{cardId}/submissions?{query}");
    }

    // CSV

    public static string CourseExportUrl(long courseId) => $"api/courses/{courseId}/export";

    public static string ExportUrl(IEnumerable<long>? courseIds)
    {
        var ids = courseIds?.ToList();
        return ids is null || ids.Count == 0 ? "api/export" : $"api/export?courseIds={string.Join(',', ids)}";
    }

    public Task<ImportResultDto> ImportCourseAsync(long courseId, string csv, ImportMode mode) =>
        ImportAsync($"api/courses/{courseId}/import?mode={ModeOf(mode)}", csv);

    public Task<ImportResultDto> ImportManyAsync(string csv, ImportMode mode) =>
        ImportAsync($"api/import?mode={ModeOf(mode)}", csv);

    private static string ModeOf(ImportMode mode) => mode == ImportMode.Replace ? "replace" : "append";

    // CSV 오류는 400과 함께 ImportResultDto로 온다 (design §4). 그 밖의 400은 ProblemDetails다.
    private async Task<ImportResultDto> ImportAsync(string url, string csv)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(csv, Encoding.UTF8, "text/csv") };
        using var response = await SendUncheckedAsync(request);
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (TryParseImportResult(body) is { } result) return result;
            throw new ApiException(response.StatusCode, MessageOf(body, response.StatusCode));
        }
        await EnsureSuccessAsync(response);
        return await ReadAsync<ImportResultDto>(response);
    }

    private static ImportResultDto? TryParseImportResult(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("inserted", out _)) return null;
            return doc.RootElement.Deserialize<ImportResultDto>(Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // 공통

    private async Task<T> GetAsync<T>(string url)
    {
        using var response = await SendRawAsync(new HttpRequestMessage(HttpMethod.Get, url));
        return await ReadAsync<T>(response);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body)
    {
        using var response = await SendRawAsync(RequestOf(method, url, body));
        return await ReadAsync<T>(response);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json)
                ?? throw new ApiException(response.StatusCode, "서버 응답이 비어 있습니다.");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new ApiException(response.StatusCode, "서버 응답을 읽지 못했습니다. 새로고침하세요.");
        }
    }

    private async Task SendAsync(HttpMethod method, string url)
    {
        using var response = await SendRawAsync(RequestOf(method, url, body: null));
    }

    private static HttpRequestMessage RequestOf(HttpMethod method, string url, object? body)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        return request;
    }

    private async Task<HttpResponseMessage> SendUncheckedAsync(HttpRequestMessage request)
    {
        try
        {
            return await http.SendAsync(request);
        }
        catch (HttpRequestException)
        {
            throw new ApiException(HttpStatusCode.ServiceUnavailable, "서버에 연결하지 못했습니다. 네트워크를 확인하고 다시 시도하세요.");
        }
        finally
        {
            request.Dispose();
        }
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request)
    {
        var response = await SendUncheckedAsync(request);
        try
        {
            await EnsureSuccessAsync(response);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            auth.MarkSignedOut();
            throw new ApiException(response.StatusCode, "로그인이 필요합니다.");
        }
        var body = await response.Content.ReadAsStringAsync();
        throw new ApiException(response.StatusCode, MessageOf(body, response.StatusCode));
    }

    /// <summary>ProblemDetails의 detail → 검증 오류 → title 순으로 메시지를 고른다.</summary>
    private static string MessageOf(string body, HttpStatusCode status)
    {
        var fallback = status switch
        {
            HttpStatusCode.NotFound => "찾는 항목이 없습니다. 이미 삭제되었을 수 있습니다.",
            HttpStatusCode.Forbidden => "이 작업을 할 권한이 없습니다.",
            _ => $"요청을 처리하지 못했습니다 ({(int)status}).",
        };
        if (string.IsNullOrWhiteSpace(body)) return fallback;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return fallback;
            if (root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String && detail.GetString() is { Length: > 0 } d)
                return d;
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                var messages = errors.EnumerateObject()
                    .SelectMany(p => p.Value.ValueKind == JsonValueKind.Array ? p.Value.EnumerateArray() : Enumerable.Empty<JsonElement>())
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetString())
                    .ToList();
                if (messages.Count > 0) return string.Join(" ", messages);
            }
            if (root.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String && title.GetString() is { Length: > 0 } t)
                return t;
        }
        catch (JsonException)
        {
        }
        return fallback;
    }
}

public enum ImportMode
{
    Append,
    Replace,
}
