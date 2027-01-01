using System.Collections.Immutable;
using WorkflowLint.Core;
using WorkflowLint.Rules.BroadPermissions;
using WorkflowLint.Rules.PullRequestTarget;
using WorkflowLint.Rules.UnpinnedAction;
using WorkflowLint.Rules.UnpinnedNestedAction;
using WorkflowLint.Shared;
using WorkflowLint.Yaml;

namespace WorkflowLint.Linting;

public enum TargetKind
{
    Workflow,
    CompositeAction,
    Skipped,
    Invalid,
}

public sealed record FileOutcome(string File, TargetKind Kind, ImmutableArray<Finding> Findings);

public sealed record LintReport(ImmutableArray<FileOutcome> Files)
{
    public ImmutableArray<Finding> Findings =>
        [.. Files.SelectMany(file => file.Findings).OrderBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line).ThenBy(f => f.Rule, StringComparer.Ordinal)];

    public int Errors => Findings.Count(f => f.Severity == Severity.Error);

    public int Warnings => Findings.Count(f => f.Severity == Severity.Warning);

    public int ExitCode => Errors > 0 ? 1 : 0;

    public int CountOf(TargetKind kind) => Files.Count(file => file.Kind == kind);
}

/// <summary>Pure: source files in, report out. Each rule is its own vertical slice under Rules/.</summary>
public static class Linter
{
    public static LintReport Lint(IEnumerable<SourceFile> files) => new([.. files.Select(LintFile)]);

    public static FileOutcome LintFile(SourceFile file) =>
        YamlReader.Parse(file.Text).Match(
            ok: root => LintTargetClassifier.Classify(file.Path, root).Match(
                some: target => new FileOutcome(file.Path, KindOf(target), ApplyRules(target)),
                none: () => new FileOutcome(file.Path, TargetKind.Skipped, [])),
            error: message => new FileOutcome(file.Path, TargetKind.Invalid, [new Finding(file.Path, 1, RuleIds.InvalidYaml, Severity.Error, message)]));

    private static TargetKind KindOf(LintTarget target) =>
        target is CompositeActionTarget ? TargetKind.CompositeAction : TargetKind.Workflow;

    private static ImmutableArray<Finding> ApplyRules(LintTarget target) => target switch
    {
        WorkflowTarget workflow =>
        [
            .. UnpinnedActionRule.Check(workflow),
            .. BroadPermissionsRule.Check(workflow),
            .. PullRequestTargetRule.Check(workflow),
        ],
        CompositeActionTarget action => UnpinnedNestedActionRule.Check(action),
        _ => [],
    };
}
