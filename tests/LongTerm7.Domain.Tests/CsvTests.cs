using LongTerm7.Domain.Csv;

namespace LongTerm7.Domain.Tests;

public class CsvTests
{
    [Fact]
    public void Parse_handles_quotes_commas_newlines_and_escaped_quotes()
    {
        var text = "a,b,c\r\n\"x, y\",\"he said \"\"hi\"\"\",\"line1\nline2\"\r\n";
        var rows = CsvCodec.Parse(text);
        Assert.Equal(2, rows.Count);
        Assert.Equal(["a", "b", "c"], rows[0].Fields);
        Assert.Equal(["x, y", "he said \"hi\"", "line1\nline2"], rows[1].Fields);
        Assert.Equal(1, rows[0].Line);
        Assert.Equal(2, rows[1].Line);
    }

    [Fact]
    public void Parse_strips_bom_skips_blank_lines_and_tracks_physical_line_numbers()
    {
        var text = "﻿a,b\n\n\"1\n2\",3\nlast,row";
        var rows = CsvCodec.Parse(text);
        Assert.Equal(3, rows.Count);
        Assert.Equal("a", rows[0].Fields[0]);
        Assert.Equal(3, rows[1].Line);
        Assert.Equal(5, rows[2].Line);
        Assert.Equal(["last", "row"], rows[2].Fields);
    }

    [Fact]
    public void Write_quotes_only_when_needed_and_round_trips()
    {
        var rows = new[]
        {
            new[] { "plain", "with,comma", "with \"quote\"", "multi\nline", "" },
        };
        var text = CsvCodec.Write(rows);
        Assert.Equal("plain,\"with,comma\",\"with \"\"quote\"\"\",\"multi\nline\",\r\n", text);
        Assert.Equal(rows[0], CsvCodec.Parse(text)[0].Fields);
    }

    [Fact]
    public void Parse_reports_unterminated_quote()
    {
        var ex = Assert.Throws<CsvFormatException>(() => CsvCodec.Parse("a,b\n\"oops,c\n"));
        Assert.Equal(2, ex.Line);
    }
}

public class CardCsvTests
{
    [Fact]
    public void Reads_single_course_rows_in_any_column_order()
    {
        var text = "English,korean,note\nI go.,나는 간다.,\nShe runs.,그녀는 달린다.,메모\n";
        var result = CardCsv.Read(text, requireCourse: false);
        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Rows.Count);
        Assert.Equal(new CardRow(2, null, null, "나는 간다.", "I go.", null), result.Rows[0]);
        Assert.Equal("메모", result.Rows[1].Note);
    }

    [Fact]
    public void Reads_course_and_day()
    {
        var text = "course,day,korean,english,note\nA,2,둘,two,\nB,,하나,one,n\n";
        var result = CardCsv.Read(text, requireCourse: true);
        Assert.Empty(result.Errors);
        Assert.Equal(new CardRow(2, "A", 2, "둘", "two", null), result.Rows[0]);
        Assert.Equal(new CardRow(3, "B", null, "하나", "one", "n"), result.Rows[1]);
    }

    [Fact]
    public void Reads_legacy_section_header_as_course()
    {
        var result = CardCsv.Read("section,day,korean,english\nA,1,가,a\n", requireCourse: true);
        Assert.Empty(result.Errors);
        Assert.Equal("A", result.Rows.Single().Course);

        // 둘 다 있으면 course가 이긴다
        var both = CardCsv.Read("section,course,korean,english\nOld,New,가,a\n", requireCourse: true);
        Assert.Equal("New", both.Rows.Single().Course);
    }

    [Fact]
    public void Missing_required_header_is_an_error()
    {
        var result = CardCsv.Read("korean,note\n가,\n", requireCourse: false);
        Assert.Contains(result.Errors, e => e.Line == 1 && e.Message.Contains("english"));
    }

    [Fact]
    public void Course_header_required_for_multi_import()
    {
        var result = CardCsv.Read("korean,english\n가,a\n", requireCourse: true);
        Assert.Contains(result.Errors, e => e.Line == 1 && e.Message.Contains("course"));
    }

    [Fact]
    public void Row_errors_carry_line_numbers()
    {
        var text = "course,day,korean,english\nA,x,가,a\nA,1,,b\n,1,다,c\n";
        var result = CardCsv.Read(text, requireCourse: true);
        Assert.Equal([2, 3, 4], result.Errors.Select(e => e.Line));
        Assert.Empty(result.Rows);
    }

    [Fact]
    public void Write_and_read_round_trip_with_course_column()
    {
        var rows = new[]
        {
            new CardRow(0, "기본동사", 1, "나는 간다, 학교에.", "I go to school.", "go"),
            new CardRow(0, "기본동사", 2, "\"따옴표\"", "quote", null),
        };
        var text = CardCsv.Write(rows, includeCourse: true);
        Assert.StartsWith("﻿course,day,korean,english,note\r\n", text);
        var back = CardCsv.Read(text, requireCourse: true);
        Assert.Empty(back.Errors);
        Assert.Equal(rows.Select(r => r with { Line = 0 }), back.Rows.Select(r => r with { Line = 0 }));
    }

    [Fact]
    public void Write_without_course_column()
    {
        var text = CardCsv.Write([new CardRow(0, "ignored", 1, "가", "a", null)], includeCourse: false);
        Assert.Equal("﻿day,korean,english,note\r\n1,가,a,\r\n", text);
    }
}
