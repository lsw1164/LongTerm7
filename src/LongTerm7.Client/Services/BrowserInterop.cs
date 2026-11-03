using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace LongTerm7.Client.Services;

public sealed record DownloadResult(bool Ok, int Status, string Message);

/// <summary>이 기기에 있는 영어 음성. Id는 voiceURI다.</summary>
public sealed record SpeechVoice(string Id, string Name, string Lang);

/// <summary>영어 문장 읽기 설정. 이 기기의 localStorage에 있다. Voice가 null이면 자동으로 고른다.</summary>
public sealed record SpeechSettings(bool Supported, string? Voice, double Rate, bool AutoPlay, SpeechVoice[] Voices);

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

    /// <summary>연결 상태가 바뀌면 target의 OnNetwork(bool)를 부른다. 지금 연결되어 있는지 돌려준다.</summary>
    public async ValueTask<bool> WatchNetworkAsync<T>(DotNetObjectReference<T> target) where T : class =>
        await (await Module).InvokeAsync<bool>("watchNetwork", target);

    /// <summary>새 버전(서비스 워커)이 준비되면 target의 OnNewVersion()을 부른다.</summary>
    public async ValueTask WatchAppUpdatesAsync<T>(DotNetObjectReference<T> target) where T : class =>
        await (await Module).InvokeVoidAsync("watchAppUpdates", target);

    /// <summary>서비스 워커가 이 화면의 요청을 맡았다 (응답이 오프라인용 캐시에 남는다).</summary>
    public async ValueTask<bool> OfflineCacheReadyAsync() => await (await Module).InvokeAsync<bool>("offlineCacheReady");

    public async ValueTask ApplyAppUpdateAsync() => await (await Module).InvokeVoidAsync("applyAppUpdate");

    public async ValueTask<string> TimeZoneAsync() => await (await Module).InvokeAsync<string>("timeZone");

    public async ValueTask<bool> ConfirmAsync(string message) => await (await Module).InvokeAsync<bool>("confirmAction", message);

    public async ValueTask<bool> CopyTextAsync(string text) => await (await Module).InvokeAsync<bool>("copyText", text);

    public async ValueTask<bool> CanSpeakAsync() => await (await Module).InvokeAsync<bool>("canSpeak");

    /// <summary>영어 문장을 읽는다. 앞에 읽던 것은 끊는다. 음성을 지원하지 않으면 false.</summary>
    public async ValueTask<bool> SpeakAsync(string text) => await (await Module).InvokeAsync<bool>("speak", text);

    public async ValueTask StopSpeakingAsync() => await (await Module).InvokeVoidAsync("stopSpeaking");

    /// <summary>waitForVoices면 음성 목록이 늦게 채워지는 브라우저(Chrome)에서 잠깐 기다린다. 영작 화면은 목록이 필요 없다.</summary>
    public async ValueTask<SpeechSettings> GetSpeechSettingsAsync(bool waitForVoices) =>
        await (await Module).InvokeAsync<SpeechSettings>("speechSettings", waitForVoices);

    public async ValueTask SetSpeechSettingsAsync(string? voice, double rate, bool autoPlay) =>
        await (await Module).InvokeVoidAsync("setSpeechSettings", voice, rate, autoPlay);

    public async ValueTask PrimeSpeechAsync() => await (await Module).InvokeVoidAsync("primeSpeech");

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
