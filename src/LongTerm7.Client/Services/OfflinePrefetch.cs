using LongTerm7.Shared;

namespace LongTerm7.Client.Services;

/// <summary>
/// 오프라인 모드 준비 (docs/design.md D13). 온라인이면 오늘 화면을 열 때 코스마다 오늘 세트, 그 카드들의 최근 제출, 코스 목록을 미리 받는다.
/// 설정(/api/auth/me)도 받는다. 앱이 처음 뜰 때 받은 것은 서비스 워커가 맡기 전이라 캐시에 없을 수 있다.
/// 응답은 서비스 워커가 캐시하므로 여기서는 서비스 워커가 맡기를 기다렸다가 화면과 같은 주소로 부르기만 한다.
/// 앱을 띄운 동안 학습일마다 한 번만 하고, 실패하면 다음에 다시 한다.
/// </summary>
public sealed class OfflinePrefetch(ApiClient api, SyncQueue sync, CookieAuthStateProvider auth, BrowserInterop browser)
{
    private const int Concurrency = 4;
    private string? _doneFor;

    public async Task RunAsync(TodayDto today)
    {
        var key = $"{auth.Me?.Id}:{today.Today}";
        if (sync.State != SyncState.Online || _doneFor == key) return;
        _doneFor = key;
        try
        {
            if (!await browser.OfflineCacheReadyAsync())
            {
                _doneFor = null;
                return;
            }
            await api.GetMeAsync();
            await api.GetCoursesAsync();
            foreach (var course in today.Courses)
            {
                await api.GetCourseTodayAsync(course.CourseId);
            }
            var cardIds = today.Courses.SelectMany(c => c.Cards).Select(c => c.CardId).Distinct();
            foreach (var chunk in cardIds.Chunk(Concurrency))
            {
                await Task.WhenAll(chunk.Select(id => api.GetSubmissionsAsync(id, before: null)));
            }
        }
        catch (Exception ex) when (ex is ApiException or Microsoft.JSInterop.JSException)
        {
            _doneFor = null;
        }
    }
}
