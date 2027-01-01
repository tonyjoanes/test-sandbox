using System.Collections.Immutable;
using WorkflowLint.Core;

namespace WorkflowLint.Yaml;

/// <summary>An immutable copy of a YAML tree with line numbers, so rules never touch the parser's mutable nodes.</summary>
public abstract record YamlValue(int Line);

public sealed record YamlScalar(int Line, string Value) : YamlValue(Line);

public sealed record YamlSequence(int Line, ImmutableArray<YamlValue> Items) : YamlValue(Line);

public sealed record YamlEntry(string Key, YamlValue Value);

public sealed record YamlMapping(int Line, ImmutableArray<YamlEntry> Entries) : YamlValue(Line)
{
    public Option<YamlValue> Get(string key) =>
        Entries.Where(entry => entry.Key == key).Select(entry => Option.Some(entry.Value)).FirstOrDefault();
}

public static class YamlValueExtensions
{
    public static Option<YamlMapping> AsMapping(this YamlValue value) =>
        value is YamlMapping mapping ? Option.Some(mapping) : Option<YamlMapping>.None;

    public static Option<YamlSequence> AsSequence(this YamlValue value) =>
        value is YamlSequence sequence ? Option.Some(sequence) : Option<YamlSequence>.None;

    public static Option<YamlScalar> AsScalar(this YamlValue value) =>
        value is YamlScalar scalar ? Option.Some(scalar) : Option<YamlScalar>.None;

    public static Option<YamlMapping> GetMapping(this YamlMapping mapping, string key) => mapping.Get(key).Bind(AsMapping);

    public static Option<YamlSequence> GetSequence(this YamlMapping mapping, string key) => mapping.Get(key).Bind(AsSequence);

    public static Option<YamlScalar> GetScalar(this YamlMapping mapping, string key) => mapping.Get(key).Bind(AsScalar);

    /// <summary>The scalar's text, or an empty string when it is missing.</summary>
    public static string Text(this Option<YamlScalar> scalar) => scalar.Map(s => s.Value).GetOrElse(string.Empty);
}
