#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// How long work items sit in each state (New, Approved, Committed, Active, Resolved ...),
// which transitions happen, and how often items bounce back to a state they already left.
// Built from full revision history via the reporting API: one paged stream for the project.
using AdoInsights;

var cli = new Cli(args, """
    time-in-state — days spent in each state, state transitions, and re-work (bounce-backs).

    Usage: dotnet run scripts/work-items/time-in-state.cs -- [options]

      --days N          read history changed in the last N days (default 180)
      --types A,B       work item types, e.g. "Bug,Product Backlog Item" (default all)
      --area PATH       only items whose current area path starts with PATH
      --state X         also list the items currently in state X, oldest first
      --done-states A,B finished states: no "now in state" age is shown for them
                        (default Done,Closed,Removed,Resolved,Completed,Cut)

    Items created before the window have an unknown entry time for their first observed
    state; that one interval is left out of the statistics.
    """);

return await Script.RunAsync(cli, async ado =>
{
    var since = cli.Since(180);
    var area = cli.Str("area");
    var done = WorkItems.DoneStates(cli);
    var now = DateTimeOffset.UtcNow;
    string[] fields = ["System.WorkItemType", "System.State", "System.Title", "System.AreaPath", "System.ChangedDate"];

    var revisions = new Dictionary<int, List<(int Rev, string State, DateTimeOffset At, string Type, string Title, string Area)>>();
    var count = 0;
    await foreach (var r in WorkItems.RevisionsAsync(ado, since, fields, cli.List("types")))
    {
        if (r.Int("id") is not { } id || r.DateField("System.ChangedDate") is not { } at) continue;
        if (!revisions.TryGetValue(id, out var list)) revisions[id] = list = [];
        list.Add((r.Int("rev") ?? 0, r.Field("System.State") ?? "", at, r.Field("System.WorkItemType") ?? "",
            r.Field("System.Title") ?? "", r.Field("System.AreaPath") ?? ""));
        if (++count % 5000 == 0) Script.Progress($"{count} revisions...");
    }

    Script.Progress($"{count} revisions of {revisions.Count} work items");

    var intervals = new List<Interval>();
    var transitions = new List<(string Type, string From, string To)>();
    foreach (var (id, revs) in revisions)
    {
        revs.Sort((a, b) => a.Rev.CompareTo(b.Rev));
        var latest = revs[^1];
        if (area is not null && !latest.Area.StartsWith(area, StringComparison.OrdinalIgnoreCase)) continue;

        var known = revs[0].Rev == 1; // we saw the creation, so the first state's entry time is real
        (string State, DateTimeOffset At)? current = null;
        var visits = new Dictionary<string, int>();
        foreach (var rev in revs)
        {
            if (current?.State == rev.State) continue;
            if (current is { } c)
            {
                intervals.Add(new Interval(id, latest.Type, latest.Title, c.State, c.At, rev.At, Open: false, Known: known,
                    Visit: visits[c.State]));
                transitions.Add((latest.Type, c.State, rev.State));
                known = true;
            }

            visits[rev.State] = visits.GetValueOrDefault(rev.State) + 1;
            current = (rev.State, rev.At);
        }

        if (current is { } last)
        {
            intervals.Add(new Interval(id, latest.Type, latest.Title, last.State, last.At, now, Open: true, Known: known,
                Visit: visits[last.State]));
        }
    }

    var stateTable = new Report("Time in state (days)", "Type", "State", "Times left", "Median", "P85", "Mean", "Now in state", "Median age now")
    {
        Note = "Median/P85/Mean over completed stays (entered and left). 'Now in state' = items currently there, with their age.",
    };
    foreach (var g in intervals.Where(i => i.Known).GroupBy(i => (i.Type, i.State)).OrderBy(g => g.Key.Type).ThenByDescending(g => g.Count()))
    {
        var left = g.Where(i => !i.Open).Select(i => i.Days).ToList();
        var open = g.Where(i => i.Open).Select(i => i.Days).ToList();
        var finished = done.Contains(g.Key.State, StringComparer.OrdinalIgnoreCase);
        stateTable.Add(g.Key.Type, g.Key.State, left.Count, Stats.Median(left), Stats.P85(left), Stats.Mean(left),
            finished ? null : open.Count, finished ? null : Stats.Median(open));
    }

    stateTable.Print(cli);

    var flow = new Report("State transitions", "Type", "From", "To", "Count")
    {
        Note = "Backward moves (e.g. Resolved -> Active, Done -> Committed) are re-work.",
    };
    foreach (var g in transitions.GroupBy(t => t).OrderBy(g => g.Key.Type).ThenByDescending(g => g.Count()))
    {
        flow.Add(g.Key.Type, g.Key.From, g.Key.To, g.Count());
    }

    flow.Print(cli);

    var bounce = new Report("Bounce-backs: items that returned to a state they had left", "Type", "Items", "Bounced", "Bounce %", "Most re-entered state")
    {
        Note = "High bounce rates into Active/Committed usually mean unclear acceptance criteria or failing verification.",
    };
    foreach (var g in intervals.GroupBy(i => i.Type).OrderByDescending(g => g.Select(i => i.Id).Distinct().Count()))
    {
        var items = g.Select(i => i.Id).Distinct().Count();
        var reentered = g.Where(i => i.Visit > 1).ToList();
        bounce.Add(g.Key, items, reentered.Select(i => i.Id).Distinct().Count(),
            Stats.Pct(reentered.Select(i => i.Id).Distinct().Count(), items),
            reentered.GroupBy(i => i.State).OrderByDescending(s => s.Count()).FirstOrDefault()?.Key);
    }

    bounce.Print(cli);

    if (cli.Str("state") is { } state)
    {
        var stuck = new Report($"Currently in {state}", "Id", "Type", "Title", "Since", "Days")
        {
            Note = "Oldest first.",
        };
        foreach (var i in intervals.Where(i => i.Open && i.State.Equals(state, StringComparison.OrdinalIgnoreCase)).OrderByDescending(i => i.Days))
        {
            stuck.Add(i.Id, i.Type, i.Title, i.Known ? i.Entered : null, i.Known ? i.Days : double.NaN);
        }

        stuck.Print(cli);
    }

    var detail = new Report("State intervals", "Id", "Type", "Title", "State", "Entered", "Left", "Days", "Still in state", "Visit #")
    {
        Note = "One row per stay in a state — the raw data for your own pivot tables (use --out).",
    };
    foreach (var i in intervals.Where(i => i.Known).OrderBy(i => i.Id).ThenBy(i => i.Entered))
    {
        detail.Add(i.Id, i.Type, i.Title, i.State, i.Entered, i.Open ? null : i.Left, i.Days, i.Open, i.Visit);
    }

    detail.Print(cli);
});

record Interval(int Id, string Type, string Title, string State, DateTimeOffset Entered, DateTimeOffset Left, bool Open, bool Known, int Visit)
{
    public double Days => (Left - Entered).TotalDays;
}
