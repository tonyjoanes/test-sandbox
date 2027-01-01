namespace WorkflowLint.Core;

/// <summary>A file's display path and its text. Produced at the IO edge, consumed by pure code.</summary>
public sealed record SourceFile(string Path, string Text);
