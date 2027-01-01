using Sample.Greetings;

namespace Sample.Greetings.Tests;

public class GreetingTests
{
    [Fact]
    public void Greets_a_named_person() => Assert.Equal("Hello, Tony!", Greeting.For(" Tony "));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Greets_a_stranger_when_no_name_is_given(string name) =>
        Assert.Equal("Hello, stranger!", Greeting.For(name));
}
