#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Variable groups: which hold secrets directly in Azure DevOps rather than linking Key Vault,
// how many secrets each has, and when they were last changed. Secret values are never read.
using AdoInsights;

var cli = new Cli(args, """
    variable-groups — secrets held in variable groups vs Key Vault-linked groups, and change age.

    Usage: dotnet run scripts/governance/variable-groups.cs -- [options]

      --old-days N      flag groups with secrets not changed for N days (default 365)

    Needs a PAT with "Variable Groups (Read)". Only variable names and the isSecret flag are used.
    """);

return await Script.RunAsync(cli, async ado =>
{
    var oldDays = cli.Int("old-days", 365);
    var now = DateTimeOffset.UtcNow;
    var groups = (await ado.GetAsync(ado.Proj("_apis/distributedtask/variablegroups"))).Arr("value").ToList();

    var report = new Report("Variable groups", "Group", "Type", "Variables", "Secrets", "Last modified", "Days since change", "Modified by", "Flags")
    {
        Note = "Type AzureKeyVault = values come from Key Vault (rotation lives there). Vsts = values stored in Azure DevOps.",
    };
    var totalSecrets = 0;
    foreach (var g in groups.OrderByDescending(g => g.Get("variables")?.EnumerateObject().Count(v => v.Value.Bool("isSecret")) ?? 0))
    {
        var variables = g.Get("variables")?.EnumerateObject().ToList() ?? [];
        var secrets = variables.Count(v => v.Value.Bool("isSecret"));
        totalSecrets += g.Str("type") == "AzureKeyVault" ? 0 : secrets;
        var modified = g.Date("modifiedOn");
        var days = modified is { } m ? Math.Floor((now - m).TotalDays) : double.NaN;

        var flags = new List<string>();
        if (g.Str("type") != "AzureKeyVault" && secrets > 0) flags.Add("secrets stored in ADO");
        if (g.Str("type") != "AzureKeyVault" && secrets > 0 && days > oldDays) flags.Add($"not changed in {oldDays}d");

        report.Add(g.Str("name"), g.Str("type"), variables.Count, secrets, modified, days, g.Str("modifiedBy", "displayName"),
            string.Join(", ", flags));
    }

    report.Print(cli);
    Console.WriteLine($"\n{groups.Count} groups, {totalSecrets} secrets stored directly in Azure DevOps.");
});
