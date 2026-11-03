using System.Net.Http.Json;
using LongTerm7.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace LongTerm7.Server.Tests;

/// <summary>테스트마다 새 SQLite 파일, 고정 시계, 개발용 로그인을 쓰는 서버.</summary>
public sealed class AppFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"lt7-test-{Guid.NewGuid():N}.db");

    /// <summary>2026-10-18 12:00 KST. 학습일은 2026-10-18이다.</summary>
    public FakeTimeProvider Time { get; } = new(DateTimeOffset.Parse("2026-10-18T03:00:00Z"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_dbPath}");
        builder.UseSetting("Auth:DevLogin", "true");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
        });
    }

    public async Task<HttpClient> LoginAsync(string email = "learner@test.dev")
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/dev-login", new DevLoginRequest(email, null));
        response.EnsureSuccessStatusCode();
        return client;
    }

    public void AdvanceDays(int days) => Time.Advance(TimeSpan.FromDays(days));

    /// <summary>지금 이 카드에 낸 새 제출 (새 ClientId).</summary>
    public SyncRequest SyncItem(long cardId, string text = "My answer.", CardGrade? grade = null, int? offset = null) =>
        new(Guid.NewGuid(), cardId, text, Time.GetUtcNow(), offset, grade);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }
}

public static class HttpClientExtensions
{
    public static async Task<T> GetOk<T>(this HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        await EnsureStatus(response, 200);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public static async Task<T> Send<T>(this HttpClient client, HttpMethod method, string url, object? body, int expectedStatus = 200)
    {
        var response = await client.SendAsync(new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) });
        await EnsureStatus(response, expectedStatus);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public static async Task<HttpResponseMessage> PostCsv(this HttpClient client, string url, string csv) =>
        await client.PostAsync(url, new StringContent(csv, System.Text.Encoding.UTF8, "text/csv"));

    public static async Task EnsureStatus(HttpResponseMessage response, int expected)
    {
        if ((int)response.StatusCode != expected)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new Xunit.Sdk.XunitException($"Expected {expected} but got {(int)response.StatusCode}: {body}");
        }
    }

    public static Task<SubmissionDto> Sync(this HttpClient client, SyncRequest item) =>
        client.Send<SubmissionDto>(HttpMethod.Post, "/api/sync", item);

    public static async Task<CourseDto> CreateCourse(this HttpClient client, string name, int dayCapacity = 100) =>
        await client.Send<CourseDto>(HttpMethod.Post, "/api/courses", new UpsertCourseRequest(name, dayCapacity), 201);

    /// <summary>
    /// count개의 Card("한글 i" / "English i")을 CSV로 넣는다. itemsPerDay가 1이면 day 열 없이 넣어 한 행이 Day 하나가 되고,
    /// 그보다 크면 Day 1부터 itemsPerDay개씩 day 열을 채운다.
    /// </summary>
    public static async Task SeedCards(this HttpClient client, long courseId, int count, int cardsPerDay = 1)
    {
        var csv = cardsPerDay == 1
            ? "korean,english\n" + string.Join("\n", Enumerable.Range(1, count).Select(i => $"한글 {i},English {i}"))
            : "day,korean,english\n" + string.Join("\n", Enumerable.Range(1, count).Select(i => $"{(i - 1) / cardsPerDay + 1},한글 {i},English {i}"));
        var response = await client.PostCsv($"/api/courses/{courseId}/import", csv);
        await EnsureStatus(response, 200);
    }
}
