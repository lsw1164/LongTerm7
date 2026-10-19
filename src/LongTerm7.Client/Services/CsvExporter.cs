namespace LongTerm7.Client.Services;

/// <summary>CSV 내보내기. 실패하면 사용자에게 보여줄 메시지를, 성공하면 null을 돌려준다.</summary>
public sealed class CsvExporter(BrowserInterop browser, CookieAuthStateProvider auth)
{
    public async Task<string?> DownloadAsync(string url, string fallbackName)
    {
        var result = await browser.DownloadAsync(url, fallbackName);
        if (result.Ok) return null;
        if (result.Status == 401)
        {
            auth.MarkSignedOut();
            return "로그인이 필요합니다.";
        }
        if (result.Status == 0) return "서버에 연결하지 못했습니다. 네트워크를 확인하고 다시 시도하세요.";
        return string.IsNullOrEmpty(result.Message) ? $"내보내지 못했습니다 ({result.Status})." : result.Message;
    }
}
