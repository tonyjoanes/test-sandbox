using WorkflowLint.Core;
using WorkflowLint.Yaml;

namespace WorkflowLint.Shared;

/// <summary>A YAML file the linter knows how to check.</summary>
public abstract record LintTarget(string FilePath, YamlMapping Root);

/// <summary>A workflow: a mapping with 'on' and 'jobs'.</summary>
public sealed record WorkflowTarget(string FilePath, YamlMapping Root) : LintTarget(FilePath, Root);

/// <summary>An action.yml or action.yaml whose runs.using is 'composite'.</summary>
public sealed record CompositeActionTarget(string FilePath, YamlMapping Root) : LintTarget(FilePath, Root);

public static class LintTargetClassifier
{
    public static Option<LintTarget> Classify(string filePath, YamlValue root) => root switch
    {
        YamlMapping map when IsActionFile(filePath) && IsComposite(map) => Option.Some<LintTarget>(new CompositeActionTarget(filePath, map)),
        YamlMapping map when !IsActionFile(filePath) && IsWorkflow(map) => Option.Some<LintTarget>(new WorkflowTarget(filePath, map)),
        _ => Option<LintTarget>.None,
    };

    private static bool IsActionFile(string filePath) => Path.GetFileName(filePath) is "action.yml" or "action.yaml";

    private static bool IsComposite(YamlMapping map) =>
        map.GetMapping("runs").Bind(runs => runs.GetScalar("using")).Text() == "composite";

    private static bool IsWorkflow(YamlMapping map) => map.Get("on").IsSome && map.Get("jobs").IsSome;
}
