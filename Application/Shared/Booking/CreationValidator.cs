using FluentValidation;

namespace Application.Shared.Booking;

internal abstract class CreationValidator<T> : AbstractValidator<T> where T : ICreationRequest
{
    protected CreationValidator()
    {
        RuleFor(x => x.Seats).GreaterThan(0);
        RuleFor(x => x.Key).NotEmpty();
    }
}
