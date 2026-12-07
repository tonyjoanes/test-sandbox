#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Every pipeline definition with YAML vs classic, enabled state and last run:
// the list for a classic-to-YAML migration or a clean-up of dead pipelines.
using AdoInsights;

var cli = new Cli(args, """
    pipeline-inventory — all build pipelines: YAML or classic, enabled, last run, stale.

    Usage: dotnet run scripts/pipelines/pipeline-inventory.cs -- [options]

      --stale-days N    a pipeline with no run for N days is stale (default 90)
      --folder PATH     only pipelines under this folder
    """);

return await Script.RunAsync(cli, async ado =>
{
    var staleDays = cli.Int("stale-days", 90);
    var folder = cli.Str("folder");
    var now = DateTimeOffset.UtcNow;

    // processType 2 = YAML; the list endpoint does not say which kind a definition is otherwise.
    var yamlIds = new HashSet<int>();
    await foreach (var d in ado.GetAllAsync(ado.Proj("_apis/build/definitions?processType=2&$top=1000")))
    {
        if (d.Int("id") is { } id) yamlIds.Add(id);
    }

    var rows = new List<(string Path, string Name, bool Yaml, string Status, DateTimeOffset? LastRun, string? LastResult, DateTimeOffset? Created, string? Author)>();
    await foreach (var d in ado.GetAllAsync(ado.Proj("_apis/build/definitions?includeLatestBuilds=true&queryOrder=definitionNameAscending&$top=1000")))
    {
        var path = d.Str("path") ?? "\\";
        if (folder is not null && !path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;

        var latest = d.Get("latestBuild");
        rows.Add((path, d.Str("name") ?? "", yamlIds.Contains(d.Int("id") ?? -1), d.Str("queueStatus") ?? "enabled",
            latest?.Date("finishTime") ?? latest?.Date("queueTime"), latest?.Str("result") ?? latest?.Str("status"),
            d.Date("createdDate"), d.Str("authoredBy", "displayName")));
    }

    bool IsStale(DateTimeOffset? lastRun) => lastRun is null || (now - lastRun.Value).TotalDays > staleDays;

    var summary = new Report("Pipeline summary", "Kind", "Pipelines", "Disabled/paused", $"No run in {staleDays}d", "Never run");
    foreach (var g in rows.GroupBy(r => r.Yaml ? "YAML" : "Classic").OrderBy(g => g.Key))
    {
        summary.Add(g.Key, g.Count(), g.Count(r => r.Status != "enabled"), g.Count(r => IsStale(r.LastRun)), g.Count(r => r.LastRun is null));
    }

    summary.Print(cli);

    var byFolder = new Report("By folder", "Folder", "Pipelines", "Classic", "Stale")
    {
        Note = "Folders usually map to teams: who owns the classic and stale pipelines.",
    };
    foreach (var g in rows.GroupBy(r => r.Path).OrderByDescending(g => g.Count(r => !r.Yaml) + g.Count(r => IsStale(r.LastRun))))
    {
        byFolder.Add(g.Key, g.Count(), g.Count(r => !r.Yaml), g.Count(r => IsStale(r.LastRun)));
    }

    byFolder.Print(cli);

    var all = new Report("Pipelines", "Folder", "Pipeline", "Kind", "Status", "Last run", "Days since", "Last result", "Stale", "Created", "Author")
    {
        Note = "Stalest first. Candidates for deletion: stale + disabled. Candidates for migration: Classic.",
    };
    foreach (var r in rows.OrderBy(r => r.LastRun ?? DateTimeOffset.MinValue))
    {
        all.Add(r.Path, r.Name, r.Yaml ? "YAML" : "Classic", r.Status, r.LastRun,
            r.LastRun is { } l ? Math.Floor((now - l).TotalDays) : double.NaN,
            r.LastResult, IsStale(r.LastRun), r.Created, r.Author);
    }

    all.Print(cli);
});
