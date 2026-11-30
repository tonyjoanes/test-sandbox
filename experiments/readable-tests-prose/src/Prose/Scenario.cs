using System.Runtime.CompilerServices;

namespace Prose;

/// <summary>
/// A scenario is a list of sentences, each backed by a plain C# method. Build one with
/// <c>using static Prose.Steps;</c> and <c>Given(...)</c> / <c>When(...)</c>, then <c>await</c> it.
/// </summary>
/// <remarks>
/// Nothing runs until the scenario is awaited (or <see cref="RunAsync"/> is called).
/// A scenario that is built and never awaited does nothing — so test methods should be
/// <c>async Task</c> and <c>await</c> the chain.
/// </remarks>
public sealed partial class Scenario
{
    readonly string _title;
    readonly List<Step> _steps = [];

    Scenario(string title) => _title = title;

    /// <summary>Start a scenario with a title of your own, instead of one taken from the test method's name.</summary>
    public static Scenario Titled(string title) => new(title);

    internal static Scenario ForMember(string memberName) => new(StepText.Title(memberName));

    public Task<ScenarioReport> RunAsync() => ScenarioRunner.RunAsync(_title, _steps);

    public TaskAwaiter<ScenarioReport> GetAwaiter() => RunAsync().GetAwaiter();

    internal Scenario Append(string keyword, string text, Func<Task> run)
    {
        _steps.Add(new Step(keyword, text, run));
        return this;
    }

    static Func<Task> Sync(Action action) => () =>
    {
        action();
        return Task.CompletedTask;
    };
}

internal sealed record Step(string Keyword, string Text, Func<Task> Run);
