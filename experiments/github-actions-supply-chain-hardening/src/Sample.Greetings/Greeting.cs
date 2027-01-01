namespace Sample.Greetings;

/// <summary>The thing the sample workflows build. Pure and boring on purpose.</summary>
public static class Greeting
{
    public static string For(string name) =>
        string.IsNullOrWhiteSpace(name) ? "Hello, stranger!" : $"Hello, {name.Trim()}!";
}
