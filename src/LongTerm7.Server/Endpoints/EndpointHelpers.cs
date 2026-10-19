using LongTerm7.Server.Auth;
using LongTerm7.Server.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace LongTerm7.Server.Endpoints;

public static class Problems
{
    public static IResult BadRequest(string detail) =>
        Results.Problem(detail: detail, statusCode: StatusCodes.Status400BadRequest, title: "요청을 처리할 수 없습니다.");

    public static IResult NotFound(string what) =>
        Results.Problem(detail: $"{what}을(를) 찾을 수 없습니다.", statusCode: StatusCodes.Status404NotFound, title: "찾을 수 없습니다.");
}

/// <summary>로그인한 사용자를 DB에서 읽어 둔다. 쿠키는 있는데 사용자가 없으면(DB 초기화 등) 로그아웃시키고 401을 돌려준다.</summary>
public sealed class CurrentUserFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var db = http.RequestServices.GetRequiredService<AppDbContext>();
        var user = await db.Users.FindAsync([http.User.UserId()], http.RequestAborted);
        if (user is null)
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Unauthorized();
        }
        http.Items[typeof(User)] = user;
        return await next(context);
    }
}

public static class HttpContextExtensions
{
    public static User AppUser(this HttpContext http) =>
        http.Items[typeof(User)] as User ?? throw new InvalidOperationException("CurrentUserFilter가 없는 엔드포인트입니다.");
}
