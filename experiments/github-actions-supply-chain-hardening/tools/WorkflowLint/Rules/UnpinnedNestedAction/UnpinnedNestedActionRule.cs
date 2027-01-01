using System.Collections.Immutable;
using WorkflowLint.Core;
using WorkflowLint.Shared;

namespace WorkflowLint.Rules.UnpinnedNestedAction;

/// <summary>
/// UNPINNED_NESTED_ACTION: a composite action's own steps must be pinned too. Pinning a composite action by SHA
/// freezes its action.yml, but if that file says 'uses: some/action@v1' you still run whatever v1 points to today.
/// This is how some SHA-pinned consumers were still hit in the ProjectDiscovery incident.
/// Offline only: it checks composite actions found in the scanned folders, not remote ones.
/// </summary>
public static class UnpinnedNestedActionRule
{
    public static ImmutableArray<Finding> Check(CompositeActionTarget action) =>
    [
        .. from uses in WorkflowQueries.UsesOf(WorkflowQueries.CompositeSteps(action.Root))
           let status = ActionReference.Classify(uses.Uses.Value)
           where status is PinStatus.Unpinned
           select new Finding(
               action.FilePath,
               uses.Uses.Line,
               RuleIds.UnpinnedNestedAction,
               Severity.Error,
               $"{uses.Where} uses '{uses.Uses.Value}': {((PinStatus.Unpinned)status).Reason}. Callers that pin this composite action by SHA still run whatever that ref points to, so pin the nested reference too. {ActionReference.HowToPin(uses.Uses.Value)}"),
    ];
}
