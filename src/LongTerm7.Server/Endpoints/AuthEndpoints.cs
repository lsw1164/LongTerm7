using System.Net.Mail;
using System.Security.Claims;
using LongTerm7.Domain;
using LongTerm7.Server.Auth;
using LongTerm7.Server.Data;
using LongTerm7.Server.Services;
using LongTerm7.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace LongTerm7.Server.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").AllowAnonymous();

        auth.MapGet("/providers", async (IAuthenticationSchemeProvider schemes, IConfiguration config) =>
            new AuthProvidersDto(await schemes.GetSchemeAsync(AuthConstants.GoogleScheme) is not null, DevLoginEnabled(config)));

        // 브라우저가 직접 이동하는 주소다. Google로 보냈다가 /signin-oidc를 거쳐 returnUrl로 돌아온다.
        auth.MapGet("/login", async (string? returnUrl, IAuthenticationSchemeProvider schemes) =>
            await schemes.GetSchemeAsync(AuthConstants.GoogleScheme) is null
                ? Problems.NotFound("Google 로그인 설정")
                : Results.Challenge(new AuthenticationProperties { RedirectUri = AuthSetup.SafeReturnUrl(returnUrl) }, [AuthConstants.GoogleScheme]));

        auth.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });

        auth.MapGet("/me", async (HttpContext http, ClaimsPrincipal principal, AppDbContext db, UserService users, CancellationToken ct) =>
        {
            if (principal.Identity?.IsAuthenticated != true) return Results.Unauthorized();
            var user = await db.Users.FindAsync([principal.UserId()], ct);
            if (user is null)
            {
                await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.Unauthorized();
            }
            return Results.Ok(users.ToDto(user));
        });

        // 개발과 테스트 전용. 운영에서는 Auth:DevLogin을 켜지 않는다.
        auth.MapPost("/dev-login", async (DevLoginRequest request, IConfiguration config, UserService users, HttpContext http, CancellationToken ct) =>
        {
            if (!DevLoginEnabled(config)) return Results.NotFound();
            var email = request.Email?.Trim() ?? "";
            if (!MailAddress.TryCreate(email, out _)) return Problems.BadRequest("이메일 형식이 올바르지 않습니다.");
            var name = string.IsNullOrWhiteSpace(request.Name) ? email : request.Name.Trim();
            var user = await users.UpsertAsync("dev:" + email.ToLowerInvariant(), email, name, null, ct);
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, UserService.CreatePrincipal(user));
            return Results.NoContent();
        });

        app.MapPut("/api/me/settings", async (UpdateSettingsRequest request, HttpContext http, AppDbContext db, UserService users, CancellationToken ct) =>
            {
                if (!StudyClock.IsValidTimeZone(request.TimeZone)) return Problems.BadRequest("알 수 없는 시간대입니다.");
                if (!StudyClock.IsValidRolloverHour(request.RolloverHour)) return Problems.BadRequest("하루 시작 시각은 0~12시여야 합니다.");
                var user = http.AppUser();
                user.TimeZone = request.TimeZone;
                user.RolloverHour = request.RolloverHour;
                await db.SaveChangesAsync(ct);
                return Results.Ok(users.ToDto(user));
            })
            .RequireAuthorization()
            .AddEndpointFilter<CurrentUserFilter>();

        return app;
    }

    private static bool DevLoginEnabled(IConfiguration config) => config.GetValue<bool>("Auth:DevLogin");
}
