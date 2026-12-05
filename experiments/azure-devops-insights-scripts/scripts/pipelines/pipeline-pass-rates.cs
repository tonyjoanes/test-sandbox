#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Pass rate and duration per pipeline over a window: which pipelines are unreliable or slow.
using AdoInsights;

var cli = new Cli(args, $"""
    pipeline-pass-rates — success rate, run count and duration per pipeline.

    Usage: dotnet run scripts/pipelines/pipeline-pass-rates.cs -- [options]

    {Builds.FilterOptions}
      --min-runs N      hide pipelines with fewer runs (default 3)
    """);

return await Script.RunAsync(cli, async ado =>
{
    var builds = await Builds.CompletedAsync(ado, cli);
    var minRuns = cli.Int("min-runs", 3);

    var perPipeline = builds
        .GroupBy(Builds.PipelineName)
        .Select(g =>
        {
            var results = g.Select(b => b.Str("result")).ToList();
            int Count(string r) => results.Count(x => x == r);
            var succeeded = Count("succeeded");
            var partial = Count("partiallySucceeded");
            var failed = Count("failed");
            var canceled = Count("canceled");
            var durations = g.Where(b => b.Str("result") != "canceled").Select(Builds.DurationMinutes).ToList();
            var latest = g.MaxBy(b => b.Date("finishTime"));
            return new
            {
                Name = g.Key,
                Runs = g.Count(),
                succeeded,
                partial,
                failed,
                canceled,
                // Cancelled runs are excluded: they say more about people than about the pipeline.
                PassRate = Stats.Pct(succeeded, g.Count() - canceled),
                Median = Stats.Median(durations),
                Hours = durations.Where(d => !double.IsNaN(d)).Sum() / 60,
                P90 = Stats.P90(durations),
                Last = latest.Str("result"),
                LastAt = latest.Date("finishTime"),
            };
        })
        .Where(p => p.Runs >= minRuns)
        .ToList();

    var table = new Report("Pipeline pass rates",
        "Pipeline", "Runs", "Pass %", "Succeeded", "Partial", "Failed", "Canceled",
        "Median min", "P90 min", "Last result", "Last finished")
    {
        Note = "Worst first. Pass % = succeeded / (runs - canceled); partially succeeded counts as not passed.",
    };
    foreach (var p in perPipeline.OrderBy(p => p.PassRate).ThenByDescending(p => p.Runs))
    {
        table.Add(p.Name, p.Runs, p.PassRate, p.succeeded, p.partial, p.failed, p.canceled,
            p.Median, p.P90, p.Last, p.LastAt);
    }

    table.Print(cli);

    var slowest = new Report("Most agent time", "Pipeline", "Runs", "Agent hours", "Median min", "P90 min")
    {
        Note = "Total run time in the window. The top of this list is where caching, splitting or trimming triggers pays off.",
    };
    foreach (var p in perPipeline.OrderByDescending(p => p.Hours))
    {
        slowest.Add(p.Name, p.Runs, p.Hours, p.Median, p.P90);
    }

    slowest.Print(cli);

    var total = builds.Count;
    var overall = new Report("Overall", "Runs", "Pipelines", "Pass %", "Failed", "Canceled", "Median min")
    {
        Note = "Whole project, all pipelines (no --min-runs filter).",
    };
    overall.Add(total, builds.Select(Builds.PipelineName).Distinct().Count(),
        Stats.Pct(builds.Count(b => b.Str("result") == "succeeded"), builds.Count(b => b.Str("result") != "canceled")),
        builds.Count(b => b.Str("result") == "failed"), builds.Count(b => b.Str("result") == "canceled"),
        Stats.Median(builds.Select(Builds.DurationMinutes)));
    overall.Print(cli);
});
