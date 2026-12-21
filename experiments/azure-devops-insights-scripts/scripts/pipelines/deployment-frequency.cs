#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// DORA-style delivery metrics from YAML pipeline Environments: deployment frequency,
// change failure rate and time to restore, per environment and per pipeline.
using AdoInsights;

var cli = new Cli(args, """
    deployment-frequency — DORA-style metrics from pipeline Environments' deployment history.

    Usage: dotnet run scripts/pipelines/deployment-frequency.cs -- [options]

      --days N          look-back window (default 90)
      --environment X   only environments whose name contains X (e.g. prod)

    Only YAML deployment jobs that target an Environment are recorded by Azure DevOps.
    Lead time for changes needs commit timestamps and is not computed here.
    """);

return await Script.RunAsync(cli, async ado =>
{
    var since = cli.Since(90);
    var weeks = Math.Max(1, (DateTimeOffset.UtcNow - since).TotalDays / 7);
    var envFilter = cli.Str("environment");

    var environments = (await AdoClient.ToListAsync(ado.GetAllAsync(ado.Proj("_apis/distributedtask/environments?$top=500"))))
        .Where(e => envFilter is null || (e.Str("name") ?? "").Contains(envFilter, StringComparison.OrdinalIgnoreCase))
        .ToList();
    Script.Progress($"{environments.Count} environments");

    var deployments = new List<Deployment>();
    await AdoClient.ForEachAsync(environments, async env =>
    {
        var list = new List<Deployment>();
        // Records come newest first: stop paging once we are clearly past the window.
        var olderInARow = 0;
        await foreach (var r in ado.GetAllAsync(ado.Proj($"_apis/distributedtask/environments/{env.Int("id")}/environmentdeploymentrecords?top=500")))
        {
            var finished = r.Date("finishTime") ?? r.Date("queueTime");
            if (finished is null) continue;
            if (finished < since)
            {
                if (++olderInARow >= 50) break;
                continue;
            }

            olderInARow = 0;
            list.Add(new Deployment(env.Str("name") ?? "", r.Str("definition", "name") ?? "", r.Str("stageName") ?? "",
                r.Str("result") ?? "inProgress", finished.Value,
                r.Date("startTime") is { } s ? (finished.Value - s).TotalMinutes : double.NaN));
        }

        lock (deployments) deployments.AddRange(list);
    });

    var completed = deployments.Where(d => d.Result is "succeeded" or "failed" or "partiallySucceeded").ToList();

    Report Metrics(string title, Func<Deployment, string> key, string keyName, string? note = null)
    {
        var report = new Report(title, keyName, "Deploys", "Per week", "Failed", "Change fail %", "Median restore h", "Median deploy min", "Last deploy")
        {
            Note = note,
        };
        foreach (var g in completed.GroupBy(key).OrderByDescending(g => g.Count()))
        {
            var failed = g.Count(d => d.Result != "succeeded");
            report.Add(g.Key, g.Count(), g.Count() / weeks, failed, Stats.Pct(failed, g.Count()),
                Stats.Median(RestoreHours(g)), Stats.Median(g.Select(d => d.Minutes)), g.Max(d => d.Finished));
        }

        return report;
    }

    Metrics("By environment", d => d.Environment, "Environment",
        "Change fail % = failed or partially succeeded / all. Restore = failed deploy to the next successful one of the same pipeline.").Print(cli);
    Metrics("By pipeline and environment", d => $"{d.Pipeline} -> {d.Environment}", "Pipeline -> environment").Print(cli);

    var weekly = new Report("Weekly deployments", "Week of", "Deploys", "Failed", "Pipelines deploying");
    foreach (var g in completed.GroupBy(d => Stats.WeekStart(d.Finished)).OrderBy(g => g.Key))
    {
        weekly.Add(g.Key, g.Count(), g.Count(d => d.Result != "succeeded"), g.Select(d => d.Pipeline).Distinct().Count());
    }

    weekly.Print(cli);
});

// For each pipeline+environment: hours from a failed deploy to the next succeeded one.
static IEnumerable<double> RestoreHours(IEnumerable<Deployment> deployments)
{
    foreach (var stream in deployments.GroupBy(d => (d.Pipeline, d.Environment)))
    {
        DateTimeOffset? brokenSince = null;
        foreach (var d in stream.OrderBy(d => d.Finished))
        {
            if (d.Result == "succeeded" && brokenSince is { } b)
            {
                yield return (d.Finished - b).TotalHours;
                brokenSince = null;
            }
            else if (d.Result != "succeeded")
            {
                brokenSince ??= d.Finished;
            }
        }
    }
}

record Deployment(string Environment, string Pipeline, string Stage, string Result, DateTimeOffset Finished, double Minutes);
