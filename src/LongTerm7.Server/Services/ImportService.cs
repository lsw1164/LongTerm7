using LongTerm7.Domain.Csv;
using LongTerm7.Server.Data;
using LongTerm7.Shared;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Services;

public enum ImportMode
{
    Append,
    Replace,
}

/// <summary>CSV import/export (docs/design.md §4). 검증을 모두 통과해야 저장하고, 저장은 SaveChanges 한 번(트랜잭션 하나)으로 한다.</summary>
public sealed class ImportService(AppDbContext db, CourseService courses, TimeProvider time)
{
    public static bool TryParseMode(string? value, out ImportMode mode)
    {
        mode = ImportMode.Append;
        if (string.IsNullOrEmpty(value)) return true;
        return Enum.TryParse(value, ignoreCase: true, out mode) && Enum.IsDefined(mode);
    }

    public async Task<ImportResultDto> ImportCourseAsync(Course course, string csv, ImportMode mode, CancellationToken ct)
    {
        var parsed = CardCsv.Read(csv, requireCourse: false);
        if (parsed.Errors.Count > 0) return Failed(parsed.Errors);

        await db.Entry(course).Collection(c => c.Cards).LoadAsync(ct);
        var rows = AssignDays(course.Cards, parsed.Rows, mode);
        var errors = RoomErrors(course.DayCapacity, course.Cards, rows, mode);
        if (errors.Count > 0) return Failed(errors);

        var (inserted, updated, deleted) = Apply(course, rows, mode);
        await db.SaveChangesAsync(ct);
        return new ImportResultDto(inserted, updated, deleted, 0, []);
    }

    /// <summary>course 열로 코스를 찾는다. 없으면 만든다. 새 코스의 Day 수는 기본값(100)과 파일의 마지막 Day 가운데 큰 값이다.</summary>
    public async Task<ImportResultDto> ImportManyAsync(long userId, string csv, ImportMode mode, CancellationToken ct)
    {
        var parsed = CardCsv.Read(csv, requireCourse: true);
        if (parsed.Errors.Count > 0) return Failed(parsed.Errors);

        var groups = parsed.Rows.GroupBy(r => r.Course!, StringComparer.Ordinal).ToList();
        var names = groups.Select(g => g.Key).ToList();
        var existing = await courses.Owned(userId)
            .Where(c => names.Contains(c.Name))
            .Include(c => c.Cards)
            .ToDictionaryAsync(c => c.Name, StringComparer.Ordinal, ct);

        var errors = new List<CsvError>();
        var plans = new List<(string Name, Course? Course, List<CardRow> Rows)>();
        foreach (var g in groups)
        {
            if (g.Key.Length > CourseService.MaxNameLength)
            {
                errors.Add(new CsvError(g.First().Line, $"코스 이름은 {CourseService.MaxNameLength}자를 넘을 수 없습니다: {g.Key}"));
                continue;
            }
            existing.TryGetValue(g.Key, out var course);
            var current = course?.Cards ?? [];
            var rows = AssignDays(current, g.ToList(), mode);
            var capacity = course?.DayCapacity ?? CourseDefaults.MaxDayCapacity;
            errors.AddRange(RoomErrors(capacity, current, rows, mode).Select(e => e with { Message = $"{g.Key}: {e.Message}" }));
            plans.Add((g.Key, course, rows));
        }
        if (errors.Count > 0) return Failed(errors.OrderBy(e => e.Line));

        int inserted = 0, updated = 0, deleted = 0, created = 0;
        var sortOrder = await courses.NextSortOrderAsync(userId, ct);
        foreach (var (name, found, rows) in plans)
        {
            var course = found;
            if (course is null)
            {
                course = courses.NewCourse(userId, name, Math.Max(CourseDefaults.DayCapacity, rows.Max(r => r.Day!.Value)));
                course.SortOrder = sortOrder++;
                db.Courses.Add(course);
                created++;
            }
            var counts = Apply(course, rows, mode);
            inserted += counts.Inserted;
            updated += counts.Updated;
            deleted += counts.Deleted;
        }
        await db.SaveChangesAsync(ct);
        return new ImportResultDto(inserted, updated, deleted, created, []);
    }

    public async Task<string> ExportAsync(long userId, IReadOnlyCollection<long>? courseIds, CancellationToken ct)
    {
        var query = courses.OwnedCards(userId);
        if (courseIds is { Count: > 0 }) query = query.Where(c => courseIds.Contains(c.CourseId));
        var rows = await query
            .OrderBy(c => c.Course!.SortOrder).ThenBy(c => c.CourseId).ThenBy(c => c.Day).ThenBy(c => c.Position)
            .Select(c => new { c.Course!.Name, c.Day, c.Korean, c.English, c.Note })
            .ToListAsync(ct);
        return CardCsv.Write(rows.Select(r => new CardRow(0, r.Name, r.Day, r.Korean, r.English, r.Note)), includeCourse: true);
    }

