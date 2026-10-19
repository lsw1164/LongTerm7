using System.Net;
using System.Net.Http.Json;
using LongTerm7.Shared;

namespace LongTerm7.Server.Tests;

public sealed class CourseTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Course_crud_with_validation()
    {
        var client = await _app.LoginAsync();
        var created = await client.CreateCourse("기본동사100");
        Assert.Equal(100, created.DayCapacity);
        Assert.Equal(CardDirection.KoreanToEnglish, created.Direction);
        Assert.False(created.IsActive);
        Assert.Null(created.Progress);

        var duplicate = await client.PostAsJsonAsync("/api/courses", new UpsertCourseRequest("기본동사100"));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        var blank = await client.PostAsJsonAsync("/api/courses", new UpsertCourseRequest("  "));
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        var tooMany = await client.PostAsJsonAsync("/api/courses", new UpsertCourseRequest("큰", CourseDefaults.MaxDayCapacity + 1));
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        foreach (var direction in new[] { "7", "\"Sideways\"" })
        {
            var bad = await client.PostAsync("/api/courses", new StringContent($$"""{"name":"방향","direction":{{direction}}}""", System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        var updated = await client.Send<CourseDto>(HttpMethod.Put, $"/api/courses/{created.Id}", new UpsertCourseRequest("SmallTalk", 50, CardDirection.EnglishToKorean));
        Assert.Equal(("SmallTalk", 50, CardDirection.EnglishToKorean), (updated.Name, updated.DayCapacity, updated.Direction));

        await client.SeedCards(created.Id, 3); // Day 1, 2, 3
        var shrink = await client.PutAsJsonAsync($"/api/courses/{created.Id}", new UpsertCourseRequest("SmallTalk", 2));
        Assert.Equal(HttpStatusCode.BadRequest, shrink.StatusCode);

        var list = await client.GetOk<List<CourseDto>>("/api/courses");
        Assert.Equal((3, 3), (list.Single().CardCount, list.Single().DayCount));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/courses/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/courses/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task Cards_keep_contiguous_positions_within_each_day()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("묶음");
        Task<CardDto> Add(string korean, int? day, int? position = null) =>
            client.Send<CardDto>(HttpMethod.Post, $"/api/courses/{course.Id}/cards", new UpsertCardRequest(korean, korean + " en", null, day, position), 201);

        var a = await Add("가", 1);
        var b = await Add("나", 1);
        await Add("다", 2);
        var d = await Add("라", null); // Day를 안 주면 마지막 Day 다음
        Assert.Equal((3, 1), (d.Day, d.Position));
        Assert.Equal((1, 2), (b.Day, b.Position));

        var first = await Add("처음", 1, position: 1);
        Assert.Equal((1, 1), (first.Day, first.Position));
        // 다른 Day로 옮기면 그 Day의 맨 뒤에 붙는다
        var moved = await client.Send<CardDto>(HttpMethod.Put, $"/api/cards/{first.Id}", new UpsertCardRequest("처음", "First", "메모", Day: 2));
        Assert.Equal((2, 2), (moved.Day, moved.Position));
        // Day 안에서 순서 바꾸기
        await client.Send<CardDto>(HttpMethod.Put, $"/api/cards/{b.Id}", new UpsertCardRequest("나", "나 en", null, Position: 1));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/cards/{a.Id}")).StatusCode);

        var cards = await client.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards");
        Assert.Equal([("나", 1, 1), ("다", 2, 1), ("처음", 2, 2), ("라", 3, 1)], cards.Select(c => (c.Korean, c.Day, c.Position)));
        Assert.Equal("메모", cards[2].Note);
    }

    [Fact]
    public async Task Day_capacity_and_cards_per_day_limit_adding_and_moving()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("작은", dayCapacity: 2);
        var url = $"/api/courses/{course.Id}/cards";

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, new UpsertCardRequest("셋째 날", "x", null, Day: 3))).StatusCode);
        await client.SeedCards(course.Id, 2); // Day 1, 2
        var full = await client.PostAsJsonAsync(url, new UpsertCardRequest("새 Day", "x"));
        Assert.Equal(HttpStatusCode.BadRequest, full.StatusCode);
        Assert.Contains("Day 수", (await full.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>())!.Detail);

        for (var i = 1; i < CourseDefaults.MaxCardsPerDay; i++)
        {
            await client.Send<CardDto>(HttpMethod.Post, url, new UpsertCardRequest($"가득 {i}", "x", null, Day: 1), 201);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, new UpsertCardRequest("넘침", "x", null, Day: 1))).StatusCode);

        var day2 = (await client.GetOk<List<CardDto>>(url)).Single(c => c.Day == 2);
        var move = await client.PutAsJsonAsync($"/api/cards/{day2.Id}", new UpsertCardRequest(day2.Korean, day2.English, null, Day: 1));
        Assert.Equal(HttpStatusCode.BadRequest, move.StatusCode);
    }

    [Fact]
    public async Task Card_validation()
    {
        var client = await _app.LoginAsync();
        var course = await client.CreateCourse("검증");
        var response = await client.PostAsJsonAsync($"/api/courses/{course.Id}/cards", new UpsertCardRequest("한글만", " "));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var dayZero = await client.PostAsJsonAsync($"/api/courses/{course.Id}/cards", new UpsertCardRequest("가", "a", null, Day: 0));
        Assert.Equal(HttpStatusCode.BadRequest, dayZero.StatusCode);
    }
}
