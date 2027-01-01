using WorkflowLint.Core;

namespace WorkflowLint.Tests;

public class UnpinnedActionRuleTests
{
    [Fact]
    public void Flags_a_tag_pinned_step_with_its_line()
    {
        var report = Lint.Yaml("""
            on: pull_request
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/checkout@v4
            """);

        var finding = Assert.Single(report.Findings);
        Assert.Equal(RuleIds.UnpinnedAction, finding.Rule);
        Assert.Equal(Severity.Error, finding.Severity);
        Assert.Equal(8, finding.Line);
        Assert.Contains("job 'build' step 1", finding.Message);
    }

    [Fact]
    public void Flags_a_reusable_workflow_called_by_branch()
    {
        var report = Lint.Yaml("""
            on: push
            permissions:
              contents: read
            jobs:
              call:
                uses: octo-org/shared/.github/workflows/build.yml@main
            """);

        Assert.Equal(RuleIds.UnpinnedAction, Assert.Single(report.Findings).Rule);
    }
}

public class UnpinnedNestedActionRuleTests
{
    [Fact]
    public void Flags_a_tag_pinned_step_inside_a_composite_action()
    {
        var report = Lint.Yaml("""
            name: setup
            runs:
              using: composite
              steps:
                - uses: actions/setup-dotnet@v5
                - run: echo ok
                  shell: bash
            """, "actions/setup/action.yml");

        var finding = Assert.Single(report.Findings);
        Assert.Equal(RuleIds.UnpinnedNestedAction, finding.Rule);
        Assert.Equal(Severity.Error, finding.Severity);
    }

    [Fact]
    public void Ignores_actions_that_are_not_composite()
    {
        var report = Lint.Yaml("""
            name: node action
            runs:
              using: node24
              main: index.js
            """, "action.yml");

        Assert.Empty(report.Findings);
        Assert.Equal(1, report.CountOf(Linting.TargetKind.Skipped));
    }
}

public class BroadPermissionsRuleTests
{
    private const string Jobs = """
        jobs:
          build:
            runs-on: ubuntu-latest
            steps:
              - run: echo ok
        """;

    [Fact]
    public void Flags_a_missing_permissions_block() =>
        Assert.Equal(RuleIds.BroadPermissions, Assert.Single(Lint.Yaml("on: push\n" + Jobs).Findings).Rule);

    [Fact]
    public void Flags_write_all() =>
        Assert.Equal(RuleIds.BroadPermissions, Assert.Single(Lint.Yaml("on: push\npermissions: write-all\n" + Jobs).Findings).Rule);

    [Fact]
    public void Flags_each_workflow_level_write_scope()
    {
        var report = Lint.Yaml("on: push\npermissions:\n  contents: write\n  packages: write\n  issues: read\n" + Jobs);

        Assert.Equal(2, report.Findings.Count(f => f.Rule == RuleIds.BroadPermissions));
    }

    [Theory]
    [InlineData("permissions: read-all")]
    [InlineData("permissions: {}")]
    [InlineData("permissions:\n  contents: read")]
    public void Accepts_read_only_or_empty_workflow_permissions(string permissions) =>
        Assert.Empty(Lint.Yaml("on: push\n" + permissions + "\n" + Jobs).Findings);

    [Fact]
    public void Allows_writes_granted_to_a_single_job()
    {
        var report = Lint.Yaml("""
            on: push
            permissions: {}
            jobs:
              release:
                runs-on: ubuntu-latest
                permissions:
                  contents: write
                steps:
                  - run: echo ok
            """);

        Assert.Empty(report.Findings);
    }
}

public class PullRequestTargetRuleTests
{
    [Theory]
    [InlineData("on: pull_request_target")]
    [InlineData("on: [push, pull_request_target]")]
    [InlineData("on:\n  pull_request_target:\n    types: [labeled]")]
    public void Warns_on_pull_request_target_in_any_trigger_shape(string on)
    {
        var report = Lint.Yaml(on + """

            permissions:
              contents: read
            jobs:
              label:
                runs-on: ubuntu-latest
                steps:
                  - run: echo label only
            """);

        var finding = Assert.Single(report.Findings);
        Assert.Equal(RuleIds.PullRequestTarget, finding.Rule);
        Assert.Equal(Severity.Warning, finding.Severity);
        Assert.Equal(0, report.ExitCode);
    }

    [Theory]
    [InlineData("- uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1\n        with:\n          ref: ${{ github.event.pull_request.head.sha }}")]
    [InlineData("- uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1\n        with:\n          repository: ${{ github.event.pull_request.head.repo.full_name }}")]
    [InlineData("- run: gh pr checkout ${{ github.event.number }}")]
    [InlineData("- run: git fetch origin ${{ github.head_ref }}")]
    public void Is_an_error_when_the_workflow_also_checks_out_the_pull_request_head(string step)
    {
        var report = Lint.Yaml("on: pull_request_target\npermissions:\n  contents: read\njobs:\n  build:\n    runs-on: ubuntu-latest\n    steps:\n      " + step + "\n");

        var finding = Assert.Single(report.Findings);
        Assert.Equal(RuleIds.PullRequestTarget, finding.Rule);
        Assert.Equal(Severity.Error, finding.Severity);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void Ignores_a_head_checkout_in_a_plain_pull_request_workflow()
    {
        var report = Lint.Yaml("""
            on: pull_request
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1
                    with:
                      ref: ${{ github.event.pull_request.head.sha }}
            """);

        Assert.Empty(report.Findings);
    }
}
