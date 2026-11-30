namespace Prose;

public static class ProseSettings
{
    /// <summary>
    /// Where each scenario's narrative is written after it runs. Defaults to the console, which
    /// MSTest and NUnit capture per test; for xUnit v3 add <c>[assembly: CaptureConsole]</c>.
    /// </summary>
    public static Action<string> Output { get; set; } = Console.WriteLine;

    /// <summary>
    /// Exceptions that are rethrown as-is instead of wrapped in <see cref="ScenarioFailedException"/>,
    /// because the test framework uses them as signals (skip, inconclusive, ignore).
    /// </summary>
    public static Func<Exception, bool> PassThrough { get; set; } = IsFrameworkSignal;

    static bool IsFrameworkSignal(Exception ex)
    {
        var name = ex.GetType().Name;
        return name.Contains("Skip", StringComparison.Ordinal)            // xUnit, NUnit
            || name.Contains("Inconclusive", StringComparison.Ordinal)    // MSTest, NUnit
            || name.Contains("Ignore", StringComparison.Ordinal)          // NUnit
            || ex.Message.StartsWith("$XunitDynamicSkip$", StringComparison.Ordinal); // xUnit v3 Assert.Skip
    }
}
