using System.Text;

namespace Prose;

public enum StepOutcome { Passed, Failed, Pending, Skipped }

public sealed record StepResult(string Keyword, string Text, StepOutcome Outcome);

/// <summary>What ran, in the words it was written in.</summary>
public sealed record ScenarioReport(string Title, IReadOnlyList<StepResult> Steps)
{
    public bool Passed => Steps.All(s => s.Outcome == StepOutcome.Passed);

    /// <summary>
    /// <code>
    /// Scenario: Customer withdraws cash from an account in credit
    ///   Given an account with a balance of 100   ✓
    ///    When the customer requests 20           ✓
    ///    Then the ATM dispenses 20               ✗ failed
    ///     And the account balance is 80          · skipped
    /// </code>
    /// </summary>
    public string Narrative
    {
        get
        {
            const int keywordWidth = 5; // "Given"
            var textWidth = Steps.Count == 0 ? 0 : Steps.Max(s => s.Text.Length);

            var sb = new StringBuilder().Append("Scenario: ").Append(Title);
            foreach (var step in Steps)
            {
                sb.AppendLine()
                  .Append("  ")
                  .Append(step.Keyword.PadLeft(keywordWidth))
                  .Append(' ')
                  .Append(step.Text.PadRight(textWidth))
                  .Append("   ")
                  .Append(Marker(step.Outcome));
            }
            return sb.ToString();
        }
    }

    public override string ToString() => Narrative;

    static string Marker(StepOutcome outcome) => outcome switch
    {
        StepOutcome.Passed => "✓",
        StepOutcome.Failed => "✗ failed",
        StepOutcome.Pending => "? not implemented yet",
        StepOutcome.Skipped => "· skipped",
        _ => "",
    };
}
