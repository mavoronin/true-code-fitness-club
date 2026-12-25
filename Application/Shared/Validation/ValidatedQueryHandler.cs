using Common.Messaging;
using FluentValidation;

namespace Application.Shared.Validation;

internal sealed class ValidatedQueryHandler<TQuery, TResponse, THandler>(
    THandler handler,
    IEnumerable<IValidator<TQuery>> validators) : IQueryHandler<TQuery, Result<TResponse>>
    where TQuery : IQuery<Result<TResponse>>
    where THandler : IQueryHandler<TQuery, Result<TResponse>>
{
    public Task<Result<TResponse>> HandleAsync(TQuery query, CancellationToken ct) =>
        RequestValidation.ExecuteAsync(query, validators, handler.HandleAsync, ct);
}
