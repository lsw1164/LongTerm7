using System.Globalization;

namespace LongTerm7.Domain;

/// <summary>채점한 제출 하나. Grade는 1(다시)..4(쉬움), ScheduleOffset은 그날 그 카드가 들어 있던 7차 칸의 offset이다 (없으면 null).</summary>
public sealed record GradedReview(string StudyDate, int Grade, int? ScheduleOffset);

/// <summary>보강 중인 카드의 상태. Step은 Intervals의 위치, Due는 다음에 볼 학습일, LastReview는 마지막으로 본 학습일이다.</summary>
public sealed record ReinforceState(int Step, string Due, string LastReview);

/// <summary>
/// 보강 복습 (docs/design.md §2.5). 7차의 마지막 칸(15일 후)에서 다시 또는 어려움으로 채점한 카드를 달력 날짜 기준으로 더 보여 준다.
/// 상태를 저장하지 않고 채점 기록을 처음부터 다시 따라가서 구한다. 그래서 채점을 바꿔도 따로 되돌릴 것이 없다.
/// </summary>
public static class Reinforcement
{
    public const int Again = 1;
    public const int Hard = 2;
    public const int Good = 3;
    public const int Easy = 4;

    /// <summary>오늘 세트에서 보강 카드의 칸 이름.</summary>
    public const string Label = "보강";

    /// <summary>보강 간격(일). 마지막 간격에서 보통이나 쉬움이면 보강을 마친다.</summary>
    public static readonly IReadOnlyList<int> Intervals = [1, 3, 7, 14, 30];

    /// <summary>보강에 들어오는 칸: 7차의 마지막 칸(15일 후).</summary>
    public static int EntryOffset => Schedule.Offsets[^1];

    /// <summary>
    /// before 학습일 전까지의 채점으로 보강 상태를 구한다. 보강 중이 아니면 null.
    /// reviews는 제출 순서대로 준다. 같은 학습일에 여러 번 채점했으면 마지막 것만 센다.
    /// </summary>
    public static ReinforceState? Replay(IEnumerable<GradedReview> reviews, string before)
    {
        ReinforceState? state = null;
        var days = reviews
            .Where(r => string.CompareOrdinal(r.StudyDate, before) < 0)
            .GroupBy(r => r.StudyDate)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (var day in days)
        {
            var review = day.Last();
            state = state is null ? Enter(review) : Review(state, review);
        }
        return state;
    }

    /// <summary>보강 밖의 카드: 15일 후 칸에서 다시면 1일 뒤, 어려움이면 3일 뒤부터 보강한다.</summary>
    private static ReinforceState? Enter(GradedReview r)
    {
        if (r.ScheduleOffset != EntryOffset) return null;
        return r.Grade switch
        {
            Again => At(0, r.StudyDate),
            Hard => At(1, r.StudyDate),
            _ => null,
        };
    }

    /// <summary>
    /// 보강 중인 카드를 다시 봤을 때. 다시는 처음 간격으로, 어려움은 같은 간격, 보통은 한 칸, 쉬움은 두 칸 올라간다.
    /// 늦게 봤으면 실제로 지난 날 수만큼은 인정한다: 지난 날 수 이하인 가장 긴 간격에서 올라간다.
    /// </summary>
    private static ReinforceState? Review(ReinforceState s, GradedReview r)
    {
        var elapsed = DaysBetween(s.LastReview, r.StudyDate);
        var earned = Enumerable.Range(0, Intervals.Count).LastOrDefault(i => Intervals[i] <= elapsed, -1);
        var from = Math.Max(s.Step, earned);
        var step = r.Grade switch
        {
            Again => 0,
            Hard => s.Step,
            Good => from + 1,
            _ => from + 2,
        };
        return step >= Intervals.Count ? null : At(step, r.StudyDate);
    }

    /// <summary>오늘 보여 줄 순서: 간격에 비해 많이 밀린 카드가 먼저다. 클수록 급하다.</summary>
    public static double Urgency(ReinforceState s, string today) =>
        (double)DaysBetween(s.LastReview, today) / Intervals[s.Step];

    public static bool IsDue(ReinforceState s, string today) => string.CompareOrdinal(s.Due, today) <= 0;

    private static ReinforceState At(int step, string studyDate) => new(step, AddDays(studyDate, Intervals[step]), studyDate);

    private static DateOnly Parse(string date) => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static int DaysBetween(string from, string to) => Parse(to).DayNumber - Parse(from).DayNumber;

    private static string AddDays(string date, int days) => Parse(date).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
