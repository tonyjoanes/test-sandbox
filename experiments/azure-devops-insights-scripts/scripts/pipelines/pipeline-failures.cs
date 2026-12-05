#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Why do pipelines fail? Reads the timeline of every failed run and groups the failing
// steps and error messages, so platform-wide causes (agent disk, feed auth, a shared
// template step) stand out from one team's broken test.
using System.Text.Json;
using System.Text.RegularExpressions;
using AdoInsights;

var cli = new Cli(args, $"""
    pipeline-failures — failing stages/tasks and the most common error messages.

    Usage: dotnet run scripts/pipelines/pipeline-failures.cs -- [options]

    {Builds.FilterOptions}
      --max-runs N      inspect at most N failed runs, newest first (default 300)
      --include-partial also inspect partiallySucceeded runs
    """);

return await Script.RunAsync(cli, async ado =>
{
    var wanted = cli.Flag("include-partial") ? new[] { "failed", "partiallySucceeded" } : ["failed"];
    var failedRuns = (await Builds.CompletedAsync(ado, cli))
        .Where(b => wanted.Contains(b.Str("result")))
        .Take(cli.Int("max-runs", 300))
        .ToList();
    Script.Progress($"reading timelines of {failedRuns.Count} failed runs");

    var failures = new List<Failure>();
    await AdoClient.ForEachAsync(failedRuns, async run =>
    {
        JsonElement timeline;
        try
        {
            timeline = await ado.GetAsync(ado.Proj($"_apis/build/builds/{run.Int("id")}/timeline"));
        }
        catch (AdoException)
        {
            return; // Retained/deleted runs can lose their timeline; skip rather than abort.
        }

        var records = timeline.Arr("records").ToDictionary(r => r.Str("id") ?? "", r => r);
        string? Ancestor(JsonElement r, string type)
        {
            for (var cur = r; ;)
            {
                if (cur.Str("type") == type) return cur.Str("name");
                if (cur.Str("parentId") is not { } parent || !records.TryGetValue(parent, out cur)) return null;
            }
        }

        var failedTasks = records.Values.Where(r => r.Str("type") == "Task" && r.Str("result") == "failed").ToList();
        var lines = new List<Failure>();
        foreach (var task in failedTasks)
        {
            var errors = task.Arr("issues").Where(i => i.Str("type") == "error").Select(i => i.Str("message") ?? "").ToList();
            lines.Add(new Failure(Builds.PipelineName(run), run.Int("id") ?? 0, run.Date("finishTime"),
                Ancestor(task, "Stage") ?? "", Ancestor(task, "Job") ?? "", task.Str("name") ?? "",
                errors.FirstOrDefault() ?? "", Builds.WebUrl(run)));
        }

        // A run can fail with no failed task: a stage/job error such as "no agent found",
        // a timeout, a cancelled dependency, a template or permission failure.
        if (lines.Count == 0)
        {
            var issue = records.Values.SelectMany(r => r.Arr("issues")).FirstOrDefault(i => i.Str("type") == "error");
            var where = records.Values.FirstOrDefault(r => r.Str("result") == "failed" && r.Str("type") is "Job" or "Stage" or "Phase");
            lines.Add(new Failure(Builds.PipelineName(run), run.Int("id") ?? 0, run.Date("finishTime"),
                where.ValueKind == JsonValueKind.Undefined ? "" : Ancestor(where, "Stage") ?? "",
                where.ValueKind == JsonValueKind.Undefined ? "" : where.Str("name") ?? "",
                "(no failed task)",
                issue.ValueKind == JsonValueKind.Undefined ? "" : issue.Str("message") ?? "", Builds.WebUrl(run)));
        }

        lock (failures) failures.AddRange(lines);
    });

    var byTask = new Report("Failing steps", "Task", "Failures", "Pipelines", "Example pipeline")
    {
        Note = "A task failing across many pipelines usually means a shared template, tool, feed or agent problem.",
    };
    foreach (var g in failures.GroupBy(f => f.Task).OrderByDescending(g => g.Count()))
    {
        byTask.Add(g.Key, g.Count(), g.Select(f => f.Pipeline).Distinct().Count(), g.First().Pipeline);
    }

    byTask.Print(cli);

    var bySignature = new Report("Top error signatures", "Error (normalised)", "Failures", "Pipelines", "Last seen")
    {
        Note = "Numbers, GUIDs, paths and URLs are masked so the same error from different runs groups together.",
    };
    foreach (var g in failures.Where(f => f.Error.Length > 0).GroupBy(f => Signature(f.Error)).OrderByDescending(g => g.Count()))
    {
        bySignature.Add(g.Key, g.Count(), g.Select(f => f.Pipeline).Distinct().Count(), g.Max(f => f.FinishedAt));
    }

    bySignature.Print(cli);

    var byPipeline = new Report("Failures by pipeline and stage", "Pipeline", "Stage", "Failures", "Most common task");
    foreach (var g in failures.GroupBy(f => (f.Pipeline, f.Stage)).OrderByDescending(g => g.Count()))
    {
        byPipeline.Add(g.Key.Pipeline, g.Key.Stage, g.Count(),
            g.GroupBy(f => f.Task).OrderByDescending(t => t.Count()).First().Key);
    }

    byPipeline.Print(cli);

    var detail = new Report("Failure detail", "Finished", "Pipeline", "Run", "Stage", "Job", "Task", "Error", "Url");
    foreach (var f in failures.OrderByDescending(f => f.FinishedAt))
    {
        detail.Add(f.FinishedAt, f.Pipeline, f.RunId, f.Stage, f.Job, f.Task, f.Error, f.Url);
    }

    detail.Print(cli);
});

static string Signature(string message)
{
    var s = message.Split('\n')[0];
    s = Regex.Replace(s, @"https?://\S+", "<url>");
    s = Regex.Replace(s, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", "<guid>");
    s = Regex.Replace(s, @"([A-Za-z]:)?[\\/][^\s'""]+", "<path>");
    s = Regex.Replace(s, @"\b[0-9a-f]{12,}\b", "<hash>");
    s = Regex.Replace(s, @"\d+", "#");
    return s.Length > 200 ? s[..200] : s.Trim();
}

record Failure(string Pipeline, int RunId, DateTimeOffset? FinishedAt, string Stage, string Job, string Task, string Error, string? Url);
