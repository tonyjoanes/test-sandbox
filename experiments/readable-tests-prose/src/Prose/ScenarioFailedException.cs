namespace Prose;

/// <summary>
/// Thrown when a step fails. The message is the narrative — which sentence failed, which passed,
/// which never ran — followed by the original failure, which is also the <see cref="Exception.InnerException"/>
/// so the assertion library's own message and stack trace are kept.
/// </summary>
public sealed class ScenarioFailedException(ScenarioReport report, Exception failure)
    : Exception($"{report.Narrative}{Environment.NewLine}{Environment.NewLine}{failure.GetType().Name}: {failure.Message}", failure)
{
    public ScenarioReport Report { get; } = report;
}
