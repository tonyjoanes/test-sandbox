using System.Collections.Immutable;
using WorkflowLint.Core;
using WorkflowLint.Linting;

namespace WorkflowLint.Reporting;

/// <summary>Pure: turns a report into the lines the CLI prints.</summary>
public static class ReportFormatter
{
    public static ImmutableArray<string> Format(LintReport report) =>
    [
        .. report.Findings.Select(f => $"{f.File}:{f.Line}: {Label(f.Severity)} {f.Rule}: {f.Message}"),
        Summary(report),
    ];

    private static string Label(Severity severity) => severity == Severity.Error ? "error" : "warning";

    private static string Summary(LintReport report) =>
        $"{report.Errors} error(s), {report.Warnings} warning(s) in {report.CountOf(TargetKind.Workflow)} workflow(s) and " +
        $"{report.CountOf(TargetKind.CompositeAction)} composite action(s); {report.CountOf(TargetKind.Skipped)} other YAML file(s) skipped.";
}
