using LongTerm7.Domain;
using LongTerm7.Server.Data;
using LongTerm7.Shared;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Services;

/// <summary>
/// Course → Day → Card 관리 (docs/design.md §1). 카드는 Day 번호를 갖고, Day 안의 Position은 항상 1..n으로 빈틈 없이 유지한다.
/// </summary>
public sealed class CourseService(AppDbContext db, StudyService study, TimeProvider time)
{
    public const int MaxNameLength = 100;
    public const int MaxTextLength = 2000;
    public const int MaxProgress = 100_000;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public IQueryable<Course> Owned(long userId) => db.Courses.Where(c => c.UserId == userId);

    public IQueryable<Card> OwnedCards(long userId) => db.Cards.Where(c => c.Course!.UserId == userId);

    /// <param name="dayCount">카드가 있는 마지막 Day. 한 회차의 길이다.</param>
    /// <param name="progress">오늘의 진도. 진행 중이 아니면 null.</param>
    public static CourseDto ToDto(Course c, int cardCount, int dayCount, int? progress)
    {
        (int Day, int Round)? at = progress is { } n ? Schedule.Locate(n, dayCount, c.StopAfterRound) : null;
        return new CourseDto(c.Id, c.Name, c.DayCapacity, c.Direction, cardCount, dayCount, c.IsActive, progress, at?.Day, at?.Round, c.SortOrder,
            progress is { } p ? StudyService.StopPlanOf(c, p, dayCount) : null);
    }

    public async Task<CourseDto> ToDtoAsync(Course c, string today, CancellationToken ct)
    {
        var count = await db.Cards.CountAsync(card => card.CourseId == c.Id, ct);
        var dayCount = await LastDayAsync(c.Id, ct);
        var progress = await study.CurrentProgressAsync(c, dayCount, today, ct); // 여기서 코스가 멈출 수 있으므로 DTO보다 먼저 구한다
        return ToDto(c, count, dayCount, progress);
    }

