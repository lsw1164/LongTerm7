using System.Net;
using System.Text.Json;
using LongTerm7.Domain;
using LongTerm7.Shared;
using Microsoft.JSInterop;

namespace LongTerm7.Client.Services;

/// <summary>
/// 이 기기에 남은 제출 하나 (localStorage <c>lt7.queue</c>). StudyDate는 기기가 StudyClock으로 구한 학습일이다.
/// Sent가 false면 아직 서버에 닿지 않았다. 보낸 것도 그 학습일 동안은 남겨서, 오프라인에서 받은 캐시 응답 위에 겹쳐 보인다.
/// </summary>
public sealed record QueuedSubmission(
    Guid ClientId,
    long UserId,
    long CourseId,
    long CardId,
    string Text,
    DateTimeOffset SubmittedAt,
    string StudyDate,
    int? Offset,
    CardGrade? Grade,
    bool Sent)
{
    public SyncRequest ToRequest() => new(ClientId, CardId, Text, SubmittedAt, Offset, Grade);

    /// <summary>화면에 보여 줄 제출. 서버 id는 아직 모르므로 0이다.</summary>
    public SubmissionDto ToDto() => new(0, ClientId, CardId, Text, SubmittedAt.UtcDateTime, StudyDate, Grade);
}

public enum SyncState
{
    Online,
    Offline,
    NeedsLogin,
}

