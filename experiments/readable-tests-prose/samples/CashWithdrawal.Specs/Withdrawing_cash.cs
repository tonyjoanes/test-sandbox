using Xunit;
using static Prose.Steps;

[assembly: CaptureConsole] // so each scenario's narrative lands in that test's output

namespace CashWithdrawal;

// The test reads top to bottom as the behaviour. The steps below it are ordinary private
// methods — named as sentences, so there is nothing to keep in sync with them.
public class Withdrawing_cash
{
    [Fact]
    public async Task Customer_withdraws_cash_from_an_account_in_credit() =>
        await Given(an_account_with_a_balance_of, 100m)
             .And(a_valid_card)
             .And(an_ATM_holding, 500m)
             .When(the_customer_requests, 20m)
             .Then(the_ATM_dispenses, 20m)
             .And(the_account_balance_is, 80m);

    [Theory]
    [InlineData(100, 20, 80)]
    [InlineData(50, 50, 0)]
    public async Task The_balance_goes_down_by_the_amount_withdrawn(decimal balance, decimal amount, decimal remaining) =>
        await Given(an_account_with_a_balance_of, balance)   // the narrative shows the row's values, not "balance"
             .And(a_valid_card)
             .And(an_ATM_holding, 500m)
             .When(the_customer_requests, amount)
             .Then(the_account_balance_is, remaining);

    [Fact]
    public async Task Customer_cannot_take_out_more_than_they_have() =>
        await Given(an_account_with_a_balance_of, 10m)
             .And(a_valid_card)
             .And(an_ATM_holding, 500m)
             .When(the_customer_requests, 20m)
             .Then(the_request_is_refused_because, Rejection.InsufficientFunds)
             .And(nothing_is_dispensed)
             .And(the_account_balance_is, 10m);

    [Fact]
    public async Task A_stolen_card_is_kept_by_the_machine() =>
        await Given(an_account_with_a_balance_of, 100m)
             .And(a_card_that_has_been_reported_stolen)
             .And(an_ATM_holding, 500m)
             .When(the_customer_requests, 20m)
             .Then(the_card_is_retained)
             .And(the_bank_is_told_about_it)      // an async step reads exactly like a sync one
             .But(nothing_is_dispensed);

    // ---- steps -------------------------------------------------------------------------------

    Account _account = null!;
    Card _card = null!;
    Atm _atm = null!;
    Rejection _outcome;

    void an_account_with_a_balance_of(decimal amount) => _account = new Account(amount);

    void a_valid_card() => _card = new Card(_account);

    void a_card_that_has_been_reported_stolen() => _card = new Card(_account) { ReportedStolen = true };

    void an_ATM_holding(decimal cash) => _atm = new Atm(cash);

    void the_customer_requests(decimal amount) => _outcome = _atm.Withdraw(_card, amount);

    void the_ATM_dispenses(decimal amount) => Assert.Equal(amount, _atm.Dispensed);

    void nothing_is_dispensed() => Assert.Equal(0m, _atm.Dispensed);

    void the_account_balance_is(decimal amount) => Assert.Equal(amount, _account.Balance);

    void the_request_is_refused_because(Rejection reason) => Assert.Equal(reason, _outcome);

    void the_card_is_retained() => Assert.Same(_card, _atm.RetainedCard);

    async Task the_bank_is_told_about_it() => Assert.True(await _atm.NotifyBankAsync(_card));
}
