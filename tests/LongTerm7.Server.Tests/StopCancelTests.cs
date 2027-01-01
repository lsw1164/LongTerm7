using System.Net;
using System.Net.Http.Json;
using LongTerm7.Shared;

namespace LongTerm7.Server.Tests;

/// <summary>멈춤 예약 취소와 예약한 코스의 진도 바꾸기 (docs/design.md §2.6).</summary>
public sealed class StopCancelTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    /// <summary>Day 30까지 카드가 있는 진행 중 코스. 1회차 예약이면 새 Day는 진도 30까지, 복습은 58까지다.</summary>
    private async Task<(HttpClient Client, long Id)> ActiveCourse(int startProgress)
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("기본동사100");
        await client.SeedCards(course.Id, 30);
        await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{course.Id}/activate", new ActivateCourseRequest(startProgress));
        return (client, course.Id);
    }

    private static Task<CourseDto> Reserve(HttpClient client, long id) =>
        client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{id}/stop-after-round", null);

    private static Task<CourseDto> Cancel(HttpClient client, long id) =>
        client.Send<CourseDto>(HttpMethod.Delete, $"/api/courses/{id}/stop-after-round", null);

    private static Task<TodayCourseDto> Today(HttpClient client, long id) => client.GetOk<TodayCourseDto>($"/api/courses/{id}/today");

    private async Task StudyAndSleep(HttpClient client, long id)
    {
        await client.Sync(_app.SyncItem((await Today(client, id)).Cards[0].CardId));
        _app.AdvanceDays(1);
    }

    [Fact]
    public async Task Cancelling_before_the_last_day_goes_on_to_the_next_round()
    {
        var (client, id) = await ActiveCourse(startProgress: 29);
        await Reserve(client, id);
        var cancelled = await Cancel(client, id);
        Assert.Equal((true, 29, 29, 1, null), (cancelled.IsActive, cancelled.Progress, cancelled.Day, cancelled.Round, cancelled.StopPlan));

        await StudyAndSleep(client, id);
        Assert.Equal(30, (await Today(client, id)).Day);
        await StudyAndSleep(client, id);
        var next = await Today(client, id);
        Assert.Equal((31, 1, 2, null), (next.Progress, next.Day, next.Round, next.StopPlan));
        Assert.Equal([1, 30, 29, 28, 25, 18, 3], next.Slots.Select(s => s.Day));
    }

    [Fact]
    public async Task Cancelling_while_only_reviews_are_left_starts_the_next_round_today()
    {
        var (client, id) = await ActiveCourse(startProgress: 30);
        await Reserve(client, id);
        for (var i = 0; i < 9; i++) await StudyAndSleep(client, id);
        Assert.Equal(39, (await Today(client, id)).Progress);

        var cancelled = await Cancel(client, id);
        Assert.Equal((31, 1, 2, null), (cancelled.Progress, cancelled.Day, cancelled.Round, cancelled.StopPlan));
        var today = await Today(client, id);
        Assert.Equal((0, 1, 2), (today.Slots[0].Offset, today.Slots[0].Day, today.Slots[0].Round));

        await StudyAndSleep(client, id);
        Assert.Equal((32, 2, 2), ((await Today(client, id)).Progress, (await Today(client, id)).Day, (await Today(client, id)).Round));
    }

    [Fact]
    public async Task Cancelling_after_the_end_has_passed_leaves_the_course_stopped()
    {
        var (client, id) = await ActiveCourse(startProgress: 30);
        await Reserve(client, id);
        await client.Send<CourseDto>(HttpMethod.Put, $"/api/courses/{id}/progress", new SetProgressRequest(58));
        await StudyAndSleep(client, id); // 마지막 복습을 마친 다음 날, 열어 둔 화면에서 취소를 누른다

        var cancelled = await Cancel(client, id);
        Assert.Equal((false, null, null), (cancelled.IsActive, cancelled.Progress, cancelled.StopPlan));
    }

    [Fact]
    public async Task Cancelling_without_a_reservation_changes_nothing()
    {
        var (client, id) = await ActiveCourse(startProgress: 39);
        var cancelled = await Cancel(client, id);
        Assert.Equal((true, 39, 9, 2, null), (cancelled.IsActive, cancelled.Progress, cancelled.Day, cancelled.Round, cancelled.StopPlan));

        await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{id}/deactivate", null);
        Assert.False((await Cancel(client, id)).IsActive);
    }

    [Fact]
    public async Task Only_the_owner_can_cancel()
    {
        var (client, id) = await ActiveCourse(startProgress: 30);
        await Reserve(client, id);
        var bob = await _app.LoginAsync("bob@test.dev");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/courses/{id}/stop-after-round")).StatusCode);
        Assert.NotNull((await Today(client, id)).StopPlan);
    }

    [Fact]
    public async Task Progress_can_move_up_to_the_reserved_end_but_not_past_it()
    {
        var (client, id) = await ActiveCourse(startProgress: 30);
        await Reserve(client, id);
        var url = $"/api/courses/{id}/progress";

        var rejected = await client.PutAsJsonAsync(url, new SetProgressRequest(59));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("예약을 먼저 취소", await rejected.Content.ReadAsStringAsync());
        var unchanged = await client.GetOk<CourseDto>($"/api/courses/{id}");
        Assert.Equal((30, new StopPlanDto(1, false, 29)), (unchanged.Progress, unchanged.StopPlan));

        var moved = await client.Send<CourseDto>(HttpMethod.Put, url, new SetProgressRequest(58));
        Assert.Equal((58, new StopPlanDto(1, true, 1)), (moved.Progress, moved.StopPlan));
        moved = await client.Send<CourseDto>(HttpMethod.Put, url, new SetProgressRequest(5));
        Assert.Equal((5, new StopPlanDto(1, false, 54)), (moved.Progress, moved.StopPlan));

        await Cancel(client, id);
        Assert.Equal(59, (await client.Send<CourseDto>(HttpMethod.Put, url, new SetProgressRequest(59))).Progress);
    }
}
