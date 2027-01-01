using System.Net;
using System.Text.Json;
using LongTerm7.Shared;

namespace LongTerm7.Server.Tests;

/// <summary>멈춤 예약: 이번 회차 끝까지 하고 멈추기 (docs/design.md §2.6).</summary>
public sealed class StopAfterRoundTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    private async Task<(HttpClient Client, CourseDto Course)> ActiveCourse(int cards, int startProgress)
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("기본동사100");
        await client.SeedCards(course.Id, cards);
        return (client, await Activate(client, course.Id, startProgress));
    }

    private static Task<CourseDto> Activate(HttpClient client, long id, int startProgress = 1) =>
        client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{id}/activate", new ActivateCourseRequest(startProgress));

    private static Task<CourseDto> Reserve(HttpClient client, long id) =>
        client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{id}/stop-after-round", null);

    private static Task<CourseDto> Course(HttpClient client, long id) => client.GetOk<CourseDto>($"/api/courses/{id}");

    private static Task<TodayCourseDto> Today(HttpClient client, long id) => client.GetOk<TodayCourseDto>($"/api/courses/{id}/today");

    /// <summary>오늘 세트의 첫 카드를 내고 다음 날로 넘어간다.</summary>
    private async Task StudyAndSleep(HttpClient client, long id, int days = 1)
    {
        for (var i = 0; i < days; i++)
        {
            await client.Sync(_app.SyncItem((await Today(client, id)).Cards[0].CardId));
            _app.AdvanceDays(1);
        }
    }

    private static async Task AssertStopped(HttpClient client, long id)
    {
        Assert.Empty((await client.GetOk<TodayDto>("/api/today")).Courses);
        var today = await client.GetAsync($"/api/courses/{id}/today");
        Assert.Equal(HttpStatusCode.BadRequest, today.StatusCode);
        Assert.Contains("진행 중인 코스가 아닙니다", await today.Content.ReadAsStringAsync());
        var course = await Course(client, id);
        Assert.Equal((false, null, null, null, null), (course.IsActive, course.Progress, course.Day, course.Round, course.StopPlan));
    }

    [Fact]
    public async Task Course_finishes_the_round_then_only_reviews_then_stops()
    {
        var (client, course) = await ActiveCourse(cards: 100, startProgress: 93);
        Assert.Null(course.StopPlan);
        course = await Reserve(client, course.Id);
        Assert.Equal((93, 93, 1), (course.Progress, course.Day, course.Round));
        Assert.Equal(new StopPlanDto(1, ReviewOnly: false, DaysLeft: 36), course.StopPlan);

        for (var day = 1; day <= 36; day++)
        {
            var today = await Today(client, course.Id);
            Assert.Equal(92 + day, today.Progress);
            var newDays = today.Slots.Where(s => s.Offset == 0).Select(s => s.Day);
            if (day <= 8) Assert.Equal([92 + day], newDays); // 8일째가 Day 100
            else Assert.Empty(newDays);
            Assert.Equal((Math.Min(92 + day, 100), 1), (today.Day, today.Round));
            Assert.Equal(new StopPlanDto(1, ReviewOnly: day >= 9, DaysLeft: 37 - day), today.StopPlan);
            if (day == 36) Assert.Equal([("15일 후", 100)], today.Slots.Select(s => (s.Label, s.Day)));
            if (day < 36) await StudyAndSleep(client, course.Id);
        }

        // 마지막 날에 낸 제출은 그날 오늘 완료로 남는다
        await client.Sync(_app.SyncItem((await Today(client, course.Id)).Cards.Single().CardId));
        var last = Assert.Single((await client.GetOk<TodayDto>("/api/today")).Courses);
        Assert.Equal((1, 1), (last.Done, last.Total));

        _app.AdvanceDays(1);
        await AssertStopped(client, course.Id);
    }

    private static Task<CourseDto> SetProgress(HttpClient client, long id, int progress) =>
        client.Send<CourseDto>(HttpMethod.Put, $"/api/courses/{id}/progress", new SetProgressRequest(progress));

    private static Task<CourseDto> StopNow(HttpClient client, long id) =>
        client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{id}/deactivate", null);

    [Fact]
    public async Task Stopping_now_drops_the_reservation()
    {
        var (client, course) = await ActiveCourse(cards: 30, startProgress: 30);
        await Reserve(client, course.Id);
        var stopped = await StopNow(client, course.Id);
        Assert.Equal((false, null), (stopped.IsActive, stopped.StopPlan));
        Assert.Null((await Activate(client, course.Id)).StopPlan);
    }

    [Fact]
    public async Task Starting_a_course_clears_its_reservation()
    {
        var (client, course) = await ActiveCourse(cards: 30, startProgress: 30);
        await Reserve(client, course.Id);
        Assert.Null((await Activate(client, course.Id, 3)).StopPlan);
    }

    [Fact]
    public async Task Course_that_stopped_by_itself_restarts_without_a_reservation()
    {
        var (client, course) = await ActiveCourse(cards: 30, startProgress: 30);
        await Reserve(client, course.Id);
        await SetProgress(client, course.Id, 58);
        await StudyAndSleep(client, course.Id);

        // 코스 목록을 먼저 열어도 멈춘 것으로 나온다
        var listed = Assert.Single(await client.GetOk<List<CourseDto>>("/api/courses"));
        Assert.Equal((false, null, null, null), (listed.IsActive, listed.Progress, listed.Day, listed.StopPlan));
        await AssertStopped(client, course.Id);

        var restarted = await Activate(client, course.Id, 30);
        Assert.Equal((true, 30, null), (restarted.IsActive, restarted.Progress, restarted.StopPlan));
        await StudyAndSleep(client, course.Id);
        var next = await Today(client, course.Id);
        Assert.Equal((31, 1, 2), (next.Progress, next.Day, next.Round));
    }

    [Fact]
    public async Task Reserving_in_the_second_round_stops_after_the_second_round()
    {
        var (client, course) = await ActiveCourse(cards: 30, startProgress: 59); // 2회차 Day 29
        course = await Reserve(client, course.Id);
        Assert.Equal((29, 2, new StopPlanDto(2, false, 30)), (course.Day, course.Round, course.StopPlan));

        await StudyAndSleep(client, course.Id);
        Assert.Equal(30, (await Today(client, course.Id)).Slots[0].Day);
        await StudyAndSleep(client, course.Id);
        var reviews = await Today(client, course.Id);
        Assert.Equal((61, 30, 2), (reviews.Progress, reviews.Day, reviews.Round));
        Assert.DoesNotContain(0, reviews.Slots.Select(s => s.Offset));
        Assert.Equal(new StopPlanDto(2, true, 28), reviews.StopPlan);

        await StudyAndSleep(client, course.Id, 27);
        Assert.Equal([30], (await Today(client, course.Id)).Slots.Select(s => s.Day));
        await StudyAndSleep(client, course.Id);
        await AssertStopped(client, course.Id);
    }

    [Fact]
    public async Task Days_off_push_the_end_back()
    {
        var (client, course) = await ActiveCourse(cards: 30, startProgress: 30);
        await Reserve(client, course.Id);
        await SetProgress(client, course.Id, 58);

        _app.AdvanceDays(5); // 마지막 복습을 앞두고 쉬었다
        var today = await Today(client, course.Id);
        Assert.Equal((58, new StopPlanDto(1, true, 1)), (today.Progress, today.StopPlan));
        Assert.Equal([30], today.Slots.Select(s => s.Day));

        await StudyAndSleep(client, course.Id);
        await AssertStopped(client, course.Id);
    }

    [Fact]
    public async Task Reserving_again_keeps_the_reserved_round()
    {
        var (client, course) = await ActiveCourse(cards: 30, startProgress: 30);
        await Reserve(client, course.Id);
        await StudyAndSleep(client, course.Id);

        var again = await Reserve(client, course.Id); // 진도 31: 예약이 없었으면 2회차다
        Assert.Equal((31, 30, 1), (again.Progress, again.Day, again.Round));
        Assert.Equal(new StopPlanDto(1, true, 28), again.StopPlan);
    }

    [Fact]
    public async Task Late_submission_that_moves_progress_past_the_end_stops_the_course()
    {
        var (client, course) = await ActiveCourse(cards: 30, startProgress: 30);
        await Reserve(client, course.Id);
        await SetProgress(client, course.Id, 58);
        var card = (await Today(client, course.Id)).Cards.Single(); // 기준점은 이미 오늘이다

        await client.Sync(_app.SyncItem(card.CardId) with { SubmittedAt = _app.Time.GetUtcNow().AddDays(-1) });
        await AssertStopped(client, course.Id);
    }

    [Fact]
    public async Task Only_an_active_course_with_cards_can_be_reserved_and_only_by_its_owner()
    {
        var (client, course) = await ActiveCourse(cards: 2, startProgress: 1);
        var url = $"/api/courses/{course.Id}/stop-after-round";

        var bob = await _app.LoginAsync("bob@test.dev");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync(url, null)).StatusCode);

        await StopNow(client, course.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(url, null)).StatusCode);

        var empty = await client.CreateCourse("빈 코스");
        await Activate(client, empty.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/courses/{empty.Id}/stop-after-round", null)).StatusCode);
        Assert.Null((await Course(client, course.Id)).StopPlan);
    }

    [Fact]
    public async Task Course_whose_cards_were_all_deleted_stays_active()
    {
        var (client, course) = await ActiveCourse(cards: 1, startProgress: 20);
        await Reserve(client, course.Id);
        foreach (var card in await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards")) await client.DeleteAsync($"/api/cards/{card.Id}");

        Assert.Empty((await Today(client, course.Id)).Slots);
        var after = await Course(client, course.Id);
        Assert.Equal((true, new StopPlanDto(20, false, 0)), (after.IsActive, after.StopPlan));
    }

    [Fact]
    public async Task Course_without_a_reservation_goes_on_to_the_next_round()
    {
        var (client, course) = await ActiveCourse(cards: 30, startProgress: 30);
        await StudyAndSleep(client, course.Id);
        var today = await Today(client, course.Id);
        Assert.Equal((31, 1, 2, null), (today.Progress, today.Day, today.Round, today.StopPlan));
        Assert.Equal([1, 30, 29, 28, 25, 18, 3], today.Slots.Select(s => s.Day));
    }

    [Fact]
    public void Responses_cached_before_reservations_existed_can_still_be_read()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var course = JsonSerializer.Deserialize<CourseDto>(
            """{"id":1,"name":"c","dayCapacity":100,"direction":"KoreanToEnglish","cardCount":1,"dayCount":1,"isActive":true,"progress":1,"day":1,"round":1,"sortOrder":1}""", web)!;
        var today = JsonSerializer.Deserialize<TodayCourseDto>(
            """{"courseId":1,"name":"c","direction":"KoreanToEnglish","today":"2026-10-18","progress":1,"day":1,"round":1,"dayCount":1,"slots":[],"done":0,"total":0,"cards":[],"reinforceDone":0,"reinforceTotal":0,"reinforceBacklog":0}""", web)!;
        Assert.Equal((1, null), (course.Progress, course.StopPlan));
        Assert.Equal(("2026-10-18", null), (today.Today, today.StopPlan));
    }
}
