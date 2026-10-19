namespace LongTerm7.Domain.Tests;

public class StudyClockTests
{
    // review-buddy spec §3.0: 9/26 01:39 KST → 9/25, 03:59:59 → 9/25, 04:00 → 9/26
    [Theory]
    [InlineData("2026-09-25T16:39:00Z", "2026-09-25")] // 01:39 KST
    [InlineData("2026-09-25T18:59:59Z", "2026-09-25")] // 03:59:59 KST
    [InlineData("2026-09-25T19:00:00Z", "2026-09-26")] // 04:00 KST
    [InlineData("2026-09-26T14:59:59Z", "2026-09-26")] // 23:59:59 KST
    public void StudyDate_uses_time_zone_and_rollover(string utc, string expected)
    {
        var at = DateTimeOffset.Parse(utc);
        Assert.Equal(expected, StudyClock.StudyDate(at, "Asia/Seoul", rolloverHour: 4));
    }

    [Fact]
    public void Rollover_zero_means_midnight()
    {
        var at = DateTimeOffset.Parse("2026-09-25T16:39:00Z"); // 01:39 KST
        Assert.Equal("2026-09-26", StudyClock.StudyDate(at, "Asia/Seoul", 0));
    }

    [Fact]
    public void Other_time_zones_work()
    {
        var at = DateTimeOffset.Parse("2026-03-10T07:30:00Z"); // 03:30 EDT
        Assert.Equal("2026-03-09", StudyClock.StudyDate(at, "America/New_York", 4));
    }

    [Fact]
    public void Unknown_time_zone_falls_back_to_default()
    {
        var at = DateTimeOffset.Parse("2026-09-25T19:00:00Z");
        Assert.Equal("2026-09-26", StudyClock.StudyDate(at, "Nowhere/Invalid", 4));
    }

    [Theory]
    [InlineData("Asia/Seoul", true)]
    [InlineData("UTC", true)]
    [InlineData("Nowhere/Invalid", false)]
    [InlineData("", false)]
    public void IsValidTimeZone(string id, bool expected)
    {
        Assert.Equal(expected, StudyClock.IsValidTimeZone(id));
    }

    [Theory]
    [InlineData("2026-09-30", 1, "2026-10-01")]
    [InlineData("2026-03-01", -1, "2026-02-28")]
    public void AddDays(string date, int k, string expected)
    {
        Assert.Equal(expected, StudyClock.AddDays(date, k));
    }
}
