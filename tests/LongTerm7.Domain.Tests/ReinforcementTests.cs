using LongTerm7.Domain;
using static LongTerm7.Domain.Reinforcement;

namespace LongTerm7.Domain.Tests;

public class ReinforcementTests
{
    private const int Last = 28; // 15일 후 칸

    private static GradedReview R(string date, int grade, int? offset = null) => new(date, grade, offset);

    [Theory]
    [InlineData(Again, 0, "2026-10-02")]
    [InlineData(Hard, 1, "2026-10-04")]
    public void Again_or_hard_at_the_last_slot_enters(int grade, int step, string due)
    {
        var state = Replay([R("2026-10-01", grade, Last)], "2026-10-02");
        Assert.Equal(new ReinforceState(step, due, "2026-10-01"), state);
    }

    [Theory]
    [InlineData(Good, Last)]
    [InlineData(Easy, Last)]
    [InlineData(Again, 13)]
    [InlineData(Again, null)]
    public void Other_grades_or_slots_do_not_enter(int grade, int? offset)
    {
        Assert.Null(Replay([R("2026-10-01", grade, offset)], "2026-10-02"));
    }

    [Fact]
    public void Grades_move_between_intervals()
    {
        var entered = R("2026-10-01", Hard, Last); // 3일 간격
        Assert.Equal(0, Replay([entered, R("2026-10-04", Again)], "2026-10-05")!.Step);
        Assert.Equal(1, Replay([entered, R("2026-10-04", Hard)], "2026-10-05")!.Step);
        Assert.Equal(2, Replay([entered, R("2026-10-04", Good)], "2026-10-05")!.Step);
        Assert.Equal(new ReinforceState(3, "2026-10-18", "2026-10-04"), Replay([entered, R("2026-10-04", Easy)], "2026-10-05"));
    }

    [Fact]
    public void Late_review_counts_the_days_that_passed()
    {
        // 3일 간격인데 10일 뒤에 봤다: 7일 간격까지는 인정하고 보통이면 그다음 14일
        var state = Replay([R("2026-10-01", Hard, Last), R("2026-10-11", Good)], "2026-10-12");
        Assert.Equal(new ReinforceState(3, "2026-10-25", "2026-10-11"), state);
    }

    [Fact]
    public void Early_review_moves_up_from_the_current_interval()
    {
        // 3일 간격인데 하루 만에 다시 봤다 (2회차 7차 세트 등): 보통이면 지금 간격에서 한 칸
        var state = Replay([R("2026-10-01", Hard, Last), R("2026-10-02", Good, 0)], "2026-10-03");
        Assert.Equal(2, state!.Step);
    }

    [Fact]
    public void Last_grade_of_a_day_wins()
    {
        var reviews = new[] { R("2026-10-01", Again, Last), R("2026-10-01", Good, Last) };
        Assert.Null(Replay(reviews, "2026-10-02"));
        Assert.Equal(0, Replay(reviews.Reverse(), "2026-10-02")!.Step);
    }

    [Fact]
    public void Good_at_the_longest_interval_graduates_and_can_enter_again()
    {
        var reviews = new List<GradedReview> { R("2026-10-01", Again, Last), R("2026-10-02", Easy), R("2026-10-09", Easy) };
        Assert.Equal(4, Replay(reviews, "2026-10-10")!.Step); // 0 → 2 → 4 (30일)
        reviews.Add(R("2026-11-08", Good));
        Assert.Null(Replay(reviews, "2026-11-09"));
        reviews.Add(R("2027-01-01", Hard, Last));
        Assert.Equal(1, Replay(reviews, "2027-01-02")!.Step);
    }

    [Fact]
    public void Replay_ignores_today_and_later()
    {
        var reviews = new[] { R("2026-10-01", Again, Last), R("2026-10-02", Good) };
        Assert.Equal(new ReinforceState(0, "2026-10-02", "2026-10-01"), Replay(reviews, "2026-10-02"));
    }

    [Fact]
    public void More_overdue_relative_to_interval_is_more_urgent()
    {
        var shortLate = new ReinforceState(1, "2026-10-04", "2026-10-01"); // 3일 간격, 오늘 10-09면 8일 지남
        var longLate = new ReinforceState(4, "2026-10-04", "2026-09-04"); // 30일 간격, 35일 지남
        Assert.True(Urgency(shortLate, "2026-10-09") > Urgency(longLate, "2026-10-09"));
        Assert.True(IsDue(shortLate, "2026-10-04"));
        Assert.False(IsDue(shortLate, "2026-10-03"));
    }
}
