using DataAccessLayer;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace WebApi.Tests.Storage;

internal static class DatabaseRace
{
    internal static Task WithConnectionsAsync(Func<ClubDbContext, ClubDbContext, Task> test) =>
        TestDatabase.InNewDatabaseAsync(async first =>
        {
            var options = new DbContextOptionsBuilder<ClubDbContext>()
                .UseNpgsql(first.Database.GetConnectionString())
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
                .Options;
            await using var second = new ClubDbContext(options);
            await first.Database.MigrateAsync();
            await DataAccessLayer.Seeding.DatabaseSeeder.SeedAsync(first);
            first.ChangeTracker.Clear();
            await test(first, second);
        });

    internal static async Task WaitForBlockAsync(ClubDbContext holder, ClubDbContext waiting, Task operation)
    {
        // решение: проверяем реальное ожидание в PostgreSQL. Задержка в процессе не доказывает блокировку.
        var pid = ((NpgsqlConnection)waiting.Database.GetDbConnection()).ProcessID;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!await holder.Database.SqlQuery<bool>(
                   $"SELECT pg_backend_pid() = ANY(pg_blocking_pids({pid})) AS \"Value\"").SingleAsync(limit.Token))
        {
            operation.IsCompleted.ShouldBeFalse();
            await Task.Delay(10, limit.Token);
        }
    }
}
