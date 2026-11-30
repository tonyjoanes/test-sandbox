using Xunit;
using static Prose.Steps;

namespace Prose.Tests;

public class ScenarioTests
{
    readonly List<string> _ran = [];

    [Fact]
    public async Task Steps_run_in_order_and_the_title_comes_from_the_test_name()
    {
        var report = await Given(first)
            .And(second)
            .When(third)
            .Then(fourth)
            .But(fifth);

        Assert.Equal(["first", "second", "third", "fourth", "fifth"], _ran);
        Assert.Equal("Steps run in order and the title comes from the test name", report.Title);
        Assert.True(report.Passed);
    }

    [Fact]
    public async Task A_scenario_can_start_with_an_action() =>
        Assert.Equal("When", (await When(first).Then(second)).Steps[0].Keyword);

    [Fact]
    public async Task Async_steps_are_awaited()
    {
        await Given(slow_first).Then(second);
        Assert.Equal(["slow first", "second"], _ran);
    }

    [Fact]
    public async Task Explicit_text_wins()
    {
        var report = await Given("a customer called \"Ann\"", () => { }).Then("all is well", () => Task.CompletedTask);
        Assert.Equal(["a customer called \"Ann\"", "all is well"], report.Steps.Select(s => s.Text));
    }

    [Fact]
    public async Task A_failing_step_stops_the_scenario_and_the_rest_are_skipped()
    {
        var failure = await Assert.ThrowsAsync<ScenarioFailedException>(async () =>
            await Given(first).When(it_breaks).Then(second));

        Assert.Equal(["first"], _ran);
        Assert.Equal([StepOutcome.Passed, StepOutcome.Failed, StepOutcome.Skipped],
            failure.Report.Steps.Select(s => s.Outcome));
        Assert.IsType<InvalidOperationException>(failure.InnerException);
    }

    [Fact]
    public async Task The_failure_message_is_the_story_of_what_happened()
    {
        var failure = await Assert.ThrowsAsync<ScenarioFailedException>(async () =>
            await Given(an_account_with_a_balance_of, 100)
                 .When(the_customer_withdraws, 20)
                 .Then(the_balance_is, 80)
                 .And(a_receipt_is_printed));

        var expected = string.Join(Environment.NewLine,
            "Scenario: The failure message is the story of what happened",
            "  Given an account with a balance of 100   ✓",
            "   When the customer withdraws 20          ✓",
            "   Then the balance is 80                  ✗ failed",
            "    And a receipt is printed               · skipped",
            "",
            "EqualException: Assert.Equal() Failure: Values differ",
            "Expected: 80",
            "Actual:   100");

        Assert.Equal(expected, failure.Message);
    }

    [Fact]
    public async Task A_step_that_throws_NotImplementedException_is_marked_as_not_written_yet()
    {
        var failure = await Assert.ThrowsAsync<ScenarioFailedException>(async () =>
            await Given(first).Then(something_not_written_yet));

        Assert.Equal(StepOutcome.Pending, failure.Report.Steps[1].Outcome);
        Assert.Contains("something not written yet   ? not implemented yet", failure.Message);
    }

    [Fact]
    public async Task Framework_skip_signals_pass_straight_through() =>
        await Assert.ThrowsAsync<FakeSkipException>(async () => await Given(first).Then(skips));

    [Fact]
    public async Task Theory_values_appear_in_the_narrative()
    {
        foreach (var amount in new[] { 5, 10 })
        {
            var report = await Given(an_account_with_a_balance_of, amount);
            Assert.Equal($"an account with a balance of {amount}", report.Steps[0].Text);
        }
    }

    [Fact]
    public async Task Nothing_runs_until_the_scenario_is_awaited()
    {
        var scenario = Given(first);
        Assert.Empty(_ran);
        await scenario;
        Assert.Equal(["first"], _ran);
    }

    // ---- steps ----
    int _balance;

    void first() => _ran.Add("first");
    void second() => _ran.Add("second");
    void third() => _ran.Add("third");
    void fourth() => _ran.Add("fourth");
    void fifth() => _ran.Add("fifth");
    async Task slow_first() { await Task.Delay(10); _ran.Add("slow first"); }
    void it_breaks() => throw new InvalidOperationException("boom");
    void something_not_written_yet() => throw new NotImplementedException();
    void skips() => throw new FakeSkipException();
    void an_account_with_a_balance_of(int amount) => _balance = amount;
    void the_customer_withdraws(int amount) { /* bug: forgot to debit */ }
    void the_balance_is(int amount) => Assert.Equal(amount, _balance);
    void a_receipt_is_printed() => _ran.Add("receipt");

    sealed class FakeSkipException : Exception;
}
