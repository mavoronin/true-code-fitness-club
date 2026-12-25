using FluentValidation;

namespace Application.Schedule.GetSchedule;

internal sealed class GetScheduleValidator : AbstractValidator<GetScheduleQuery>
{
    public GetScheduleValidator()
    {
        RuleFor(x => x.To).GreaterThan(x => x.From);
        RuleFor(x => x.Limit).InclusiveBetween(1, 100);
    }
}
