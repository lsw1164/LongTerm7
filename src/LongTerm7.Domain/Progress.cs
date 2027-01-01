namespace LongTerm7.Domain;

/// <summary>진도(N) 진행 (docs/design.md §2.3).</summary>
public static class ProgressRule
{
    /// <summary>
    /// 기준점에서 오늘의 진도를 구한다. 기준일부터 어제까지 공부한 학습일마다 1씩 더한다.
    /// 오늘 공부한 것은 세지 않으므로 오늘의 진도는 하루 동안 바뀌지 않는다.
    /// </summary>
    public static int Current(int anchorProgress, string anchorDate, IEnumerable<string> studyDates, string today)
    {
        if (string.CompareOrdinal(anchorDate, today) >= 0) return anchorProgress;
        var studied = studyDates
            .Where(d => string.CompareOrdinal(d, anchorDate) >= 0 && string.CompareOrdinal(d, today) < 0)
            .Distinct()
            .Count();
        return anchorProgress + studied;
    }

    /// <summary>
    /// 멈춤 예약(§2.6)이 있는 코스의 오늘의 진도. <see cref="Current"/>와 같지만, 복습만 남은 기간에 오늘 세트의 카드가 0장인 날은
    /// 공부하지 않아도 1 오른다. 기준일부터 어제까지 달력으로 하루씩 세므로 하루에 많아야 1 오르고, 며칠 만에 열어도 날마다 연 것과 같다.
    /// 마지막 복습을 지나면 더 세지 않는다.
    /// </summary>
    /// <param name="daysWithCards">카드가 있는 Day. 비어 있으면 안 된다.</param>
    public static int CurrentUntilStop(
        int anchorProgress, string anchorDate, IEnumerable<string> studyDates, string today, int stopAfterRound, IReadOnlySet<int> daysWithCards)
    {
        var dayCount = daysWithCards.Max();
        var lastNewDay = Schedule.LastNewDay(dayCount, stopAfterRound);
        var lastReview = Schedule.LastReview(dayCount, stopAfterRound);
        var studied = studyDates.ToHashSet();
        var n = anchorProgress;
        for (var date = anchorDate; n <= lastReview && string.CompareOrdinal(date, today) < 0; date = StudyClock.AddDays(date, 1))
        {
            if (studied.Contains(date) || (n > lastNewDay && !HasCards(n))) n++;
        }
        return n;

        bool HasCards(int progress) => Schedule.Slots(progress, dayCount, stopAfterRound).Any(s => daysWithCards.Contains(s.Day));
    }
}
