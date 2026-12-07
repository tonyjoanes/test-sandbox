#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// How long jobs wait for an agent, per pool and per hour of day: the capacity-planning
// numbers behind "the pipelines are slow". Uses the pool job-request history (the data
// behind a pool's "Jobs" tab), which covers every job, YAML or classic, in every project.
using AdoInsights;

var cli = new Cli(args, """
    agent-wait-times — queue wait (queued → agent assigned) and run time per agent pool.

    Usage: dotnet run scripts/agents/agent-wait-times.cs -- [options]

      --days N          look-back window (default 7)
      --pool TEXT       only pools whose name contains TEXT (includes Microsoft-hosted pools)
      --requests N      job requests to read per pool, newest first (default 5000)

    Needs a PAT with "Agent Pools (Read)". Times of day are UTC.
    """);

return await Script.RunAsync(cli, async ado =>
{
    var since = cli.Since(7);
    var poolFilter = cli.Str("pool");
    var perPool = cli.Int("requests", 5000);

    var pools = (await ado.GetAsync(ado.Org("_apis/distributedtask/pools"))).Arr("value")
        .Where(p => poolFilter is null || (p.Str("name") ?? "").Contains(poolFilter, StringComparison.OrdinalIgnoreCase))
        .ToList();

    var jobs = new List<Job>();
    await AdoClient.ForEachAsync(pools, async pool =>
    {
        var page = await ado.GetAsync(ado.Org($"_apis/distributedtask/pools/{pool.Int("id")}/jobrequests?$top={perPool}"));
        var list = page.Arr("value")
            .Where(r => r.Date("queueTime") >= since)
            .Select(r =>
            {
                var queued = r.Date("queueTime")!.Value;
                var assigned = r.Date("assignTime");
                var received = r.Date("receiveTime");
                var finished = r.Date("finishTime");
                return new Job(pool.Str("name") ?? "", r.Str("definition", "name") ?? r.Str("owner", "name") ?? "",
                    queued, assigned is { } a ? (a - queued).TotalMinutes : double.NaN,
                    received is { } s && finished is { } f ? (f - s).TotalMinutes : double.NaN,
                    r.Str("result") ?? (assigned is null ? "waiting" : "running"));
            })
            .ToList();
        lock (jobs) jobs.AddRange(list);
    });
    Script.Progress($"{jobs.Count} jobs across {pools.Count} pools since {since:yyyy-MM-dd}");

    var byPool = new Report("Wait for an agent, by pool", "Pool", "Jobs", "Median wait min", "P90 wait min", "Max wait min",
        "Waited > 5 min %", "Median run min", "Agent hours", "Still waiting")
    {
        Note = "Wait = queued until an agent was assigned. Sustained P90 above a few minutes means the pool is too small at peak.",
    };
    foreach (var g in jobs.GroupBy(j => j.Pool).OrderByDescending(g => Stats.P90(g.Select(j => j.WaitMinutes))))
    {
        var waits = g.Select(j => j.WaitMinutes).Where(w => !double.IsNaN(w)).ToList();
        byPool.Add(g.Key, g.Count(), Stats.Median(waits), Stats.P90(waits), waits.Count > 0 ? waits.Max() : double.NaN,
            Stats.Pct(waits.Count(w => w > 5), waits.Count), Stats.Median(g.Select(j => j.RunMinutes)),
            g.Select(j => j.RunMinutes).Where(r => !double.IsNaN(r)).Sum() / 60, g.Count(j => j.Result == "waiting"));
    }

    byPool.Print(cli);

    var byHour = new Report("P90 wait by hour of day (UTC)", ["Pool", .. Enumerable.Range(0, 24).Select(h => $"{h:00}")])
    {
        Note = "Minutes. Find the peak hours, then size scale-set minimums or schedules around them.",
    };
    foreach (var g in jobs.GroupBy(j => j.Pool).OrderBy(g => g.Key))
    {
        byHour.Add([g.Key, .. Enumerable.Range(0, 24).Select(h =>
            (object?)Stats.P90(g.Where(j => j.Queued.Hour == h).Select(j => j.WaitMinutes)))]);
    }

    byHour.Print(cli);

    var byPipeline = new Report("Top consumers", "Pool", "Pipeline", "Jobs", "Agent hours", "Median run min", "Median wait min")
    {
        Note = "Who uses each pool most — useful for charge-back and for knowing whom to talk to before changing a pool.",
    };
    foreach (var g in jobs.GroupBy(j => (j.Pool, j.Pipeline))
                 .OrderByDescending(g => g.Select(j => j.RunMinutes).Where(r => !double.IsNaN(r)).Sum()))
    {
        byPipeline.Add(g.Key.Pool, g.Key.Pipeline, g.Count(), g.Select(j => j.RunMinutes).Where(r => !double.IsNaN(r)).Sum() / 60,
            Stats.Median(g.Select(j => j.RunMinutes)), Stats.Median(g.Select(j => j.WaitMinutes)));
    }

    byPipeline.Print(cli);
});

record Job(string Pool, string Pipeline, DateTimeOffset Queued, double WaitMinutes, double RunMinutes, string Result);
