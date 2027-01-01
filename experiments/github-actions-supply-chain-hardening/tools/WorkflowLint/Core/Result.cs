using System.Diagnostics;

namespace WorkflowLint.Core;

/// <summary>An outcome that either succeeded with a value or failed with an error value. No exceptions for expected failures.</summary>
public abstract record Result<T, TError>
{
    private Result()
    {
    }

    public sealed record Ok(T Value) : Result<T, TError>;

    public sealed record Error(TError Value) : Result<T, TError>;

    public TResult Match<TResult>(Func<T, TResult> ok, Func<TError, TResult> error) => this switch
    {
        Ok success => ok(success.Value),
        Error failure => error(failure.Value),
        _ => throw new UnreachableException(),
    };
}
