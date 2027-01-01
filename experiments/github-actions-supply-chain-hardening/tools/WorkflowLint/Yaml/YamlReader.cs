using WorkflowLint.Core;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace WorkflowLint.Yaml;

/// <summary>Turns YAML text into an immutable YamlValue tree. Parser exceptions become an Error result here and go no further.</summary>
public static class YamlReader
{
    public static Result<YamlValue, string> Parse(string text)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException ex)
        {
            return new Result<YamlValue, string>.Error($"the file is not valid YAML (line {ex.Start.Line}): {ex.Message}");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // YamlDotNet reports some malformed input (duplicate keys, unterminated flow collections) this way.
            return new Result<YamlValue, string>.Error($"the file is not valid YAML: {ex.Message}");
        }

        return stream.Documents.Count == 0
            ? new Result<YamlValue, string>.Ok(new YamlScalar(1, string.Empty))
            : new Result<YamlValue, string>.Ok(Convert(stream.Documents[0].RootNode));
    }

    private static YamlValue Convert(YamlNode node) => node switch
    {
        YamlScalarNode scalar => new YamlScalar(LineOf(scalar), scalar.Value ?? string.Empty),
        YamlSequenceNode sequence => new YamlSequence(LineOf(sequence), [.. sequence.Children.Select(Convert)]),
        YamlMappingNode mapping => new YamlMapping(
            LineOf(mapping),
            [.. mapping.Children.Select(pair => new YamlEntry(KeyOf(pair.Key), Convert(pair.Value)))]),
        _ => new YamlScalar(LineOf(node), string.Empty),
    };

    private static string KeyOf(YamlNode key) => key is YamlScalarNode scalar ? scalar.Value ?? string.Empty : key.ToString();

    private static int LineOf(YamlNode node) => (int)node.Start.Line;
}
