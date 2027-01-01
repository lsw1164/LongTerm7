namespace LongTerm7.Domain.Tests;

public class ProgressTests
{
    // review-buddy spec §3.4 예: 9/23에 N=4, 9/23·9/24·9/25에 학습 → 9/26의 N은 7. 9/24에 쉬었으면 6.
    [Fact]
    public void Advance_adds_one_per_studied_day_before_today()
    {
        var studied = new[] { "2026-09-23", "2026-09-24", "2026-09-25" };
        Assert.Equal(7, ProgressRule.Current(4, "2026-09-23", studied, "2026-09-26"));
    }

    [Fact]
    public void Skipped_days_do_not_advance()
    {
        var studied = new[] { "2026-09-23", "2026-09-25" };
        Assert.Equal(6, ProgressRule.Current(4, "2026-09-23", studied, "2026-09-26"));
    }

    [Fact]
    public void Today_and_days_before_anchor_are_not_counted()
    {
        var studied = new[] { "2026-09-20", "2026-09-26" };
        Assert.Equal(4, ProgressRule.Current(4, "2026-09-23", studied, "2026-09-26"));
    }

    [Fact]
    public void Duplicate_dates_count_once()
    {
        var studied = new[] { "2026-09-24", "2026-09-24" };
        Assert.Equal(5, ProgressRule.Current(4, "2026-09-23", studied, "2026-09-26"));
    }

    [Fact]
    public void Anchor_today_or_later_is_returned_as_is()
    {
        Assert.Equal(4, ProgressRule.Current(4, "2026-09-26", ["2026-09-26"], "2026-09-26"));
        Assert.Equal(4, ProgressRule.Current(4, "2026-09-27", ["2026-09-26"], "2026-09-26"));
    }

    // Day 1~3에 카드가 있고 1회차까지만 하는 코스: 새 Day는 진도 3까지, 마지막 복습은 31.
    // 복습만 남은 기간에 카드가 있는 진도는 4~9, 14~16, 29~31이다.
    private static int Reserved(int n, string today, params string[] studied) =>
        ProgressRule.CurrentUntilStop(n, "2026-09-01", studied, today, stopAfterRound: 1, daysWithCards: new HashSet<int> { 1, 2, 3 });

    [Fact]
    public void Review_only_days_without_cards_pass_one_per_calendar_day()
    {
        Assert.Equal(10, Reserved(10, "2026-09-01"));
        Assert.Equal(11, Reserved(10, "2026-09-02"));
        Assert.Equal(13, Reserved(10, "2026-09-04"));
        Assert.Equal(14, Reserved(10, "2026-09-05"));
    }

    [Fact]
    public void Review_only_days_with_cards_wait_for_study()
    {
        Assert.Equal(14, Reserved(10, "2026-12-31"));
        Assert.Equal(17, Reserved(14, "2026-09-10", "2026-09-03", "2026-09-05", "2026-09-09"));
        // 9/9에 16을 마치고 9/10부터 빈 날이 이어진다
        Assert.Equal(19, Reserved(14, "2026-09-12", "2026-09-03", "2026-09-05", "2026-09-09"));
    }

    [Fact]
    public void Studying_on_a_day_without_cards_still_adds_only_one() =>
        Assert.Equal(12, Reserved(10, "2026-09-03", "2026-09-01", "2026-09-02"));

    [Fact]
    public void Walk_ends_once_the_last_review_is_done() =>
        Assert.Equal(32, Reserved(31, "2036-09-01", "2026-09-01", "2026-09-02", "2026-09-03"));

    [Fact]
    public void Days_without_cards_before_the_last_new_day_do_not_pass() =>
        // 진도 10의 칸(Day 10, 9, 8, 7, 4)에 카드가 없지만 아직 새 Day가 남았다
        Assert.Equal(10, ProgressRule.CurrentUntilStop(10, "2026-09-01", [], "2026-09-20", stopAfterRound: 1, daysWithCards: new HashSet<int> { 1, 30 }));
}
