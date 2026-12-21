#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

// Service connection audit: which still use secrets instead of workload identity federation,
// which are shared across projects, which are broken, and which nobody has used lately.
using AdoInsights;

var cli = new Cli(args, """
    service-connections — authentication scheme, sharing, readiness and last use of every service connection.

    Usage: dotnet run scripts/governance/service-connections.cs -- [options]

      --unused-days N   flag connections not used by a pipeline in N days (default 90)
      --no-usage        skip the last-used lookup (one request per connection)

    Needs a PAT with "Service Connections (Read)".
    """);

return await Script.RunAsync(cli, async ado =>
{
    var unusedDays = cli.Int("unused-days", 90);
    var now = DateTimeOffset.UtcNow;

    var endpoints = (await ado.GetAsync(ado.Proj("_apis/serviceendpoint/endpoints?includeFailed=true"))).Arr("value").ToList();
    Script.Progress($"{endpoints.Count} service connections");

    var lastUse = new Dictionary<string, (DateTimeOffset? When, string? Pipeline, string? Result)>();
    if (!cli.Flag("no-usage"))
    {
        await AdoClient.ForEachAsync(endpoints, async e =>
        {
            var history = await ado.GetAsync(ado.Proj($"_apis/serviceendpoint/{e.Str("id")}/executionhistory?top=1"));
            var latest = history.Arr("value").FirstOrDefault();
            var entry = latest.ValueKind == System.Text.Json.JsonValueKind.Undefined
                ? (null, null, null)
                : (latest.Date("data", "finishTime") ?? latest.Date("data", "startTime"),
                   latest.Str("data", "definition", "name"), latest.Str("data", "result"));
            lock (lastUse) lastUse[e.Str("id")!] = entry;
        });
    }

    var schemes = new Report("By type and authentication scheme", "Type", "Scheme", "Connections")
    {
        Note = "ServicePrincipal (secret) and UsernamePassword/Token schemes hold secrets that expire or leak; " +
               "WorkloadIdentityFederation and ManagedServiceIdentity do not.",
    };
    foreach (var g in endpoints.GroupBy(e => (e.Str("type") ?? "", e.Str("authorization", "scheme") ?? "")).OrderByDescending(g => g.Count()))
    {
        schemes.Add(g.Key.Item1, g.Key.Item2, g.Count());
    }

    schemes.Print(cli);

    var all = new Report("Service connections", "Name", "Type", "Scheme", "Secret-based", "Shared with projects", "Ready",
        "Last used", "Days since use", "Last pipeline", "Created by", "Flags")
    {
        Note = "Flags list what to act on. 'migrate to WIF' applies to Azure RM connections still using a client secret.",
    };
    foreach (var e in endpoints.OrderBy(e => e.Str("type")).ThenBy(e => e.Str("name")))
    {
        var scheme = e.Str("authorization", "scheme") ?? "";
        var type = e.Str("type") ?? "";
        var secretBased = scheme is "ServicePrincipal" or "UsernamePassword" or "Token" or "Basic" or "Certificate";
        var shared = e.Arr("serviceEndpointProjectReferences").Count();
        var (when, pipeline, _) = lastUse.GetValueOrDefault(e.Str("id") ?? "");
        var days = when is { } w ? Math.Floor((now - w).TotalDays) : double.NaN;

        var flags = new List<string>();
        if (type == "azurerm" && scheme == "ServicePrincipal") flags.Add("migrate to WIF");
        else if (secretBased) flags.Add("secret-based");
        if (!e.Bool("isReady")) flags.Add("not ready");
        if (shared > 1) flags.Add($"shared x{shared}");
        if (!cli.Flag("no-usage") && (when is null || days > unusedDays)) flags.Add(when is null ? "never used" : "unused");

        all.Add(e.Str("name"), type, scheme, secretBased, shared, e.Bool("isReady"), when, days, pipeline,
            e.Str("createdBy", "displayName"), string.Join(", ", flags));
    }

    all.Print(cli);
});
