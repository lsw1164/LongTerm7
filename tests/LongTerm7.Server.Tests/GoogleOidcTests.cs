using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using LongTerm7.Server.Auth;
using LongTerm7.Server.Data;
using LongTerm7.Shared;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace LongTerm7.Server.Tests;

/// <summary>
/// Google OIDC 코드 흐름 전체를 가짜 Google로 확인한다:
/// 인가 요청 → /signin-oidc 콜백 → 코드 교환(PKCE) → id_token 검증 → 사용자 저장 → 앱 쿠키.
/// 실제 Google과 다른 것은 discovery 문서, token 엔드포인트, 서명 키뿐이다.
/// </summary>
public sealed class GoogleOidcTests : IDisposable
{
    private const string Issuer = "https://accounts.google.com";
    private const string ClientId = "test-client.apps.googleusercontent.com";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";

    private readonly AppFactory _app = new();
    private readonly FakeGoogle _google = new();
    private readonly WebApplicationFactory<Program> _host;

    public GoogleOidcTests()
    {
        _host = _app.WithWebHostBuilder(b =>
        {
            b.UseSetting("Auth:Google:ClientId", ClientId);
            b.UseSetting("Auth:Google:ClientSecret", "test-secret");
            b.ConfigureTestServices(services =>
            {
                // 상관관계 쿠키 만료와 토큰 수명은 실제 시각으로 검사되므로 이 테스트는 실제 시계를 쓴다.
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(TimeProvider.System);
                services.PostConfigure<OpenIdConnectOptions>(AuthConstants.GoogleScheme, _google.Apply);
            });
        });
    }

    public void Dispose()
    {
        _host.Dispose();
        _app.Dispose();
    }

