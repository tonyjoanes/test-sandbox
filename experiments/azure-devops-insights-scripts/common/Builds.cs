using System.Text.Json;

namespace AdoInsights;

public static class Builds
{
    public const string FilterOptions = """
          --days N          look-back window on finish time (default 30)
          --branch REF      only runs of this branch, e.g. refs/heads/main
          --reason R        only runs with this trigger reason: individualCI, batchedCI,
                            pullRequest, schedule, manual, resourceTrigger ...
          --pipeline TEXT   only pipelines whose name contains TEXT
          --folder PATH     only pipelines under this folder, e.g. \Platform
        """;

    /// <summary>Completed runs that finished inside the <c>--days</c> window, after the common filters.</summary>
    public static async Task<List<JsonElement>> CompletedAsync(AdoClient ado, Cli cli, int defaultDays = 30)
    {
        var url = ado.Proj("_apis/build/builds")
            + $"?minTime={Uri.EscapeDataString(cli.Since(defaultDays).ToString("O"))}"
            + "&statusFilter=completed&queryOrder=finishTimeDescending&$top=5000";
        if (cli.Str("branch") is { } branch) url += $"&branchName={Uri.EscapeDataString(branch)}";
        if (cli.Str("reason") is { } reason) url += $"&reasonFilter={Uri.EscapeDataString(reason)}";

        var name = cli.Str("pipeline");
        var folder = cli.Str("folder");
        var builds = new List<JsonElement>();
        await foreach (var b in ado.GetAllAsync(url))
        {
            if (name is not null && !(b.Str("definition", "name") ?? "").Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (folder is not null && !(b.Str("definition", "path") ?? "").StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
            builds.Add(b);
        }

        Script.Progress($"{builds.Count} completed runs since {cli.Since(defaultDays):yyyy-MM-dd}");
        return builds;
    }

    /// <summary>"folder\name" — pipeline names are only unique within a folder.</summary>
    public static string PipelineName(JsonElement build)
    {
        var path = (build.Str("definition", "path") ?? "\\").Trim('\\');
        var name = build.Str("definition", "name") ?? "?";
        return path.Length == 0 ? name : $"{path}\\{name}";
    }

    public static double DurationMinutes(JsonElement build) =>
        build.Date("startTime") is { } s && build.Date("finishTime") is { } f ? (f - s).TotalMinutes : double.NaN;

    public static string? WebUrl(JsonElement build) => build.Str("_links", "web", "href");
}
