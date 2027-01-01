using LongTerm7.Server.Services;
using LongTerm7.Shared;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Endpoints;

public static class CourseEndpoints
{
    public static RouteGroupBuilder MapCourseEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/courses", async (HttpContext http, CourseService courses, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            return Results.Ok(await courses.ListAsync(user.Id, users.Today(user), ct));
        });

        api.MapPost("/courses", async (UpsertCourseRequest request, HttpContext http, CourseService courses, CancellationToken ct) =>
        {
            var user = http.AppUser();
            if (await courses.ValidateAsync(user.Id, request, null, ct) is { } error) return Problems.BadRequest(error);
            var course = await courses.CreateAsync(user.Id, request, ct);
            return Results.Created($"/api/courses/{course.Id}", CourseService.ToDto(course, 0, 0, null));
        });

        api.MapGet("/courses/{id:long}", async (long id, HttpContext http, CourseService courses, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            return course is null ? Problems.NotFound("코스") : Results.Ok(await courses.ToDtoAsync(course, users.Today(user), ct));
        });

        api.MapPut("/courses/{id:long}", async (long id, UpsertCourseRequest request, HttpContext http, CourseService courses, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            if (await courses.ValidateAsync(user.Id, request, course, ct) is { } error) return Problems.BadRequest(error);
            await courses.UpdateAsync(course, request, ct);
            return Results.Ok(await courses.ToDtoAsync(course, users.Today(user), ct));
        });

        api.MapDelete("/courses/{id:long}", async (long id, HttpContext http, CourseService courses, CancellationToken ct) =>
        {
            var course = await courses.Owned(http.AppUser().Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            await courses.DeleteAsync(course, ct);
            return Results.NoContent();
        });

        api.MapPost("/courses/{id:long}/activate", async (long id, ActivateCourseRequest? request, HttpContext http, CourseService courses, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            var start = request?.StartProgress ?? 1;
            if (start is < 1 or > CourseService.MaxProgress) return Problems.BadRequest($"시작 진도는 1~{CourseService.MaxProgress}이어야 합니다.");
            var today = users.Today(user);
            await courses.ActivateAsync(course, start, today, ct);
            return Results.Ok(await courses.ToDtoAsync(course, today, ct));
        });

        api.MapPost("/courses/{id:long}/deactivate", async (long id, HttpContext http, CourseService courses, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            await courses.DeactivateAsync(course, ct);
            return Results.Ok(await courses.ToDtoAsync(course, users.Today(user), ct));
        });

        // 멈춤 예약: 이번 회차 끝까지 하고 멈추기 (§2.6)
        api.MapPost("/courses/{id:long}/stop-after-round", async (long id, HttpContext http, CourseService courses, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            var today = users.Today(user);
            if (await courses.ReserveStopAsync(course, today, ct) is { } error) return Problems.BadRequest(error);
            return Results.Ok(await courses.ToDtoAsync(course, today, ct));
        });

        // 멈춤 예약 취소 (§2.6)
        api.MapDelete("/courses/{id:long}/stop-after-round", async (long id, HttpContext http, CourseService courses, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            var today = users.Today(user);
            await courses.CancelStopAsync(course, today, ct);
            return Results.Ok(await courses.ToDtoAsync(course, today, ct));
        });

        api.MapPut("/courses/{id:long}/progress", async (long id, SetProgressRequest request, HttpContext http, CourseService courses, UserService users, CancellationToken ct) =>
        {
            var user = http.AppUser();
            var course = await courses.Owned(user.Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            if (!course.IsActive) return Problems.BadRequest("진행 중인 코스만 진도를 바꿀 수 있습니다.");
            if (request.Progress is < 1 or > CourseService.MaxProgress) return Problems.BadRequest($"진도는 1~{CourseService.MaxProgress}이어야 합니다.");
            var today = users.Today(user);
            if (await courses.SetProgressAsync(course, request.Progress, today, ct) is { } error) return Problems.BadRequest(error);
            return Results.Ok(await courses.ToDtoAsync(course, today, ct));
        });

        // ---- Cards ----

        api.MapGet("/courses/{id:long}/cards", async (long id, HttpContext http, CourseService courses, CancellationToken ct) =>
        {
            var course = await courses.Owned(http.AppUser().Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            return course is null ? Problems.NotFound("코스") : Results.Ok(await courses.ListCardsAsync(course, ct));
        });

        api.MapPost("/courses/{id:long}/cards", async (long id, UpsertCardRequest request, HttpContext http, CourseService courses, CancellationToken ct) =>
        {
            var course = await courses.Owned(http.AppUser().Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (course is null) return Problems.NotFound("코스");
            if (CourseService.ValidateCard(request) is { } error) return Problems.BadRequest(error);
            var (card, roomError) = await courses.AddCardAsync(course, request, ct);
            if (card is null) return Problems.BadRequest(roomError!);
            return Results.Created($"/api/cards/{card.Id}", CourseService.ToDto(card, 0));
        });

        api.MapGet("/cards/{id:long}", async (long id, HttpContext http, CourseService courses, CancellationToken ct) =>
        {
            var card = await courses.OwnedCards(http.AppUser().Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            return card is null ? Problems.NotFound("카드") : Results.Ok(await courses.CardDtoAsync(card, ct));
        });

        api.MapPut("/cards/{id:long}", async (long id, UpsertCardRequest request, HttpContext http, CourseService courses, CancellationToken ct) =>
        {
            var card = await courses.OwnedCards(http.AppUser().Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (card is null) return Problems.NotFound("카드");
            if (CourseService.ValidateCard(request) is { } error) return Problems.BadRequest(error);
            if (await courses.UpdateCardAsync(card, request, ct) is { } roomError) return Problems.BadRequest(roomError);
            return Results.Ok(await courses.CardDtoAsync(card, ct));
        });

        api.MapDelete("/cards/{id:long}", async (long id, HttpContext http, CourseService courses, CancellationToken ct) =>
        {
            var card = await courses.OwnedCards(http.AppUser().Id).SingleOrDefaultAsync(c => c.Id == id, ct);
            if (card is null) return Problems.NotFound("카드");
            await courses.DeleteCardAsync(card, ct);
            return Results.NoContent();
        });

        return api;
    }
}
