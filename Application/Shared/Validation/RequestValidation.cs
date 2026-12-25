using FluentValidation;
using FluentValidation.Results;

namespace Application.Shared.Validation;

internal static class RequestValidation
{
    public static async Task<Result<TResponse>> ExecuteAsync<TRequest, TResponse>(
        TRequest request,
        IEnumerable<IValidator<TRequest>> validators,
        Func<TRequest, CancellationToken, Task<Result<TResponse>>> handle,
        CancellationToken ct)
    {
        var failures = new List<ValidationFailure>();
        foreach (var validator in validators)
        {
            // решение: отдельный контекст не переносит ошибки и данные между валидаторами одного запроса.
            var result = await validator.ValidateAsync(new ValidationContext<TRequest>(request), ct);
            failures.AddRange(result.Errors);
        }

        if (failures.Count != 0)
        {
            return new Result<TResponse>.Invalid(new ValidationResult(failures).ToDictionary());
        }

        return await handle(request, ct);
    }
}
