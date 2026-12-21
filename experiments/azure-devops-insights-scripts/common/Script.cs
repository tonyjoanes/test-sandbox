using System.Diagnostics;

namespace AdoInsights;

public static class Script
{
    /// <summary>
    /// Connects, runs the script body and turns API errors into a one-line message and exit code 1,
    /// instead of a stack trace.
    /// </summary>
    public static async Task<int> RunAsync(Cli cli, Func<AdoClient, Task> body)
    {
        var clock = Stopwatch.StartNew();
        using var ado = AdoClient.FromEnvironment(cli);
        try
        {
            await body(ado);
            Console.Error.WriteLine($"\n{ado.RequestCount} API requests in {clock.Elapsed.TotalSeconds:0.0}s");
            return 0;
        }
        catch (AdoException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    /// <summary>Progress on stderr so it does not end up in redirected output.</summary>
    public static void Progress(string message) => Console.Error.WriteLine($"  {message}");
}
