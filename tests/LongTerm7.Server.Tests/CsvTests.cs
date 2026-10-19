using System.Net;
using System.Net.Http.Json;
using System.Text;
using LongTerm7.Shared;

namespace LongTerm7.Server.Tests;

public sealed class CsvTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    private static async Task<ImportResultDto> Import(HttpClient client, string url, string csv, int expectedStatus = 200)
    {
        var response = await client.PostCsv(url, csv);
        await HttpClientExtensions.EnsureStatus(response, expectedStatus);
        return (await response.Content.ReadFromJsonAsync<ImportResultDto>())!;
    }

    [Fact]
    public async Task Course_export_has_bom_header_and_quotes_and_round_trips()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("기본동사");
        var result = await Import(client, $"/api/courses/{course.Id}/import",
            "day,korean,english,note\n2,\"둘, 그리고\",Two,\n1,하나,One,\"메모 \"\"인용\"\"\"\n");
        Assert.Equal(2, result.Inserted);

        var response = await client.GetAsync($"/api/courses/{course.Id}/export");
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("기본동사.csv", response.Content.Headers.ContentDisposition?.FileNameStar);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        Assert.Equal("day,korean,english,note\r\n1,하나,One,\"메모 \"\"인용\"\"\"\r\n2,\"둘, 그리고\",Two,\r\n", text);

        var other = await client.CreateCourse("복사본");
        Assert.Equal(2, (await Import(client, $"/api/courses/{other.Id}/import", Encoding.UTF8.GetString(bytes))).Inserted);
        var cards = await client.GetOk<List<CardDto>>($"/api/courses/{other.Id}/cards");
        Assert.Equal(["하나", "둘, 그리고"], cards.Select(c => c.Korean));
    }

    [Fact]
    public async Task Append_adds_after_existing_cards()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("추가");
        await client.SeedCards(course.Id, 2);
        var result = await Import(client, $"/api/courses/{course.Id}/import?mode=append", "korean,english\n셋,Three\n");
        Assert.Equal((1, 0, 0), (result.Inserted, result.Updated, result.Deleted));
        var cards = await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards");
        Assert.Equal(["한글 1", "한글 2", "셋"], cards.Select(c => c.Korean));
        Assert.Equal([(1, 1), (2, 1), (3, 1)], cards.Select(c => (c.Day, c.Position))); // day가 빈 행은 마지막 Day 다음 Day
    }

    [Fact]
    public async Task Append_with_day_goes_to_the_end_of_that_day()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("Day에 추가");
        await client.SeedCards(course.Id, 2);
        var result = await Import(client, $"/api/courses/{course.Id}/import", "day,korean,english\n1,추가,Extra\n");
        Assert.Equal(1, result.Inserted);
        var cards = await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards");
        Assert.Equal([("한글 1", 1, 1), ("추가", 1, 2), ("한글 2", 2, 1)], cards.Select(c => (c.Korean, c.Day, c.Position)));
    }

    [Fact]
    public async Task Replace_matches_cards_by_order_within_each_day()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("Day별 교체");
        await client.SeedCards(course.Id, 4, cardsPerDay: 2); // Day 1: 한글 1, 2 / Day 2: 한글 3, 4
        var before = await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards");
        await client.PostAsJsonAsync($"/api/cards/{before[3].Id}/submissions", new SubmitRequest("kept"));

        var result = await Import(client, $"/api/courses/{course.Id}/import?mode=replace",
            "day,korean,english\n2,고친 셋,Three\n2,고친 넷,Four\n2,새 다섯,Five\n");
        Assert.Equal((1, 2, 2), (result.Inserted, result.Updated, result.Deleted));

        var after = await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards");
        Assert.Equal([2, 2, 2], after.Select(c => c.Day));
        Assert.Equal([before[2].Id, before[3].Id], after.Take(2).Select(c => c.Id));
        Assert.Equal(1, after[1].SubmissionCount);
    }

    [Fact]
    public async Task Replace_updates_in_place_keeping_history_and_trims_extra_cards()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("교체");
        await client.SeedCards(course.Id, 3);
        var before = await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards");
        await client.PostAsJsonAsync($"/api/cards/{before[1].Id}/submissions", new SubmitRequest("kept"));

        var result = await Import(client, $"/api/courses/{course.Id}/import?mode=replace", "korean,english\n한글 1,English 1\n고친 둘,Fixed two\n");
        Assert.Equal((0, 1, 1), (result.Inserted, result.Updated, result.Deleted));

        var after = await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards");
        Assert.Equal([before[0].Id, before[1].Id], after.Select(c => c.Id));
        Assert.Equal("고친 둘", after[1].Korean);
        Assert.Equal(1, after[1].SubmissionCount);
    }

    [Fact]
    public async Task Invalid_rows_return_400_with_lines_and_change_nothing()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("오류");
        var result = await Import(client, $"/api/courses/{course.Id}/import", "korean,english\n좋음,Good\n,Missing korean\n나쁨,\n", 400);
        Assert.Equal([3, 4], result.Errors.Select(e => e.Line));
        Assert.Empty(await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards"));

        var badMode = await client.PostCsv($"/api/courses/{course.Id}/import?mode=merge", "korean,english\n가,a\n");
        Assert.Equal(HttpStatusCode.BadRequest, badMode.StatusCode);
    }

    [Fact]
    public async Task Import_beyond_day_capacity_or_cards_per_day_is_rejected()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("작은", dayCapacity: 2);
        var result = await Import(client, $"/api/courses/{course.Id}/import", "korean,english\n가,a\n나,b\n다,c\n", 400);
        Assert.Equal(4, result.Errors.Single().Line);
        Assert.Contains("Day 수(2)", result.Errors.Single().Message);

        var crowded = "day,korean,english\n" + string.Join("\n", Enumerable.Range(1, CourseDefaults.MaxCardsPerDay + 1).Select(i => $"1,가{i},a"));
        result = await Import(client, $"/api/courses/{course.Id}/import", crowded, 400);
        Assert.Contains($"{CourseDefaults.MaxCardsPerDay}장까지", result.Errors.Single().Message);
        Assert.Empty(await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards"));
    }

    [Fact]
    public async Task Multi_import_sizes_new_courses_to_their_last_day()
    {
        var client = await _app.LoginAsync();
        await Import(client, "/api/import", "course,day,korean,english\n긴 교재,150,가,a\n짧은 교재,3,나,b\n");
        var courses = await client.GetOk<List<CourseDto>>("/api/courses");
        Assert.Equal([("긴 교재", 150, 150), ("짧은 교재", 100, 3)], courses.Select(s => (s.Name, s.DayCapacity, s.DayCount)));
    }

    [Fact]
    public async Task Multi_import_creates_and_fills_courses_and_multi_export_filters()
    {
        var client = await _app.LoginAsync();
        var existing = await client.CreateCourse("SmallTalk");
        await client.SeedCards(existing.Id, 1);

        var csv = "course,day,korean,english,note\nModelExamples,1,가,A,\nSmallTalk,,나,B,\nModelExamples,2,다,C,메모\n";
        var result = await Import(client, "/api/import", csv);
        Assert.Equal((3, 1), (result.Inserted, result.CoursesCreated));

        var courses = await client.GetOk<List<CourseDto>>("/api/courses");
        Assert.Equal([("SmallTalk", 2), ("ModelExamples", 2)], courses.Select(s => (s.Name, s.CardCount)));

        var all = await client.GetStringAsync("/api/export"); // GetStringAsync는 BOM을 떼고 디코딩한다
        Assert.Equal(
            "course,day,korean,english,note\r\nSmallTalk,1,한글 1,English 1,\r\nSmallTalk,2,나,B,\r\nModelExamples,1,가,A,\r\nModelExamples,2,다,C,메모\r\n",
            all);
        var one = await client.GetStringAsync($"/api/export?courseIds={courses[1].Id}");
        Assert.DoesNotContain("SmallTalk", one);

        var missingCourse = await Import(client, "/api/import", "korean,english\n가,a\n", 400);
        Assert.Contains("course", missingCourse.Errors.Single().Message);
    }

    [Fact]
    public async Task Multi_import_of_own_export_with_replace_is_idempotent()
    {
        var client = await _app.LoginAsync();
        await Import(client, "/api/import", "course,korean,english\nA,가,a\nB,나,b\n");
        var export = await client.GetStringAsync("/api/export");
        var result = await Import(client, "/api/import?mode=replace", export);
        Assert.Equal((0, 0, 0, 0), (result.Inserted, result.Updated, result.Deleted, result.CoursesCreated));
    }
}
