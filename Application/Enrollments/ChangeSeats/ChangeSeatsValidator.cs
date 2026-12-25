using FluentValidation;

namespace Application.Enrollments.ChangeSeats;

internal sealed class ChangeSeatsValidator : AbstractValidator<ChangeSeatsCommand>
{
    public ChangeSeatsValidator()
    {
        RuleFor(x => x.Seats).GreaterThan(0);
    }
}
