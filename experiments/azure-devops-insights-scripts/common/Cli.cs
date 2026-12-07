namespace AdoInsights;

/// <summary>
/// Minimal argument parser: <c>--name value</c>, <c>--name=value</c> and bare <c>--flag</c>.
/// Every script gets the common options for free (see <see cref="CommonHelp"/>).
/// </summary>
public sealed class Cli
{
    public const string CommonHelp = """

        Common options:
          --org URL|NAME    organisation (default: $ADO_ORG_URL or $ADO_ORG)
          --project NAME    project      (default: $ADO_PROJECT)
          --top N           rows to print per table, 0 = all (default 25)
          --out DIR         also write every table as CSV into DIR
          --help            show this help

        Authentication: set ADO_PAT to a personal access token (read-only scopes are enough).
        """;

    private readonly Dictionary<string, string> _options = new(StringComparer.OrdinalIgnoreCase);

    public Cli(string[] args, string usage)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                Fail($"Unexpected argument '{arg}'. Options look like --name value.");
            }

            var name = arg[2..];
            var eq = name.IndexOf('=');
            if (eq >= 0)
            {
                _options[name[..eq]] = name[(eq + 1)..];
            }
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                _options[name] = args[++i];
            }
            else
            {
                _options[name] = "true";
            }
        }

        if (Flag("help") || Flag("h"))
        {
            Console.WriteLine(usage.TrimEnd());
            Console.WriteLine(CommonHelp);
            Environment.Exit(0);
        }
    }

    public bool Has(string name) => _options.ContainsKey(name);

    public string? Str(string name, string? fallback = null) =>
        _options.TryGetValue(name, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

    public int Int(string name, int fallback)
    {
        var v = Str(name);
        if (v is null) return fallback;
        return int.TryParse(v, out var n) ? n : Fail<int>($"--{name} expects a whole number, got '{v}'.");
    }

    public bool Flag(string name) =>
        _options.TryGetValue(name, out var v) && !v.Equals("false", StringComparison.OrdinalIgnoreCase);

    /// <summary>Comma-separated list option; empty when not given.</summary>
    public string[] List(string name, params string[] fallback)
    {
        var v = Str(name);
        return v is null
            ? fallback
            : v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>UTC start of a look-back window of <c>--days</c> days.</summary>
    public DateTimeOffset Since(int defaultDays) => DateTimeOffset.UtcNow.AddDays(-Int("days", defaultDays));

    public static void Fail(string message) => Fail<int>(message);

    public static T Fail<T>(string message)
    {
        Console.Error.WriteLine($"error: {message}");
        Environment.Exit(2);
        return default!;
    }
}
