#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Self-hosted agent estate: pools, online/offline/disabled agents, agent versions and OS,
// busy right now, and agents idle for a long time (candidates to scale down).
using AdoInsights;

var cli = new Cli(args, """
    agent-pools — agent pool and agent inventory for the organisation (no --project needed).

    Usage: dotnet run scripts/agents/agent-pools.cs -- [options]

      --pool TEXT       only pools whose name contains TEXT
      --idle-days N     flag agents with no completed job for N days (default 14)

    Needs a PAT with "Agent Pools (Read)".
    """);

return await Script.RunAsync(cli, async ado =>
{
    var idleDays = cli.Int("idle-days", 14);
    var poolFilter = cli.Str("pool");
    var now = DateTimeOffset.UtcNow;

    var pools = (await ado.GetAsync(ado.Org("_apis/distributedtask/pools"))).Arr("value")
        .Where(p => poolFilter is null || (p.Str("name") ?? "").Contains(poolFilter, StringComparison.OrdinalIgnoreCase))
        .ToList();

    var agents = new List<Agent>();
    await AdoClient.ForEachAsync(pools.Where(p => !p.Bool("isHosted")), async pool =>
    {
        var page = await ado.GetAsync(ado.Org(
            $"_apis/distributedtask/pools/{pool.Int("id")}/agents?includeAssignedRequest=true&includeLastCompletedRequest=true"));
        var list = page.Arr("value").Select(a => new Agent(
            pool.Str("name") ?? "", a.Str("name") ?? "", a.Str("status") ?? "", a.Bool("enabled"),
            a.Str("version") ?? "", a.Str("osDescription") ?? "",
            a.Get("assignedRequest") is not null,
            a.Date("lastCompletedRequest", "finishTime"), a.Date("createdOn"))).ToList();
        lock (agents) agents.AddRange(list);
    });

    var poolTable = new Report("Pools", "Pool", "Hosted", "Agents", "Online", "Offline", "Disabled", "Busy now", "Busy %", "Auto-provision")
    {
        Note = "Microsoft-hosted pools have no agents to list. Busy % = busy / online enabled agents, right now.",
    };
    foreach (var pool in pools.OrderBy(p => p.Bool("isHosted")).ThenBy(p => p.Str("name")))
    {
        var mine = agents.Where(a => a.Pool == pool.Str("name")).ToList();
        var usable = mine.Count(a => a.Online && a.Enabled);
        poolTable.Add(pool.Str("name"), pool.Bool("isHosted"), mine.Count, mine.Count(a => a.Online), mine.Count(a => !a.Online),
            mine.Count(a => !a.Enabled), mine.Count(a => a.Busy), Stats.Pct(mine.Count(a => a.Busy), usable), pool.Bool("autoProvision"));
    }

    poolTable.Print(cli);

    var versions = new Report("Agent versions", "Version", "Agents", "Pools")
    {
        Note = "Old agent versions miss fixes and eventually stop being able to run newer tasks.",
    };
    foreach (var g in agents.GroupBy(a => a.Version).OrderBy(g => Version.TryParse(g.Key, out var v) ? v : new Version()))
    {
        versions.Add(g.Key, g.Count(), string.Join(", ", g.Select(a => a.Pool).Distinct()));
    }

    versions.Print(cli);

    var os = new Report("Operating systems", "OS", "Agents");
    foreach (var g in agents.GroupBy(a => a.Os).OrderByDescending(g => g.Count()))
    {
        os.Add(g.Key, g.Count());
    }

    os.Print(cli);

    var attention = new Report("Agents needing attention", "Pool", "Agent", "Status", "Enabled", "Version", "Last job finished", "Idle days", "Why")
    {
        Note = $"Offline, disabled, or no completed job in {idleDays} days.",
    };
    foreach (var a in agents.OrderBy(a => a.Pool).ThenBy(a => a.Name))
    {
        var idle = a.LastJob is { } l ? (now - l).TotalDays : (a.Created is { } c ? (now - c).TotalDays : double.NaN);
        var reasons = new List<string>();
        if (!a.Online) reasons.Add("offline");
        if (!a.Enabled) reasons.Add("disabled");
        if (!a.Busy && (double.IsNaN(idle) || idle > idleDays)) reasons.Add(a.LastJob is null ? "never ran a job" : "idle");
        if (reasons.Count > 0)
        {
            attention.Add(a.Pool, a.Name, a.Status, a.Enabled, a.Version, a.LastJob, Math.Floor(idle), string.Join(", ", reasons));
        }
    }

    attention.Print(cli);
});

record Agent(string Pool, string Name, string Status, bool Enabled, string Version, string Os, bool Busy, DateTimeOffset? LastJob, DateTimeOffset? Created)
{
    public bool Online => Status.Equals("online", StringComparison.OrdinalIgnoreCase);
}
