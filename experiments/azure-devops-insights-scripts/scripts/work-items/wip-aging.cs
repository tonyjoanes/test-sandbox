#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// What is open right now and how old is it: work in progress by state, age buckets, and
// the items that have been sitting in their current state the longest. Uses
// System.StateChangeDate, so it needs no history.
using AdoInsights;

var cli = new Cli(args, $"""
    wip-aging — open work items by state with age and time in current state.

    Usage: dotnet run scripts/work-items/wip-aging.cs -- [options]

    {WorkItems.WorkItemOptions}
      --assigned        add a work-in-progress-per-person table
    """);

return await Script.RunAsync(cli, async ado =>
{
    var done = WorkItems.DoneStates(cli);
    var wiql = $"""
        SELECT [System.Id] FROM WorkItems
        WHERE [System.TeamProject] = @project
          AND [System.State] NOT IN ({string.Join(", ", done.Select(s => $"'{WorkItems.Escape(s)}'"))})
          {WorkItems.Filters(cli, "Bug", "Product Backlog Item", "User Story", "Requirement", "Issue", "Feature")}
        """;

    var now = DateTimeOffset.UtcNow;
    var items = (await WorkItems.QueryAsync(ado, wiql,
            "System.Id", "System.WorkItemType", "System.Title", "System.State", "System.AreaPath",
            "System.AssignedTo", "System.CreatedDate", "Microsoft.VSTS.Common.StateChangeDate"))
        .Select(wi => new
        {
            Id = wi.Int("id") ?? 0,
            Type = wi.Field("System.WorkItemType") ?? "",
            Title = wi.Field("System.Title") ?? "",
            State = wi.Field("System.State") ?? "",
            Area = wi.Field("System.AreaPath") ?? "",
            AssignedTo = wi.Field("System.AssignedTo") ?? "(unassigned)",
            Age = wi.DateField("System.CreatedDate") is { } c ? (now - c).TotalDays : double.NaN,
            InState = wi.DateField("Microsoft.VSTS.Common.StateChangeDate") is { } s ? (now - s).TotalDays : double.NaN,
        })
        .ToList();
    Script.Progress($"{items.Count} open items");

    var byState = new Report("Open work by state", ["Type", "State", "Items", "Median days in state", "Max days in state", .. Stats.AgeBuckets])
    {
        Note = "Age buckets count items by days in their current state.",
    };
    foreach (var g in items.GroupBy(i => (i.Type, i.State)).OrderBy(g => g.Key.Type).ThenByDescending(g => g.Count()))
    {
        byState.Add([g.Key.Type, g.Key.State, g.Count(), Stats.Median(g.Select(i => i.InState)), g.Max(i => i.InState),
            .. Stats.AgeBuckets.Select(b => (object?)g.Count(i => Stats.AgeBucket(i.InState) == b))]);
    }

    byState.Print(cli);

    var byArea = new Report("Open work by area", "Area", "Items", "Median age days", "Over 90 days old");
    foreach (var g in items.GroupBy(i => i.Area).OrderByDescending(g => g.Count()))
    {
        byArea.Add(g.Key, g.Count(), Stats.Median(g.Select(i => i.Age)), g.Count(i => i.Age > 90));
    }

    byArea.Print(cli);

    if (cli.Flag("assigned"))
    {
        var byPerson = new Report("Work in progress per person", "Assigned to", "Items", "States");
        foreach (var g in items.GroupBy(i => i.AssignedTo).OrderByDescending(g => g.Count()))
        {
            byPerson.Add(g.Key, g.Count(), string.Join(", ", g.GroupBy(i => i.State).Select(s => $"{s.Key} {s.Count()}")));
        }

        byPerson.Print(cli);
    }

    var oldest = new Report("Longest in current state", "Id", "Type", "State", "Days in state", "Age days", "Assigned to", "Title")
    {
        Note = "Candidates to close, split or unblock.",
    };
    foreach (var i in items.OrderByDescending(i => i.InState))
    {
        oldest.Add(i.Id, i.Type, i.State, i.InState, i.Age, i.AssignedTo, i.Title);
    }

    oldest.Print(cli);
});
