#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Governance check: does every repository's default branch have the branch policies the
// platform expects (minimum reviewers, build validation, comment resolution, linked work items)?
using System.Text.Json;
using AdoInsights;

var cli = new Cli(args, """
    branch-policy-audit — branch policies on each repository's default branch.

    Usage: dotnet run scripts/repos/branch-policy-audit.cs -- [options]

      --repo TEXT       only repositories whose name contains TEXT
      --min-reviewers N reviewers the standard requires (default 1)
      --require A,B     policies that must be present and blocking
                        (default "Minimum number of reviewers,Build")

    Policy names are Azure DevOps' own: Minimum number of reviewers, Build, Comment requirements,
    Work item linking, Required reviewers, Require a merge strategy, Status.
    """);

return await Script.RunAsync(cli, async ado =>
{
    var repoFilter = cli.Str("repo");
    var minReviewers = cli.Int("min-reviewers", 1);
    var required = cli.List("require", "Minimum number of reviewers", "Build");
    string[] shown = ["Minimum number of reviewers", "Build", "Comment requirements", "Work item linking", "Required reviewers", "Require a merge strategy"];

    var repos = (await ado.GetAsync(ado.Proj("_apis/git/repositories"))).Arr("value")
        .Where(r => !r.Bool("isDisabled"))
        .Where(r => repoFilter is null || (r.Str("name") ?? "").Contains(repoFilter, StringComparison.OrdinalIgnoreCase))
        .OrderBy(r => r.Str("name"))
        .ToList();
    var policies = (await AdoClient.ToListAsync(ado.GetAllAsync(ado.Proj("_apis/policy/configurations"))))
        .Where(p => p.Bool("isEnabled") && !p.Bool("isDeleted"))
        .ToList();
    Script.Progress($"{repos.Count} repositories, {policies.Count} enabled policies");

    var matrix = new Report("Default branch policies", ["Repository", "Default branch", .. shown, "Compliant", "Missing"])
    {
        Note = "blocking / optional / - (not set). Reviewers column shows the minimum count. Policies set for all repositories count.",
    };
    var nonCompliant = 0;
    foreach (var repo in repos)
    {
        var branch = repo.Str("defaultBranch");
        if (branch is null)
        {
            matrix.Add([repo.Str("name"), "(empty repo)", .. shown.Select(_ => (object?)""), true, ""]);
            continue;
        }

        var applicable = policies.Where(p => AppliesTo(p, repo.Str("id")!, branch)).ToList();
        string Cell(string type)
        {
            var found = applicable.Where(p => p.Str("type", "displayName") == type).ToList();
            if (found.Count == 0) return "-";
            var blocking = found.Any(p => p.Bool("isBlocking"));
            return type == "Minimum number of reviewers"
                ? $"{found.Max(p => p.Int("settings", "minimumApproverCount") ?? 0)} {(blocking ? "blocking" : "optional")}"
                : blocking ? "blocking" : "optional";
        }

        var missing = required.Where(type => !applicable.Any(p => p.Str("type", "displayName") == type && p.Bool("isBlocking"))).ToList();
        var reviewers = applicable.Where(p => p.Str("type", "displayName") == "Minimum number of reviewers" && p.Bool("isBlocking"))
            .Select(p => p.Int("settings", "minimumApproverCount") ?? 0).DefaultIfEmpty(0).Max();
        if (required.Contains("Minimum number of reviewers") && reviewers < minReviewers && !missing.Contains("Minimum number of reviewers"))
        {
            missing.Add($"reviewers < {minReviewers}");
        }

        if (missing.Count > 0) nonCompliant++;
        matrix.Add([repo.Str("name"), branch.Replace("refs/heads/", ""), .. shown.Select(t => (object?)Cell(t)), missing.Count == 0, string.Join("; ", missing)]);
    }

    matrix.Print(cli);
    Console.WriteLine($"\n{repos.Count - nonCompliant} of {repos.Count} repositories meet the standard ({string.Join(", ", required)}, reviewers >= {minReviewers}).");

    var inventory = new Report("Repository inventory", "Repository", "Default branch", "Size MB", "Web URL");
    foreach (var repo in repos)
    {
        inventory.Add(repo.Str("name"), repo.Str("defaultBranch")?.Replace("refs/heads/", ""),
            (repo.Num("size") ?? 0) / 1024 / 1024, repo.Str("webUrl"));
    }

    inventory.Print(cli);
});

// A policy scope entry with no repositoryId applies to every repository; refName may be exact or a prefix.
static bool AppliesTo(JsonElement policy, string repoId, string branch)
{
    var scopes = policy.Arr("settings", "scope").ToList();
    if (scopes.Count == 0) return false;
    return scopes.Any(s =>
    {
        var scopeRepo = s.Str("repositoryId");
        if (scopeRepo is not null && !scopeRepo.Equals(repoId, StringComparison.OrdinalIgnoreCase)) return false;
        var refName = s.Str("refName");
        if (refName is null) return true;
        return s.Str("matchKind")?.Equals("prefix", StringComparison.OrdinalIgnoreCase) == true
            ? branch.StartsWith(refName, StringComparison.OrdinalIgnoreCase)
            : branch.Equals(refName, StringComparison.OrdinalIgnoreCase);
    });
}
