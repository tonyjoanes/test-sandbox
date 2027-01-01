using WorkflowLint.Core;
using WorkflowLint.FileSystem;
using WorkflowLint.Linting;

namespace WorkflowLint.Tests;

internal static class Lint
{
    public static LintReport Yaml(string yaml, string path = ".github/workflows/test.yml") =>
        Linter.Lint([new SourceFile(path, yaml)]);

    public static LintReport Folder(string relativeFolder) =>
        WorkflowFileSource.Load(Path.Combine(AppContext.BaseDirectory, relativeFolder), AppContext.BaseDirectory)
            .Match<LintReport>(ok: files => Linter.Lint(files), error: message => throw new InvalidOperationException(message));
}
