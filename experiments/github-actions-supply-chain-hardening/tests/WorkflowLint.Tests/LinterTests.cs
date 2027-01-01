using WorkflowLint.Core;
using WorkflowLint.Linting;
using WorkflowLint.Reporting;

namespace WorkflowLint.Tests;

public class LinterTests
{
    [Fact]
    public void Invalid_yaml_is_reported_as_an_error_value_not_an_exception()
    {
        var report = Lint.Yaml("on: [push\njobs: {");

        Assert.Equal(RuleIds.InvalidYaml, Assert.Single(report.Findings).Rule);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void Yaml_that_is_not_a_workflow_or_composite_action_is_skipped()
    {
        var report = Lint.Yaml("version: 2\nupdates: []\n", ".github/dependabot.yml");

        Assert.Empty(report.Findings);
        Assert.Equal(1, report.CountOf(TargetKind.Skipped));
    }

    [Fact]
    public void Formats_one_line_per_finding_with_file_line_rule_and_message_then_a_summary()
    {
        var report = Lint.Yaml("on: push\njobs:\n  a:\n    runs-on: ubuntu-latest\n    steps:\n      - uses: actions/checkout@v4\n", "ci.yml");

        var lines = ReportFormatter.Format(report);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("ci.yml:1: error BROAD_PERMISSIONS: ", lines[0]);
        Assert.StartsWith("ci.yml:6: error UNPINNED_ACTION: ", lines[1]);
        Assert.Equal("2 error(s), 0 warning(s) in 1 workflow(s) and 0 composite action(s); 0 other YAML file(s) skipped.", lines[2]);
    }
}
