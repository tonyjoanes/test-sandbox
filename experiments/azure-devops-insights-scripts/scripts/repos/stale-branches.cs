#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Branches nobody has committed to for a long time, with how far they are behind/ahead of
// the default branch: the clean-up list, and a hint at long-lived branching habits.
using AdoInsights;

var cli = new Cli(args, """
    stale-branches — branches with no commits for N days, per repository.

    Usage: dotnet run scripts/repos/stale-branches.cs -- [options]

      --days N          a branch is stale after N days without a commit (default 90)
      --repo TEXT       only repositories whose name contains TEXT

    "Ahead 0" means everything on the branch is already in the default branch: safe to delete.
    """);

return await Script.RunAsync(cli, async ado =>
{
    var staleDays = cli.Int("days", 90);
    var repoFilter = cli.Str("repo");
    var now = DateTimeOffset.UtcNow;

    var repos = (await ado.GetAsync(ado.Proj("_apis/git/repositories"))).Arr("value")
        .Where(r => !r.Bool("isDisabled") && r.Str("defaultBranch") is not null)
        .Where(r => repoFilter is null || (r.Str("name") ?? "").Contains(repoFilter, StringComparison.OrdinalIgnoreCase))
        .ToList();

    var branches = new List<Branch>();
    await AdoClient.ForEachAsync(repos, async repo =>
    {
        // Branch stats compare every branch to the default branch in one call.
        var stats = await ado.GetAsync(ado.Proj($"_apis/git/repositories/{repo.Str("id")}/stats/branches"));
        var list = stats.Arr("value")
            .Where(b => !b.Bool("isBaseVersion"))
            .Select(b => new Branch(repo.Str("name") ?? "", b.Str("name") ?? "",
                b.Date("commit", "committer", "date"), b.Str("commit", "author", "name") ?? "",
                b.Int("aheadCount") ?? 0, b.Int("behindCount") ?? 0))
            .ToList();
        lock (branches) branches.AddRange(list);
    });

    bool Stale(Branch b) => b.LastCommit is null || (now - b.LastCommit.Value).TotalDays > staleDays;

    var summary = new Report("Branches per repository", "Repository", "Branches", "Stale", "Stale and fully merged", "Oldest commit")
    {
        Note = $"Stale = no commit in {staleDays} days. Fully merged = ahead 0 (nothing to lose by deleting).",
    };
    foreach (var g in branches.GroupBy(b => b.Repo).OrderByDescending(g => g.Count(Stale)))
    {
        summary.Add(g.Key, g.Count(), g.Count(Stale), g.Count(b => Stale(b) && b.Ahead == 0), g.Min(b => b.LastCommit));
    }

    summary.Print(cli);

    var list = new Report("Stale branches", "Repository", "Branch", "Last commit", "Days", "Last author", "Ahead", "Behind")
    {
        Note = "Oldest first.",
    };
    foreach (var b in branches.Where(Stale).OrderBy(b => b.LastCommit ?? DateTimeOffset.MinValue))
    {
        list.Add(b.Repo, b.Name, b.LastCommit, b.LastCommit is { } c ? Math.Floor((now - c).TotalDays) : double.NaN, b.Author, b.Ahead, b.Behind);
    }

    list.Print(cli);
});

record Branch(string Repo, string Name, DateTimeOffset? LastCommit, string Author, int Ahead, int Behind);
