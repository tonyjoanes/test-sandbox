using WorkflowLint.Core;
using WorkflowLint.Linting;

namespace WorkflowLint.Tests;

/// <summary>Lints the static fixtures in samples/ and the lab's own workflows in workflows/ as text.</summary>
public class SampleTests
{
    [Fact]
    public void Nothing_fires_on_the_safe_samples()
    {
        var report = Lint.Folder("samples/safe");

        Assert.Empty(report.Findings);
        Assert.Equal(0, report.ExitCode);
        Assert.Equal(2, report.CountOf(TargetKind.Workflow));
        Assert.Equal(1, report.CountOf(TargetKind.CompositeAction));
    }

    [Fact]
    public void The_labs_own_workflows_pass()
    {
        var report = Lint.Folder("workflows");

        Assert.Empty(report.Findings);
        Assert.Equal(2, report.CountOf(TargetKind.Workflow));
    }

    [Theory]
    [InlineData(RuleIds.UnpinnedAction, "pr-preview.yml")]
    [InlineData(RuleIds.UnpinnedAction, "missing-permissions.yml")]
    [InlineData(RuleIds.UnpinnedAction, "workflow-level-writes.yml")]
    [InlineData(RuleIds.UnpinnedNestedAction, "actions/bootstrap/action.yml")]
    [InlineData(RuleIds.BroadPermissions, "pr-preview.yml")]
    [InlineData(RuleIds.BroadPermissions, "missing-permissions.yml")]
    [InlineData(RuleIds.BroadPermissions, "workflow-level-writes.yml")]
    public void Each_rule_fires_on_the_misconfigured_samples(string rule, string file)
    {
        var report = Lint.Folder("samples/misconfigured");

        Assert.Contains(report.Findings, f => f.Rule == rule && f.Severity == Severity.Error && f.File.EndsWith(file, StringComparison.Ordinal));
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void Pull_request_target_with_a_head_checkout_is_an_error_in_the_misconfigured_sample()
    {
        var report = Lint.Folder("samples/misconfigured");

        var finding = Assert.Single(report.Findings, f => f.Rule == RuleIds.PullRequestTarget);
        Assert.Equal(Severity.Error, finding.Severity);
        Assert.EndsWith("pr-preview.yml", finding.File, StringComparison.Ordinal);
    }
}
