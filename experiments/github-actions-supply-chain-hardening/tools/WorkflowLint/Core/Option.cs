namespace WorkflowLint.Core;

/// <summary>A value that may be missing, used instead of null.</summary>
public readonly record struct Option<T>
{
    private readonly T _value;

    private Option(T value)
    {
        _value = value;
        IsSome = true;
    }

    public bool IsSome { get; }

    public static Option<T> None => default;

    public static Option<T> Some(T value) => new(value);

    public TResult Match<TResult>(Func<T, TResult> some, Func<TResult> none) => IsSome ? some(_value) : none();

    public Option<TResult> Map<TResult>(Func<T, TResult> map) => IsSome ? Option<TResult>.Some(map(_value)) : Option<TResult>.None;

    public Option<TResult> Bind<TResult>(Func<T, Option<TResult>> bind) => IsSome ? bind(_value) : Option<TResult>.None;

    public T GetOrElse(T fallback) => IsSome ? _value : fallback;

    public IEnumerable<T> AsEnumerable() => IsSome ? [_value] : [];
}

public static class Option
{
    public static Option<T> Some<T>(T value) => Option<T>.Some(value);
}
