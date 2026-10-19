namespace LongTerm7.Domain;

/// <summary>오늘 세트의 칸 하나 (docs/design.md §2.2).</summary>
public sealed record ScheduleSlot(string Label, int Offset, int Day, int Round);

/// <summary>7차 복습 일정. Day는 1..DayCount(카드가 있는 마지막 Day), 진도 N은 1부터 회차를 넘어 계속 커진다.</summary>
public static class Schedule
{
    public static readonly IReadOnlyList<int> Offsets = [0, 1, 2, 3, 6, 13, 28];
    public static readonly IReadOnlyList<string> Labels = ["0일차", "1일차", "2일차", "3일차", "3일 후", "7일 후", "15일 후"];

    /// <summary>N의 오늘 세트. x = N − offset이 1보다 작은 칸은 없고, 같은 Day가 다시 나오면 앞 칸만 남긴다.</summary>
    public static IReadOnlyList<ScheduleSlot> Slots(int n, int dayCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(dayCount);
        if (dayCount == 0) return [];

        var slots = new List<ScheduleSlot>(Offsets.Count);
        var seen = new HashSet<int>();
        for (var i = 0; i < Offsets.Count; i++)
        {
            var x = n - Offsets[i];
            if (x < 1) continue;
            var day = DayOf(x, dayCount);
            if (seen.Add(day)) slots.Add(new ScheduleSlot(Labels[i], Offsets[i], day, RoundOf(x, dayCount)));
        }
        return slots;
    }

    /// <summary>N을 한 회차 안의 Day로 접는다: ((N − 1) mod DayCount) + 1</summary>
    public static int DayOf(int n, int dayCount) => (n - 1) % dayCount + 1;

    /// <summary>회차: floor((N − 1) / DayCount) + 1</summary>
    public static int RoundOf(int n, int dayCount) => (n - 1) / dayCount + 1;

    /// <summary>진도 N의 Day와 회차. 카드가 아직 없으면(DayCount 0) 1회차의 Day N으로 본다.</summary>
    public static (int Day, int Round) Locate(int n, int dayCount) =>
        dayCount == 0 ? (n, 1) : (DayOf(n, dayCount), RoundOf(n, dayCount));
}
