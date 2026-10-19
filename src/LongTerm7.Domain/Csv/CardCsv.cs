using System.Globalization;

namespace LongTerm7.Domain.Csv;

/// <summary>CSV 한 줄에 담긴 Card. Line은 파일의 줄 번호(오류 표시용)다. Day가 null이면 가져올 때 새 Day를 만든다.</summary>
public sealed record CardRow(int Line, string? Course, int? Day, string Korean, string English, string? Note);

public sealed record CsvError(int Line, string Message);

public sealed record CardCsvResult(IReadOnlyList<CardRow> Rows, IReadOnlyList<CsvError> Errors);

/// <summary>Card CSV 형식 (docs/design.md §4): course,day,korean,english,note</summary>
public static class CardCsv
{
    public const string CourseColumn = "course";

    /// <summary>Course가 Section이던 때 내보낸 파일도 읽는다.</summary>
    public const string LegacyCourseColumn = "section";
    public const string DayColumn = "day";
    public const string KoreanColumn = "korean";
    public const string EnglishColumn = "english";
    public const string NoteColumn = "note";

    public static CardCsvResult Read(string text, bool requireCourse)
    {
        IReadOnlyList<CsvRow> rows;
        try
        {
            rows = CsvCodec.Parse(text);
        }
        catch (CsvFormatException e)
        {
            return Fail(e.Line, e.Message);
        }
        if (rows.Count == 0) return Fail(1, "빈 파일입니다. 첫 줄에 헤더가 있어야 합니다.");

        var header = rows[0];
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Fields.Length; i++) columns.TryAdd(header.Fields[i].Trim(), i);
        if (!columns.ContainsKey(CourseColumn) && columns.TryGetValue(LegacyCourseColumn, out var legacy)) columns[CourseColumn] = legacy;

        string[] required = requireCourse ? [CourseColumn, KoreanColumn, EnglishColumn] : [KoreanColumn, EnglishColumn];
        var missing = required.Where(c => !columns.ContainsKey(c)).ToList();
        if (missing.Count > 0) return Fail(header.Line, $"필수 열이 없습니다: {string.Join(", ", missing)}");

        var items = new List<CardRow>();
        var errors = new List<CsvError>();
        foreach (var row in rows.Skip(1))
        {
            string? Get(string column) =>
                columns.TryGetValue(column, out var index) && index < row.Fields.Length ? row.Fields[index].Trim() : null;

            if (row.Fields.All(string.IsNullOrWhiteSpace)) continue;

            var rowErrors = new List<string>();
            var course = Get(CourseColumn);
            if (requireCourse && string.IsNullOrEmpty(course)) rowErrors.Add("course가 비어 있습니다.");

            int? day = null;
            var rawDay = Get(DayColumn);
            if (!string.IsNullOrEmpty(rawDay))
            {
                if (int.TryParse(rawDay, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d >= 1) day = d;
                else rowErrors.Add("day는 1 이상의 정수여야 합니다.");
            }

            var korean = Get(KoreanColumn);
            if (string.IsNullOrEmpty(korean)) rowErrors.Add("korean이 비어 있습니다.");
            var english = Get(EnglishColumn);
            if (string.IsNullOrEmpty(english)) rowErrors.Add("english가 비어 있습니다.");

            if (rowErrors.Count > 0)
            {
                errors.AddRange(rowErrors.Select(m => new CsvError(row.Line, m)));
                continue;
            }
            var note = Get(NoteColumn);
            items.Add(new CardRow(row.Line, string.IsNullOrEmpty(course) ? null : course, day, korean!, english!, string.IsNullOrEmpty(note) ? null : note));
        }
        return new CardCsvResult(items, errors);
    }

    /// <summary>UTF-8 BOM과 헤더를 붙인 CSV. Excel에서 한글이 깨지지 않는다.</summary>
    public static string Write(IEnumerable<CardRow> rows, bool includeCourse)
    {
        string[] header = includeCourse
            ? [CourseColumn, DayColumn, KoreanColumn, EnglishColumn, NoteColumn]
            : [DayColumn, KoreanColumn, EnglishColumn, NoteColumn];
        IReadOnlyList<string> Fields(CardRow r)
        {
            var day = r.Day?.ToString(CultureInfo.InvariantCulture) ?? "";
            return includeCourse
                ? [r.Course ?? "", day, r.Korean, r.English, r.Note ?? ""]
                : [day, r.Korean, r.English, r.Note ?? ""];
        }
        return "﻿" + CsvCodec.Write(rows.Select(Fields).Prepend(header));
    }

    private static CardCsvResult Fail(int line, string message) => new([], [new CsvError(line, message)]);
}
