using Common.Messaging;
using FluentValidation;

namespace Application.Shared.Validation;

internal sealed class ValidatedCommandHandler<TCommand, TResponse, THandler>(
    THandler handler,
    IEnumerable<IValidator<TCommand>> validators) : ICommandHandler<TCommand, Result<TResponse>>
    where TCommand : ICommand<Result<TResponse>>
    where THandler : ICommandHandler<TCommand, Result<TResponse>>
{
    public Task<Result<TResponse>> HandleAsync(TCommand command, CancellationToken ct) =>
        RequestValidation.ExecuteAsync(command, validators, handler.HandleAsync, ct);
}
