using LongTerm7.Shared;

namespace LongTerm7.Server.Tests;

/// <summary>멈춤을 예약한 코스에서 복습할 카드가 없는 날 (docs/design.md §2.3, §2.6).</summary>
public sealed class ReviewOnlyDayTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    /// <summary>days의 Day마다 카드를 한 장씩 넣고, 1회차까지만 하도록 예약한 코스.</summary>
    private async Task<(HttpClient Client, long Id)> ReservedCourse(int[] days, int progress)
    {
        var (client, id) = await ActiveCourse(days, 1);
        await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{id}/stop-after-round", null);
        await SetProgress(client, id, progress);
        return (client, id);
    }

    private async Task<(HttpClient Client, long Id)> ActiveCourse(int[] days, int progress)
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("짧은 코스");
        var csv = "day,korean,english\n" + string.Join("\n", days.Select(d => $"{d},한글 {d},English {d}"));
        await HttpClientExtensions.EnsureStatus(await client.PostCsv($"/api/courses/{course.Id}/import", csv), 200);
        await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{course.Id}/activate", new ActivateCourseRequest(progress));
        return (client, course.Id);
    }

    private static Task<CourseDto> SetProgress(HttpClient client, long id, int progress) =>
        client.Send<CourseDto>(HttpMethod.Put, $"/api/courses/{id}/progress", new SetProgressRequest(progress));

    private static Task<TodayCourseDto> Today(HttpClient client, long id) => client.GetOk<TodayCourseDto>($"/api/courses/{id}/today");

    /// <summary>날마다 열어서 카드가 있으면 공부한다. 멈출 때까지 카드가 있던 날의 진도를 돌려주고, 날마다 진도가 1씩 오르는지 본다.</summary>
    private async Task<List<int>> StudyUntilStopped(HttpClient client, long id, int from, int last)
    {
        var withCards = new List<int>();
        for (var n = from; n <= last; n++)
        {
            var today = Assert.Single((await client.GetOk<TodayDto>("/api/today")).Courses);
            Assert.Equal(n, today.Progress);
            if (today.Cards.Count > 0)
            {
                withCards.Add(n);
                await client.Sync(_app.SyncItem(today.Cards[0].CardId));
            }
            _app.AdvanceDays(1);
        }
        Assert.Empty((await client.GetOk<TodayDto>("/api/today")).Courses);
        Assert.False((await client.GetOk<CourseDto>($"/api/courses/{id}")).IsActive);
        return withCards;
    }

    [Fact]
    public async Task Short_course_passes_days_without_cards_and_stops()
    {
        var (client, id) = await ReservedCourse([1, 2, 3], progress: 3);
        Assert.Equal([3, 4, 5, 6, 7, 8, 9, 14, 15, 16, 29, 30, 31], await StudyUntilStopped(client, id, from: 3, last: 31));
    }

    [Fact]
    public async Task Course_with_empty_days_in_the_middle_passes_them_and_stops()
    {
        // 진도 34: 칸은 Day 28, 21, 6으로 있지만 카드가 없다
        var (client, id) = await ReservedCourse([1, 30], progress: 30);
        Assert.Equal([30, 31, 32, 33, 36, 43, 58], await StudyUntilStopped(client, id, from: 30, last: 58));
    }

    [Fact]
    public async Task Course_reserved_before_a_long_run_of_empty_days_passes_them_and_stops()
    {
        // 진도 5: 칸은 Day 5, 4, 3, 2로 있지만 카드가 없고, 새 Day(20)는 아직 남았다
        var (client, id) = await ReservedCourse([1, 20], progress: 1);
        Assert.Equal([1, 2, 3, 4, 7, 14, 20, 21, 22, 23, 26, 29, 33, 48], await StudyUntilStopped(client, id, from: 1, last: 48));
    }

    [Fact]
    public async Task Days_with_the_app_closed_count_the_same_as_days_it_was_opened()
    {
        var (client, id) = await ReservedCourse([1, 2, 3], progress: 9);
        await client.Sync(_app.SyncItem((await Today(client, id)).Cards.Single().CardId));

        _app.AdvanceDays(3); // 공부한 9, 빈 10과 11
        Assert.Equal(12, (await Today(client, id)).Progress);
        _app.AdvanceDays(300); // 빈 12와 13을 지나 카드가 있는 14에서 기다린다
        client = await _app.LoginAsync(); // 그 사이 로그인이 끊겼다
        var today = await Today(client, id);
        Assert.Equal((14, new StopPlanDto(1, true, 18)), (today.Progress, today.StopPlan));
        Assert.Equal([1], today.Cards.Select(c => c.Day));
    }

    [Fact]
    public async Task Reinforcement_on_an_empty_day_is_offered_and_the_day_counts_once()
    {
        var (client, id) = await ReservedCourse([1, 2, 3], progress: 9);
        await client.Sync(_app.SyncItem((await Today(client, id)).Cards.Single().CardId, grade: CardGrade.Again, offset: 28));
        _app.AdvanceDays(1);

        var empty = await Today(client, id);
        Assert.Equal((10, 0, 1), (empty.Progress, empty.Total, empty.ReinforceTotal));
        await client.Sync(_app.SyncItem(Assert.Single(empty.Cards).CardId, grade: CardGrade.Easy));
        _app.AdvanceDays(1);
        Assert.Equal(11, (await Today(client, id)).Progress);
    }

    [Fact]
    public async Task Course_without_a_reservation_still_waits_on_a_day_without_cards()
    {
        var (client, id) = await ActiveCourse([1, 30], progress: 10);
        _app.AdvanceDays(5);
        var today = await Today(client, id);
        Assert.Equal((10, 0), (today.Progress, today.Total));
    }
}
