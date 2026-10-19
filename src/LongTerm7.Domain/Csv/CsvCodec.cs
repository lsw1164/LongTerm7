using System.Text;

namespace LongTerm7.Domain.Csv;

/// <summary>CSV 한 행. Line은 행이 시작하는 물리적 줄 번호(1부터)다.</summary>
public sealed record CsvRow(int Line, string[] Fields);

public sealed class CsvFormatException(int line, string message) : FormatException(message)
{
    public int Line { get; } = line;
}

/// <summary>RFC 4180 CSV. 따옴표 안의 쉼표, 줄바꿈, "" 이스케이프를 다룬다. BOM과 빈 줄은 건너뛴다.</summary>
public static class CsvCodec
{
    public static IReadOnlyList<CsvRow> Parse(string text)
    {
        var rows = new List<CsvRow>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var line = 1;
        var rowLine = 1;
        var quoteLine = 0;
        var inQuotes = false;
        var rowHasContent = false;
        var i = text.StartsWith('﻿') ? 1 : 0;

        void EndRow()
        {
            if (rowHasContent)
            {
                fields.Add(field.ToString());
                rows.Add(new CsvRow(rowLine, [.. fields]));
            }
            fields.Clear();
            field.Clear();
            rowHasContent = false;
        }

        while (i < text.Length)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (inQuotes)
            {
                if (c == '"' && next == '"') { field.Append('"'); i += 2; continue; }
                if (c == '"') { inQuotes = false; i++; continue; }
                if (c == '\r' && next == '\n') { i++; continue; }
                if (c is '\r' or '\n') { field.Append('\n'); line++; i++; continue; }
                field.Append(c);
                i++;
                continue;
            }

            switch (c)
            {
                case '"' when field.Length == 0:
                    if (!rowHasContent) rowLine = line;
                    inQuotes = true;
                    quoteLine = line;
                    rowHasContent = true;
                    break;
                case ',':
                    if (!rowHasContent) rowLine = line;
                    fields.Add(field.ToString());
                    field.Clear();
                    rowHasContent = true;
                    break;
                case '\r' or '\n':
                    if (c == '\r' && next == '\n') i++;
                    EndRow();
                    line++;
                    break;
                default:
                    if (!rowHasContent) rowLine = line;
                    field.Append(c);
                    rowHasContent = true;
                    break;
            }
            i++;
        }

        if (inQuotes) throw new CsvFormatException(quoteLine, "따옴표가 닫히지 않았습니다.");
        EndRow();
        return rows;
    }

    public static string Write(IEnumerable<IReadOnlyList<string>> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Count; i++)
            {
                if (i > 0) sb.Append(',');
                AppendField(sb, row[i]);
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    private static void AppendField(StringBuilder sb, string value)
    {
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            sb.Append(value);
            return;
        }
        sb.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
    }
}
