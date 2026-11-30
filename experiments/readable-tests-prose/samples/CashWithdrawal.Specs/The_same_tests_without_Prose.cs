using Xunit;

namespace CashWithdrawal;

// For comparison: the first two scenarios from Withdrawing_cash, as most of us write them today.
// Same assertions, same coverage — but you read the code to find out what the behaviour is,
// and when one fails you get "Assert.Equal() Failure: Expected 80, Actual 100" and a line number.
public class The_same_tests_without_Prose
{
    [Fact]
    public void Withdraw_AccountInCredit_DispensesCashAndDebitsAccount()
    {
        // Arrange
        var account = new Account(100m);
        var card = new Card(account);
        var atm = new Atm(500m);

        // Act
        var result = atm.Withdraw(card, 20m);

        // Assert
        Assert.Equal(Rejection.None, result);
        Assert.Equal(20m, atm.Dispensed);
        Assert.Equal(80m, account.Balance);
    }

    [Fact]
    public void Withdraw_AmountExceedsBalance_ReturnsInsufficientFunds()
    {
        var account = new Account(10m);
        var atm = new Atm(500m);

        var result = atm.Withdraw(new Card(account), 20m);

        Assert.Equal(Rejection.InsufficientFunds, result);
        Assert.Equal(0m, atm.Dispensed);
        Assert.Equal(10m, account.Balance);
    }
}
