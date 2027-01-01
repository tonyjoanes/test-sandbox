using System.Collections.Immutable;
using WorkflowLint.Core;
using WorkflowLint.Shared;
using WorkflowLint.Yaml;

namespace WorkflowLint.Rules.PullRequestTarget;

/// <summary>
/// PULL_REQUEST_TARGET: a 'pull_request_target' trigger runs in the context of the base repository, with its
/// secrets and a token that can write, even for pull requests from forks. On its own that is a warning to review.
/// If the same workflow also checks out the pull request's head, it runs untrusted code with those secrets,
/// which is an error. That is the pattern behind the ProjectDiscovery incident.
/// </summary>
public static class PullRequestTargetRule
{
    private const string Trigger = "pull_request_target";

    public static ImmutableArray<Finding> Check(WorkflowTarget workflow) =>
        TriggerLine(workflow.Root).Match<ImmutableArray<Finding>>(
            some: line => HeadCheckouts(workflow.Root) switch
            {
                [] =>
                [
                    new Finding(workflow.FilePath, line, RuleIds.PullRequestTarget, Severity.Warning,
                        "the workflow runs on 'pull_request_target', which gets repository secrets and a write token even for fork pull requests. Review it: never check out or run pull request code here, or switch to 'pull_request'."),
                ],
                var checkouts =>
                [
                    .. checkouts.Select(step => new Finding(workflow.FilePath, step.Step.Line, RuleIds.PullRequestTarget, Severity.Error,
                        $"the workflow runs on 'pull_request_target' and {step.Where} checks out the pull request head. That runs untrusted fork code with the base repository's secrets and token. Use 'pull_request' for untrusted code."))
                ],
            },
            none: () => []);

    private static Option<int> TriggerLine(YamlMapping root) =>
        root.Get("on").Bind(on => on switch
        {
            YamlScalar { Value: Trigger } scalar => Option.Some(scalar.Line),
            YamlSequence sequence => sequence.Items.OfType<YamlScalar>().Where(item => item.Value == Trigger).Select(item => Option.Some(item.Line)).FirstOrDefault(),
            YamlMapping events => events.Entries.Where(entry => entry.Key == Trigger).Select(entry => Option.Some(entry.Value.Line)).FirstOrDefault(),
            _ => Option<int>.None,
        });

    private static ImmutableArray<StepRef> HeadCheckouts(YamlMapping root) =>
        [.. WorkflowQueries.JobSteps(root).Where(step => ChecksOutHead(step.Step))];

    private static bool ChecksOutHead(YamlMapping step)
    {
        var uses = step.GetScalar("uses").Text();
        var with = step.GetMapping("with");
        var checkoutActionOnHead =
            uses.StartsWith("actions/checkout@", StringComparison.Ordinal) &&
            with.Map(w => MentionsHead(w.GetScalar("ref").Text()) || MentionsHead(w.GetScalar("repository").Text())).GetOrElse(false);

        var script = step.GetScalar("run").Text();
        var scriptedCheckout =
            script.Contains("gh pr checkout", StringComparison.Ordinal) ||
            (MentionsHead(script) && script.Contains("git ", StringComparison.Ordinal));

        return checkoutActionOnHead || scriptedCheckout;
    }

    private static bool MentionsHead(string text) =>
        text.Contains("github.event.pull_request.head", StringComparison.Ordinal) ||
        text.Contains("github.head_ref", StringComparison.Ordinal);
}
