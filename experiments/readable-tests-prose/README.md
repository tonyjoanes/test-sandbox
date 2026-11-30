# Prose — .NET tests that read like sentences

A tiny library (~400 hand-written lines plus generated keyword overloads, no dependencies) for writing tests as Given/When/Then sentences
**in the test itself** — no `.feature` files, no step-binding attributes, no regexes, no base class.
It runs inside xUnit, MSTest or NUnit as an ordinary test.

```csharp
[Fact]
public async Task Customer_withdraws_cash_from_an_account_in_credit() =>
    await Given(an_account_with_a_balance_of, 100m)
         .And(a_valid_card)
         .And(an_ATM_holding, 500m)
         .When(the_customer_requests, 20m)
         .Then(the_ATM_dispenses, 20m)
         .And(the_account_balance_is, 80m);

void an_account_with_a_balance_of(decimal amount) => _account = new Account(amount);
void the_account_balance_is(decimal amount)       => Assert.Equal(amount, _account.Balance);
// ...
```

Steps are plain private methods named as sentences. The sentence *is* the method name, so there
is nothing to keep in sync — rename the method and the narrative follows.

## What you get when it fails

The failure message is the story — which sentence failed, which passed, which never ran — then
the assertion library's own message (kept as the `InnerException`, stack trace intact):

```
Prose.ScenarioFailedException : Scenario: Customer withdraws cash from an account in credit
  Given an account with a balance of 100   ✓
    And a valid card                       ✓
    And an ATM holding 500                 ✓
   When the customer requests 20           ✓
   Then the ATM dispenses 20               ✓
    And the account balance is 80          ✗ failed

EqualException: Assert.Equal() Failure: Values differ
Expected: 80
Actual:   100
```

(That's real output — captured by commenting out the debit in `Atm.cs`.) Passing scenarios write
the same narrative to the test's output, so the test run doubles as living documentation.

Compare [`The_same_tests_without_Prose.cs`](samples/CashWithdrawal.Specs/The_same_tests_without_Prose.cs)
— same assertions, written Arrange/Act/Assert.

## How the sentences are made

| You write | It reads |
|---|---|
| `Given(a_valid_card)` | `Given a valid card` |
| `When(the_customer_requests, 20m)` | `When the customer requests 20` |
| `When(the_customer_requests, amount)` in a `[Theory]` | the **row's value**, e.g. `When the customer requests 50` |
| `Then(the_request_is_refused_because, Rejection.InsufficientFunds)` | `Then the request is refused because insufficient funds` |
| `void withdrawing_amount_pounds(decimal amount)` with 20 | `withdrawing 20 pounds` — a word matching a parameter name is replaced by its value |
| `Given(an_ATM_holding, 500m)` | `an ATM holding 500` — acronyms keep their case |
| `async Task the_bank_is_told_about_itAsync()` | `the bank is told about it` — async steps just work |
| a local function `void the_lights_are_off()` | `the lights are off` |
| `Given(() => _steps.load(count: 3))` | `load 3` — lambdas use their source text via `[CallerArgumentExpression]` |
| `Given("a customer called \"Ann\"", () => ...)` | exactly what you wrote |

The scenario title is the test method's name (`[CallerMemberName]`), humanised. Use
`Scenario.Titled("...").Given(...)` for something else. Steps throwing `NotImplementedException`
show as `? not implemented yet`, so you can write the sentences first and fill them in.

Prefer the method-group form (`When(step, arg)`) over lambdas: it gets real values and parameter
placeholders. Lambdas only have the source text, so a `[Theory]` lambda shows `amount`, not `50`.

## Using it

```csharp
using static Prose.Steps;
[assembly: CaptureConsole]   // xUnit v3 only — so narratives land in each test's output
```

Then make the test `async Task` and `await` the chain. **Nothing runs until it's awaited** — a
chain in a `void` test that isn't awaited silently does nothing. (A Roslyn analyzer to flag that is
the obvious next addition.)

Settings: `ProseSettings.Output` (where narratives go; default console) and
`ProseSettings.PassThrough` (exceptions rethrown untouched — by default the frameworks' skip /
inconclusive / ignore signals, so `Assert.Skip` etc. still behave).

## Haven't SpecFlow / NBehave already solved this?

Fair question, so here's the honest landscape:

- **SpecFlow** is end-of-life; **Reqnroll** is its maintained fork. Both are built around
  `.feature` files plus binding classes — exactly the overhead this avoids. Worth it when
  non-developers genuinely author or sign off the Gherkin; overhead when they don't.
- **NBehave** is long dormant.
- **TestStack.BDDfy** is the closest relative and worth looking at: in-code, reads method names,
  and its fluent API captures argument values via expression trees. Differences here: steps are
  method groups (no `x => x.` noise), async steps are first-class, no base class or conventions to
  learn, and the narrative is *in the failure message* rather than only in a separate report.
- **LightBDD** is in-code too, with excellent HTML reports, but asks for its own base classes,
  attributes and per-framework integration packages.

Prose's bet is that most teams want BDD-style *readability* rather than BDD *tooling*, and that
modern C# (`[CallerArgumentExpression]`, `[CallerMemberName]`, method-group inference) now makes
that achievable in a few hundred lines you own outright.

## Layout

```
src/Prose/                   the library
  StepText.cs                code → sentence (names, values, placeholders, lambda text)
  ScenarioRunner.cs          runs steps, stops at first failure, skips the rest
  ScenarioReport.cs          the narrative
  *.g.cs                     Given/And/But/When/Then overloads — generated by tools/generate-steps.sh
tests/Prose.Tests/           the library's own tests (written with Prose where it helps)
samples/CashWithdrawal.Specs a worked example on a tiny ATM domain, plus the same tests without Prose
```

## Running it

```bash
dotnet test --solution Prose.slnx     # .NET 10 SDK; 45 tests
```

## Not done yet (deliberately)

- An analyzer for un-awaited scenarios (see above).
- An HTML/Markdown report aggregated across a run (the `ScenarioReport` objects already hold everything).
- Steps with more than three arguments (regenerate with a higher arity if you need it — though a
  step needing four arguments is usually two sentences).
- Packaging to NuGet.
