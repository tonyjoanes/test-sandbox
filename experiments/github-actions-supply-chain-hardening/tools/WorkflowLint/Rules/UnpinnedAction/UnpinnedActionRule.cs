using System.Collections.Immutable;
using WorkflowLint.Core;
using WorkflowLint.Shared;

namespace WorkflowLint.Rules.UnpinnedAction;

/// <summary>
/// UNPINNED_ACTION: every 'uses:' in a workflow (steps and reusable workflow calls) must be a local path,
/// a docker image pinned by digest, or pinned to a full 40-character commit SHA.
/// </summary>
public static class UnpinnedActionRule
{
    public static ImmutableArray<Finding> Check(WorkflowTarget workflow) =>
    [
        .. from uses in WorkflowQueries.UsesOf(WorkflowQueries.JobSteps(workflow.Root)).Concat(WorkflowQueries.ReusableWorkflowCalls(workflow.Root))
           let status = ActionReference.Classify(uses.Uses.Value)
           where status is PinStatus.Unpinned
           select new Finding(
               workflow.FilePath,
               uses.Uses.Line,
               RuleIds.UnpinnedAction,
               Severity.Error,
               $"{uses.Where} uses '{uses.Uses.Value}': {((PinStatus.Unpinned)status).Reason}. {ActionReference.HowToPin(uses.Uses.Value)}"),
    ];
}
