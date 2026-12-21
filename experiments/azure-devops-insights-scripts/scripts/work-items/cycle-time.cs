#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Lead time (created → closed), cycle time (activated → closed) and weekly throughput
// for work items closed in the window. Uses the date fields Azure DevOps stamps itself,
// so it needs no history and is cheap to run.
using AdoInsights;

var cli = new Cli(args, $"""
    cycle-time — lead time, cycle time and throughput of closed work items.

    Usage: dotnet run scripts/work-items/cycle-time.cs -- [options]

      --days N          items closed in the last N days (default 90)
    {WorkItems.WorkItemOptions}

    Lead time  = Created  → Closed.   Cycle time = Activated → Closed.
    Items that skipped the "active/in progress" state have no cycle time.
    """);

return await Script.RunAsync(cli, async ado =>
{
    var days = cli.Int("days", 90);
    var wiql = $"""
        SELECT [System.Id] FROM WorkItems
        WHERE [System.TeamProject] = @project
          AND [Microsoft.VSTS.Common.ClosedDate] >= @Today - {days}
          AND [System.State] <> 'Removed'
          {WorkItems.Filters(cli, "Bug", "Product Backlog Item", "User Story", "Requirement", "Issue", "Feature")}
        """;

    var items = await WorkItems.QueryAsync(ado, wiql,
        "System.Id", "System.WorkItemType", "System.Title", "System.AreaPath", "System.State",
        "System.CreatedDate", "Microsoft.VSTS.Common.ActivatedDate", "Microsoft.VSTS.Common.ClosedDate",
        "Microsoft.VSTS.Scheduling.StoryPoints", "Microsoft.VSTS.Scheduling.Effort");
    Script.Progress($"{items.Count} items closed in the last {days} days");

    var rows = items.Select(wi =>
    {
        var created = wi.DateField("System.CreatedDate");
        var activated = wi.DateField("Microsoft.VSTS.Common.ActivatedDate");
        var closed = wi.DateField("Microsoft.VSTS.Common.ClosedDate");
        return new
        {
            Id = wi.Int("id") ?? 0,
            Type = wi.Field("System.WorkItemType") ?? "",
            Title = wi.Field("System.Title") ?? "",
            Area = wi.Field("System.AreaPath") ?? "",
            Closed = closed,
            Lead = created is { } c && closed is { } d ? (d - c).TotalDays : double.NaN,
            Cycle = activated is { } a && closed is { } e && e >= a ? (e - a).TotalDays : double.NaN,
            Size = wi.Num("fields", "Microsoft.VSTS.Scheduling.StoryPoints") ?? wi.Num("fields", "Microsoft.VSTS.Scheduling.Effort"),
        };
    }).Where(r => r.Closed is not null).ToList();

    var summary = new Report("Lead and cycle time by type (days)", "Type", "Closed", "Lead median", "Lead P85", "Cycle median", "Cycle P85", "No cycle time", "Per week")
    {
        Note = "P85 is the 'we finish 85% of these within N days' number to use for forecasts and SLAs.",
    };
    foreach (var g in rows.GroupBy(r => r.Type).OrderByDescending(g => g.Count()))
    {
        summary.Add(g.Key, g.Count(), Stats.Median(g.Select(r => r.Lead)), Stats.P85(g.Select(r => r.Lead)),
            Stats.Median(g.Select(r => r.Cycle)), Stats.P85(g.Select(r => r.Cycle)), g.Count(r => double.IsNaN(r.Cycle)),
            g.Count() / (days / 7.0));
    }

    summary.Print(cli);

    var byArea = new Report("By area path", "Area", "Closed", "Lead median", "Cycle median", "Cycle P85");
    foreach (var g in rows.GroupBy(r => r.Area).OrderByDescending(g => g.Count()))
    {
        byArea.Add(g.Key, g.Count(), Stats.Median(g.Select(r => r.Lead)), Stats.Median(g.Select(r => r.Cycle)), Stats.P85(g.Select(r => r.Cycle)));
    }

    byArea.Print(cli);

    var types = rows.Select(r => r.Type).Distinct().Order().ToArray();
    var weekly = new Report("Weekly throughput (items closed)", ["Week of", .. types, "Total", "Cycle median"]);
    foreach (var g in rows.GroupBy(r => Stats.WeekStart(r.Closed!.Value)).OrderBy(g => g.Key))
    {
        weekly.Add([g.Key, .. types.Select(t => (object?)g.Count(r => r.Type == t)), g.Count(), Stats.Median(g.Select(r => r.Cycle))]);
    }

    weekly.Print(cli);

    var outliers = new Report("Longest cycle times", "Id", "Type", "Title", "Area", "Closed", "Cycle days", "Lead days", "Size")
    {
        Note = "Worth a look in retros: what made these take so long?",
    };
    foreach (var r in rows.Where(r => !double.IsNaN(r.Cycle)).OrderByDescending(r => r.Cycle))
    {
        outliers.Add(r.Id, r.Type, r.Title, r.Area, r.Closed, r.Cycle, r.Lead, r.Size);
    }

    outliers.Print(cli);
});
