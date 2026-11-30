using Xunit;

namespace Prose.Tests;

public class StepTextTests
{
    [Theory]
    [InlineData("Customer_withdraws_cash", "Customer withdraws cash")]
    [InlineData("CustomerWithdrawsCash", "Customer withdraws cash")]
    [InlineData("customer_withdraws_cash_Async", "Customer withdraws cash")]
    [InlineData("CustomerWithdrawsCashAsync", "Customer withdraws cash")]
    [InlineData("An_ATM_with_no_cash", "An ATM with no cash")]
    [InlineData("AnATMWithNoCash", "An ATM with no cash")]
    public void Titles_come_from_member_names(string member, string expected) =>
        Assert.Equal(expected, StepText.Title(member));

    [Fact]
    public void Method_group_uses_the_method_name() =>
        Assert.Equal("a valid card", StepText.For(a_valid_card, "a_valid_card"));

    [Fact]
    public void Async_suffix_is_dropped() =>
        Assert.Equal("the bank is told", StepText.For(the_bank_is_toldAsync, "the_bank_is_toldAsync"));

    [Fact]
    public void Argument_values_go_on_the_end() =>
        Assert.Equal("the customer requests 20", StepText.For((Action<int>)the_customer_requests, null, 20));

    [Fact]
    public void A_word_matching_a_parameter_name_is_replaced_by_its_value() =>
        Assert.Equal("withdrawing 20 pounds from savings",
            StepText.For((Action<int>)withdrawing_amount_pounds_from_savings, null, 20));

    [Fact]
    public void Camel_case_parameter_names_match_runs_of_words() =>
        Assert.Equal("card \"4929\" is reported stolen",
            StepText.For((Action<string>)card_cardNumber_is_reported_stolen, null, "4929"));

    [Fact]
    public void Placed_and_unplaced_arguments_mix() =>
        Assert.Equal("transfer 50 to \"savings\"",
            StepText.For((Action<string, int>)transfer_amount_to, null, "savings", 50));

    [Fact]
    public void Local_functions_use_their_own_name()
    {
        void the_lights_are_off() { }
        Assert.Equal("the lights are off", StepText.For(the_lights_are_off, "the_lights_are_off"));
    }

    [Theory]
    [InlineData("() => the_customer_requests(20)", "the customer requests 20")]
    [InlineData("() => _steps.the_customer_requests(amount: 20)", "the customer requests 20")]
    [InlineData("async () => await the_bank_is_toldAsync().ConfigureAwait(false)", "the bank is told")]
    [InlineData("() => transfer(Money.Of(5, \"GBP\"), \"a, b\")", "transfer Money.Of(5, \"GBP\") \"a, b\"")]
    [InlineData("() => { x++; y++; }", "{ x++; y++; }")]
    public void Lambdas_read_as_their_source_text(string expression, string expected) =>
        Assert.Equal(expected, StepText.FromExpression(expression, []));

    [Fact]
    public void Lambdas_passed_as_steps_use_the_caller_expression()
    {
        var x = 0;
        Action step = () => x++;
        Assert.Equal("x++", StepText.For(step, "() => x++"));
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void Values_are_formatted_for_reading(object? value, string expected) =>
        Assert.Equal(expected, StepText.Format(value));

    public static TheoryData<object?, string> Values => new()
    {
        { null, "null" },
        { "Bob", "\"Bob\"" },
        { true, "true" },
        { 12.5m, "12.5" },
        { new DateTime(2026, 11, 30), "2026-11-30" },
        { new[] { 1, 2, 3 }, "1, 2 and 3" },
        { Array.Empty<int>(), "nothing" },
        { DayOfWeek.Monday, "monday" },
        { ConsoleKey.PageDown, "page down" },
    };

    static void a_valid_card() { }
    static Task the_bank_is_toldAsync() => Task.CompletedTask;
    static void the_customer_requests(int amount) { }
    static void withdrawing_amount_pounds_from_savings(int amount) { }
    static void card_cardNumber_is_reported_stolen(string cardNumber) { }
    static void transfer_amount_to(string account, int amount) { }
}
