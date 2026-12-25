using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace WebApi.Tests;

public class ApiApplicationFactory : WebApplicationFactory<Program>
{
    public FakeTimeProvider Clock { get; init; } = new(DateTimeOffset.UtcNow);

    public string PostgresConnectionString { get; init; } = TestDatabase.PostgresConnectionString;

    public string RedisPrefix { get; init; } = $"{TestDatabase.RedisPrefix}{Guid.NewGuid():N}:";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = PostgresConnectionString,
                ["ConnectionStrings:Redis"] = TestDatabase.RedisConnectionString,
                ["RateLimit:KeyPrefix"] = RedisPrefix
            });
        });
    }
}
