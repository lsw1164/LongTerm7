using System.Text;
using LongTerm7.Server.Services;
using LongTerm7.Shared;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Endpoints;

public static class CsvEndpoints
{
    private const long MaxImportBytes = 5 * 1024 * 1024;
    private const string CsvContentType = "text/csv; charset=utf-8";

    public static RouteGroupBuilder MapCsvEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/courses/{id:long}/export", async (long id, HttpContext http, CourseService courses, ImportService csv, CancellationToken ct) =>
        {
            var course = await courses.Owned(http.AppUser().Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            return Results.File(Encoding.UTF8.GetBytes(await csv.ExportCourseAsync(course, ct)), CsvContentType, FileName(course.Name) + ".csv");
        });

        api.MapPost("/courses/{id:long}/import", async (long id, string? mode, HttpRequest request, CourseService courses, ImportService csv, CancellationToken ct) =>
        {
            var course = await courses.Owned(request.HttpContext.AppUser().Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            if (!ImportService.TryParseMode(mode, out var importMode)) return Problems.BadRequest("mode는 append 또는 replace입니다.");
            if (await ReadBodyAsync(request, ct) is not { } text) return TooLarge();
            return ToResult(await csv.ImportCourseAsync(course, text, importMode, ct));
        });

        api.MapGet("/export", async (string? courseIds, HttpContext http, UserService users, ImportService csv, CancellationToken ct) =>
        {
            var ids = new List<long>();
            foreach (var part in (courseIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!long.TryParse(part, out var id)) return Problems.BadRequest("courseIds는 쉼표로 구분한 숫자입니다.");
                ids.Add(id);
            }
            var user = http.AppUser();
            var text = await csv.ExportAsync(user.Id, ids, ct);
            return Results.File(Encoding.UTF8.GetBytes(text), CsvContentType, $"longterm7-{users.Today(user)}.csv");
        });

        api.MapPost("/import", async (string? mode, HttpRequest request, ImportService csv, CancellationToken ct) =>
        {
            if (!ImportService.TryParseMode(mode, out var importMode)) return Problems.BadRequest("mode는 append 또는 replace입니다.");
            if (await ReadBodyAsync(request, ct) is not { } text) return TooLarge();
            return ToResult(await csv.ImportManyAsync(request.HttpContext.AppUser().Id, text, importMode, ct));
        });

        return api;
    }

    private static IResult ToResult(ImportResultDto result) => result.Errors.Count > 0 ? Results.BadRequest(result) : Results.Ok(result);

    private static IResult TooLarge() =>
        Results.Problem(detail: $"CSV는 {MaxImportBytes / 1024 / 1024}MB를 넘을 수 없습니다.", statusCode: StatusCodes.Status413PayloadTooLarge);

    /// <summary>본문을 UTF-8 문자열로 읽는다. 너무 크면 null.</summary>
    private static async Task<string?> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > MaxImportBytes) return null;
        using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = new StringBuilder();
        var buffer = new char[16 * 1024];
        int read;
        while ((read = await reader.ReadAsync(buffer, ct)) > 0)
        {
            text.Append(buffer, 0, read);
            if (text.Length > MaxImportBytes) return null;
        }
        return text.ToString();
    }

    private static string FileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Append('"').ToHashSet();
        var safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return safe.Length == 0 ? "course" : safe;
    }
}
