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

    private static IServiceCollection CreateServices(IConfiguration configuration) =>
        new ServiceCollection()
            .AddLogging()
            .AddMetrics()
            .AddSingleton(configuration)
            .AddProblemDetails()
            .AddBookingRateLimiting();
}
