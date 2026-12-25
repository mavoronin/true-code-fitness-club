using FluentValidation;

namespace Application.Analytics.GetRoomLoad;

internal sealed class GetRoomLoadValidator : AbstractValidator<GetRoomLoadQuery>
{
    public GetRoomLoadValidator()
    {
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From);
    }
}
