using System.Collections.Immutable;
using WorkflowLint.Core;

namespace WorkflowLint.FileSystem;

/// <summary>The only code that reads the disk. It returns values (or an error value) for the pure core.</summary>
public static class WorkflowFileSource
{
    public static Result<ImmutableArray<SourceFile>, string> Load(string path, string displayRoot)
    {
        if (File.Exists(path))
        {
            return new Result<ImmutableArray<SourceFile>, string>.Ok([Read(path, displayRoot)]);
        }

        if (Directory.Exists(path))
        {
            return new Result<ImmutableArray<SourceFile>, string>.Ok(
            [
                .. Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Where(IsYaml)
                    .Order(StringComparer.Ordinal)
                    .Select(file => Read(file, displayRoot)),
            ]);
        }

        return new Result<ImmutableArray<SourceFile>, string>.Error($"path not found: {path}");
    }

    private static bool IsYaml(string file) =>
        Path.GetExtension(file) is ".yml" or ".yaml";

    private static SourceFile Read(string file, string displayRoot) =>
        new(Path.GetRelativePath(displayRoot, Path.GetFullPath(file)).Replace('\\', '/'), File.ReadAllText(file));
}
