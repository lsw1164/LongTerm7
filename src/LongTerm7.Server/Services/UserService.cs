using System.Security.Claims;
using LongTerm7.Domain;
using LongTerm7.Server.Auth;
using LongTerm7.Server.Data;
using LongTerm7.Shared;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Services;

public sealed class UserService(AppDbContext db, TimeProvider time)
{
    /// <summary>로그인할 때마다 이메일, 이름, 사진을 최신 값으로 맞춘다. 처음이면 만든다.</summary>
    public async Task<User> UpsertAsync(string subject, string email, string name, string? pictureUrl, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Subject == subject, ct);
        if (user is null)
        {
            user = new User
            {
                Subject = subject,
                Email = email,
                Name = name,
                TimeZone = StudyClock.DefaultTimeZone,
                RolloverHour = StudyClock.DefaultRolloverHour,
                CreatedAt = time.GetUtcNow().UtcDateTime,
            };
            db.Users.Add(user);
        }
        user.Email = email;
        user.Name = string.IsNullOrWhiteSpace(name) ? email : name;
        user.PictureUrl = pictureUrl;
        await db.SaveChangesAsync(ct);
        return user;
    }

    public static ClaimsPrincipal CreatePrincipal(User user) =>
        new(new ClaimsIdentity(
            [
                new Claim(AuthConstants.UserIdClaim, user.Id.ToString()),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Name, user.Name),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme));

    public string Today(User user) => StudyClock.StudyDate(time.GetUtcNow(), user.TimeZone, user.RolloverHour);

    public MeDto ToDto(User user) => new(user.Id, user.Email, user.Name, user.PictureUrl, user.TimeZone, user.RolloverHour, Today(user));
}
