using Microsoft.Extensions.Options;

namespace WebApi.RateLimiting;

internal sealed class BookingRateLimitOptionsValidator : IValidateOptions<BookingRateLimitOptions>
{
    public ValidateOptionsResult Validate(string? name, BookingRateLimitOptions options)
    {
        if (name != Options.DefaultName)
        {
            return ValidateOptionsResult.Skip;
        }

        var result = new ValidateOptionsResultBuilder();
        if (options.PermitLimit <= 0)
        {
            result.AddError("RateLimit:PermitLimit must be greater than zero.");
        }

        if (options.Window <= TimeSpan.Zero || options.Window.Ticks % TimeSpan.TicksPerMicrosecond != 0)
        {
            result.AddError("RateLimit:Window must be a positive whole number of microseconds.");
        }

        if (string.IsNullOrWhiteSpace(options.KeyPrefix))
        {
            result.AddError("RateLimit:KeyPrefix must not be empty or whitespace.");
        }

        return result.Build();
    }
}
