using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace WebApi.Tests;

internal static class ApiTestExtensions
{
    public static ClubDbContext CreateDb(this ApiApplicationFactory factory)
    {
        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Postgres");
        return new ClubDbContext(new DbContextOptionsBuilder<ClubDbContext>().UseNpgsql(connectionString).Options);
    }

    public static async Task<HttpClient> LoginAsync(this ApiApplicationFactory factory, string email)
    {
        var client = factory.CreateClient();
        try
        {
            using var response = await client.PostAsJsonAsync("/auth/login",
                new { email, password = DatabaseSeeder.DefaultPassword });
            var login = await response.ReadJsonAsync(HttpStatusCode.OK);
            login.ShouldHaveFields("accessToken", "expiresAt");
            login.GetProperty("expiresAt").GetDateTime().ShouldBeGreaterThan(DateTime.UtcNow);
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        response.StatusCode.ShouldBe(expected);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<JsonElement> ReadProblemAsync(this HttpResponseMessage response, HttpStatusCode expected,
        string? reason = null)
    {
        var problem = await response.ReadJsonAsync(expected);
        problem.GetProperty("status").GetInt32().ShouldBe((int)expected);
        problem.GetProperty("title").GetString().ShouldNotBeNullOrWhiteSpace();
        if (expected == HttpStatusCode.Conflict)
        {
            problem.GetProperty("reason").GetString().ShouldBe(reason);
        }
        else
        {
            problem.TryGetProperty("reason", out _).ShouldBeFalse();
        }

        return problem;
    }

    public static void ShouldHaveFields(this JsonElement json, params string[] names)
    {
        json.ValueKind.ShouldBe(JsonValueKind.Object);
        json.EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal).ShouldBe(names.Order(StringComparer.Ordinal));
    }
}
