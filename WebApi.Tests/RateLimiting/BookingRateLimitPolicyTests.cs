using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using WebApi.RateLimiting;

namespace WebApi.Tests.RateLimiting;

[TestClass]
public class BookingRateLimitPolicyTests
{
    [TestMethod]
    public void DefaultsAllowSixtyRequestsPerMinute()
    {
        using var services = CreateServices(new ConfigurationBuilder().Build()).BuildServiceProvider();
        var options = services.GetRequiredService<IOptions<BookingRateLimitOptions>>().Value;

        options.PermitLimit.ShouldBe(60);
        options.Window.ShouldBe(TimeSpan.FromMinutes(1));
        options.KeyPrefix.ShouldNotBeNullOrWhiteSpace();
    }

    [TestMethod]
    [DataRow("PermitLimit", "0")]
    [DataRow("Window", "00:00:00")]
    [DataRow("Window", "00:00:00.0000001")]
    [DataRow("KeyPrefix", " ")]
    public void InvalidConfigurationFailsValidation(string name, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimit:" + name] = value
        }).Build();
        using var services = CreateServices(configuration).BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() =>
            services.GetRequiredService<IOptions<BookingRateLimitOptions>>().Value);
    }

    [TestMethod]
    public void StartupReportsAllInvalidRateLimitSettings()
    {
        var settings = new Dictionary<string, string?>
        {
            ["RateLimit:PermitLimit"] = "0",
            ["RateLimit:Window"] = "00:00:00.0000001",
            ["RateLimit:KeyPrefix"] = " "
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var services = CreateServices(configuration).BuildServiceProvider();
        var startup = services.GetRequiredService<IStartupValidator>();

        var error = Should.Throw<OptionsValidationException>(startup.Validate);
        error.Failures.Count().ShouldBe(settings.Count);
        foreach (var key in settings.Keys)
        {
            error.Message.ShouldContain(key);
        }
    }

    [TestMethod]
    public async Task ScheduleAppliesTheConfiguredLimitAndWindow()
    {
        await using var factory = new ApiApplicationFactory();
        await using var app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RateLimit:PermitLimit"] = "1",
                    ["RateLimit:Window"] = "00:00:30"
                })));
        const string email = "user001@club.test";
        using var member = await factory.LoginAsync(email);
        using var client = app.CreateClient();
        const string path = "/schedule?from=2030-03-07T10:00Z&to=2030-03-08T10:00Z";

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var anonymous = await client.GetAsync(path);
            anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        client.DefaultRequestHeaders.Authorization = member.DefaultRequestHeaders.Authorization;
        using var first = await client.GetAsync(path);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var denied = await client.GetAsync(path);
        await denied.ReadProblemAsync(HttpStatusCode.TooManyRequests);

        await using var db = factory.CreateDb();
        var userId = await db.Users.Where(x => x.Email == email).Select(x => x.Id).SingleAsync();
        var key = factory.RedisPrefix + userId;
        var database = app.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var entry = (await database.SortedSetRangeByRankWithScoresAsync(key)).Single();
        ((long)await database.ExecuteAsync("PEXPIRETIME", key)).ShouldBe(((long)entry.Score + 999) / 1000 + 30_000);
    }

    private static IServiceCollection CreateServices(IConfiguration configuration) =>
        new ServiceCollection()
            .AddLogging()
            .AddMetrics()
            .AddSingleton(configuration)
            .AddProblemDetails()
            .AddBookingRateLimiting();
}
