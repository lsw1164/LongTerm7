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
            foreach (var course in active) result.Add(await study.TodayAsync(course, today, ct));
            return Results.Ok(new TodayDto(today, result));
        });

        api.MapGet("/courses/{id:long}/today", async (long id, HttpContext http, CourseService courses, StudyService study, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            if (!course.IsActive) return Problems.BadRequest("진행 중인 코스가 아닙니다. 코스 목록에서 진행을 켜세요.");
            return Results.Ok(await study.TodayAsync(course, users.Today(user), ct));
        });

        api.MapPost("/cards/{id:long}/submissions", async (long id, SubmitRequest request, HttpContext http, AppDbContext db, CourseService courses, StudyService study, UserService users, TimeProvider time, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var card = await courses.OwnedCards(user.Id).Include(c => c.Course).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (card is null) return Problems.NotFound("카드");
            var text = request.Text?.Trim() ?? "";
            if (text.Length == 0) return Problems.BadRequest("내용을 입력해 주세요.");
            if (text.Length > CourseService.MaxTextLength) return Problems.BadRequest($"{CourseService.MaxTextLength}자를 넘을 수 없습니다.");

            var today = users.Today(user);
            var submission = new Submission
            {
                UserId = user.Id,
                CardId = card.Id,
                CourseId = card.CourseId,
                Text = text,
                SubmittedAt = time.GetUtcNow().UtcDateTime,
                StudyDate = today,
                ScheduleOffset = await study.ScheduleOffsetAsync(card.Course!, card.Day, today, ct),
            };
            db.Submissions.Add(submission);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/cards/{card.Id}/submissions", new SubmitResultDto(ToDto(submission), StudyService.AnswerOf(card, card.Course!.Direction), card.Note));
        });

        // 추천 답안을 본 뒤 매기는 채점. 다시 매기면 바뀐다. 보강 상태는 채점 기록에서 매번 다시 구하므로 따로 되돌릴 것이 없다.
        api.MapPut("/submissions/{id:long}/grade", async (long id, GradeRequest request, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            if (!Enum.IsDefined(request.Grade)) return Problems.BadRequest("채점은 다시, 어려움, 보통, 쉬움 가운데 하나입니다.");
            var userId = http.AppUser().Id;
            var submission = await db.Submissions.SingleOrDefaultAsync(s => s.Id == id && s.UserId == userId, ct);
            if (submission is null) return Problems.NotFound("제출");
            submission.Grade = request.Grade;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(submission));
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

    private static SubmissionDto ToDto(Submission s) => new(s.Id, s.CardId, s.Text, s.SubmittedAt, s.StudyDate, s.Grade);
}
