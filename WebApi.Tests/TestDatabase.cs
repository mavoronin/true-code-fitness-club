using DataAccessLayer;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using StackExchange.Redis;

namespace WebApi.Tests;

[TestClass]
public static class TestDatabase
{
    private const string DefaultServerConnectionString =
        "Host=localhost;Port=5433;Database=postgres;Username=club;Password=club";

    private const string DefaultRedisConnectionString = "localhost:6380,defaultDatabase=1";

    private static readonly string ServerConnectionString =
        Environment.GetEnvironmentVariable("TEST_POSTGRES") ?? DefaultServerConnectionString;

    public static string PostgresConnectionString { get; private set; } = null!;

    public static string RedisConnectionString { get; private set; } = null!;

    public static string RedisPrefix { get; } = $"club_tests:{Guid.NewGuid():N}:";

    [AssemblyInitialize]
    public static async Task InitializeAsync(TestContext testContext)
    {
        RedisConnectionString =
            Environment.GetEnvironmentVariable("TEST_REDIS") ?? DefaultRedisConnectionString;

        PostgresConnectionString = await CreateDatabaseAsync();
    }

    internal static async Task InNewDatabaseAsync(Func<ClubDbContext, Task> test)
    {
        var connectionString = await CreateDatabaseAsync();
        try
        {
            var options = new DbContextOptionsBuilder<ClubDbContext>().UseNpgsql(connectionString).Options;
            await using var db = new ClubDbContext(options);
            await test(db);
        }
        finally
        {
            await DropDatabaseAsync(connectionString);
        }
    }

    private static async Task<string> CreateDatabaseAsync()
    {
        var databaseName = $"club_tests_{Guid.NewGuid():N}";

        await using var connection = new NpgsqlConnection(ServerConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE \"{databaseName}\"";
        await command.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(ServerConnectionString) { Database = databaseName }.ConnectionString;
    }

    private static async Task DeleteRunKeysAsync()
    {
        using var connection = await ConnectionMultiplexer.ConnectAsync(RedisConnectionString);
        var database = connection.GetDatabase();

        foreach (var endpoint in connection.GetEndPoints())
        {
            var server = connection.GetServer(endpoint);
            if (server.IsReplica)
            {
                continue;
            }

            await foreach (var key in server.KeysAsync(database.Database, RedisPrefix + "*"))
            {
                await database.KeyDeleteAsync(key);
            }
        }
    }

    [AssemblyCleanup]
    public static async Task CleanupAsync()
    {
        if (PostgresConnectionString == null)
        {
            return;
        }

        try
        {
            await DeleteRunKeysAsync();
        }
        finally
        {
            await DropDatabaseAsync(PostgresConnectionString);
        }
    }

    private static async Task DropDatabaseAsync(string connectionString)
    {
        await using var testConnection = new NpgsqlConnection(connectionString);
        NpgsqlConnection.ClearPool(testConnection);

        await using var connection = new NpgsqlConnection(ServerConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{testConnection.Database}\" WITH (FORCE)";
        await command.ExecuteNonQueryAsync();
    }
}
