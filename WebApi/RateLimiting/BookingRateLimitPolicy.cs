using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using StackExchange.Redis;

namespace WebApi.RateLimiting;

public sealed class BookingRateLimitPolicy(
    IDatabaseAsync database,
    BookingRateLimitOptions options,
    TimeProvider clock) : IRateLimiterPolicy<string>
{
    public const string Name = "booking";

    public RateLimitPartition<string> GetPartition(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        var userId = long.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);
        var key = options.KeyPrefix + userId.ToString(CultureInfo.InvariantCulture);
        return RateLimitPartition.Get(key, id => new RedisSlidingWindowRateLimiter(database, id, options, clock));
    }

    public Func<OnRejectedContext, CancellationToken, ValueTask> OnRejected => static (context, _) =>
    {
        // решение: если проверить лимит не удалось, код 503 отличает сбой от исчерпания бюджета.
        var exhausted = context.Lease.TryGetMetadata(RedisSlidingWindowRateLimiter.LimitExceeded, out var exceeded)
                        && exceeded;
        var status = exhausted ? StatusCodes.Status429TooManyRequests : StatusCodes.Status503ServiceUnavailable;
        return new ValueTask(Results.Problem(statusCode: status).ExecuteAsync(context.HttpContext));
    };
}
