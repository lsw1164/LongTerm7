using System.Net;
using System.Net.Http.Json;
using LongTerm7.Shared;

namespace LongTerm7.Server.Tests;

/// <summary>동기화: 제출과 채점은 POST /api/sync로만 받는다 (docs/design.md D13).</summary>
public sealed class SyncTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    private async Task<(HttpClient Client, CourseDto Course)> ActiveCourse(int cards = 30, int startProgress = 1)
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("기본동사100");
        await client.SeedCards(course.Id, cards);
        course = await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{course.Id}/activate", new ActivateCourseRequest(startProgress));
        return (client, course);
    }

    private static Task<TodayCourseDto> Today(HttpClient client, long courseId) => client.GetOk<TodayCourseDto>($"/api/courses/{courseId}/today");

    [Fact]
    public async Task A_submission_synced_the_next_day_is_saved_on_the_study_day_it_was_written()
    {
        var (client, course) = await ActiveCourse();
        var card = (await Today(client, course.Id)).Cards.Single();
        var writtenAt = _app.Time.GetUtcNow().AddHours(8); // 10-18 20:00 KST

        _app.AdvanceDays(1); // 오프라인으로 하루를 넘긴 뒤 보낸다
        var id = Guid.NewGuid();
        var saved = await client.Sync(new SyncRequest(id, card.CardId, "  I write.  ", writtenAt, ScheduleOffset: 0));

        Assert.Equal((id, "I write.", "2026-10-18", writtenAt.UtcDateTime), (saved.ClientId, saved.Text, saved.StudyDate, saved.SubmittedAt));
        var today = await Today(client, course.Id);
        Assert.Equal(2, today.Progress); // 어제 공부한 날로 센다
        Assert.False(today.Cards.Single(c => c.CardId == card.CardId).DoneToday);
    }

    [Fact]
    public async Task A_late_submission_from_before_the_anchor_moves_progress_up_once_for_that_day()
    {
        var (client, course) = await ActiveCourse();
        var card = (await Today(client, course.Id)).Cards.Single();
        var late = _app.SyncItem(card.CardId) with { SubmittedAt = _app.Time.GetUtcNow().AddHours(8) }; // 10-18 20:00 KST, 오프라인

        _app.AdvanceDays(1);
        Assert.Equal(1, (await Today(client, course.Id)).Progress); // 다른 기기가 먼저 오늘 세트를 받아 기준점이 10-19로 옮겨졌다

        await client.Sync(late);
        Assert.Equal(2, (await Today(client, course.Id)).Progress);

        await client.Sync(late); // 다시 보낸 것
        await client.Sync(late with { ClientId = Guid.NewGuid(), Text = "again" }); // 같은 날 늦게 온 다른 제출
        var today = await Today(client, course.Id);
        Assert.Equal(2, today.Progress);
        Assert.Equal([2, 1], today.Slots.Select(s => s.Day));
    }

    [Fact]
    public async Task Items_that_can_never_be_saved_are_rejected_with_4xx()
    {
        var (alice, course) = await ActiveCourse();
        var card = (await Today(alice, course.Id)).Cards.Single();
        var bad = new object[]
        {
            _app.SyncItem(card.CardId, "   "),
            _app.SyncItem(card.CardId, new string('a', 2001)),
            _app.SyncItem(card.CardId, offset: 5), // 7차 칸이 아니다
            _app.SyncItem(card.CardId) with { ClientId = Guid.Empty },
            _app.SyncItem(card.CardId) with { SubmittedAt = default },
            new { clientId = Guid.NewGuid(), cardId = card.CardId, text = "a", submittedAt = _app.Time.GetUtcNow(), grade = "Perfect" },
            new { clientId = Guid.NewGuid(), cardId = card.CardId, text = "a", submittedAt = _app.Time.GetUtcNow(), grade = 9 },
        };
        foreach (var body in bad)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync("/api/sync", body)).StatusCode);
        }

        var bob = await _app.LoginAsync("bob@test.dev");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync("/api/sync", _app.SyncItem(card.CardId))).StatusCode);

        await alice.DeleteAsync($"/api/cards/{card.CardId}"); // 오프라인인 사이 다른 기기에서 카드를 지웠다
        Assert.Equal(HttpStatusCode.NotFound, (await alice.PostAsJsonAsync("/api/sync", _app.SyncItem(card.CardId))).StatusCode);
        Assert.Equal(1, (await Today(alice, course.Id)).Progress);
    }

    [Fact]
    public async Task Submissions_and_grades_are_accepted_only_through_sync()
    {
        var (client, course) = await ActiveCourse();
        var card = (await Today(client, course.Id)).Cards.Single();
        var saved = await client.Sync(_app.SyncItem(card.CardId));

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/cards/{card.CardId}/submissions", new { text = "old app" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/submissions/{saved.Id}/grade", new { grade = "Easy" })).StatusCode);
        var history = await client.GetOk<SubmissionPageDto>($"/api/cards/{card.CardId}/submissions");
        Assert.Equal([(saved.Id, (CardGrade?)null)], history.Items.Select(s => (s.Id, s.Grade)));
    }

    [Fact]
    public async Task A_submission_time_ahead_of_the_server_clock_is_saved_as_now()
    {
        var (client, course) = await ActiveCourse();
        var card = (await Today(client, course.Id)).Cards.Single();
        var saved = await client.Sync(_app.SyncItem(card.CardId) with { SubmittedAt = _app.Time.GetUtcNow().AddDays(1) }); // 기기 시계가 빠르다
        Assert.Equal(("2026-10-18", _app.Time.GetUtcNow().UtcDateTime), (saved.StudyDate, saved.SubmittedAt));
    }

    [Fact]
    public async Task Sending_the_same_item_again_saves_it_once_and_the_last_grade_wins()
    {
        var (client, course) = await ActiveCourse();
        var card = (await Today(client, course.Id)).Cards.Single();
        var item = _app.SyncItem(card.CardId, "I write.");

        var first = await client.Sync(item);
        var resent = await client.Sync(item); // 응답을 받지 못해 다시 보냈다
        Assert.Equal(first.Id, resent.Id);

        await client.Sync(item with { Grade = CardGrade.Hard });
        await client.Sync(item with { Text = "changed", Grade = CardGrade.Easy }); // 다른 기기에서 채점을 바꿨다
        var regraded = await client.Sync(item); // 채점 없이 다시 보내도 채점은 지우지 않는다

        Assert.Equal((first.Id, "I write.", CardGrade.Easy), (regraded.Id, regraded.Text, regraded.Grade));
        var history = await client.GetOk<SubmissionPageDto>($"/api/cards/{card.CardId}/submissions");
        Assert.Equal([(first.Id, CardGrade.Easy)], history.Items.Select(s => (s.Id, s.Grade)));
    }
}
