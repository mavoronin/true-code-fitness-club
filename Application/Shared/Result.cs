namespace Application.Shared;

public abstract record Result<T>
{
    private Result()
    {
    }

    public sealed record Success(T Value) : Result<T>;

    public sealed record Invalid(IDictionary<string, string[]> Errors) : Result<T>;

    public abstract record Failure : Result<T>;

    public sealed record NotFound : Failure;

    public sealed record Conflict(string Reason) : Failure;
}
