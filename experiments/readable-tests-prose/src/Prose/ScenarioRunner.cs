using System.Runtime.ExceptionServices;

namespace Prose;

internal static class ScenarioRunner
{
    public static async Task<ScenarioReport> RunAsync(string title, IReadOnlyList<Step> steps)
    {
        var results = new List<StepResult>(steps.Count);
        Exception? failure = null;

        foreach (var step in steps)
        {
            if (failure is not null)
            {
                results.Add(new StepResult(step.Keyword, step.Text, StepOutcome.Skipped));
                continue;
            }

            try
            {
                await step.Run();
                results.Add(new StepResult(step.Keyword, step.Text, StepOutcome.Passed));
            }
            catch (Exception ex)
            {
                failure = ex;
                var outcome = ex is NotImplementedException ? StepOutcome.Pending : StepOutcome.Failed;
                results.Add(new StepResult(step.Keyword, step.Text, outcome));
            }
        }

        var report = new ScenarioReport(title, results);
        ProseSettings.Output(report.Narrative);

        if (failure is not null)
        {
            // Skips and inconclusives are signals to the test framework, not failures: hand them
            // back untouched so the framework still sees what it expects.
            if (ProseSettings.PassThrough(failure))
                ExceptionDispatchInfo.Throw(failure);

            throw new ScenarioFailedException(report, failure);
        }

        return report;
    }
}
