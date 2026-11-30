namespace CashWithdrawal;

// The thing under test. Deliberately small: the interesting part of this sample is the specs.

public sealed class Account(decimal balance)
{
    public decimal Balance { get; private set; } = balance;

    public void Debit(decimal amount) => Balance -= amount;
}

public sealed class Card(Account account)
{
    public Account Account { get; } = account;
    public bool ReportedStolen { get; set; }
}

public enum Rejection { None, InsufficientFunds, CardRetained, OutOfCash }

public sealed class Atm(decimal cashInMachine)
{
    public decimal CashInMachine { get; private set; } = cashInMachine;
    public decimal Dispensed { get; private set; }
    public Card? RetainedCard { get; private set; }

    public Rejection Withdraw(Card card, decimal amount)
    {
        if (card.ReportedStolen)
        {
            RetainedCard = card;
            return Rejection.CardRetained;
        }
        if (amount > card.Account.Balance) return Rejection.InsufficientFunds;
        if (amount > CashInMachine) return Rejection.OutOfCash;

        card.Account.Debit(amount);
        CashInMachine -= amount;
        Dispensed = amount;
        return Rejection.None;
    }

    public Task<bool> NotifyBankAsync(Card card) => Task.FromResult(card.ReportedStolen);
}
