using System.Text;

namespace Contabot.Application.Import;

/// <summary>Lector CSV (RFC 4180): comillas, comillas dobles escapadas, saltos de línea dentro de campos y delimitador automático.</summary>
public static class Csv
{
    /// <summary>Filas de campos. Detecta «,», «;» o tabulador por la primera línea y descarta las filas vacías.</summary>
    public static List<string[]> Parse(string text)
    {
        text = text.TrimStart('﻿'); // BOM de Excel
        var delimiter = DetectDelimiter(text);

        var rows = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        void EndField() { fields.Add(field.ToString()); field.Clear(); }
        void EndRow()
        {
            EndField();
            if (fields.Count > 1 || fields[0].Trim().Length > 0) rows.Add([.. fields]);
            fields.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"' && field.Length == 0) quoted = true;
            else if (c == delimiter) EndField();
            else if (c == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') i++; EndRow(); }
            else if (c == '\n') EndRow();
            else field.Append(c);
        }
        if (field.Length > 0 || fields.Count > 0) EndRow();
        return rows;
    }

    private static char DetectDelimiter(string text)
    {
        var end = text.IndexOfAny(['\r', '\n']);
        var first = end < 0 ? text : text[..end];
        var best = (Char: ',', Count: -1);
        foreach (var candidate in new[] { ',', ';', '\t' })
        {
            var count = CountOutsideQuotes(first, candidate);
            if (count > best.Count) best = (candidate, count);
        }
        return best.Char;
    }

    private static int CountOutsideQuotes(string line, char c)
    {
        var count = 0;
        var quoted = false;
        foreach (var ch in line)
        {
            if (ch == '"') quoted = !quoted;
            else if (ch == c && !quoted) count++;
        }
        return count;
    }
}
