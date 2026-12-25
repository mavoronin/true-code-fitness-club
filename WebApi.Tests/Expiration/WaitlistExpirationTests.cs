using Application.Shared;
using Application.Waitlist.ExpireWaitlist;
using Application.Waitlist.FindExpirationCandidates;
using Common.Messaging;
using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using WebApi.Tests.Storage;
using WebApi.Waitlist;

namespace WebApi.Tests.Expiration;

[TestClass]
public class WaitlistExpirationTests
{
    private static readonly DateTime Start = new(2031, 1, 5, 12, 0, 0, DateTimeKind.Utc);

    private const long TimerLimitTicks = uint.MaxValue * TimeSpan.TicksPerMillisecond;

    [TestMethod]
    [DataRow(TimeSpan.TicksPerMillisecond - 1, false)]
    [DataRow(TimeSpan.TicksPerMillisecond, true)]
    [DataRow(TimerLimitTicks - 1, true)]
    [DataRow(TimerLimitTicks, false)]
    public void StartupChecksExpirationIntervalBoundaries(long ticks, bool valid)
    {
        const string key = "WaitlistExpiration:Interval";
        var interval = TimeSpan.FromTicks(ticks);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [key] = interval.ToString("c") }).Build();
        using var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddWaitlistExpiration()
            .BuildServiceProvider();
        var startup = services.GetRequiredService<IStartupValidator>();

        if (valid)
        {
            startup.Validate();
            services.GetRequiredService<IOptions<WaitlistExpirationOptions>>().Value.Interval.ShouldBe(interval);
        }
        else
        {
            Should.Throw<OptionsValidationException>(startup.Validate).Message.ShouldContain(key);
        }
    }

    [TestMethod]
    [DataRow(null, 60)]
    [DataRow("00:00:07", 7)]
    public Task TimerUsesTheConfiguredIntervalAndRechecksOnEveryTick(string? interval, int seconds) =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await using var factory = CreateFactory(db);
            var app = interval == null ? factory : factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["WaitlistExpiration:Interval"] = interval
                    })));

            var period = TimeSpan.FromSeconds(seconds);
            app.Services.GetRequiredService<IOptions<WaitlistExpirationOptions>>().Value.Interval.ShouldBe(period);
            var lessons = await PrepareClassesAsync(db, 3);
            lessons[0].StartsAt = Start.AddDays(-1);
            lessons[1].StartsAt = Start + period;
            lessons[2].StartsAt = lessons[1].StartsAt.AddMicroseconds(1);
            await db.SaveChangesAsync();

            factory.Clock.Advance(period - TimeSpan.FromMilliseconds(1));
            (await db.WaitlistEntries.CountAsync(x => x.Status == WaitlistStatus.Waiting)).ShouldBe(3);
            factory.Clock.Advance(TimeSpan.FromMilliseconds(1));
            await WaitUntilAsync(() => db.WaitlistEntries.AnyAsync(x =>
                x.ClassId == lessons[1].Id && x.Status == WaitlistStatus.Expired));
            (await StatusesAsync(db)).ShouldBe([WaitlistStatus.Expired, WaitlistStatus.Expired, WaitlistStatus.Waiting]);

            factory.Clock.Advance(period);
            await WaitUntilAsync(() => db.WaitlistEntries.AllAsync(x => x.Status == WaitlistStatus.Expired));
            await using var scope = app.Services.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ExpireWaitlistCommand, Result<int>>>();
            (await handler.HandleAsync(new ExpireWaitlistCommand(lessons[0].Id), default)).ShouldBe(new Result<int>.Success(0));
        });

    [TestMethod]
    public Task ScanDrainsMultipleBatchesWithoutChangingHistoryBookingsOrPasses() =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await using var factory = CreateFactory(db);
            using var client = factory.CreateClient();
            var lessons = await PrepareClassesAsync(db, 103);
            lessons[^2].IsCancelled = true;
            lessons[^2].StartsAt = Start.AddDays(1);
            lessons[^1].IsCancelled = true;
            var id = lessons[^1].Id;
            var promoted = Entry(id, 2);
            promoted.Status = WaitlistStatus.Promoted;
            promoted.Enrollment = new Enrollment
            {
                UserId = promoted.UserId, ClassId = id, CreatedAt = Start.AddHours(-2),
                Seats = 1, Status = EnrollmentStatus.Active
            };
            var history = new[] { WaitlistStatus.Cancelled, WaitlistStatus.Rejected, WaitlistStatus.Expired };
            db.WaitlistEntries.AddRange(promoted, Entry(id, 3));
            foreach (var status in history)
            {
                var old = Entry(id, 3);
                old.Status = status;
                db.WaitlistEntries.Add(old);
            }

            await db.SaveChangesAsync();

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var query = scope.ServiceProvider
                    .GetRequiredService<IQueryHandler<FindExpirationCandidatesQuery, Result<long[]>>>();
                var first = await query.HandleAsync(new FindExpirationCandidatesQuery(null), default);
                var ids = first.ShouldBeOfType<Result<long[]>.Success>().Value;
                ids.ShouldBe(lessons.Take(100).Select(x => x.Id).ToArray());
                var second = await query.HandleAsync(new FindExpirationCandidatesQuery(ids[^1]), default);
                second.ShouldBeOfType<Result<long[]>.Success>().Value
                    .ShouldBe(lessons.Skip(100).Select(x => x.Id).ToArray());
                scope.ServiceProvider.GetRequiredService<ClubDbContext>().ChangeTracker.Entries().ShouldBeEmpty();
            }

            var passes = db.Passes.OrderBy(x => x.UserId).Select(x => new { x.UserId, x.RemainingVisits });
            var bookings = db.Enrollments.IgnoreQueryFilters().OrderBy(x => x.Id).Select(x => new
            {
                x.Id, x.ClassId, x.UserId, x.Seats, x.Status, x.CancelledAt, x.RefundedVisits
            });
            var beforePasses = await passes.ToListAsync();
            var beforeBookings = await bookings.ToListAsync();

            factory.Clock.Advance(TimeSpan.FromMinutes(1));
            await WaitUntilAsync(() => db.WaitlistEntries.AllAsync(x => x.Status != WaitlistStatus.Waiting));

            var entries = await db.WaitlistEntries.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            entries.Count.ShouldBe(108);
            entries.Where(x => x.ClassId < lessons[^2].Id).Count(x => x.Status == WaitlistStatus.Expired).ShouldBe(101);
            entries.Single(x => x.ClassId == lessons[^2].Id).Status.ShouldBe(WaitlistStatus.ClassCancelled);
            var cancelled = entries.Where(x => x.ClassId == id).ToList();
            cancelled.Count(x => x.Status == WaitlistStatus.ClassCancelled).ShouldBe(2);
            cancelled.Single(x => x.Status == WaitlistStatus.Promoted).EnrollmentId.ShouldBe(promoted.Enrollment.Id);
            cancelled.Where(x => history.Contains(x.Status)).Select(x => x.Status).ShouldBe(history);
            (await passes.ToListAsync()).ShouldBe(beforePasses);
            (await bookings.ToListAsync()).ShouldBe(beforeBookings);
        });

    [TestMethod]
    public Task TwoHostsWaitForAnExitAndPreserveTheCommittedDecision() =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await using var first = CreateFactory(db);
            await using var second = CreateFactory(db);
            using var firstClient = first.CreateClient();
            using var secondClient = second.CreateClient();
            var lesson = (await PrepareClassesAsync(db, 1)).Single();
            db.WaitlistEntries.Add(Entry(lesson.Id, 2));
            await db.SaveChangesAsync();

            var owner = new UnitOfWork(db);
            await using var observer = first.CreateDb();
            await using (var transaction = await owner.BeginTransactionAsync())
            {
                await owner.Class.LockAsync(lesson.Id);
                var exiting = (await owner.Waitlist.GetWaitingAsync(lesson.Id)).First();
                exiting.Status = WaitlistStatus.Cancelled;
                lesson.IsCancelled = true;
                await owner.SaveChangesAsync();

                first.Clock.Advance(TimeSpan.FromMinutes(1));
                second.Clock.Advance(TimeSpan.FromMinutes(1));
                await WaitUntilAsync(async () => await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*)::int AS "Value" FROM pg_stat_activity
                    WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0
                      AND query LIKE '%FOR UPDATE%'
                    """).SingleAsync() == 2);
                await transaction.CommitAsync();
            }

            await WaitUntilAsync(() => observer.WaitlistEntries.AnyAsync(x => x.Status == WaitlistStatus.ClassCancelled));
            (await StatusesAsync(observer)).ShouldBe([WaitlistStatus.Cancelled, WaitlistStatus.ClassCancelled]);
        });

    [TestMethod]
    public Task AClassRescheduledWhileWaitingRemainsOpen() =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await using var factory = CreateFactory(db);
            await using var scope = factory.Services.CreateAsyncScope();
            var worker = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ExpireWaitlistCommand, Result<int>>>();
            var lesson = (await PrepareClassesAsync(db, 1)).Single();
            var owner = new UnitOfWork(db);
            await using var transaction = await owner.BeginTransactionAsync();
            await owner.Class.LockAsync(lesson.Id);
            await worker.Database.OpenConnectionAsync();
            var result = handler.HandleAsync(new ExpireWaitlistCommand(lesson.Id), default);
            try
            {
                await DatabaseRace.WaitForBlockAsync(db, worker, result);
                lesson.StartsAt = Start.AddHours(1);
                await owner.SaveChangesAsync();
            }
            finally
            {
                await transaction.CommitAsync();
            }

            (await result).ShouldBe(new Result<int>.Success(0));
            (await StatusesAsync(db)).ShouldBe([WaitlistStatus.Waiting]);
        });

    [TestMethod]
    public Task FailureRollsBackOneClassAndTheNextTickRetriesIt() =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await using var factory = CreateFactory(db);
            using var client = factory.CreateClient();
            var lessons = await PrepareClassesAsync(db, 2);
            db.WaitlistEntries.Add(Entry(lessons[0].Id, 2));
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE waitlist_entries ADD CONSTRAINT test_failure CHECK (user_id <> 2 OR status <> 'expired')
                """);

            factory.Clock.Advance(TimeSpan.FromMinutes(1));
            await WaitUntilAsync(() => db.WaitlistEntries.AnyAsync(x =>
                x.ClassId == lessons[1].Id && x.Status == WaitlistStatus.Expired));
            (await StatusesAsync(db)).ShouldBe([WaitlistStatus.Waiting, WaitlistStatus.Waiting, WaitlistStatus.Expired]);

            await db.Database.ExecuteSqlRawAsync("ALTER TABLE waitlist_entries DROP CONSTRAINT test_failure");
            factory.Clock.Advance(TimeSpan.FromMinutes(1));
            await WaitUntilAsync(() => db.WaitlistEntries.AllAsync(x => x.Status == WaitlistStatus.Expired));
        });

    private static ApiApplicationFactory CreateFactory(ClubDbContext db) => new()
    {
        PostgresConnectionString = db.Database.GetConnectionString()!,
        Clock = new FakeTimeProvider(Start)
    };

    private static async Task<Class[]> PrepareClassesAsync(ClubDbContext db, int count)
    {
        var lessons = await db.Classes.IgnoreQueryFilters().OrderBy(x => x.Id).Take(count).ToArrayAsync();
        lessons.Length.ShouldBe(count);
        foreach (var lesson in lessons)
        {
            lesson.StartsAt = Start;
            lesson.IsCancelled = false;
            db.WaitlistEntries.Add(Entry(lesson.Id, 1));
        }

        await db.SaveChangesAsync();
        return lessons;
    }

    private static WaitlistEntry Entry(long classId, long userId) => new()
    {
        UserId = userId, ClassId = classId, CreatedAt = Start.AddDays(-2), Seats = 1
    };

    private static Task<string[]> StatusesAsync(ClubDbContext db) =>
        db.WaitlistEntries.OrderBy(x => x.ClassId).ThenBy(x => x.Id).Select(x => x.Status).ToArrayAsync();

    private static async Task WaitUntilAsync(Func<Task<bool>> observed)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!await observed())
        {
            await Task.Delay(10, limit.Token);
        }
    }
}
