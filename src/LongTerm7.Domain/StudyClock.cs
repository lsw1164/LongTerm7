using System.Globalization;

namespace LongTerm7.Domain;

/// <summary>학습일: 사용자 시간대의 시각에서 RolloverHour시간을 뺀 날짜 (docs/design.md §2.1).</summary>
public static class StudyClock
{
    public const string DefaultTimeZone = "Asia/Seoul";
    public const int DefaultRolloverHour = 4;
    private const string DateFormat = "yyyy-MM-dd";

    public static string StudyDate(DateTimeOffset at, string timeZone, int rolloverHour)
    {
        var local = TimeZoneInfo.ConvertTime(at, ResolveTimeZone(timeZone));
        return local.AddHours(-rolloverHour).ToString(DateFormat, CultureInfo.InvariantCulture);
    }

    public static bool IsValidTimeZone(string? id) => !string.IsNullOrWhiteSpace(id) && TryFind(id, out _);

    public static bool IsValidRolloverHour(int hour) => hour is >= 0 and <= 12;

    public static string AddDays(string date, int days) =>
        DateOnly.ParseExact(date, DateFormat, CultureInfo.InvariantCulture).AddDays(days).ToString(DateFormat, CultureInfo.InvariantCulture);

    private static TimeZoneInfo ResolveTimeZone(string id) =>
        TryFind(id, out var zone) || TryFind(DefaultTimeZone, out zone) ? zone : TimeZoneInfo.Utc;

    private static bool TryFind(string id, out TimeZoneInfo zone)
    {
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            zone = TimeZoneInfo.Utc;
            return false;
        }
    }
}
