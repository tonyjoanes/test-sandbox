#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Automated test results published by pipelines: test pass rate per pipeline, the tests that
// fail most often, and "flaky" tests that both failed and passed in the same pipeline.
using AdoInsights;

var cli = new Cli(args, """
    test-health — automated test pass rates, most-failing tests and flaky candidates.

    Usage: dotnet run scripts/pipelines/test-health.cs -- [options]

      --days N          look-back window (default 14; the API is queried a week at a time)
      --pipeline TEXT   only test runs whose name contains TEXT
      --max-runs N      read failed results of at most N runs (default 200)
    """);

return await Script.RunAsync(cli, async ado =>
{
    var since = cli.Since(14);
    var nameFilter = cli.Str("pipeline");

    // The test runs query accepts at most a 7-day range, so walk the window in weeks.
    var runs = new List<TestRun>();
    for (var from = since; from < DateTimeOffset.UtcNow; from = from.AddDays(7))
    {
        var to = from.AddDays(7) < DateTimeOffset.UtcNow ? from.AddDays(7) : DateTimeOffset.UtcNow;
        var url = ado.Proj("_apis/test/runs")
            + $"?minLastUpdatedDate={Uri.EscapeDataString(from.ToString("O"))}"
            + $"&maxLastUpdatedDate={Uri.EscapeDataString(to.ToString("O"))}"
            + "&isAutomated=true&state=Completed&$top=1000";
        await foreach (var r in ado.GetAllAsync(url))
        {
            var name = r.Str("name") ?? "";
            if (nameFilter is not null && !name.Contains(nameFilter, StringComparison.OrdinalIgnoreCase)) continue;

            var total = r.Int("totalTests") ?? 0;
            var passed = r.Int("passedTests") ?? 0;
            var notApplicable = r.Int("notApplicableTests") ?? 0;
            runs.Add(new TestRun(r.Int("id") ?? 0, name, r.Date("completedDate"), total, passed,
                Math.Max(0, r.Int("unanalyzedTests") ?? total - passed - notApplicable)));
        }
    }

    runs = runs.DistinctBy(r => r.Id).ToList();
    Script.Progress($"{runs.Count} automated test runs");

    var perPipeline = new Report("Test pass rate by run name", "Run name", "Runs", "Runs with failures", "Tests (avg)", "Test pass %", "Last run")
    {
        Note = "Run name is usually the pipeline or job that published the results.",
    };
    foreach (var g in runs.GroupBy(r => r.Name).OrderBy(g => Stats.Pct(g.Sum(r => r.Passed), g.Sum(r => r.Total))))
    {
        perPipeline.Add(g.Key, g.Count(), g.Count(r => r.Failed > 0), g.Average(r => (double)r.Total),
            Stats.Pct(g.Sum(r => r.Passed), g.Sum(r => r.Total)), g.Max(r => r.Completed));
    }

    perPipeline.Print(cli);

    // Results of every run that had failures; and, for flaky detection, which tests passed elsewhere.
    var failedRuns = runs.Where(r => r.Failed > 0).OrderByDescending(r => r.Completed).Take(cli.Int("max-runs", 200)).ToList();
    Script.Progress($"reading failed results of {failedRuns.Count} runs");
    var failures = new List<(string RunName, string Test, string Message, DateTimeOffset? When)>();
    await AdoClient.ForEachAsync(failedRuns, async run =>
    {
        var page = await ado.GetAsync(ado.Proj($"_apis/test/Runs/{run.Id}/results?outcomes=Failed&$top=1000"));
        var list = page.Arr("value")
            .Select(t => (run.Name, t.Str("automatedTestName") ?? t.Str("testCaseTitle") ?? "?",
                (t.Str("errorMessage") ?? "").Split('\n')[0], run.Completed))
            .ToList();
        lock (failures) failures.AddRange(list);
    });

    var runsPerName = runs.GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.Count());
    var tests = new Report("Most failing tests", "Test", "Run name", "Failed in runs", "Of runs", "Fail %", "Flaky?", "Last failed", "Last error")
    {
        Note = "Flaky? = failed in some runs of this run name but not all — a candidate for quarantine or a fix.",
    };
    foreach (var g in failures.GroupBy(f => (f.Test, f.RunName)).OrderByDescending(g => g.Count()))
    {
        var of = runsPerName.GetValueOrDefault(g.Key.RunName);
        tests.Add(g.Key.Test, g.Key.RunName, g.Count(), of, Stats.Pct(g.Count(), of),
            g.Count() < of, g.Max(f => f.When), g.OrderByDescending(f => f.When).First().Message);
    }

    tests.Print(cli);
});

record TestRun(int Id, string Name, DateTimeOffset? Completed, int Total, int Passed, int Failed);
