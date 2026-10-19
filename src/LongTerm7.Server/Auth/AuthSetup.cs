using System.Security.Claims;
using LongTerm7.Server.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace LongTerm7.Server.Auth;

public static class AuthConstants
{
    public const string GoogleScheme = "Google";
    public const string UserIdClaim = "uid";
    public const string CookieName = "lt7.auth";
}

/// <summary>
/// BFF 인증 (docs/design.md D8): 서버가 Google OIDC 코드 흐름을 처리하고, 앱 쿠키에는 사용자 id만 담는다.
/// 토큰은 브라우저로 보내지 않는다.
/// </summary>
public static class AuthSetup
{
    public static IServiceCollection AddAppAuthentication(this IServiceCollection services, IConfiguration config)
    {
        var auth = services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = AuthConstants.CookieName;
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromDays(30);
                o.SlidingExpiration = true;
                // SPA가 부르는 API이므로 로그인 페이지로 보내지 않고 상태 코드만 돌려준다.
                o.Events.OnRedirectToLogin = ctx => SetStatus(ctx.Response, StatusCodes.Status401Unauthorized);
                o.Events.OnRedirectToAccessDenied = ctx => SetStatus(ctx.Response, StatusCodes.Status403Forbidden);
            });

        var google = config.GetSection("Auth:Google");
        if (!string.IsNullOrWhiteSpace(google["ClientId"]))
        {
            auth.AddOpenIdConnect(AuthConstants.GoogleScheme, "Google", o =>
            {
                o.Authority = "https://accounts.google.com";
                o.ClientId = google["ClientId"];
                o.ClientSecret = google["ClientSecret"];
                o.ResponseType = OpenIdConnectResponseType.Code;
                o.UsePkce = true;
                o.Scope.Clear();
                o.Scope.Add("openid");
                o.Scope.Add("email");
                o.Scope.Add("profile");
                o.CallbackPath = "/signin-oidc";
                o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                o.MapInboundClaims = false;
                o.SaveTokens = false;
                // OnTokenValidated는 nonce 검사보다 먼저 불린다. 모든 검증이 끝난 뒤인 여기서 사용자를 저장한다.
                o.Events.OnTicketReceived = async ctx =>
                {
                    var claims = ctx.Principal!;
                    var users = ctx.HttpContext.RequestServices.GetRequiredService<UserService>();
                    var user = await users.UpsertAsync(
                        "google:" + claims.FindFirstValue("sub"),
                        claims.FindFirstValue("email") ?? "",
                        claims.FindFirstValue("name") ?? claims.FindFirstValue("email") ?? "",
                        claims.FindFirstValue("picture"),
                        ctx.HttpContext.RequestAborted);
                    ctx.Principal = UserService.CreatePrincipal(user);
                };
                // 동의 화면에서 취소했거나 토큰 검증에 실패하면 500 대신 로그인 화면으로 돌려보낸다.
                o.Events.OnRemoteFailure = ctx =>
                {
                    ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger(typeof(AuthSetup)).LogWarning(ctx.Failure, "Google 로그인 실패");
                    ctx.Response.Redirect("/?loginError=1");
                    ctx.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        }

        services.AddAuthorization();
        return services;
    }

    public static long UserId(this ClaimsPrincipal principal) =>
        long.Parse(principal.FindFirstValue(AuthConstants.UserIdClaim) ?? throw new InvalidOperationException("uid claim missing"));

    /// <summary>오픈 리디렉트를 막는다: 같은 사이트의 경로만 받는다.</summary>
    public static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\")
            ? returnUrl
            : "/";

    private static Task SetStatus(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }
}
