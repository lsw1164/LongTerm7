using LongTerm7.Server.Auth;
using LongTerm7.Server.Data;
using LongTerm7.Server.Endpoints;
using LongTerm7.Server.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Cloud Run 같은 호스트는 PORT 환경 변수로 포트를 알려준다.
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port)
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

builder.Services.AddProblemDetails();
builder.Services.AddAppDatabase(builder.Configuration);
builder.Services.AddDataProtection()
    .SetApplicationName("LongTerm7")
    .PersistKeysToDbContext<AppDbContext>();
builder.Services.AddAppAuthentication(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<StudyService>();
builder.Services.AddScoped<CourseService>();
builder.Services.AddScoped<ImportService>();

// TLS는 앞단(로드밸런서, 프록시)에서 끝난다. OIDC redirect_uri가 https로 만들어지도록 X-Forwarded-*를 믿는다.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

// 시간대 데이터(tzdata)가 없는 이미지면 학습일이 조용히 UTC로 계산된다. 눈에 띄게 남긴다.
if (!LongTerm7.Domain.StudyClock.IsValidTimeZone(LongTerm7.Domain.StudyClock.DefaultTimeZone))
{
    app.Logger.LogError("시간대 {TimeZone}을(를) 찾을 수 없습니다. tzdata가 있는 이미지를 쓰세요. 학습일이 UTC로 계산됩니다.", LongTerm7.Domain.StudyClock.DefaultTimeZone);
}

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.UseForwardedHeaders();
app.UseExceptionHandler();

app.UseAuthentication();
app.UseAuthorization();

// Blazor WebAssembly 클라이언트(_framework 포함)를 같은 origin에서 서빙한다 (쿠키 인증을 위해).
// .NET 10 클라이언트는 import map으로 지문이 붙은 주소(js/app.{hash}.js)를 부르므로 UseStaticFiles가 아니라 MapStaticAssets를 쓴다.
// UseBlazorFrameworkFiles는 /_framework를 별도 파이프라인으로 떼어 내서 이 엔드포인트와 함께 쓸 수 없다.
app.MapStaticAssets();

app.MapAuthEndpoints();
app.MapGroup("/api")
    .RequireAuthorization()
    .AddEndpointFilter<CurrentUserFilter>()
    .MapCourseEndpoints()
    .MapStudyEndpoints()
    .MapCsvEndpoints();
app.Map("/api/{**rest}", () => Problems.NotFound("API")).AllowAnonymous();
app.MapGet("/healthz", () => Results.Ok("ok")).AllowAnonymous();

app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
