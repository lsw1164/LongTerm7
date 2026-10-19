namespace LongTerm7.Client.Services;

public static class Format
{
    /// <summary>DAY 096처럼 세 자리로 채운다.</summary>
    public static string Day(int day) => $"DAY {day:000}";

    /// <summary>서버 시각(UTC)을 브라우저 시간대로 보여준다. Kind가 없으면 UTC로 본다.</summary>
    public static string Time(DateTime submittedAt)
    {
        var utc = submittedAt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(submittedAt, DateTimeKind.Utc) : submittedAt;
        return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }
}
