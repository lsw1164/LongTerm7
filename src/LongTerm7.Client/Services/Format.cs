using LongTerm7.Shared;

namespace LongTerm7.Client.Services;

public static class Format
{
    /// <summary>DAY 096처럼 세 자리로 채운다.</summary>
    public static string Day(int day) => $"DAY {day:000}";

    /// <summary>진행 중인 코스의 상태 한 줄: 오늘의 Day와 멈춤 예약 (docs/design.md §2.6). 진행 중이 아니면 null.</summary>
    public static string? CourseStatus(CourseDto c)
    {
        if (!c.IsActive || c.Day is not { } day) return null;
        if (c.StopPlan is { ReviewOnly: true } plan) return ReviewOnly(plan);
        var round = c.Round >= 2 ? $" ({c.Round}회차)" : null;
        // 예약한 뒤 DayCount가 바뀌면 지금 회차와 예약한 회차가 다를 수 있다
        var until = c.StopPlan is not { } stop ? null : stop.AfterRound == c.Round ? " · 이번 회차까지만" : $" · {stop.AfterRound}회차까지만";
        return $"진행 중, 오늘 {Day(day)}{round}{until}";
    }

    /// <summary>새 Day가 끝난 코스: 남은 공부일 수는 오늘을 포함한다.</summary>
    public static string ReviewOnly(StopPlanDto plan) => $"복습만 남음 · {plan.DaysLeft}일";

    /// <summary>서버 시각(UTC)을 브라우저 시간대로 보여준다. Kind가 없으면 UTC로 본다.</summary>
    public static string Time(DateTime submittedAt)
    {
        var utc = submittedAt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(submittedAt, DateTimeKind.Utc) : submittedAt;
        return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }
}
