using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace WebApi.RateLimiting;

public static class BookingRateLimitingExtensions
{
    public static IServiceCollection AddBookingRateLimiting(this IServiceCollection services)
    {
        services.AddOptionsWithValidateOnStart<BookingRateLimitOptions, BookingRateLimitOptionsValidator>()
            .BindConfiguration("RateLimit");

        services.AddRateLimiter();
        services.AddOptions<RateLimiterOptions>()
            .Configure<IConnectionMultiplexer, IOptions<BookingRateLimitOptions>>((options, redis, limits) =>
                options.AddPolicy(BookingRateLimitPolicy.Name,
                    new BookingRateLimitPolicy(redis.GetDatabase(), limits.Value, TimeProvider.System)));

        return services;
    }
}
