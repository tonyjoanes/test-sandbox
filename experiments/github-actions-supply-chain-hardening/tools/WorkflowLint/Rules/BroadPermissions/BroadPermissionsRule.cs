using System.Collections.Immutable;
using WorkflowLint.Core;
using WorkflowLint.Shared;
using WorkflowLint.Yaml;

namespace WorkflowLint.Rules.BroadPermissions;

/// <summary>
/// BROAD_PERMISSIONS: the workflow must set top-level 'permissions', and it must not grant 'write-all' or any
/// write scope at workflow level. Grant writes per job, only to the job that needs them.
/// </summary>
public static class BroadPermissionsRule
{
    public static ImmutableArray<Finding> Check(WorkflowTarget workflow) =>
        workflow.Root.Get("permissions").Match<ImmutableArray<Finding>>(
            some: permissions => permissions switch
            {
                YamlScalar { Value: "write-all" } scalar =>
                [
                    Error(workflow, scalar.Line, "workflow-level 'permissions: write-all' gives every job a token that can push code, create releases and change packages. Set 'permissions: contents: read' and grant writes to the one job that needs them."),
                ],
                YamlMapping scopes =>
                [
                    .. scopes.Entries
                        .Where(scope => scope.Value is YamlScalar { Value: "write" })
                        .Select(scope => Error(workflow, scope.Value.Line, $"workflow-level permission '{scope.Key}: write' applies to every job. Move it to the job that needs it and keep the top level read-only.")),
                ],
                _ => [],
            },
            none: () =>
            [
                Error(workflow, workflow.Root.Line, "there is no top-level 'permissions' block, so every job gets the repository's default token permissions, which may be read and write. Add 'permissions: contents: read'."),
            ]);

    private static Finding Error(WorkflowTarget workflow, int line, string message) =>
        new(workflow.FilePath, line, RuleIds.BroadPermissions, Severity.Error, message);
}
