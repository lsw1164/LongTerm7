using System.Net;
using System.Net.Http.Json;
using LongTerm7.Shared;

namespace LongTerm7.Server.Tests;

public sealed class StudyTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    private async Task<(HttpClient Client, CourseDto Course)> ActiveCourse(int cards = 30, int cardsPerDay = 1, int startProgress = 1)
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("기본동사100");
        await client.SeedCards(course.Id, cards, cardsPerDay);
        course = await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{course.Id}/activate", new ActivateCourseRequest(startProgress));
        return (client, course);
    }

    private static Task<TodayCourseDto> Today(HttpClient client, long courseId) => client.GetOk<TodayCourseDto>($"/api/courses/{courseId}/today");

    private static async Task Submit(HttpClient client, long cardId, string text = "My answer.")
    {
        var response = await client.PostAsJsonAsync($"/api/cards/{cardId}/submissions", new SubmitRequest(text));
        await HttpClientExtensions.EnsureStatus(response, 201);
    }

    [Fact]
    public async Task Activation_starts_at_progress_one_with_single_slot()
    {
        var (client, course) = await ActiveCourse();
        Assert.True(course.IsActive);
        Assert.Equal((1, 1, 1), (course.Progress, course.Day, course.Round));

        var today = await Today(client, course.Id);
        Assert.Equal((1, 1), (today.Progress, today.Day));
        Assert.Equal(CardDirection.KoreanToEnglish, today.Direction);
        Assert.Equal([1], today.Slots.Select(s => s.Day));
        Assert.Equal("0일차", today.Slots[0].Label);
        Assert.Equal((0, 1), (today.Done, today.Total));
        Assert.Equal("한글 1", today.Cards.Single().Prompt);
    }

    [Fact]
    public async Task Submitting_marks_card_done_and_returns_model_answer()
    {
        var (client, course) = await ActiveCourse();
        var card = (await Today(client, course.Id)).Cards.Single();

        var response = await client.PostAsJsonAsync($"/api/cards/{card.CardId}/submissions", new SubmitRequest("  I write.  "));
        await HttpClientExtensions.EnsureStatus(response, 201);
        var result = (await response.Content.ReadFromJsonAsync<SubmitResultDto>())!;
        Assert.Equal("English 1", result.Answer);
        Assert.Equal("I write.", result.Submission.Text);
        Assert.Equal("2026-10-18", result.Submission.StudyDate);

        var today = await Today(client, course.Id);
        Assert.True(today.Cards.Single().DoneToday);
        Assert.Equal((1, 1), (today.Done, today.Total));

        var empty = await client.PostAsJsonAsync($"/api/cards/{card.CardId}/submissions", new SubmitRequest("   "));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task Progress_advances_only_after_days_with_study()
    {
        var (client, course) = await ActiveCourse();
        await Submit(client, (await Today(client, course.Id)).Cards[0].CardId);

        _app.AdvanceDays(1); // 공부한 다음 날 → 진도 2
        var today = await Today(client, course.Id);
        Assert.Equal(2, today.Progress);
        Assert.Equal([2, 1], today.Slots.Select(s => s.Day));
        Assert.Equal(["0일차", "1일차"], today.Slots.Select(s => s.Label));
        Assert.Equal(0, today.Done);

        _app.AdvanceDays(1); // 어제 쉬었으므로 진도는 그대로
        Assert.Equal(2, (await Today(client, course.Id)).Progress);

        await Submit(client, (await Today(client, course.Id)).Cards[0].CardId);
        await Submit(client, (await Today(client, course.Id)).Cards[0].CardId); // 같은 날 두 번 제출해도 하루로 센다
        Assert.Equal(2, (await Today(client, course.Id)).Progress); // 오늘 공부해도 오늘의 진도는 그대로

        _app.AdvanceDays(1);
        Assert.Equal(3, (await Today(client, course.Id)).Progress);
    }

    [Fact]
    public async Task Late_night_study_counts_for_previous_study_day()
    {
        var (client, course) = await ActiveCourse();
        _app.Time.Advance(TimeSpan.FromHours(14)); // 10-19 02:00 KST → 학습일 10-18
        await Submit(client, (await Today(client, course.Id)).Cards[0].CardId);
        var today = await Today(client, course.Id);
        Assert.Equal((1, 1), (today.Progress, today.Done));

        _app.Time.Advance(TimeSpan.FromHours(2)); // 04:00 KST → 학습일 10-19
        Assert.Equal(2, (await Today(client, course.Id)).Progress);
    }

    [Fact]
    public async Task Set_progress_follows_seven_step_schedule()
    {
        var (client, course) = await ActiveCourse(cards: 100);
        var updated = await client.Send<CourseDto>(HttpMethod.Put, $"/api/courses/{course.Id}/progress", new SetProgressRequest(96));
        Assert.Equal((96, 96, 1), (updated.Progress, updated.Day, updated.Round));

        var today = await Today(client, course.Id);
        Assert.Equal([96, 95, 94, 93, 90, 83, 68], today.Slots.Select(s => s.Day));
        Assert.Equal(["0일차", "1일차", "2일차", "3일차", "3일 후", "7일 후", "15일 후"], today.Slots.Select(s => s.Label));
        Assert.Equal(7, today.Total);
        Assert.Equal(["한글 96", "한글 95", "한글 94", "한글 93", "한글 90", "한글 83", "한글 68"], today.Cards.Select(c => c.Prompt));

        await client.Send<CourseDto>(HttpMethod.Put, $"/api/courses/{course.Id}/progress", new SetProgressRequest(101));
        today = await Today(client, course.Id);
        Assert.Equal((101, 1, 2), (today.Progress, today.Day, today.Round)); // 진도 101은 2회차 Day 1
        Assert.Equal([1, 100, 99, 98, 95, 88, 73], today.Slots.Select(s => s.Day));
    }

    [Fact]
    public async Task A_day_holds_several_cards_in_order()
    {
        var (client, course) = await ActiveCourse(cards: 12, cardsPerDay: 3, startProgress: 2);
        var today = await Today(client, course.Id);
        Assert.Equal([2, 1], today.Slots.Select(s => s.Day));
        Assert.Equal(6, today.Total);
        Assert.Equal(["한글 4", "한글 5", "한글 6", "한글 1", "한글 2", "한글 3"], today.Cards.Select(c => c.Prompt));
    }

    [Fact]
    public async Task Days_can_hold_different_counts_and_empty_days_show_as_zero_slots()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("들쭉날쭉");
        await client.PostCsv($"/api/courses/{course.Id}/import", "day,korean,english\n1,가,a\n1,나,b\n3,다,c\n3,라,d\n3,마,e\n");
        await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{course.Id}/activate", new ActivateCourseRequest(3));

        var today = await Today(client, course.Id);
        Assert.Equal(3, today.DayCount); // 한 회차는 카드가 있는 마지막 Day까지
        Assert.Equal([(3, 3), (2, 0), (1, 2)], today.Slots.Select(s => (s.Day, s.Total)));
        Assert.Equal(["다", "라", "마", "가", "나"], today.Cards.Select(c => c.Prompt));
    }

    [Fact]
    public async Task Today_lists_only_active_courses()
    {
        var (client, active) = await ActiveCourse();
        var idle = await client.CreateCourse("쉬는 중");
        await client.SeedCards(idle.Id, 3);

        var today = await client.GetOk<TodayDto>("/api/today");
        Assert.Equal("2026-10-18", today.Today);
        Assert.Equal([active.Id], today.Courses.Select(s => s.CourseId));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/courses/{idle.Id}/today")).StatusCode);
        await client.Send<CourseDto>(HttpMethod.Post, $"/api/courses/{active.Id}/deactivate", null);
        Assert.Empty((await client.GetOk<TodayDto>("/api/today")).Courses);
    }

    [Fact]
    public async Task English_to_korean_course_prompts_english_and_answers_korean()
    {
        var (client, course) = await ActiveCourse(cards: 3);
        course = await client.Send<CourseDto>(HttpMethod.Put, $"/api/courses/{course.Id}",
            new UpsertCourseRequest(course.Name, course.DayCapacity, CardDirection.EnglishToKorean));
        Assert.Equal(CardDirection.EnglishToKorean, course.Direction);

        var today = await Today(client, course.Id);
        Assert.Equal(CardDirection.EnglishToKorean, today.Direction);
        var card = today.Cards.Single();
        Assert.Equal("English 1", card.Prompt);

        var response = await client.PostAsJsonAsync($"/api/cards/{card.CardId}/submissions", new SubmitRequest("한글 하나"));
        await HttpClientExtensions.EnsureStatus(response, 201);
        Assert.Equal("한글 1", (await response.Content.ReadFromJsonAsync<SubmitResultDto>())!.Answer);

        // 방향은 JSON에 이름으로 나간다
        var json = await client.GetStringAsync($"/api/courses/{course.Id}");
        Assert.Contains("\"direction\":\"EnglishToKorean\"", json);
    }

    [Fact]
    public async Task Submission_history_pages_newest_first()
    {
        var (client, course) = await ActiveCourse(cards: 1);
        var cardId = (await Today(client, course.Id)).Cards[0].CardId;
        for (var i = 1; i <= 25; i++) await Submit(client, cardId, $"answer {i}");

        var page1 = await client.GetOk<SubmissionPageDto>($"/api/cards/{cardId}/submissions");
        Assert.Equal(10, page1.Items.Count);
        Assert.Equal("answer 25", page1.Items[0].Text);
        Assert.NotNull(page1.NextBefore);

        var page2 = await client.GetOk<SubmissionPageDto>($"/api/cards/{cardId}/submissions?before={page1.NextBefore}&limit=10");
        Assert.Equal("answer 15", page2.Items[0].Text);
        var page3 = await client.GetOk<SubmissionPageDto>($"/api/cards/{cardId}/submissions?before={page2.NextBefore}&limit=10");
        Assert.Equal(5, page3.Items.Count);
        Assert.Equal("answer 1", page3.Items[^1].Text);
        Assert.Null(page3.NextBefore);

        var card = await client.GetOk<CardDto>($"/api/cards/{cardId}");
        Assert.Equal(25, card.SubmissionCount);
    }
}
