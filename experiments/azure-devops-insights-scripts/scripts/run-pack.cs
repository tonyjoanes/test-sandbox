#!/usr/bin/env dotnet
#:project ../common/AdoInsights.csproj

// Runs a set of scripts one after another and saves every table as CSV under
// reports/<yyyy-MM-dd>-<pack>/<script>/, plus each script's console output as <script>.txt.
using System.Diagnostics;
using AdoInsights;

var packs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
{
    ["weekly"] =
    [
        "pipelines/pipeline-pass-rates.cs --days 7",
        "pipelines/pipeline-failures.cs --days 7",
        "agents/agent-wait-times.cs --days 7",
        "pipelines/deployment-frequency.cs --days 30",
        "repos/pr-metrics.cs --days 7",
        "work-items/wip-aging.cs",
        "work-items/bug-health.cs --days 30",
    ],
    ["monthly"] =
    [
        "pipelines/pipeline-pass-rates.cs --days 30",
        "pipelines/pipeline-failures.cs --days 30",
        "pipelines/test-health.cs --days 28",
        "pipelines/deployment-frequency.cs --days 90",
        "work-items/cycle-time.cs --days 90",
        "work-items/time-in-state.cs --days 180",
        "repos/pr-metrics.cs --days 30",
    ],
    ["governance"] =
    [
        "pipelines/pipeline-inventory.cs",
        "agents/agent-pools.cs",
        "repos/branch-policy-audit.cs",
        "repos/stale-branches.cs",
        "governance/service-connections.cs",
        "governance/variable-groups.cs",
    ],
};

var cli = new Cli(args, $"""
    run-pack — run a pack of scripts and keep all their tables as CSV, e.g. for a weekly review.

    Usage: dotnet run scripts/run-pack.cs -- --pack weekly [--out reports]

      --pack NAME       {string.Join(" | ", packs.Keys)} (default weekly)
      --out DIR         root folder; a dated sub-folder is created (default reports)

    Any other option (e.g. --project, --area, --folder) is passed on to every script.
    """);

var pack = cli.Str("pack", "weekly")!;
if (!packs.TryGetValue(pack, out var scripts)) Cli.Fail($"Unknown pack '{pack}'. Choose one of: {string.Join(", ", packs.Keys)}.");

var root = Path.Combine(cli.Str("out", "reports")!, $"{DateTime.Now:yyyy-MM-dd}-{pack}");
var scriptsDir = AppContext.GetData("EntryPointFileDirectoryPath") as string
    ?? Cli.Fail<string>("Run this with `dotnet run scripts/run-pack.cs` (needs the .NET 10 SDK).");
var passThrough = PassThrough(args);
var failures = 0;

foreach (var entry in scripts!)
{
    var parts = entry.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var name = Path.GetFileNameWithoutExtension(parts[0]);
    var outDir = Path.Combine(root, name);
    Directory.CreateDirectory(outDir);

    var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var a in (string[])["run", Path.Combine(scriptsDir, parts[0]), "--", .. parts[1..], "--top", "0", "--out", outDir, .. passThrough])
    {
        psi.ArgumentList.Add(a);
    }

    Console.Write($"{entry,-50} ");
    var clock = Stopwatch.StartNew();
    using var process = Process.Start(psi)!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    await File.WriteAllTextAsync(Path.Combine(root, name + ".txt"), await stdout + await stderr);

    if (process.ExitCode == 0)
    {
        Console.WriteLine($"ok   {clock.Elapsed.TotalSeconds,5:0.0}s");
    }
    else
    {
        failures++;
        Console.WriteLine($"FAILED (exit {process.ExitCode}) — see {Path.Combine(root, name + ".txt")}");
    }
}

Console.WriteLine($"\nReports in {Path.GetFullPath(root)}");
return failures == 0 ? 0 : 1;

// Options for the pack runner itself are not forwarded; everything else is.
static List<string> PassThrough(string[] args)
{
    var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--pack", "--out", "--top" };
    var result = new List<string>();
    for (var i = 0; i < args.Length; i++)
    {
        var name = args[i].Split('=')[0];
        var hasValue = !args[i].Contains('=') && i + 1 < args.Length && !args[i + 1].StartsWith("--");
        if (own.Contains(name))
        {
            if (hasValue) i++;
            continue;
        }

        result.Add(args[i]);
        if (hasValue) result.Add(args[++i]);
    }

    return result;
}
