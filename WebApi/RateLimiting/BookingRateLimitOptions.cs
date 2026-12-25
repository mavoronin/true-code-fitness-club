namespace WebApi.RateLimiting;

public sealed class BookingRateLimitOptions
{
    public int PermitLimit { get; init; } = 60;

    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(1);

    public string KeyPrefix { get; init; } = "fitness-club:rate:";
}