    [Fact]
    public async Task Code_flow_signs_in_and_stores_google_user()
    {
        var client = NewBrowser();
        Assert.True((await client.GetOk<AuthProvidersDto>("/api/auth/providers")).Google);

        var callback = await SignInWithGoogleAsync(client, "/courses");

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("/courses", callback.Headers.Location!.OriginalString);

        var token = _google.TokenRequest!;
        Assert.Equal("authorization_code", token["grant_type"]);
        Assert.Equal("auth-code", token["code"]);
        Assert.Equal("https://localhost/signin-oidc", token["redirect_uri"]);
        Assert.Equal(_google.CodeChallenge, Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(token["code_verifier"]!))));

        var me = await client.GetOk<MeDto>("/api/auth/me");
        Assert.Equal("learner@gmail.com", me.Email);
        Assert.Equal("Learner", me.Name);
        Assert.Equal("https://example.com/me.png", me.PictureUrl);

        using var scope = _host.Services.CreateScope();
        var user = scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Single(u => u.Id == me.Id);
        Assert.Equal("google:1234567890", user.Subject);
    }

    [Fact]
    public async Task Same_google_account_is_the_same_user_with_updated_profile()
    {
        var first = NewBrowser();
        await SignInWithGoogleAsync(first, "/");
        var before = await first.GetOk<MeDto>("/api/auth/me");
        await first.CreateCourse("내 Course");

        _google.Email = "renamed@gmail.com";
        _google.Name = "New Name";
        var second = NewBrowser();
        await SignInWithGoogleAsync(second, "/");
        var after = await second.GetOk<MeDto>("/api/auth/me");

        Assert.Equal(before.Id, after.Id);
        Assert.Equal("renamed@gmail.com", after.Email);
        Assert.Equal("New Name", after.Name);
        Assert.Single(await second.GetOk<List<CourseDto>>("/api/courses"));
    }

    [Theory]
    [InlineData("unknown-key")]
    [InlineData("wrong-nonce")]
    [InlineData("wrong-audience")]
    [InlineData("wrong-issuer")]
    [InlineData("expired")]
    public async Task Invalid_id_token_is_rejected_and_returns_to_login(string tamper)
    {
        _google.Tamper = tamper;
        var client = NewBrowser();

        var callback = await SignInWithGoogleAsync(client, "/courses");

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("/?loginError=1", callback.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        using var scope = _host.Services.CreateScope();
        Assert.Empty(scope.ServiceProvider.GetRequiredService<AppDbContext>().Users);
    }

    [Fact]
    public async Task Cancelled_consent_returns_to_login_with_error()
    {
        var client = NewBrowser();
        var authorize = await StartLoginAsync(client, "/");

        var callback = await client.PostAsync("/signin-oidc", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["error"] = "access_denied",
            ["state"] = authorize["state"]!,
        }));

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("/?loginError=1", callback.Headers.Location!.OriginalString);
        Assert.Null(_google.TokenRequest);
    }

    [Fact]
    public async Task Callback_without_matching_correlation_cookie_is_rejected()
    {
        var authorize = await StartLoginAsync(NewBrowser(), "/");

        // 다른 브라우저(쿠키 없음)에서 같은 state로 콜백을 보낸다.
        var callback = await NewBrowser().PostAsync("/signin-oidc", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "auth-code",
            ["state"] = authorize["state"]!,
        }));

        Assert.Equal("/?loginError=1", callback.Headers.Location!.OriginalString);
        Assert.Null(_google.TokenRequest);
    }

    [Fact]
    public async Task Redirect_uri_uses_the_public_host_behind_https_proxy()
    {
        // Tailscale Funnel(과 Cloudflare Tunnel)은 공개 주소를 Host로 그대로 넘기고 X-Forwarded-Proto: https를 붙인다. 앱까지는 http다.
        var client = _host.CreateClient(new() { BaseAddress = new Uri("http://lt7.example.com"), AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/login?returnUrl=%2F");
        request.Headers.Add("X-Forwarded-Proto", "https");

        var challenge = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        Assert.Equal("https://lt7.example.com/signin-oidc", QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["redirect_uri"]);
    }

    /// <summary>쿠키를 기억하고 리디렉션은 따라가지 않는 HTTPS 브라우저.</summary>
    private HttpClient NewBrowser() =>
        _host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private async Task<Dictionary<string, string?>> StartLoginAsync(HttpClient client, string returnUrl)
    {
        var challenge = await client.GetAsync($"/api/auth/login?returnUrl={Uri.EscapeDataString(returnUrl)}");
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var location = challenge.Headers.Location!;
        Assert.Equal(Issuer + "/o/oauth2/v2/auth", location.GetLeftPart(UriPartial.Path));

        var query = QueryHelpers.ParseQuery(location.Query).ToDictionary(p => p.Key, p => (string?)p.Value.ToString());
        Assert.Equal(ClientId, query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("form_post", query["response_mode"]);
        Assert.Equal("openid email profile", query["scope"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("https://localhost/signin-oidc", query["redirect_uri"]);

        _google.Nonce = query["nonce"];
        _google.CodeChallenge = query["code_challenge"];
        return query;
    }

    /// <summary>Google 화면에서 동의했다고 보고, Google이 브라우저를 /signin-oidc로 POST시키는 단계까지 진행한다.</summary>
    private async Task<HttpResponseMessage> SignInWithGoogleAsync(HttpClient client, string returnUrl)
    {
        var authorize = await StartLoginAsync(client, returnUrl);
        return await client.PostAsync("/signin-oidc", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "auth-code",
            ["state"] = authorize["state"]!,
        }));
    }

    /// <summary>Google의 discovery 설정과 token 엔드포인트를 흉내 낸다.</summary>
    private sealed class FakeGoogle : HttpMessageHandler
    {
        private readonly RsaSecurityKey _signingKey = new(RSA.Create(2048)) { KeyId = "google-key" };
        private readonly RsaSecurityKey _otherKey = new(RSA.Create(2048)) { KeyId = "google-key" };

        public string Email { get; set; } = "learner@gmail.com";
        public string Name { get; set; } = "Learner";
        public string? Nonce { get; set; }
        public string? CodeChallenge { get; set; }
        public string? Tamper { get; set; }
        public Dictionary<string, string?>? TokenRequest { get; private set; }

        public void Apply(OpenIdConnectOptions o)
        {
            var config = new OpenIdConnectConfiguration
            {
                Issuer = Issuer,
                AuthorizationEndpoint = Issuer + "/o/oauth2/v2/auth",
                TokenEndpoint = TokenEndpoint,
            };
            config.SigningKeys.Add(_signingKey);
            o.Configuration = config;
            o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(config);
            o.Backchannel = new HttpClient(this);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.ToString() != TokenEndpoint) return new HttpResponseMessage(HttpStatusCode.NotFound);
            TokenRequest = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct))
                .ToDictionary(p => p.Key, p => (string?)p.Value.ToString());

            var now = DateTime.UtcNow;
            var expires = Tamper == "expired" ? now.AddHours(-1) : now.AddHours(1);
            var idToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Tamper == "wrong-issuer" ? "https://evil.example" : Issuer,
                Audience = Tamper == "wrong-audience" ? "someone-else" : ClientId,
                IssuedAt = expires.AddHours(-2),
                NotBefore = expires.AddHours(-2),
                Expires = expires,
                Claims = new Dictionary<string, object>
                {
                    ["sub"] = "1234567890",
                    ["email"] = Email,
                    ["email_verified"] = true,
                    ["name"] = Name,
                    ["picture"] = "https://example.com/me.png",
                    ["nonce"] = Tamper == "wrong-nonce" ? "not-the-nonce" : Nonce!,
                },
                SigningCredentials = new SigningCredentials(Tamper == "unknown-key" ? _otherKey : _signingKey, SecurityAlgorithms.RsaSha256),
            });

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new Dictionary<string, object>
                {
                    ["access_token"] = "access-token",
                    ["id_token"] = idToken,
                    ["token_type"] = "Bearer",
                    ["expires_in"] = 3599,
                }),
            };
        }
    }
}
