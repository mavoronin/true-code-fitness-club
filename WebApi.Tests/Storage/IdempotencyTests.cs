using System.Text.Json;
using Application.Enrollments.CreateEnrollment;
using Application.Shared;
using Application.Shared.Booking;
using Application.Shared.Idempotency;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Tests.Storage;

[TestClass]
public class IdempotencyTests
{
    private static Task<Result<EnrollmentCreated>> Create(int id, CreateEnrollmentCommand command)
    {
        var booking = new EnrollmentCreated(id, command.ClassId, command.Seats, "active", command.RequestedAt);
        return Task.FromResult<Result<EnrollmentCreated>>(new Result<EnrollmentCreated>.Success(booking));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task ConcurrentClaimWaitsForCommitOrTakesOverAfterRollback(bool commit) =>
        DatabaseRace.WithConnectionsAsync(async (first, second) =>
        {
            var request = new CreateEnrollmentCommand(1, 2, 1, "same", DateTime.UtcNow.AtDatabasePrecision());
            var owner = new UnitOfWork(first);
            var contender = new UnitOfWork(second);
            var original = new IdempotencyService(owner);
            var competing = new IdempotencyService(contender);
            await using var winner = await owner.BeginTransactionAsync();
            await using var waiting = await contender.BeginTransactionAsync();

            await original.ExecuteAsync(IdempotencyService.Enrollment, request, () => Create(1, request), default);
            await owner.SaveChangesAsync();

            var calls = 0;
            var next = competing.ExecuteAsync(IdempotencyService.Enrollment, request, () =>
            {
                calls++;
                return Create(2, request);
            }, default);
            try
            {
                await DatabaseRace.WaitForBlockAsync(first, second, next);
            }
            finally
            {
                if (commit)
                {
                    await winner.CommitAsync();
                }
                else
                {
                    await winner.RollbackAsync();
                }
            }

            var response = (await next).ShouldBeOfType<Result<EnrollmentCreated>.Success>();
            response.Value.Id.ShouldBe(commit ? 1 : 2);
            calls.ShouldBe(commit ? 0 : 1);
            await contender.SaveChangesAsync();
            await waiting.CommitAsync();

            var record = await first.IdempotencyRecords.AsNoTracking().SingleAsync();
            record.ResponseJson.ShouldNotBeNull();
            JsonSerializer.Deserialize<EnrollmentCreated>(record.ResponseJson, JsonSerializerOptions.Web).ShouldBe(response.Value);
        });

    [TestMethod]
    public Task FingerprintDistinguishesTheClassAndSeatCountEvenWhenTheDigitsMatch() =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await db.Database.MigrateAsync();
            await DataAccessLayer.Seeding.DatabaseSeeder.SeedAsync(db);
            var request = new CreateEnrollmentCommand(1, 23, 4, "same", DateTime.UtcNow.AtDatabasePrecision());
            var unit = new UnitOfWork(db);
            var service = new IdempotencyService(unit);
            var calls = 0;
            async Task<EnrollmentCreated> Execute(CreateEnrollmentCommand current)
            {
                await using var tx = await unit.BeginTransactionAsync();
                var result = await service.ExecuteAsync(IdempotencyService.Enrollment, current,
                    () => Create(++calls, current), default);
                await unit.SaveChangesAsync();
                await tx.CommitAsync();
                db.ChangeTracker.Clear();
                return result.ShouldBeOfType<Result<EnrollmentCreated>.Success>().Value;
            }

            var first = await Execute(request);
            (await Execute(request with { ClassId = 24 })).Id.ShouldBe(2);
            (await Execute(request with { Seats = 5 })).Id.ShouldBe(3);
            (await Execute(request with { ClassId = 2, Seats = 34 })).Id.ShouldBe(4);
            (await Execute(request with { RequestedAt = request.RequestedAt.AddDays(3) })).ShouldBe(first);
            calls.ShouldBe(4);
            (await db.IdempotencyRecords.CountAsync()).ShouldBe(4);
        });

    [TestMethod]
    public async Task ClaimOutsideATransactionDoesNotLeaveAnUnfinishedRequest()
    {
        await using var factory = new ApiApplicationFactory();
        await using var db = factory.CreateDb();
        var service = new IdempotencyService(new UnitOfWork(db));
        var request = new CreateEnrollmentCommand(1, 2, 1, Guid.NewGuid().ToString(), DateTime.UtcNow);
        var before = await db.IdempotencyRecords.CountAsync();
        await Should.ThrowAsync<InvalidOperationException>(() =>
            service.ExecuteAsync(IdempotencyService.Enrollment, request, () => Create(1, request), default));
        (await db.IdempotencyRecords.CountAsync()).ShouldBe(before);
    }
}
