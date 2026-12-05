#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Pull request flow per repository: how long PRs stay open, abandon rate, reviewer load,
// time to first review (optional), and PRs that have been open too long.
using AdoInsights;

var cli = new Cli(args, """
    pr-metrics — PR completion time, abandon rate, reviewers and stale open PRs per repository.

    Usage: dotnet run scripts/repos/pr-metrics.cs -- [options]

      --days N            PRs created in the last N days (default 30)
      --repo TEXT         only repositories whose name contains TEXT
      --stale-days N      open PRs older than this are listed as stale (default 7)
      --first-response    also measure time to first review comment or vote
                          (reads each PR's threads: one extra request per PR)
    """);

return await Script.RunAsync(cli, async ado =>
{
    var since = cli.Since(30);
    var repoFilter = cli.Str("repo");
    var staleDays = cli.Int("stale-days", 7);
    var now = DateTimeOffset.UtcNow;

    var url = ado.Proj("_apis/git/pullrequests")
        + "?searchCriteria.status=all&searchCriteria.queryTimeRangeType=created"
        + $"&searchCriteria.minTime={Uri.EscapeDataString(since.ToString("O"))}";
    var prs = new List<Pr>();
    await foreach (var p in ado.GetSkipPagedAsync(url))
    {
        var created = p.Date("creationDate");
        // Open PRs are always included, whenever they were created.
        if (created is null || (created < since && p.Str("status") != "active")) continue;

        var repo = p.Str("repository", "name") ?? "";
        if (repoFilter is not null && !repo.Contains(repoFilter, StringComparison.OrdinalIgnoreCase)) continue;

        var people = p.Arr("reviewers").Where(r => !r.Bool("isContainer")).ToList();
        prs.Add(new Pr(p.Int("pullRequestId") ?? 0, p.Str("repository", "id") ?? "", repo, p.Str("title") ?? "",
            p.Str("status") ?? "", p.Bool("isDraft"), p.Str("createdBy", "id") ?? "", p.Str("createdBy", "displayName") ?? "",
            created.Value, p.Date("closedDate"), (p.Str("targetRefName") ?? "").Replace("refs/heads/", ""),
            people.Select(r => r.Str("displayName") ?? "").ToList(),
            people.Count(r => (r.Int("vote") ?? 0) > 0)));
    }

    Script.Progress($"{prs.Count} pull requests");

    // Open PRs created long ago come from a separate query, as the time filter excludes them.
    var seen = prs.Select(p => p.Id).ToHashSet();
    await foreach (var p in ado.GetSkipPagedAsync(ado.Proj("_apis/git/pullrequests?searchCriteria.status=active")))
    {
        var id = p.Int("pullRequestId") ?? 0;
        var repo = p.Str("repository", "name") ?? "";
        if (!seen.Add(id) || (repoFilter is not null && !repo.Contains(repoFilter, StringComparison.OrdinalIgnoreCase))) continue;
        prs.Add(new Pr(id, p.Str("repository", "id") ?? "", repo, p.Str("title") ?? "", "active", p.Bool("isDraft"),
            p.Str("createdBy", "id") ?? "", p.Str("createdBy", "displayName") ?? "", p.Date("creationDate") ?? now, null,
            (p.Str("targetRefName") ?? "").Replace("refs/heads/", ""),
            p.Arr("reviewers").Select(r => r.Str("displayName") ?? "").ToList(), 0));
    }

    var firstResponse = new Dictionary<int, double>();
    if (cli.Flag("first-response"))
    {
        var inWindow = prs.Where(p => p.Created >= since).ToList();
        Script.Progress($"reading threads of {inWindow.Count} PRs");
        await AdoClient.ForEachAsync(inWindow, async pr =>
        {
            var threads = await ado.GetAsync(ado.Proj($"_apis/git/repositories/{pr.RepoId}/pullRequests/{pr.Id}/threads"));
            var first = threads.Arr("value")
                .Where(t => t.Str("properties", "CodeReviewThreadType", "$value") is "VoteUpdate" or null)
                .SelectMany(t => t.Arr("comments").Select(c => (Thread: t, Comment: c)))
                .Where(x => x.Comment.Str("author", "id") != pr.AuthorId
                         && (x.Comment.Str("commentType") == "text" || x.Thread.Str("properties", "CodeReviewThreadType", "$value") == "VoteUpdate"))
                .Select(x => x.Comment.Date("publishedDate"))
                .Where(d => d is not null)
                .Min();
            if (first is { } f)
            {
                lock (firstResponse) firstResponse[pr.Id] = (f - pr.Created).TotalHours;
            }
        });
    }

    var recent = prs.Where(p => p.Created >= since).ToList();
    var byRepo = new Report("Pull requests by repository", "Repository", "Created", "Completed", "Abandoned", "Open",
        "Abandon %", "Median hours to complete", "P85 hours", "Median first response h", "Avg reviewers")
    {
        Note = "PRs created in the window. Hours are wall-clock, including nights and weekends.",
    };
    foreach (var g in recent.GroupBy(p => p.Repo).OrderByDescending(g => g.Count()))
    {
        var completed = g.Where(p => p.Status == "completed").ToList();
        var hours = completed.Select(p => p.Closed is { } c ? (c - p.Created).TotalHours : double.NaN).ToList();
        var abandoned = g.Count(p => p.Status == "abandoned");
        byRepo.Add(g.Key, g.Count(), completed.Count, abandoned, g.Count(p => p.Status == "active"),
            Stats.Pct(abandoned, completed.Count + abandoned), Stats.Median(hours), Stats.P85(hours),
            Stats.Median(g.Where(p => firstResponse.ContainsKey(p.Id)).Select(p => firstResponse[p.Id])),
            g.Average(p => (double)p.Reviewers.Count));
    }

    byRepo.Print(cli);

    var reviewers = new Report("Reviewer load", "Reviewer", "PRs asked to review", "Repositories")
    {
        Note = "Includes required reviewers added by policy. A few names at the top = a review bottleneck.",
    };
    foreach (var g in recent.SelectMany(p => p.Reviewers.Select(r => (Reviewer: r, p.Repo))).GroupBy(x => x.Reviewer).OrderByDescending(g => g.Count()))
    {
        reviewers.Add(g.Key, g.Count(), g.Select(x => x.Repo).Distinct().Count());
    }

    reviewers.Print(cli);

    var authors = new Report("Authors", "Author", "PRs created", "Completed", "Median hours to complete");
    foreach (var g in recent.GroupBy(p => p.Author).OrderByDescending(g => g.Count()))
    {
        authors.Add(g.Key, g.Count(), g.Count(p => p.Status == "completed"),
            Stats.Median(g.Where(p => p.Status == "completed" && p.Closed is not null).Select(p => (p.Closed!.Value - p.Created).TotalHours)));
    }

    authors.Print(cli);

    var stale = new Report($"Open PRs older than {staleDays} days", "Repository", "PR", "Title", "Author", "Target", "Draft", "Age days", "Approvals")
    {
        Note = "Oldest first. Long-lived PRs mean merge pain: nudge, split or abandon.",
    };
    foreach (var p in prs.Where(p => p.Status == "active" && (now - p.Created).TotalDays > staleDays).OrderBy(p => p.Created))
    {
        stale.Add(p.Repo, p.Id, p.Title, p.Author, p.Target, p.IsDraft, (now - p.Created).TotalDays, p.Approvals);
    }

    stale.Print(cli);
});

record Pr(int Id, string RepoId, string Repo, string Title, string Status, bool IsDraft, string AuthorId, string Author,
    DateTimeOffset Created, DateTimeOffset? Closed, string Target, List<string> Reviewers, int Approvals);
