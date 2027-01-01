namespace LongTerm7.Domain.Tests;

public class ScheduleTests
{
    // review-buddy spec §3.1 표 (Day 100개)
    [Theory]
    [InlineData(96, new[] { 96, 95, 94, 93, 90, 83, 68 })]
    [InlineData(196, new[] { 96, 95, 94, 93, 90, 83, 68 })]
    [InlineData(100, new[] { 100, 99, 98, 97, 94, 87, 72 })]
    [InlineData(110, new[] { 10, 9, 8, 7, 4, 97, 82 })]
    [InlineData(101, new[] { 1, 100, 99, 98, 95, 88, 73 })]
    [InlineData(105, new[] { 5, 4, 3, 2, 99, 92, 77 })]
    [InlineData(5, new[] { 5, 4, 3, 2 })]
    [InlineData(3, new[] { 3, 2, 1 })]
    [InlineData(1, new[] { 1 })]
    public void Slots_match_review_buddy_table(int n, int[] expectedDays)
    {
        var slots = Schedule.Slots(n, dayCount: 100);
        Assert.Equal(expectedDays, slots.Select(s => s.Day));
    }

    [Fact]
    public void Slots_keep_labels_and_offsets_of_surviving_slots()
    {
        var slots = Schedule.Slots(5, 100);
        Assert.Equal(["0일차", "1일차", "2일차", "3일차"], slots.Select(s => s.Label));
        Assert.Equal([0, 1, 2, 3], slots.Select(s => s.Offset));
    }

    [Fact]
    public void Slots_report_round_of_each_slot()
    {
        var slots = Schedule.Slots(101, 100);
        Assert.Equal([2, 1, 1, 1, 1, 1, 1], slots.Select(s => s.Round));
    }

    [Fact]
    public void Small_day_count_drops_duplicate_days_keeping_first_slot()
    {
        // DayCount 5, N 30: x = 30,29,28,27,24,17,2 → day 5,4,3,2,4,2,2
        var slots = Schedule.Slots(30, 5);
        Assert.Equal([5, 4, 3, 2], slots.Select(s => s.Day));
        Assert.Equal(["0일차", "1일차", "2일차", "3일차"], slots.Select(s => s.Label));
    }

    [Fact]
    public void No_days_means_no_slots()
    {
        Assert.Empty(Schedule.Slots(10, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Day_must_be_positive(int n)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Schedule.Slots(n, 100));
    }

    [Theory]
    [InlineData(1, 100, 1)]
    [InlineData(100, 100, 1)]
    [InlineData(101, 100, 2)]
    [InlineData(250, 100, 3)]
    public void RoundOf_counts_cycles(int n, int dayCount, int expected)
    {
        Assert.Equal(expected, Schedule.RoundOf(n, dayCount));
    }

    [Theory]
    [InlineData(1, 100, 1)]
    [InlineData(101, 100, 1)]
    [InlineData(200, 100, 100)]
    [InlineData(12, 5, 2)]
    public void DayOf_wraps_n_into_cycle(int n, int dayCount, int expected)
    {
        Assert.Equal(expected, Schedule.DayOf(n, dayCount));
    }

    // 이번 회차까지만 (§2.6): 마지막 새 Day(회차 × 100)를 넘는 칸은 없다
    [Theory]
    [InlineData(93, 1, new[] { 93, 92, 91, 90, 87, 80, 65 })]
    [InlineData(100, 1, new[] { 100, 99, 98, 97, 94, 87, 72 })]
    [InlineData(101, 1, new[] { 100, 99, 98, 95, 88, 73 })]
    [InlineData(107, 1, new[] { 94, 79 })]
    [InlineData(113, 1, new[] { 100, 85 })]
    [InlineData(114, 1, new[] { 86 })]
    [InlineData(128, 1, new[] { 100 })]
    [InlineData(129, 1, new int[0])]
    [InlineData(101, 2, new[] { 1, 100, 99, 98, 95, 88, 73 })]
    [InlineData(228, 2, new[] { 100 })]
    public void Slots_after_the_last_round_keep_only_reviews(int n, int stopAfterRound, int[] expectedDays)
    {
        Assert.Equal(expectedDays, Schedule.Slots(n, 100, stopAfterRound).Select(s => s.Day));
    }

    [Fact]
    public void Short_course_keeps_the_last_review_of_its_last_day()
    {
        // DayCount 5, 1회차까지만. N 8: x = 8,7,6,5,2 → 5(3일차), 2(3일 후)
        Assert.Equal([("3일차", 5), ("3일 후", 2)], Schedule.Slots(8, 5, 1).Select(s => (s.Label, s.Day)));
        Assert.Empty(Schedule.Slots(19, 5, 1)); // 7일 후와 15일 후 사이에는 볼 Day가 없다
        Assert.Equal([("15일 후", 5)], Schedule.Slots(33, 5, 1).Select(s => (s.Label, s.Day)));
    }

    [Theory]
    [InlineData(93, 1, 93, 1)]
    [InlineData(101, 1, 100, 1)]
    [InlineData(128, 1, 100, 1)]
    [InlineData(150, 2, 50, 2)]
    [InlineData(201, 2, 100, 2)]
    public void Locate_stays_on_the_last_day_of_the_last_round(int n, int stopAfterRound, int day, int round)
    {
        Assert.Equal((day, round), Schedule.Locate(n, 100, stopAfterRound));
    }
}
