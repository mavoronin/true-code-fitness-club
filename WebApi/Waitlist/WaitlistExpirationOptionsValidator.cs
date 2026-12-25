using Microsoft.Extensions.Options;

namespace WebApi.Waitlist;

internal sealed class WaitlistExpirationOptionsValidator : IValidateOptions<WaitlistExpirationOptions>
{
    public ValidateOptionsResult Validate(string? name, WaitlistExpirationOptions options)
    {
        if (name != Options.DefaultName)
        {
            return ValidateOptionsResult.Skip;
        }

        return options.Interval.TotalMilliseconds is >= 1 and < uint.MaxValue
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"WaitlistExpiration:Interval must be at least 1 ms and less than {uint.MaxValue} ms.");
    }
}