/// <summary>
/// 오프라인 모드의 제출과 채점 (docs/design.md D13). 화면은 여기에 쌓고 바로 넘어가며, 동기화(POST /api/sync)는 뒤에서 한 건씩 돈다.
/// <list type="bullet">
/// <item>401: 대기열을 둔 채 로그인을 요구하고, 다시 로그인하면 이어서 보낸다.</item>
/// <item>401을 뺀 4xx: 다시 보내도 저장되지 않으므로 그 항목을 빼고 알린다.</item>
/// <item>5xx와 네트워크 오류: 30초, 1분, 2분 뒤에 다시 보낸다 (그 뒤로는 2분마다). 브라우저가 다시 연결되면 바로 보내고, 그게 실패하면 2초 뒤 한 번 더 보낸다.</item>
/// </list>
/// 스낵바는 2건 이상 쌓였던 대기열을 다 보냈을 때, 로그인이 끊겼을 때, 항목을 뺄 때만 띄운다.
/// 오프라인이 되거나 다시 연결된 것은 알리지 않는다 (상단 막대의 대기 건수로 충분하다).
/// localStorage는 동기 호출로 읽고 쓴다. 읽고 고치고 쓰는 사이에 다른 작업이 끼어들지 않게 하려는 것이다.
/// </summary>
public sealed class SyncQueue : IDisposable
{
    private const string StorageKey = "lt7.queue";
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)];
    private static readonly TimeSpan ReconnectRetry = TimeSpan.FromSeconds(2);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiClient _api;
    private readonly CookieAuthStateProvider _auth;
    private readonly BrowserInterop _browser;
    private readonly Snackbar _snackbar;
    private readonly IJSInProcessRuntime _js;

    private List<QueuedSubmission> _entries;
    private Task? _flush;
    private CancellationTokenSource? _retry;
    private int _retryStep;
    private bool _watching;
    private Backlog _backlog = new(null, 0, 0);
    private DotNetObjectReference<SyncQueue>? _self;

    public SyncQueue(ApiClient api, CookieAuthStateProvider auth, BrowserInterop browser, Snackbar snackbar, IJSRuntime js)
    {
        _api = api;
        _auth = auth;
        _browser = browser;
        _snackbar = snackbar;
        _js = (IJSInProcessRuntime)js;
        _entries = Load();
    }

    public SyncState State { get; private set; } = SyncState.Online;

    /// <summary>대기 건수나 상태가 바뀌었다 (상단 막대).</summary>
    public event Action? Changed;

    private long? UserId => _auth.Me?.Id;

    /// <summary>로그인한 사용자의 아직 보내지 못한 제출과 채점 수.</summary>
    public int PendingCount => CountPending(UserId);

    private int CountPending(long? userId) => _entries.Count(e => e.UserId == userId && !e.Sent);

    /// <summary>이 기기에서 구한 지금의 학습일. 로그인 정보(시간대, 하루가 바뀌는 시각)가 없으면 null.</summary>
    public string? DeviceToday() =>
        _auth.Me is { } me ? StudyClock.StudyDate(DateTimeOffset.UtcNow, me.TimeZone, me.RolloverHour) : null;

    /// <summary>
    /// 로그인한 화면이 뜰 때마다 부른다 (SyncBadge). 연결 상태를 듣기 시작하고, 지난 학습일의 보낸 기록을 지우고, 남은 것을 보낸다.
    /// 401 뒤에 다시 로그인했을 때도 여기서 이어서 보낸다.
    /// </summary>
    public async Task StartAsync()
    {
        if (!_watching)
        {
            _watching = true;
            _self = DotNetObjectReference.Create(this);
            try
            {
                if (!await _browser.WatchNetworkAsync(_self)) SetState(SyncState.Offline);
            }
            catch (JSException)
            {
                // 연결 상태를 못 들어도 실패한 동기화로 오프라인을 안다
            }
        }
        Prune();
        await FlushAsync();
    }

    /// <summary>
    /// 한 번 쌓였다가 다 보낼 때까지의 대기열. Peak는 보내려고 볼 때마다 센 대기 건수의 최댓값이고, Sent는 그동안 보낸 건수다.
    /// 온라인에서 내고 채점한 것은 한 건씩 바로 나가므로 Peak가 1에 머문다.
    /// </summary>
    private sealed record Backlog(long? UserId, int Peak, int Sent);

    /// <summary>제출을 대기열에 넣고 뒤에서 보낸다. 어제 세트에서 낸 것이면 7차 칸 offset을 비운다 (보강 진입에 쓰지 않는다).</summary>
    public QueuedSubmission Submit(long courseId, StudyCardDto card, string text, bool yesterdaysSet)
    {
        var userId = UserId ?? throw new InvalidOperationException("로그인하지 않았습니다.");
        var entry = new QueuedSubmission(
            Guid.NewGuid(), userId, courseId, card.CardId, text.Trim(), DateTimeOffset.UtcNow, DeviceToday()!,
            yesterdaysSet ? null : card.Offset, Grade: null, Sent: false);
        Mutate(list => list.Add(entry));
        _ = FlushAsync();
        return entry;
    }

    /// <summary>
    /// 제출에 채점을 매기거나 바꾼다. 이 기기에서 낸 것이면 그 항목을 고치고, 서버 기록에서 온 것이면 같은 ClientId로 채점만 다시 보낸다.
    /// </summary>
    public SubmissionDto Grade(long courseId, SubmissionDto submission, CardGrade grade)
    {
        var userId = UserId ?? throw new InvalidOperationException("로그인하지 않았습니다.");
        Mutate(list =>
        {
            var i = list.FindIndex(e => e.UserId == userId && e.ClientId == submission.ClientId);
            if (i >= 0) list[i] = list[i] with { Grade = grade, Sent = false };
            else list.Add(new QueuedSubmission(
                submission.ClientId, userId, courseId, submission.CardId, submission.Text, submission.SubmittedAt, submission.StudyDate,
                Offset: null, grade, Sent: false));
        });
        _ = FlushAsync();
        return submission with { Grade = grade };
    }

    /// <summary>이 기기에 남은 이 카드의 마지막 제출 가운데 학습일이 since 이후인 것.</summary>
    public SubmissionDto? Latest(long cardId, string since) =>
        _entries
            .Where(e => e.UserId == UserId && e.CardId == cardId && string.CompareOrdinal(e.StudyDate, since) >= 0)
            .MaxBy(e => e.SubmittedAt)?.ToDto();

    /// <summary>
    /// 받아 둔 오늘 세트에 이 기기의 제출을 겹친다. 오프라인이면 그 전에 받아 둔 응답이 오므로, 그 뒤에 낸 카드도 완료로 보이게 한다.
    /// 어제 세트를 이어서 푼 제출은 오늘 학습일에 들어가므로 세트의 학습일 이후 것을 모두 센다.
    /// </summary>
    public TodayCourseDto Apply(TodayCourseDto set)
    {
        var done = _entries
            .Where(e => e.UserId == UserId && e.CourseId == set.CourseId && string.CompareOrdinal(e.StudyDate, set.Today) >= 0)
            .Select(e => e.CardId)
            .ToHashSet();
        if (!set.Cards.Any(c => !c.DoneToday && done.Contains(c.CardId))) return set;

        var cards = set.Cards.Select(c => c.DoneToday || !done.Contains(c.CardId) ? c : c with { DoneToday = true }).ToList();
        var slots = set.Slots.Select(s => s with { Done = cards.Count(c => !c.Reinforce && c.Offset == s.Offset && c.DoneToday) }).ToList();
        return set with
        {
            Cards = cards,
            Slots = slots,
            Done = slots.Sum(s => s.Done),
            ReinforceDone = cards.Count(c => c.Reinforce && c.DoneToday),
        };
    }

    /// <summary>
    /// 카드의 제출 기록 한 페이지(최신순)에 이 기기의 제출을 겹친다. 이 기기에서 매긴 채점이 있으면 그 값을 보여 주고,
    /// 첫 페이지에는 서버(또는 받아 둔 캐시)에 아직 없는 제출을 넣는다. 다음 페이지가 있으면 이 페이지의 가장 오래된 것보다 새것만 넣는다.
    /// 그보다 오래된 것은 서버의 다음 페이지에 있다.
    /// </summary>
    public List<SubmissionDto> Apply(long cardId, IReadOnlyList<SubmissionDto> page, bool firstPage, bool hasMore)
    {
        var mine = _entries.Where(e => e.UserId == UserId && e.CardId == cardId).ToList();
        var items = page.Select(s => mine.FirstOrDefault(e => e.ClientId == s.ClientId)?.Grade is { } grade ? s with { Grade = grade } : s).ToList();
        if (!firstPage) return items;

        var known = items.Select(s => s.ClientId).ToHashSet();
        var oldest = hasMore && items.Count > 0 ? items[^1].SubmittedAt : DateTime.MinValue;
        var missing = mine.Where(e => !known.Contains(e.ClientId) && e.SubmittedAt.UtcDateTime >= oldest).Select(e => e.ToDto());
        return [.. items.Concat(missing).OrderByDescending(s => s.SubmittedAt)];
    }

    /// <summary>남은 것을 지금 보낸다. 이미 보내는 중이면 그것이 끝나기를 기다린다. 실패해도 던지지 않는다.</summary>
    public async Task FlushAsync()
    {
        if (_flush is { } running)
        {
            await running;
            return;
        }
        var task = RunAsync();
        _flush = task;
        try
        {
            await task;
        }
        finally
        {
            if (_flush == task) _flush = null;
        }
    }

    /// <summary>
    /// 새 날의 세트를 받기 전에 대기열을 먼저 비운다 (늦은 제출이 진도에 먼저 들어가게). 연결이 늘어져도 화면을 오래 막지 않도록 몇 초만 기다린다.
    /// </summary>
    public async Task FlushBeforeLoadAsync()
    {
        try
        {
            await FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
        }
    }

    /// <summary>이 기기에서 낸 제출이나 채점이 아직 서버에 닿지 않았다.</summary>
    public bool IsPending(Guid clientId) => _entries.Any(e => e.UserId == UserId && e.ClientId == clientId && !e.Sent);

    /// <summary>로그아웃할 때 "버리고 나가기": 보내지 못한 제출과 채점을 지운다.</summary>
    public void DiscardPending()
    {
        if (UserId is not { } userId) return;
        Mutate(list => list.RemoveAll(e => e.UserId == userId && !e.Sent));
        _backlog = new(null, 0, 0);
    }

    /// <summary>로그아웃: 이 사용자의 보낸 기록을 지운다. 서버에 이미 있으므로 이 기기에 둘 까닭이 없다.</summary>
    public void ForgetSent()
    {
        if (UserId is not { } userId) return;
        Mutate(list => list.RemoveAll(e => e.UserId == userId && e.Sent));
    }

    /// <summary>브라우저의 online, offline 이벤트 (js/app.js watchNetwork).</summary>
    [JSInvokable]
    public async Task OnNetwork(bool online)
    {
        if (!online)
        {
            SetState(SyncState.Offline);
            return;
        }
        _retryStep = 0;
        await FlushAsync();
        if (State == SyncState.Offline && PendingCount > 0)
        {
            // online 이벤트가 실제로 요청이 나가기 조금 전에 올 때가 있다. 그 실패로 30초를 기다리지 않고 곧 한 번 더 보낸다.
            await Task.Delay(ReconnectRetry);
            _retryStep = 0;
            await FlushAsync();
        }
        if (State == SyncState.Offline && PendingCount == 0) SetState(SyncState.Online);
    }

    private async Task RunAsync()
    {
        _retry?.Cancel();
        if (UserId is not { } userId) return;
        if (_backlog.UserId != userId) _backlog = new(userId, 0, 0);
        while ((_entries = Load()).FirstOrDefault(e => e.UserId == userId && !e.Sent) is { } next)
        {
            _backlog = _backlog with { Peak = Math.Max(_backlog.Peak, CountPending(userId)) };
            try
            {
                await _api.SyncAsync(next.ToRequest());
            }
            catch (ApiException ex) when (ex.Status == HttpStatusCode.Unauthorized)
            {
                // ApiClient가 이미 로그인 화면으로 바꿨다. 대기열은 그대로 두고, 다시 로그인하면 이어서 보낸다.
                _snackbar.Show($"로그인이 끊겼습니다. 다시 로그인하면 이 기기에 남은 {CountPending(userId)}건을 보냅니다.");
                SetState(SyncState.NeedsLogin);
                return;
            }
            catch (ApiException ex) when ((int)ex.Status is >= 400 and < 500)
            {
                Mutate(list => list.RemoveAll(e => e.UserId == userId && e.ClientId == next.ClientId));
                _snackbar.Show($"제출 하나를 저장하지 못해 대기열에서 뺐습니다. {ex.Message}");
                continue;
            }
            catch (ApiException)
            {
                SetState(SyncState.Offline);
                ScheduleRetry();
                return;
            }
            // 보내는 사이 채점을 바꿨으면 그 채점도 보내야 하므로 보낸 것으로 표시하지 않는다
            Mutate(list =>
            {
                var i = list.IndexOf(next);
                if (i >= 0) list[i] = next with { Sent = true };
            });
            _backlog = _backlog with { Sent = _backlog.Sent + 1 };
        }
        _retryStep = 0;
        var drained = _backlog;
        _backlog = new(userId, 0, 0);
        if (drained is { Peak: >= 2, Sent: > 0 }) _snackbar.Show($"이 기기에 남아 있던 {drained.Sent}건을 서버에 보냈습니다.");
        // 보낼 것이 없었으면 연결 상태를 모르므로 그대로 둔다
        if (drained.Sent > 0 || State == SyncState.NeedsLogin) SetState(SyncState.Online);
    }

    private void ScheduleRetry()
    {
        _retry?.Cancel();
        var cts = _retry = new CancellationTokenSource();
        var delay = RetryDelays[Math.Min(_retryStep++, RetryDelays.Length - 1)];
        _ = RetryLaterAsync(delay, cts.Token);
    }

    private async Task RetryLaterAsync(TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delay, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await FlushAsync();
    }

    private void SetState(SyncState state)
    {
        if (State == state) return;
        State = state;
        Changed?.Invoke();
    }

    /// <summary>저장소에서 다시 읽어 고친 뒤 바로 쓴다. 다른 탭이 그 사이 넣은 항목을 덮어쓰지 않게 하려는 것이다.</summary>
    private void Mutate(Action<List<QueuedSubmission>> change)
    {
        var list = Load();
        change(list);
        Save(list);
        _entries = list;
        Changed?.Invoke();
    }

    /// <summary>지난 학습일에 보낸 기록은 지운다. 어제 세트를 이어서 푸는 경우가 있으므로 어제 것까지는 둔다.</summary>
    private void Prune()
    {
        if (DeviceToday() is not { } today) return;
        var keepFrom = StudyClock.AddDays(today, -1);
        if (_entries.Any(e => e.Sent && string.CompareOrdinal(e.StudyDate, keepFrom) < 0))
        {
            Mutate(list => list.RemoveAll(e => e.Sent && string.CompareOrdinal(e.StudyDate, keepFrom) < 0));
        }
    }

    private List<QueuedSubmission> Load()
    {
        try
        {
            var json = _js.Invoke<string?>("localStorage.getItem", StorageKey);
            return string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<List<QueuedSubmission>>(json, Json) ?? [];
        }
        catch (JSException)
        {
            return [.. _entries ?? []]; // 저장소가 막힌 브라우저: 이 탭이 열려 있는 동안만 남는다
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Save(List<QueuedSubmission> list)
    {
        try
        {
            if (list.Count == 0) _js.InvokeVoid("localStorage.removeItem", StorageKey);
            else _js.InvokeVoid("localStorage.setItem", StorageKey, JsonSerializer.Serialize(list, Json));
        }
        catch (JSException)
        {
        }
    }

    public void Dispose()
    {
        _retry?.Cancel();
        _self?.Dispose();
    }
}
