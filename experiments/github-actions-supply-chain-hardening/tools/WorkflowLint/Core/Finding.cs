namespace WorkflowLint.Core;

public enum Severity
{
    Warning,
    Error,
}

/// <summary>One problem in one file. Line is 1-based.</summary>
public sealed record Finding(string File, int Line, string Rule, Severity Severity, string Message);

public static class RuleIds
{
    public const string UnpinnedAction = "UNPINNED_ACTION";
    public const string UnpinnedNestedAction = "UNPINNED_NESTED_ACTION";
    public const string BroadPermissions = "BROAD_PERMISSIONS";
    public const string PullRequestTarget = "PULL_REQUEST_TARGET";
    public const string InvalidYaml = "INVALID_YAML";
}
