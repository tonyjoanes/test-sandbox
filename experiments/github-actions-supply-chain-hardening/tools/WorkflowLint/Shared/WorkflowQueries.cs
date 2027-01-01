using System.Collections.Immutable;
using WorkflowLint.Yaml;

namespace WorkflowLint.Shared;

/// <summary>A step plus a human description of where it is, such as "job 'build' step 2".</summary>
public sealed record StepRef(string Where, YamlMapping Step);

/// <summary>A 'uses:' value plus where it was found.</summary>
public sealed record UsesRef(string Where, YamlScalar Uses);

/// <summary>Read-only queries over workflow and composite action trees, shared by the rule slices.</summary>
public static class WorkflowQueries
{
    public static ImmutableArray<StepRef> JobSteps(YamlMapping workflow) =>
    [
        .. from job in Jobs(workflow)
           from steps in job.Body.GetSequence("steps").AsEnumerable()
           from step in StepsOf(steps, $"job '{job.Id}' step ")
           select step,
    ];

    public static ImmutableArray<StepRef> CompositeSteps(YamlMapping action) =>
    [
        .. from runs in action.GetMapping("runs").AsEnumerable()
           from steps in runs.GetSequence("steps").AsEnumerable()
           from step in StepsOf(steps, "composite step ")
           select step,
    ];

    public static ImmutableArray<UsesRef> UsesOf(IEnumerable<StepRef> steps) =>
    [
        .. from step in steps
           from uses in step.Step.GetScalar("uses").AsEnumerable()
           select new UsesRef(step.Where, uses),
    ];

    /// <summary>Jobs that call a reusable workflow with 'jobs.&lt;id&gt;.uses'.</summary>
    public static ImmutableArray<UsesRef> ReusableWorkflowCalls(YamlMapping workflow) =>
    [
        .. from job in Jobs(workflow)
           from uses in job.Body.GetScalar("uses").AsEnumerable()
           select new UsesRef($"job '{job.Id}'", uses),
    ];

    private static IEnumerable<(string Id, YamlMapping Body)> Jobs(YamlMapping workflow) =>
        from jobs in workflow.GetMapping("jobs").AsEnumerable()
        from job in jobs.Entries
        from body in job.Value.AsMapping().AsEnumerable()
        select (job.Key, body);

    private static IEnumerable<StepRef> StepsOf(YamlSequence steps, string prefix) =>
        steps.Items
            .Select((item, index) => (item, index))
            .SelectMany(pair => pair.item.AsMapping().AsEnumerable().Select(step => new StepRef(Describe(prefix, pair.index, step), step)));

    private static string Describe(string prefix, int index, YamlMapping step) =>
        step.GetScalar("name").Match(
            some: name => $"{prefix}{index + 1} ('{name.Value}')",
            none: () => $"{prefix}{index + 1}");
}
