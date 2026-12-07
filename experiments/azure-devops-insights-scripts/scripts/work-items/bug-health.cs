#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Are we keeping up with bugs? Created vs closed per week, open bugs by severity and
// priority, time to close by severity, and reopen rate.
using AdoInsights;

var cli = new Cli(args, $"""
    bug-health — bug inflow vs outflow, open bug profile, and time to close by severity.

    Usage: dotnet run scripts/work-items/bug-health.cs -- [options]

      --days N          window for the inflow/outflow trend (default 90)
    {WorkItems.WorkItemOptions}
    """);

return await Script.RunAsync(cli, async ado =>
{
    var days = cli.Int("days", 90);
    var now = DateTimeOffset.UtcNow;
    var since = now.AddDays(-days);
    var done = WorkItems.DoneStates(cli);
    string[] fields =
    [
        "System.Id", "System.Title", "System.State", "System.AreaPath", "System.CreatedDate",
        "Microsoft.VSTS.Common.ClosedDate", "Microsoft.VSTS.Common.Severity", "Microsoft.VSTS.Common.Priority",
        "System.Reason", "System.Tags",
    ];

    // Bugs that are open now, or were created or closed inside the window.
    var wiql = $"""
        SELECT [System.Id] FROM WorkItems
        WHERE [System.TeamProject] = @project
          AND [System.State] <> 'Removed'
          AND ([System.CreatedDate] >= @Today - {days}
               OR [Microsoft.VSTS.Common.ClosedDate] >= @Today - {days}
               OR [System.State] NOT IN ({string.Join(", ", done.Select(s => $"'{WorkItems.Escape(s)}'"))}))
          {WorkItems.Filters(cli, "Bug")}
        """;
    var bugs = (await WorkItems.QueryAsync(ado, wiql, fields)).Select(wi => new
    {
        Id = wi.Int("id") ?? 0,
        Title = wi.Field("System.Title") ?? "",
        State = wi.Field("System.State") ?? "",
        Created = wi.DateField("System.CreatedDate") ?? now,
        IsOpen = !done.Contains(wi.Field("System.State"), StringComparer.OrdinalIgnoreCase),
        Closed = done.Contains(wi.Field("System.State"), StringComparer.OrdinalIgnoreCase) ? wi.DateField("Microsoft.VSTS.Common.ClosedDate") : null,
        Severity = wi.Field("Microsoft.VSTS.Common.Severity") ?? "(none)",
        Priority = wi.Field("Microsoft.VSTS.Common.Priority") ?? "(none)",
        Reopened = (wi.Field("System.Reason") ?? "").Contains("Reactivated", StringComparison.OrdinalIgnoreCase)
                || (wi.Field("System.Reason") ?? "").Contains("Reopen", StringComparison.OrdinalIgnoreCase),
    }).ToList();
    Script.Progress($"{bugs.Count} bugs");

    var weekly = new Report("Bug inflow vs outflow", "Week of", "Created", "Closed", "Net", "Open at week end")
    {
        Note = "Net > 0 week after week means the bug backlog is growing.",
    };
    var openNow = bugs.Count(b => b.IsOpen);
    var weeks = Enumerable.Range(0, (int)Math.Ceiling(days / 7.0) + 1)
        .Select(i => Stats.WeekStart(since.AddDays(7 * i))).Distinct().Where(w => w <= DateOnly.FromDateTime(now.UtcDateTime)).ToList();
    // Walk backwards from today's open count to reconstruct the open count at each week end.
    var open = openNow;
    var rows = new List<object?[]>();
    foreach (var week in weeks.AsEnumerable().Reverse())
    {
        var created = bugs.Count(b => Stats.WeekStart(b.Created) == week);
        var closed = bugs.Count(b => b.Closed is { } c && Stats.WeekStart(c) == week);
        rows.Add([week, created, closed, created - closed, open]);
        open = open - created + closed;
    }

    foreach (var row in rows.AsEnumerable().Reverse()) weekly.Add(row);
    weekly.Print(cli);

    var openBugs = bugs.Where(b => b.IsOpen).ToList();
    var profile = new Report("Open bugs by severity and priority", ["Severity", "Open", "Median age days", .. Stats.AgeBuckets]);
    foreach (var g in openBugs.GroupBy(b => b.Severity).OrderBy(g => g.Key))
    {
        profile.Add([g.Key, g.Count(), Stats.Median(g.Select(b => (now - b.Created).TotalDays)),
            .. Stats.AgeBuckets.Select(a => (object?)g.Count(b => Stats.AgeBucket((now - b.Created).TotalDays) == a))]);
    }

    profile.Print(cli);

    var priority = new Report("Open bugs by priority", "Priority", "Open", "Median age days", "Oldest days");
    foreach (var g in openBugs.GroupBy(b => b.Priority).OrderBy(g => g.Key))
    {
        priority.Add(g.Key, g.Count(), Stats.Median(g.Select(b => (now - b.Created).TotalDays)), g.Max(b => (now - b.Created).TotalDays));
    }

    priority.Print(cli);

    var mttr = new Report("Time to close by severity (bugs closed in window)", "Severity", "Closed", "Median days", "P85 days", "Reopened %")
    {
        Note = "Compare against your severity SLAs. Reopened = current reason says reactivated/reopened.",
    };
    foreach (var g in bugs.Where(b => b.Closed >= since).GroupBy(b => b.Severity).OrderBy(g => g.Key))
    {
        var durations = g.Select(b => (b.Closed!.Value - b.Created).TotalDays).ToList();
        mttr.Add(g.Key, g.Count(), Stats.Median(durations), Stats.P85(durations), Stats.Pct(g.Count(b => b.Reopened), g.Count()));
    }

    mttr.Print(cli);

    var oldest = new Report("Oldest open bugs", "Id", "Severity", "Priority", "State", "Age days", "Title");
    foreach (var b in openBugs.OrderBy(b => b.Created))
    {
        oldest.Add(b.Id, b.Severity, b.Priority, b.State, (now - b.Created).TotalDays, b.Title);
    }

    oldest.Print(cli);
});
