using LongTerm7.Domain;
using LongTerm7.Server.Data;
using LongTerm7.Server.Services;
using LongTerm7.Shared;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Endpoints;

public static class StudyEndpoints
{
    public static RouteGroupBuilder MapStudyEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/today", async (HttpContext http, CourseService courses, StudyService study, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var today = users.Today(user);
            var active = await courses.Owned(user.Id).Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync(ct);
            var result = new List<TodayCourseDto>(active.Count);
            foreach (var course in active)
            {
                if (await study.TodayAsync(course, today, ct) is { } set) result.Add(set); // 멈춤 예약이 끝난 코스는 빠진다
            }
            return Results.Ok(new TodayDto(today, result));
        });

        api.MapGet("/courses/{id:long}/today", async (long id, HttpContext http, CourseService courses, StudyService study, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            return await study.TodayAsync(course, users.Today(user), ct) is { } set
                ? Results.Ok(set)
                : Problems.BadRequest("진행 중인 코스가 아닙니다. 코스 목록에서 진행을 켜세요.");
        });

        // 동기화 한 건: 제출 하나와 그 채점 (D13). 기기에 쌓였다가 늦게 올 수 있다.
        api.MapPost("/sync", async (SyncRequest item, HttpContext http, CourseService courses, StudyService study, CancellationToken ct) =>
        {
            if (Invalid(item) is { } problem) return problem;
            var user = http.AppUser();
            var card = await courses.OwnedCards(user.Id).SingleOrDefaultAsync(c => c.Id == item.CardId, ct);
            if (card is null) return Problems.NotFound("카드");
            return Results.Ok(ToDto(await study.SyncAsync(user, card, item, ct)));
        });

        // 최신순 커서 페이지: before보다 작은 id를 limit개. 더 있으면 nextBefore에 마지막 id를 준다.
        api.MapGet("/cards/{id:long}/submissions", async (long id, long? before, int? limit, HttpContext http, AppDbContext db, CourseService courses, CancellationToken ct) =>
        {
            if (!await courses.OwnedCards(http.AppUser().Id).AnyAsync(c => c.Id == id, ct)) return Problems.NotFound("카드");
            var take = Math.Clamp(limit ?? SubmissionPaging.DefaultLimit, 1, SubmissionPaging.MaxLimit);
            var query = db.Submissions.Where(s => s.CardId == id);
            if (before is { } b) query = query.Where(s => s.Id < b);
            var rows = await query.OrderByDescending(s => s.Id).Take(take + 1).AsNoTracking().ToListAsync(ct);
            var page = rows.Take(take).Select(ToDto).ToList();
            return Results.Ok(new SubmissionPageDto(page, rows.Count > take ? page[^1].Id : null));
        });

        return api;
    }

    /// <summary>다시 보내도 저장할 수 없는 항목. 클라이언트는 4xx를 영구 실패로 보고 대기열에서 뺀다.</summary>
    private static IResult? Invalid(SyncRequest item)
    {
        if (item.ClientId == Guid.Empty) return Problems.BadRequest("제출 id가 없습니다.");
        if (item.SubmittedAt == default) return Problems.BadRequest("제출 시각이 없습니다.");
        var text = item.Text?.Trim() ?? "";
        if (text.Length == 0) return Problems.BadRequest("내용을 입력해 주세요.");
        if (text.Length > CourseService.MaxTextLength) return Problems.BadRequest($"{CourseService.MaxTextLength}자를 넘을 수 없습니다.");
        if (item.Grade is { } grade && !Enum.IsDefined(grade)) return Problems.BadRequest("채점은 다시, 어려움, 보통, 쉬움 가운데 하나입니다.");
        if (item.ScheduleOffset is { } offset && !Schedule.Offsets.Contains(offset)) return Problems.BadRequest("7차 칸의 offset이 아닙니다.");
        return null;
    }

    private static SubmissionDto ToDto(Submission s) => new(s.Id, s.ClientId, s.CardId, s.Text, s.SubmittedAt, s.StudyDate, s.Grade);
}
