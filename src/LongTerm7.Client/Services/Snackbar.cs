namespace LongTerm7.Client.Services;

/// <summary>화면 아래에 잠깐 뜨는 알림 하나. Action이 있으면 사용자가 누르거나 닫을 때까지 남는다.</summary>
public sealed record SnackbarMessage(int Id, string Text, string? ActionLabel = null, Func<Task>? Action = null)
{
    public bool Sticky => Action is not null;
}

/// <summary>스낵바 알림 (docs/design.md D13: 쌓였던 대기열을 다 보냈을 때, 로그인이 끊겼을 때, 항목을 뺄 때, 새 버전이 준비됐을 때). SnackbarHost가 그린다.</summary>
public sealed class Snackbar
{
    private readonly List<SnackbarMessage> _messages = [];
    private int _nextId;

    public IReadOnlyList<SnackbarMessage> Messages => _messages;

    public event Action? Changed;

    public void Show(string text, string? actionLabel = null, Func<Task>? action = null)
    {
        _messages.RemoveAll(m => m.Text == text); // 같은 알림은 하나만 남긴다
        _messages.Add(new SnackbarMessage(++_nextId, text, actionLabel, action));
        Changed?.Invoke();
    }

    public void Dismiss(int id)
    {
        if (_messages.RemoveAll(m => m.Id == id) > 0) Changed?.Invoke();
    }
}
