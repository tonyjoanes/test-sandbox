using System.Globalization;
using System.Text;

namespace AdoInsights;

/// <summary>
/// A table: printed to the console (first <c>--top</c> rows) and, with <c>--out DIR</c>,
/// written in full to <c>DIR/&lt;name&gt;.csv</c> for Excel / Power BI.
/// </summary>
public sealed class Report(string title, params string[] columns)
{
    private readonly List<object?[]> _rows = [];

    public string Title { get; } = title;

    /// <summary>One line printed under the title: how to read the table, caveats.</summary>
    public string? Note { get; init; }

    public int Count => _rows.Count;

    public Report Add(params object?[] values)
    {
        if (values.Length != columns.Length)
        {
            throw new ArgumentException($"'{Title}' has {columns.Length} columns but a row had {values.Length}.");
        }

        _rows.Add(values);
        return this;
    }

    public void Print(Cli cli)
    {
        var top = cli.Int("top", 25);
        var shown = top > 0 ? _rows.Take(top).ToList() : _rows;

        Console.WriteLine();
        Console.WriteLine($"== {Title} ==");
        if (Note is not null) Console.WriteLine(Note);

        if (_rows.Count == 0)
        {
            Console.WriteLine("(no data)");
        }
        else
        {
            var cells = shown.Select(r => r.Select(Display).ToArray()).ToList();
            var widths = columns.Select((c, i) => Math.Min(60, Math.Max(c.Length, cells.Max(r => r[i].Length)))).ToArray();
            var numeric = columns.Select((_, i) => shown.All(r => r[i] is null or int or long or double)).ToArray();

            Console.WriteLine(Line(columns, widths, numeric));
            Console.WriteLine(string.Join("  ", widths.Select(w => new string('-', w))));
            foreach (var row in cells) Console.WriteLine(Line(row, widths, numeric));

            if (shown.Count < _rows.Count)
            {
                Console.WriteLine($"... {_rows.Count - shown.Count} more rows (use --top 0 or --out DIR to see all)");
            }
        }

        var outDir = cli.Str("out");
        if (outDir is not null)
        {
            Directory.CreateDirectory(outDir);
            var path = Path.Combine(outDir, Slug(Title) + ".csv");
            File.WriteAllText(path, ToCsv(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Console.WriteLine($"-> {path}");
        }
    }

    public string ToCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', columns.Select(Csv)));
        foreach (var row in _rows) sb.AppendLine(string.Join(',', row.Select(v => Csv(Raw(v)))));
        return sb.ToString();
    }

    private static string Line(string[] cells, int[] widths, bool[] rightAlign) =>
        string.Join("  ", cells.Select((c, i) =>
        {
            var cell = c.Length > widths[i] ? c[..(widths[i] - 1)] + "…" : c;
            return rightAlign[i] ? cell.PadLeft(widths[i]) : cell.PadRight(widths[i]);
        })).TrimEnd();

    private static string Display(object? v) => v switch
    {
        null => "",
        double d when double.IsNaN(d) => "-",
        double d => d.ToString(Math.Abs(d) >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture),
        DateTimeOffset dt => dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool b => b ? "yes" : "no",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    private static string Raw(object? v) => v switch
    {
        double d when double.IsNaN(d) => "",
        double d => d.ToString("0.##", CultureInfo.InvariantCulture),
        DateTimeOffset dt => dt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        _ => Display(v),
    };

    private static string Csv(string s) =>
        s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;

    private static string Slug(string s) =>
        System.Text.RegularExpressions.Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
}
