using LongTerm7.Shared;

namespace LongTerm7.Server.Tests;

/// <summary>채점과 보강 복습 (docs/design.md §2.5).</summary>
public sealed class GradingTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    private static Task<TodayCourseDto> Today(HttpClient client, long courseId) => client.GetOk<TodayCourseDto>($"/api/courses/{courseId}/today");

    /// <summary>오늘 세트의 카드에 제출하고 채점한다. 7차 칸의 offset은 기기가 오늘 세트에서 읽어 함께 보낸다.</summary>
    private async Task<SubmissionDto> SubmitAndGrade(HttpClient client, long courseId, long cardId, CardGrade grade)
    {
        var today = await Today(client, courseId);
        var card = today.Cards.Single(c => c.CardId == cardId);
        int? offset = card.Reinforce ? null : today.Slots.Single(s => s.Label == card.SlotLabel).Offset;
        return await client.Sync(_app.SyncItem(cardId, "answer", grade, offset));
    }

    /// <summary>
    /// Day 1에 firstDay장, Day 2..days에 한 장씩 넣고 진도 29에서 시작한다. 진도 29의 15일 후 칸이 Day 1이다.
    /// days가 29보다 커야 다음 날(진도 30)의 7차 세트에 Day 1이 다시 들어가지 않는다.
    /// </summary>
    private async Task<(HttpClient Client, long CourseId)> CourseAtLastSlotOfDayOne(int firstDay = 1, int days = 40)
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("보강");
        var rows = Enumerable.Range(1, firstDay).Select(i => $"1,첫날 {i},first {i}")
            .Concat(Enumerable.Range(2, days - 1).Select(d => $"{d},한글 {d},English {d}"));
        await HttpClientExtensions.EnsureStatus(await client.PostCsv($"/api/courses/{course.Id}/import", "day,korean,english\n" + string.Join("\n", rows)), 200);
        await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{course.Id}/activate", new ActivateCourseRequest(29));
        return (client, course.Id);
    }

    [Fact]
    public async Task Hard_at_the_last_slot_comes_back_three_days_later_as_reinforce()
    {
        var (client, courseId) = await CourseAtLastSlotOfDayOne();
        var today = await Today(client, courseId);
        Assert.Equal("15일 후", today.Slots.Single(s => s.Day == 1).Label);
        var card = today.Cards.Single(c => c.Day == 1);
        var graded = await SubmitAndGrade(client, courseId, card.CardId, CardGrade.Hard);
        Assert.Equal(CardGrade.Hard, graded.Grade);
        Assert.Equal(0, today.ReinforceTotal);

        _app.AdvanceDays(1); // 진도 30. 어려움은 3일 뒤라 아직 없다
        Assert.Equal(0, (await Today(client, courseId)).ReinforceTotal);

        _app.AdvanceDays(2); // 쉬었으므로 진도는 그대로 30
        today = await Today(client, courseId);
        Assert.Equal(30, today.Progress);
        Assert.Equal((0, 1, 0), (today.ReinforceDone, today.ReinforceTotal, today.ReinforceBacklog));
        var reinforce = today.Cards[^1];
        Assert.Equal((card.CardId, true, "보강", "첫날 1"), (reinforce.CardId, reinforce.Reinforce, reinforce.SlotLabel, reinforce.Prompt));
        Assert.Equal(7, today.Total); // 7차 세트는 따로 센다
        Assert.DoesNotContain(today.Cards.Take(today.Cards.Count - 1), c => c.Reinforce);

        await SubmitAndGrade(client, courseId, card.CardId, CardGrade.Good);
        today = await Today(client, courseId);
        Assert.Equal((1, 1), (today.ReinforceDone, today.ReinforceTotal)); // 오늘 목록은 그대로 두고 완료로 센다
        Assert.True(today.Cards[^1].DoneToday);

        _app.AdvanceDays(1); // 보통 → 7일 간격
        Assert.Equal(0, (await Today(client, courseId)).ReinforceTotal);
        _app.AdvanceDays(6);
        Assert.Equal(1, (await Today(client, courseId)).ReinforceTotal);
    }

    [Fact]
    public async Task Regrading_the_same_day_replaces_the_grade()
    {
        var (client, courseId) = await CourseAtLastSlotOfDayOne();
        var card = (await Today(client, courseId)).Cards.Single(c => c.Day == 1);
        var graded = await SubmitAndGrade(client, courseId, card.CardId, CardGrade.Again);
        // 지난 제출의 ClientId로 채점만 다시 보낸다
        var regraded = await client.Sync(new SyncRequest(graded.ClientId, card.CardId, graded.Text, graded.SubmittedAt, Grade: CardGrade.Easy));
        Assert.Equal(CardGrade.Easy, regraded.Grade);

        var page = await client.GetOk<SubmissionPageDto>($"/api/cards/{card.CardId}/submissions");
        Assert.Equal(CardGrade.Easy, page.Items.Single().Grade);
        Assert.Contains("\"grade\":\"Easy\"", await client.GetStringAsync($"/api/cards/{card.CardId}/submissions")); // 채점은 JSON에 이름으로 나간다

        _app.AdvanceDays(1);
        Assert.Equal(0, (await Today(client, courseId)).ReinforceTotal);
    }

    [Fact]
    public async Task Grading_other_slots_or_good_grades_does_not_reinforce()
    {
        var (client, courseId) = await CourseAtLastSlotOfDayOne();
        var today = await Today(client, courseId);
        await SubmitAndGrade(client, courseId, today.Cards.Single(c => c.Day == 29).CardId, CardGrade.Again); // 0일차 칸
        await SubmitAndGrade(client, courseId, today.Cards.Single(c => c.Day == 1).CardId, CardGrade.Good);

        _app.AdvanceDays(3);
        Assert.Equal(0, (await Today(client, courseId)).ReinforceTotal);
    }

    [Fact]
    public async Task Reinforce_shows_at_most_twenty_a_day_and_keeps_the_list_while_grading()
    {
        var (client, courseId) = await CourseAtLastSlotOfDayOne(firstDay: 25);
        foreach (var card in (await Today(client, courseId)).Cards.Where(c => c.Day == 1))
        {
            await SubmitAndGrade(client, courseId, card.CardId, CardGrade.Again);
        }

        _app.AdvanceDays(1);
        var today = await Today(client, courseId);
        Assert.Equal((0, 20, 5), (today.ReinforceDone, today.ReinforceTotal, today.ReinforceBacklog));
        var shown = today.Cards.Where(c => c.Reinforce).Select(c => c.CardId).ToList();

        foreach (var id in shown.Take(3)) await SubmitAndGrade(client, courseId, id, CardGrade.Good);
        today = await Today(client, courseId);
        Assert.Equal((3, 20, 5), (today.ReinforceDone, today.ReinforceTotal, today.ReinforceBacklog));
        Assert.Equal(shown, today.Cards.Where(c => c.Reinforce).Select(c => c.CardId));
    }
}
