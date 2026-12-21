#!/usr/bin/env dotnet
#:project ../common/AdoInsights.csproj

// Run this first: proves the PAT works and lists the projects it can see.
using AdoInsights;

var cli = new Cli(args, """
    check-connection — verify ADO_ORG_URL / ADO_PAT and list the projects the token can read.

    Usage: dotnet run scripts/check-connection.cs
    """);

return await Script.RunAsync(cli, async ado =>
{
    var me = await ado.GetAsync(ado.Org("_apis/connectionData?api-version=7.1-preview"));
    Console.WriteLine($"Organisation : {ado.OrgUrl}");
    Console.WriteLine($"Signed in as : {me.Str("authenticatedUser", "providerDisplayName")}");
    if (ado.HasProject) Console.WriteLine($"Project      : {ado.Project}");

    var projects = new Report("Projects", "Name", "Visibility", "Last updated", "Description");
    await foreach (var p in ado.GetAllAsync(ado.Org("_apis/projects?$top=500")))
    {
        projects.Add(p.Str("name"), p.Str("visibility"), p.Date("lastUpdateTime"), p.Str("description"));
    }

    projects.Print(cli);
});
