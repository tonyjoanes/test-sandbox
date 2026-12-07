using System.Globalization;
using System.Text.Json;

namespace AdoInsights;

/// <summary>
/// Null-tolerant accessors over <see cref="JsonElement"/>, so scripts can read
/// <c>build.Str("definition", "name")</c> without declaring DTOs for every response shape.
/// </summary>
public static class Json
{
    public static JsonElement? Get(this JsonElement e, params string[] path)
    {
        var current = e;
        foreach (var name in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
            {
                return null;
            }
        }

        return current.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : current;
    }

    public static string? Str(this JsonElement e, params string[] path) => e.Get(path) switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } s => s.GetString(),
        // Identity fields in work items come back as objects: show the person's name.
        { ValueKind: JsonValueKind.Object } o => o.Str("displayName") ?? o.GetRawText(),
        var other => other.Value.GetRawText(),
    };

    public static int? Int(this JsonElement e, params string[] path) => e.Get(path) switch
    {
        { ValueKind: JsonValueKind.Number } n when n.TryGetInt32(out var i) => i,
        { ValueKind: JsonValueKind.String } s when int.TryParse(s.GetString(), out var i) => i,
        _ => null,
    };

    public static double? Num(this JsonElement e, params string[] path) => e.Get(path) switch
    {
        { ValueKind: JsonValueKind.Number } n => n.GetDouble(),
        { ValueKind: JsonValueKind.String } s when double.TryParse(s.GetString(), CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    public static bool Bool(this JsonElement e, params string[] path) => e.Get(path) switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.String } s => bool.TryParse(s.GetString(), out var b) && b,
        _ => false,
    };

    /// <summary>Dates; Azure DevOps' "0001-01-01" placeholder for "not set" comes back as null.</summary>
    public static DateTimeOffset? Date(this JsonElement e, params string[] path)
    {
        var s = e.Str(path);
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) && d.Year > 1900
            ? d.ToUniversalTime()
            : null;
    }

    public static IEnumerable<JsonElement> Arr(this JsonElement e, params string[] path) =>
        e.Get(path) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    /// <summary>Work item field, e.g. <c>wi.Field("System.State")</c>.</summary>
    public static string? Field(this JsonElement workItem, string referenceName) => workItem.Str("fields", referenceName);

    public static DateTimeOffset? DateField(this JsonElement workItem, string referenceName) => workItem.Date("fields", referenceName);
}