    public async Task<string> ExportCourseAsync(Course course, CancellationToken ct)
    {
        var cards = await db.Cards.Where(c => c.CourseId == course.Id).OrderBy(c => c.Day).ThenBy(c => c.Position).AsNoTracking().ToListAsync(ct);
        return CardCsv.Write(cards.Select(c => new CardRow(0, course.Name, c.Day, c.Korean, c.English, c.Note)), includeCourse: false);
    }

    /// <summary>
    /// day가 빈 행은 한 행이 Day 하나가 되어 마지막 Day 뒤에 차례로 붙는다.
    /// 마지막 Day는 파일의 가장 큰 day이고, append면 기존 카드의 마지막 Day도 함께 본다.
    /// </summary>
    private static List<CardRow> AssignDays(IEnumerable<Card> current, IReadOnlyList<CardRow> rows, ImportMode mode)
    {
        var last = rows.Max(r => r.Day) ?? 0;
        if (mode == ImportMode.Append) last = Math.Max(last, current.Select(c => c.Day).DefaultIfEmpty(0).Max());
        return rows.Select(r => r.Day is null ? r with { Day = ++last } : r).ToList();
    }

    /// <summary>가져온 뒤의 모습으로 검사한다: day ≤ Day 수, Day마다 카드 ≤ MaxCardsPerDay.</summary>
    private static List<CsvError> RoomErrors(int dayCapacity, IEnumerable<Card> current, List<CardRow> rows, ImportMode mode)
    {
        var errors = rows
            .Where(r => r.Day > dayCapacity)
            .Select(r => new CsvError(r.Line, $"day {r.Day}가 Day 수({dayCapacity})를 넘습니다. 코스 설정에서 Day 수를 늘리세요."))
            .ToList();
        var kept = mode == ImportMode.Append
            ? current.GroupBy(c => c.Day).ToDictionary(g => g.Key, g => g.Count())
            : [];
        foreach (var g in rows.GroupBy(r => r.Day!.Value))
        {
            var total = g.Count() + kept.GetValueOrDefault(g.Key);
            if (total > CourseDefaults.MaxCardsPerDay)
                errors.Add(new CsvError(g.First().Line, $"Day {g.Key}의 카드가 {total}장이 됩니다. Day마다 {CourseDefaults.MaxCardsPerDay}장까지입니다."));
        }
        return errors;
    }

    /// <summary>
    /// Day마다 따로 적용한다. 같은 Day 안의 순서는 파일 순서다.
    /// append: 그 Day의 기존 카드 뒤에 붙인다.
    /// replace: Day d의 i번째 행이 Day d의 기존 i번째 카드를 고친다(제출 기록 유지). 남는 기존 카드는 지우고 모자라면 만든다.
    /// </summary>
    private (int Inserted, int Updated, int Deleted) Apply(Course course, List<CardRow> rows, ImportMode mode)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var current = course.Cards.ToLookup(c => c.Day);
        var incoming = rows.ToLookup(r => r.Day!.Value);
        var days = mode == ImportMode.Append
            ? incoming.Select(g => g.Key).ToList()
            : current.Select(g => g.Key).Union(incoming.Select(g => g.Key)).ToList();
        int inserted = 0, updated = 0, deleted = 0;

        foreach (var day in days)
        {
            var existing = current[day].OrderBy(c => c.Position).ThenBy(c => c.Id).ToList();
            var dayRows = incoming[day].OrderBy(r => r.Line).ToList();
            var keep = mode == ImportMode.Append ? existing.Count : Math.Min(existing.Count, dayRows.Count);
            var result = existing.Take(keep).ToList();
            if (mode == ImportMode.Replace)
            {
                for (var i = 0; i < keep; i++)
                {
                    var (card, row) = (existing[i], dayRows[i]);
                    if (card.Korean == row.Korean && card.English == row.English && card.Note == row.Note) continue;
                    (card.Korean, card.English, card.Note, card.UpdatedAt) = (row.Korean, row.English, row.Note, now);
                    updated++;
                }
                foreach (var extra in existing.Skip(keep))
                {
                    course.Cards.Remove(extra);
                    db.Cards.Remove(extra);
                    deleted++;
                }
            }
            foreach (var row in mode == ImportMode.Append ? dayRows : dayRows.Skip(keep))
            {
                var card = new Card { Day = day, Korean = row.Korean, English = row.English, Note = row.Note, CreatedAt = now, UpdatedAt = now };
                course.Cards.Add(card);
                result.Add(card);
                inserted++;
            }
            CourseService.Renumber(result);
        }
        return (inserted, updated, deleted);
    }

    private static ImportResultDto Failed(IEnumerable<CsvError> errors) =>
        new(0, 0, 0, 0, errors.Select(e => new ImportErrorDto(e.Line, e.Message)).ToList());
}
