using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Tests.Bookings;

internal static class BookingRace
{
    internal static async Task<HttpResponseMessage[]> InOrderAsync(
        BookingClub club, long classId, params Func<Task<HttpResponseMessage>>[] requests)
    {
        await using var holder = club.Factory.CreateDb();
        var unit = new UnitOfWork(holder);
        await using var transaction = await unit.BeginTransactionAsync();
        await unit.Class.LockAsync(classId);
        var pending = new List<Task<HttpResponseMessage>>();
        try
        {
            foreach (var request in requests)
            {
                var response = request();
                pending.Add(response);
                await WaitForBlockedAsync(club, pending.Count, response);
            }
        }
        finally
        {
            await transaction.CommitAsync();
        }

        return await Task.WhenAll(pending);
    }

    internal static async Task WaitForBlockedAsync(BookingClub club, int expected, Task operation)
    {
        // решение: запускаем следующий запрос, когда PostgreSQL подтвердил ожидание предыдущего на отдельном соединении.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (await club.Db.Database.SqlQuery<int>($"""
                   SELECT COUNT(*)::int AS "Value" FROM pg_stat_activity
                   WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0
                   """).SingleAsync(limit.Token) < expected)
        {
            operation.IsCompleted.ShouldBeFalse();
            await Task.Delay(10, limit.Token);
        }
    }
}
