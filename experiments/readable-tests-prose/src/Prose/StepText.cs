using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Prose;

/// <summary>
/// Turns the code a test was written in into the sentence it reads as.
/// <list type="bullet">
///   <item>Method groups (<c>a_valid_card</c>, <c>the_customer_requests, 20</c>) use the method's
///   real name and the real argument values — so a <c>[Theory]</c> row shows its numbers.</item>
///   <item>Local functions use the local function's name.</item>
///   <item>Lambdas fall back to the source text the compiler hands us via
///   <c>[CallerArgumentExpression]</c>, tidied up.</item>
/// </list>
/// </summary>
internal static partial class StepText
{
    public static string For(Delegate step, string? expression, params object?[] args)
    {
        var method = step.Method;

        if (LocalFunctionName(method.Name) is { } local)
            return FromName(local, method.GetParameters(), args);

        if (!IsCompilerGenerated(method))
            return FromName(method.Name, method.GetParameters(), args);

        return FromExpression(expression ?? method.Name, args);
    }

    /// <summary>"Customer_withdraws_cash" / "CustomerWithdrawsCash" → "Customer withdraws cash".</summary>
    public static string Title(string memberName)
    {
        var sentence = string.Join(' ', Words(StripAsync(memberName)).Select(Word));
        return sentence.Length == 0 ? sentence : char.ToUpperInvariant(sentence[0]) + sentence[1..];
    }

    /// <summary>
    /// Method name to sentence. A word (or run of words) in the name that matches a parameter
    /// name is replaced by that argument's value; any arguments not placed that way go on the end.
    /// <c>withdrawing_amount_pounds(int amount)</c> with 20 → "withdrawing 20 pounds".
    /// </summary>
    internal static string FromName(string name, ParameterInfo[] parameters, object?[] args)
    {
        var words = Words(StripAsync(name));
        var placed = new bool[parameters.Length];
        var output = new List<string>();

        for (var i = 0; i < words.Count;)
        {
            var (index, length) = MatchParameter(words, i, parameters, placed);
            if (index >= 0)
            {
                output.Add(Format(args[index]));
                placed[index] = true;
                i += length;
            }
            else
            {
                output.Add(Word(words[i]));
                i++;
            }
        }

        for (var p = 0; p < parameters.Length && p < args.Length; p++)
            if (!placed[p])
                output.Add(Format(args[p]));

        return string.Join(' ', output);
    }

    /// <summary>"() => _steps.the_customer_requests(amount: 20)" → "the customer requests 20".</summary>
    internal static string FromExpression(string expression, object?[] args)
    {
        var body = expression.Trim();
        body = LeadingNoise().Replace(body, "");
        body = TrailingConfigureAwait().Replace(body, "");
        body = body.Trim();

        var call = MethodCall().Match(body);
        if (call.Success)
        {
            var words = Words(StripAsync(call.Groups["name"].Value)).Select(Word);
            var callArgs = SplitTopLevel(call.Groups["args"].Value)
                .Select(a => NamedArgument().Replace(a.Trim(), ""))
                .Where(a => a.Length > 0);
            return string.Join(' ', words.Concat(callArgs).Concat(args.Select(Format)));
        }

        var member = MemberPath().Match(body);
        if (member.Success)
            return string.Join(' ', Words(StripAsync(member.Groups["name"].Value)).Select(Word).Concat(args.Select(Format)));

        // A statement lambda or something exotic: show the code rather than guess at English.
        return Whitespace().Replace(body, " ");
    }

    internal static string Format(object? value) => value switch
    {
        null => "null",
        string s => $"\"{s}\"",
        bool b => b ? "true" : "false",
        DateTime d when d.TimeOfDay == TimeSpan.Zero => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Enum e => string.Join(' ', Words(e.ToString()).Select(Word)),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable items => FormatList(items.Cast<object?>().Select(Format).ToList()),
        _ => value.ToString() ?? "",
    };

    static string FormatList(List<string> items) => items.Count switch
    {
        0 => "nothing",
        1 => items[0],
        _ => string.Join(", ", items[..^1]) + " and " + items[^1],
    };

    /// <summary>Splits on underscores and camel/Pascal humps, keeping acronyms ("ATM", "PIN") whole.</summary>
    internal static List<string> Words(string identifier)
    {
        var words = new List<string>();
        foreach (var chunk in identifier.Split('_', StringSplitOptions.RemoveEmptyEntries))
            words.AddRange(Hump().Matches(chunk).Select(m => m.Value));
        return words;
    }

    static string Word(string word) =>
        word.Length > 1 && word.All(c => !char.IsLetter(c) || char.IsUpper(c)) ? word : word.ToLowerInvariant();

    static (int Index, int Length) MatchParameter(List<string> words, int at, ParameterInfo[] parameters, bool[] placed)
    {
        for (var p = 0; p < parameters.Length; p++)
        {
            if (placed[p] || parameters[p].Name is not { } paramName)
                continue;

            var paramWords = Words(paramName);
            if (at + paramWords.Count > words.Count)
                continue;

            var matches = true;
            for (var k = 0; k < paramWords.Count && matches; k++)
                matches = string.Equals(words[at + k], paramWords[k], StringComparison.OrdinalIgnoreCase);

            if (matches)
                return (p, paramWords.Count);
        }
        return (-1, 0);
    }

    static IEnumerable<string> SplitTopLevel(string args)
    {
        var current = new StringBuilder();
        var depth = 0;
        var inString = false;
        for (var i = 0; i < args.Length; i++)
        {
            var c = args[i];
            if (inString)
            {
                current.Append(c);
                if (c == '\\' && i + 1 < args.Length) current.Append(args[++i]);
                else if (c == '"') inString = false;
                continue;
            }
            switch (c)
            {
                case '"': inString = true; break;
                case '(' or '[' or '{': depth++; break;
                case ')' or ']' or '}': depth--; break;
                case ',' when depth == 0:
                    yield return current.ToString();
                    current.Clear();
                    continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) yield return current.ToString();
    }

    static string StripAsync(string name) =>
        name.Length > 5 && name.EndsWith("Async", StringComparison.Ordinal) ? name[..^5] : name;

    static bool IsCompilerGenerated(MethodInfo method) => method.Name.Contains('<');

    static string? LocalFunctionName(string methodName) =>
        LocalFunction().Match(methodName) is { Success: true } m ? m.Groups["name"].Value : null;

    // <TestName>g__the_step|0_0  — how Roslyn names a local function.
    [GeneratedRegex(@"g__(?<name>\w+)\|")]
    private static partial Regex LocalFunction();

    [GeneratedRegex(@"^(async\s+)?(\(\s*\)|_)\s*=>\s*(await\s+)?")]
    private static partial Regex LeadingNoise();

    [GeneratedRegex(@"\.ConfigureAwait\((true|false)\)$")]
    private static partial Regex TrailingConfigureAwait();

    [GeneratedRegex(@"^(?:[\w.]+\.)?(?<name>\w+)(?:<[^()]*>)?\((?<args>.*)\)$", RegexOptions.Singleline)]
    private static partial Regex MethodCall();

    [GeneratedRegex(@"^(?:[\w.]+\.)?(?<name>\w+)$")]
    private static partial Regex MemberPath();

    [GeneratedRegex(@"^\w+\s*:\s*")]
    private static partial Regex NamedArgument();

    [GeneratedRegex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|\d+|[^A-Za-z\d]+")]
    private static partial Regex Hump();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
