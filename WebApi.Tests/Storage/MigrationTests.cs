using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace WebApi.Tests.Storage;

[TestClass]
public class MigrationTests
{
    [TestMethod]
    public Task NewDatabaseAndRestartPreserveSeededBookingsAndBalances() =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await db.Database.MigrateAsync();
            await DatabaseSeeder.SeedAsync(db);
            db.ChangeTracker.Clear();
            (await db.Users.CountAsync()).ShouldBe(205);
            (await db.Rooms.CountAsync()).ShouldBe(10);
            (await db.Classes.IgnoreQueryFilters().CountAsync()).ShouldBe(200);
            (await db.Classes.CountAsync()).ShouldBe(184);
            var balances = await db.Passes.OrderBy(x => x.UserId).Select(x => x.RemainingVisits).ToListAsync();
            balances.Count.ShouldBe(205);
            balances.Sum().ShouldBe(4126);

            var bookings = await db.Enrollments.IgnoreQueryFilters().AsNoTracking()
                .Include(x => x.Class).OrderBy(x => x.Id).ToListAsync();
            bookings.Count.ShouldBe(305);
            bookings.GroupBy(x => x.Seats).OrderBy(g => g.Key).Select(g => g.Count()).ShouldBe([96, 145, 64]);
            var cancelled = bookings.Where(x => x.Status == EnrollmentStatus.Cancelled).ToList();
            cancelled.Count.ShouldBe(50);
            cancelled.Sum(x => x.Seats).ShouldBe(101);
            bookings.Except(cancelled).Sum(x => x.Seats).ShouldBe(477);
            foreach (var booking in bookings)
            {
                if (booking.CancelledAt is { } time)
                {
                    var full = booking.Class.IsCancelled || booking.Class.StartsAt - time >= TimeSpan.FromHours(2);
                    booking.RefundedVisits.ShouldBe(full ? booking.Seats : 0);
                }
                else
                {
                    booking.RefundedVisits.ShouldBeNull();
                }
            }

            await db.Database.MigrateAsync();
            await DatabaseSeeder.SeedAsync(db);
            (await db.Passes.OrderBy(x => x.UserId).Select(x => x.RemainingVisits).ToListAsync()).ShouldBe(balances);
            (await db.Enrollments.OrderBy(x => x.Id).Select(x => x.RefundedVisits).ToListAsync())
                .ShouldBe(bookings.Select(x => x.RefundedVisits));
            (await db.WaitlistEntries.AnyAsync()).ShouldBeFalse();
            (await db.IdempotencyRecords.AnyAsync()).ShouldBeFalse();
        });

    [TestMethod]
    public Task UpgradeReconstructsRefundsWithoutRecalculatingBalancesAndCanRollBack() =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            const string initial = "20260922072701_Initial";
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(initial);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO rooms (id, name) VALUES (1, 'Room');
                INSERT INTO users (id, email, password_hash, role, created_at)
                    VALUES (1, 'migration@club.test', '', 'user', now());
                INSERT INTO passes (user_id, remaining_visits, valid_until) VALUES (1, 7, '2027-01-31');
                INSERT INTO classes (id, room_id, title, starts_at, duration_minutes, capacity, is_cancelled)
                    VALUES (1, 1, 'A', '2027-01-01T12:00Z', 30, 10, false),
                           (2, 1, 'B', '2027-01-01T12:00Z', 30, 10, true);
                INSERT INTO enrollments (user_id, class_id, seats, status, created_at, cancelled_at)
                    VALUES (1, 1, 1, 'active', '2027-01-01T07:00Z', NULL),
                           (1, 1, 2, 'cancelled', '2027-01-01T07:00Z', '2027-01-01T09:00Z'),
                           (1, 1, 3, 'cancelled', '2027-01-01T07:00Z', '2027-01-01T10:00Z'),
                           (1, 1, 4, 'cancelled', '2027-01-01T07:00Z', '2027-01-01T10:00:00.000001Z'),
                           (1, 2, 5, 'cancelled', '2027-01-01T07:00Z', '2027-01-01T13:00Z');
                """);

            async Task CheckUpgradeAsync()
            {
                await migrator.MigrateAsync();
                (await db.Enrollments.OrderBy(x => x.Id).Select(x => x.RefundedVisits).ToListAsync())
                    .ShouldBe(new int?[] { null, 2, 3, 0, 5 });
                (await db.Passes.Select(x => x.RemainingVisits).SingleAsync()).ShouldBe(7);
            }

            await CheckUpgradeAsync();
            await migrator.MigrateAsync(initial);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initial]);
            (await db.Database.SqlQuery<bool>($"""
                SELECT to_regclass('waitlist_entries') IS NULL
                    AND to_regclass('idempotency_records') IS NULL
                    AND NOT EXISTS (SELECT FROM information_schema.columns
                        WHERE table_name = 'enrollments' AND column_name = 'refunded_visits') AS "Value"
                """).SingleAsync()).ShouldBeTrue();
            await CheckUpgradeAsync();
        });
}
