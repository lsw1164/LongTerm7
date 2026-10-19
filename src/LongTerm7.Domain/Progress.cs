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
}
