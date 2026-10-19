using System.Net;
using System.Net.Http.Json;
using LongTerm7.Server.Data;
using LongTerm7.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LongTerm7.Server.Tests;

public sealed class AuthTests : IDisposable
{
    private readonly AppFactory _app = new();

    public void Dispose() => _app.Dispose();

    [Theory]
    [InlineData("/api/courses")]
    [InlineData("/api/today")]
    [InlineData("/api/auth/me")]
    [InlineData("/api/export")]
    public async Task Api_answers_401_instead_of_redirecting(string url)
    {
        var client = _app.CreateClient(new() { AllowAutoRedirect = false });
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Dev_login_sets_cookie_and_me_returns_user_with_study_date()
    {
        var client = await _app.LoginAsync("Someone@Test.dev");
        var me = await client.GetOk<MeDto>("/api/auth/me");
        Assert.Equal("Someone@Test.dev", me.Email);
        Assert.Equal("Asia/Seoul", me.TimeZone);
        Assert.Equal(4, me.RolloverHour);
        Assert.Equal("2026-10-18", me.Today);
    }

    [Fact]
    public async Task Logout_clears_session()
    {
        var client = await _app.LoginAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Providers_report_dev_login_and_no_google_without_config()
    {
        var providers = await _app.CreateClient().GetOk<AuthProvidersDto>("/api/auth/providers");
        Assert.True(providers.Dev);
        Assert.False(providers.Google);
        Assert.Equal(HttpStatusCode.NotFound, (await _app.CreateClient().GetAsync("/api/auth/login")).StatusCode);
    }

    [Theory]
    [InlineData("/courses", "/courses")]
    [InlineData("/study/3?x=1", "/study/3?x=1")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("https://evil.example/", "/")]
    public void Return_url_must_be_local(string? input, string expected)
    {
        Assert.Equal(expected, LongTerm7.Server.Auth.AuthSetup.SafeReturnUrl(input));
    }

    [Fact]
    public async Task Dev_login_is_disabled_unless_configured()
    {
        using var app = new AppFactory();
        var client = app.WithWebHostBuilder(b => b.UseSetting("Auth:DevLogin", "false")).CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/dev-login", new DevLoginRequest("x@test.dev", null));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Settings_validate_time_zone_and_change_study_date()
    {
        var client = await _app.LoginAsync();
        var bad = await client.PutAsJsonAsync("/api/me/settings", new UpdateSettingsRequest("Mars/Base", 4));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        // 2026-10-18 03:00 UTC = 10-17 23:00 New York → 학습일 10-17
        var me = await client.Send<MeDto>(HttpMethod.Put, "/api/me/settings", new UpdateSettingsRequest("America/New_York", 4));
        Assert.Equal("2026-10-17", me.Today);
    }

    [Fact]
    public async Task Unknown_api_route_is_404_not_spa_fallback()
    {
        var client = await _app.LoginAsync();
        var response = await client.GetAsync("/api/nope");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Data_protection_keys_are_stored_in_database()
    {
        await _app.LoginAsync();
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.NotEmpty(db.DataProtectionKeys);
    }

    [Fact]
    public async Task Users_cannot_reach_each_others_data()
    {
        var alice = await _app.LoginAsync("alice@test.dev");
        var course = await alice.CreateCourse("Alice only");
        await alice.SeedCards(course.Id, 1);
        var cards = await alice.GetOk<List<CardDto>>($"/api/courses/{course.Id}/cards");

        var bob = await _app.LoginAsync("bob@test.dev");
        Assert.Empty(await bob.GetOk<List<CourseDto>>("/api/courses"));
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/courses/{course.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/cards/{cards[0].Id}/submissions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await bob.PostAsJsonAsync($"/api/cards/{cards[0].Id}/submissions", new SubmitRequest("hi"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/courses/{course.Id}/export")).StatusCode);
    }
}
