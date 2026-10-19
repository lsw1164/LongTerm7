using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using LongTerm7.Shared;
using Microsoft.AspNetCore.Components.Authorization;

namespace LongTerm7.Client.Services;

/// <summary>
/// 로그인 상태는 서버 쿠키가 들고 있다. 클라이언트는 <c>GET /api/auth/me</c>로 확인만 한다 (401이면 비로그인).
/// </summary>
public sealed class CookieAuthStateProvider(HttpClient http) : AuthenticationStateProvider
{
    private static readonly AuthenticationState Anonymous = new(new ClaimsPrincipal(new ClaimsIdentity()));

    private Task<AuthenticationState>? _state;

    public MeDto? Me { get; private set; }

    public override Task<AuthenticationState> GetAuthenticationStateAsync() => _state ??= LoadAsync();

    /// <summary>서버에 다시 물어본다 (로그인, 설정 변경 뒤).</summary>
    public void Refresh()
    {
        _state = LoadAsync();
        NotifyAuthenticationStateChanged(_state);
    }

    /// <summary>API가 401을 돌려줬을 때. 화면이 곧바로 로그인으로 바뀐다.</summary>
    public void MarkSignedOut()
    {
        if (Me is null && _state is { IsCompletedSuccessfully: true }) return;
        Me = null;
        _state = Task.FromResult(Anonymous);
        NotifyAuthenticationStateChanged(_state);
    }

    public void Update(MeDto me)
    {
        Me = me;
        _state = Task.FromResult(StateOf(me));
        NotifyAuthenticationStateChanged(_state);
    }

    private async Task<AuthenticationState> LoadAsync()
    {
        try
        {
            using var response = await http.GetAsync("api/auth/me");
            if (response.StatusCode == HttpStatusCode.Unauthorized || !response.IsSuccessStatusCode)
            {
                Me = null;
                return Anonymous;
            }
            Me = await response.Content.ReadFromJsonAsync<MeDto>();
            return Me is null ? Anonymous : StateOf(Me);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            Me = null;
            return Anonymous;
        }
    }

    private static AuthenticationState StateOf(MeDto me)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, me.Id.ToString()),
            new Claim(ClaimTypes.Name, me.Name),
            new Claim(ClaimTypes.Email, me.Email),
        ], authenticationType: "cookie");
        return new AuthenticationState(new ClaimsPrincipal(identity));
    }
}