    public async Task<List<CourseDto>> ListAsync(long userId, string today, CancellationToken ct)
    {
        var rows = await Owned(userId)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new { Course = c, Count = c.Cards.Count, LastDay = c.Cards.Max(card => (int?)card.Day) ?? 0 })
            .ToListAsync(ct);
        var result = new List<CourseDto>(rows.Count);
        foreach (var r in rows) result.Add(ToDto(r.Course, r.Count, r.LastDay, await study.CurrentProgressAsync(r.Course, r.LastDay, today, ct)));
        return result;
    }

    /// <summary>카드가 있는 마지막 Day. 카드가 없으면 0.</summary>
    public async Task<int> LastDayAsync(long courseId, CancellationToken ct) =>
        await db.Cards.Where(c => c.CourseId == courseId).MaxAsync(c => (int?)c.Day, ct) ?? 0;

    public async Task<string?> ValidateAsync(long userId, UpsertCourseRequest r, Course? existing, CancellationToken ct)
    {
        var name = r.Name?.Trim() ?? "";
        if (name.Length is 0 or > MaxNameLength) return $"이름은 1~{MaxNameLength}자여야 합니다.";
        if (r.DayCapacity is < 1 or > CourseDefaults.MaxDayCapacity) return $"Day 수는 1~{CourseDefaults.MaxDayCapacity}이어야 합니다.";
        if (!Enum.IsDefined(r.Direction)) return "출제 방향이 올바르지 않습니다.";
        if (await Owned(userId).AnyAsync(c => c.Name == name && (existing == null || c.Id != existing.Id), ct)) return "같은 이름의 코스가 이미 있습니다.";
        if (existing is not null && await LastDayAsync(existing.Id, ct) is var lastDay && r.DayCapacity < lastDay)
            return $"이미 Day {lastDay}까지 카드가 있어서 Day 수를 그보다 줄일 수 없습니다.";
        return null;
    }

    public async Task<Course> CreateAsync(long userId, UpsertCourseRequest r, CancellationToken ct)
    {
        var course = NewCourse(userId, r.Name.Trim(), r.DayCapacity);
        course.Direction = r.Direction;
        course.SortOrder = r.SortOrder ?? await NextSortOrderAsync(userId, ct);
        db.Courses.Add(course);
        await db.SaveChangesAsync(ct);
        return course;
    }

    public Course NewCourse(long userId, string name, int dayCapacity = CourseDefaults.DayCapacity) =>
        new()
        {
            UserId = userId,
            Name = name,
            DayCapacity = dayCapacity,
            CreatedAt = Now,
            UpdatedAt = Now,
        };

    public async Task<int> NextSortOrderAsync(long userId, CancellationToken ct) =>
        (await Owned(userId).MaxAsync(c => (int?)c.SortOrder, ct) ?? 0) + 1;

    public async Task UpdateAsync(Course course, UpsertCourseRequest r, CancellationToken ct)
    {
        course.Name = r.Name.Trim();
        course.DayCapacity = r.DayCapacity;
        course.Direction = r.Direction;
        if (r.SortOrder is { } order) course.SortOrder = order;
        course.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>진행을 켠다. 예전 멈춤 예약은 지운다 (§2.6).</summary>
    public Task ActivateAsync(Course course, int startProgress, string today, CancellationToken ct)
    {
        course.StopAfterRound = null;
        return SetAnchorAsync(course, startProgress, today, ct);
    }

    /// <summary>오늘의 진도를 바꾼다. 멈춤 예약은 그대로 두고, 예약한 끝을 넘는 값이면 바꾸지 않고 이유를 돌려준다 (§2.6).</summary>
    public async Task<string?> SetProgressAsync(Course course, int progress, string today, CancellationToken ct)
    {
        if (course.StopAfterRound is { } last && await LastDayAsync(course.Id, ct) is > 0 and var dayCount
            && Schedule.LastReviewProgress(dayCount, last) is var end && progress > end)
            return $"{last}회차까지만 하도록 예약해서 진도를 {end}까지만 바꿀 수 있습니다. 더 나아가려면 예약을 먼저 취소하세요.";
        await SetAnchorAsync(course, progress, today, ct);
        return null;
    }

    /// <summary>오늘의 진도를 정한다: 기준점 = {progress, 오늘}. 멈춤 예약은 그대로 둔다.</summary>
    private async Task SetAnchorAsync(Course course, int progress, string today, CancellationToken ct)
    {
        course.IsActive = true;
        course.AnchorProgress = progress;
        course.AnchorDate = today;
        course.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
    }

    public Task DeactivateAsync(Course course, CancellationToken ct) => study.StopAsync(course, ct);

    /// <summary>
    /// 지금 회차까지만 하고 멈추도록 예약한다 (§2.6). 할 수 없으면 이유를 돌려준다.
    /// 이미 예약했으면 그대로 둔다. 복습만 남은 기간의 진도로 다시 구하면 다음 회차가 되기 때문이다.
    /// </summary>
    public async Task<string?> ReserveStopAsync(Course course, string today, CancellationToken ct)
    {
        var dayCount = await LastDayAsync(course.Id, ct);
        if (await study.CurrentProgressAsync(course, dayCount, today, ct) is not { } n) return "진행 중인 코스만 멈춤을 예약할 수 있습니다.";
        if (dayCount == 0) return "카드가 없는 코스는 멈춤을 예약할 수 없습니다.";
        if (course.StopAfterRound is not null) return null;
        course.StopAfterRound = Schedule.RoundOf(n, dayCount);
        course.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>
    /// 멈춤 예약을 취소한다 (§2.6). 예약이 없거나 그사이 끝나서 멈췄으면 아무것도 바꾸지 않는다.
    /// 복습만 남았으면 진도를 다음 회차 Day 1로 옮긴다. 그대로 두면 복습만 한 날만큼 다음 회차의 앞쪽 Day를 건너뛰기 때문이다.
    /// </summary>
    public async Task CancelStopAsync(Course course, string today, CancellationToken ct)
    {
        var dayCount = await LastDayAsync(course.Id, ct);
        if (await study.CurrentProgressAsync(course, dayCount, today, ct) is not { } n) return;
        if (course.StopAfterRound is not { } last) return;
        course.StopAfterRound = null;
        var nextRoundStart = Schedule.LastNewDayProgress(dayCount, last) + 1;
        await SetAnchorAsync(course, dayCount == 0 ? n : Math.Min(n, nextRoundStart), today, ct);
    }

    public async Task DeleteAsync(Course course, CancellationToken ct)
    {
        db.Courses.Remove(course);
        await db.SaveChangesAsync(ct);
    }

    // ---- Cards ----

    public static string? ValidateCard(UpsertCardRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Korean)) return "한국어를 입력하세요.";
        if (string.IsNullOrWhiteSpace(r.English)) return "영어를 입력하세요.";
        if (r.Korean.Length > MaxTextLength || r.English.Length > MaxTextLength || (r.Note?.Length ?? 0) > MaxTextLength)
            return $"카드의 각 칸은 {MaxTextLength}자를 넘을 수 없습니다.";
        if (r.Day is < 1) return "day는 1 이상이어야 합니다.";
        if (r.Position is < 1) return "position은 1 이상이어야 합니다.";
        return null;
    }

    public async Task<List<CardDto>> ListCardsAsync(Course course, CancellationToken ct)
    {
        var rows = await db.Cards
            .Where(c => c.CourseId == course.Id)
            .OrderBy(c => c.Day).ThenBy(c => c.Position)
            .Select(c => new { Card = c, Count = c.Submissions.Count })
            .AsNoTracking()
            .ToListAsync(ct);
        return rows.Select(r => ToDto(r.Card, r.Count)).ToList();
    }

    public async Task<CardDto> CardDtoAsync(Card card, CancellationToken ct) =>
        ToDto(card, await db.Submissions.CountAsync(s => s.CardId == card.Id, ct));

    public static CardDto ToDto(Card c, int submissionCount) =>
        new(c.Id, c.CourseId, c.Day, c.Position, c.Korean, c.English, c.Note, submissionCount);

    /// <summary>Day를 안 주면 마지막 Day 다음에 새 Day를 만든다. 넣을 수 없으면 Card 대신 이유를 돌려준다.</summary>
    public async Task<(Card? Card, string? Error)> AddCardAsync(Course course, UpsertCardRequest r, CancellationToken ct)
    {
        var day = r.Day ?? await LastDayAsync(course.Id, ct) + 1;
        var dayCards = await LoadDayAsync(course.Id, day, ct);
        if (CheckRoom(course, day, dayCards.Count) is { } error) return (null, error);

        var card = new Card
        {
            CourseId = course.Id,
            Day = day,
            Korean = r.Korean.Trim(),
            English = r.English.Trim(),
            Note = NullIfBlank(r.Note),
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        dayCards.Insert(Math.Clamp((r.Position ?? int.MaxValue) - 1, 0, dayCards.Count), card);
        Renumber(dayCards);
        db.Cards.Add(card);
        await db.SaveChangesAsync(ct);
        return (card, null);
    }

    /// <summary>Day를 바꾸면 그 Day의 맨 뒤(또는 Position)로 옮긴다. 옮길 수 없으면 이유를 돌려준다.</summary>
    public async Task<string?> UpdateCardAsync(Card card, UpsertCardRequest r, CancellationToken ct)
    {
        var targetDay = r.Day ?? card.Day;
        if (targetDay != card.Day)
        {
            var course = await db.Courses.SingleAsync(c => c.Id == card.CourseId, ct);
            var target = await LoadDayAsync(card.CourseId, targetDay, ct);
            if (CheckRoom(course, targetDay, target.Count) is { } error) return error;

            var source = await LoadDayAsync(card.CourseId, card.Day, ct);
            source.Remove(card);
            Renumber(source);
            card.Day = targetDay;
            target.Insert(Math.Clamp((r.Position ?? int.MaxValue) - 1, 0, target.Count), card);
            Renumber(target);
        }
        else if (r.Position is { } position && position != card.Position)
        {
            var dayCards = await LoadDayAsync(card.CourseId, card.Day, ct);
            dayCards.Remove(card);
            dayCards.Insert(Math.Clamp(position - 1, 0, dayCards.Count), card);
            Renumber(dayCards);
        }

        card.Korean = r.Korean.Trim();
        card.English = r.English.Trim();
        card.Note = NullIfBlank(r.Note);
        card.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task DeleteCardAsync(Card card, CancellationToken ct)
    {
        var dayCards = await LoadDayAsync(card.CourseId, card.Day, ct);
        dayCards.Remove(card);
        db.Cards.Remove(card);
        Renumber(dayCards);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>day에 카드를 한 장 더 넣을 수 있는지. 안 되면 이유.</summary>
    public static string? CheckRoom(Course course, int day, int cardsInDay)
    {
        if (day > course.DayCapacity)
            return $"Day는 1~{course.DayCapacity}이어야 합니다. Day가 더 필요하면 코스 설정에서 Day 수를 늘리세요.";
        if (cardsInDay >= CourseDefaults.MaxCardsPerDay)
            return $"Day {day}에는 카드를 {CourseDefaults.MaxCardsPerDay}장까지 담을 수 있습니다.";
        return null;
    }

    private Task<List<Card>> LoadDayAsync(long courseId, int day, CancellationToken ct) =>
        db.Cards.Where(c => c.CourseId == courseId && c.Day == day).OrderBy(c => c.Position).ThenBy(c => c.Id).ToListAsync(ct);

    public static void Renumber(IEnumerable<Card> ordered)
    {
        var position = 1;
        foreach (var card in ordered) card.Position = position++;
    }

    public static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
