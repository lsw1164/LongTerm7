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
}
