using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace LongTerm7.Client.Services;

public sealed record DownloadResult(bool Ok, int Status, string Message);

/// <summary>wwwroot/js/app.js 모듈을 한 번만 불러와 쓴다.</summary>
public sealed class BrowserInterop(IJSRuntime js, NavigationManager nav) : IAsyncDisposable
{
    private Task<IJSObjectReference>? _module;

    // import()는 blazor 스크립트 위치 기준으로 풀릴 수 있으므로 앱 기준 절대 URL을 넘긴다
    private Task<IJSObjectReference> Module =>
        _module ??= js.InvokeAsync<IJSObjectReference>("import", new Uri(new Uri(nav.BaseUri), "js/app.js").ToString()).AsTask();

    public async ValueTask<IJSObjectReference> ObserveSentinelAsync<T>(ElementReference element, DotNetObjectReference<T> target) where T : class =>
        await (await Module).InvokeAsync<IJSObjectReference>("observeSentinel", element, target);

    public async ValueTask<IJSObjectReference> AttachStudyKeysAsync<T>(ElementReference textarea, DotNetObjectReference<T> target) where T : class =>
        await (await Module).InvokeAsync<IJSObjectReference>("attachStudyKeys", textarea, target);

    public async ValueTask<DownloadResult> DownloadAsync(string url, string fallbackName) =>
        await (await Module).InvokeAsync<DownloadResult>("download", url, fallbackName);

    public async ValueTask<string> TimeZoneAsync() => await (await Module).InvokeAsync<string>("timeZone");

    public async ValueTask<bool> ConfirmAsync(string message) => await (await Module).InvokeAsync<bool>("confirmAction", message);

    public async ValueTask<bool> CopyTextAsync(string text) => await (await Module).InvokeAsync<bool>("copyText", text);

    // 테마는 index.html <head>에서 먼저 불러오는 js/theme.js가 관리한다.
    public async ValueTask<string> GetThemeAsync() => await js.InvokeAsync<string>("lt7Theme.get");

    public async ValueTask<string> SetThemeAsync(string mode) => await js.InvokeAsync<string>("lt7Theme.set", mode);

    public async ValueTask DisposeAsync()
    {
        if (_module is { IsCompletedSuccessfully: true })
        {
            try
            {
                await (await _module).DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }
}
