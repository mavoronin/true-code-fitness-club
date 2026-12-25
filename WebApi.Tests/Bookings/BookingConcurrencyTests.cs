using System.Net;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class BookingConcurrencyTests
{
    private static async Task<T> BehindLockAsync<T>(
        BookingClub club, Func<UnitOfWork, Task> acquire, int connections, Func<Task<T>> execute,
        Action? whileBlocked = null)
    {
        await using var holder = club.Factory.CreateDb();
        var unit = new UnitOfWork(holder);
        await using var transaction = await unit.BeginTransactionAsync();
        await acquire(unit);
        var operation = execute();
        try
        {
            await BookingRace.WaitForBlockedAsync(club, connections, operation);
            whileBlocked?.Invoke();
        }
        finally
        {
            await transaction.CommitAsync();
        }

        return await operation;
    }

    [TestMethod]
    public Task OppositeQueuesOnTwoClassesCreditAndChargeTheSamePassesWithoutDeadlock() =>
        InClubAsync(async club =>
        {
            var a = await club.MemberAsync(101, 3);
            var b = await club.MemberAsync(102, 3);
            var first = await club.ClassAsync(2);
            var second = await club.ClassAsync(2);
            var firstBooking = await BookAsync(a, first, 2);
            var secondBooking = await BookAsync(b, second, 2);
            await WaitAsync(b, first, 1);
            await WaitAsync(a, first, 1);
            await WaitAsync(a, second, 1);
            await WaitAsync(b, second, 1);

            var results = await BehindLockAsync(club, unit => unit.Pass.LockByUsersAsync([a.Id]), 2,
                () => StartTogetherAsync(
                    () => UpdatedAsync(a.Client, $"/enrollments/{firstBooking}/cancel"),
                    () => UpdatedAsync(b.Client, $"/enrollments/{secondBooking}/cancel")));
            results.Select(x => x.GetProperty("refundedVisits").GetInt32()).ShouldBe([2, 2]);

            foreach (var session in new[] { first, second })
            {
                var history = await club.Db.Enrollments.Where(x => x.ClassId == session.Id).ToArrayAsync();
                history.Single(x => x.Status == "cancelled").RefundedVisits.ShouldBe(2);
                var active = history.Where(x => x.Status == "active").OrderBy(x => x.UserId).ToArray();
                active.Select(x => x.UserId).ShouldBe([a.Id, b.Id]);
                active.Sum(x => x.Seats).ShouldBe(2);
                var queue = await club.Db.WaitlistEntries.Where(x => x.ClassId == session.Id)
                    .OrderBy(x => x.UserId).ToArrayAsync();
                queue.Select(x => x.Status).ShouldBe(["promoted", "promoted"]);
                queue.Select(x => x.EnrollmentId).ShouldBe(active.Select(x => (long?)x.Id));
            }

            (await club.BalanceAsync(a)).ShouldBe(1);
            (await club.BalanceAsync(b)).ShouldBe(1);
            (await club.Db.IdempotencyRecords.CountAsync()).ShouldBe(6);
        });

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task CreationAndEnlargementCompeteForTheLastSeatOrTheLastVisit(bool sameClass) =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 2);
            var member = sameClass ? await club.MemberAsync(102, 1) : owner;
            var first = await club.ClassAsync(2);
            var other = sameClass ? first : await club.ClassAsync(1);
            var booking = await BookAsync(owner, first, 1);

            Task Acquire(UnitOfWork unit) => sameClass
                ? unit.Class.LockAsync(first.Id)
                : unit.Pass.LockByUsersAsync([owner.Id]);

            var attempts = await BehindLockAsync(club, Acquire, 2, () => StartTogetherAsync(
                () => PostAsync(owner.Client, $"/enrollments/{booking}/seats", new { seats = 2 }),
                () => PostAsync(member.Client, "/enrollments", new { classId = other.Id, seats = 1 }, "new")));
            using var resize = attempts[0];
            using var create = attempts[1];
            var enlarged = resize.StatusCode == HttpStatusCode.OK;
            resize.StatusCode.ShouldBe(enlarged ? HttpStatusCode.OK : HttpStatusCode.Conflict);
            create.StatusCode.ShouldBe(enlarged ? HttpStatusCode.Conflict : HttpStatusCode.Created);
            var failure = await (enlarged ? create : resize).ReadJsonAsync(HttpStatusCode.Conflict);
            failure.GetProperty("reason").GetString().ShouldBe(sameClass ? "capacity-exceeded" : "pass-exhausted");

            var bookings = await club.Db.Enrollments.Where(x => x.ClassId == first.Id || x.ClassId == other.Id)
                .ToArrayAsync();
            bookings.Single(x => x.Id == booking).Seats.ShouldBe(enlarged ? 2 : 1);
            bookings.All(x => x.Status == "active").ShouldBeTrue();
            bookings.Sum(x => x.Seats).ShouldBe(2);
            bookings.Length.ShouldBe(enlarged ? 1 : 2);
            (await club.BalanceAsync(owner)).ShouldBe(sameClass && !enlarged ? 1 : 0);
            (await club.BalanceAsync(member)).ShouldBe(sameClass && enlarged ? 1 : 0);
            (await club.Db.IdempotencyRecords.CountAsync()).ShouldBe(bookings.Length);
            (await club.Db.WaitlistEntries.AnyAsync()).ShouldBeFalse();
        });

    [TestMethod]
    public Task CancellationBeforeStartStillSucceedsButPassLockDelaysPromotionUntilTheStart() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 1);
            var member = await club.MemberAsync(102, 1);
            var requestedAt = club.Now;
            var session = await club.ClassAsync(1, requestedAt.AddSeconds(5));
            var booking = await BookAsync(owner, session, 1);
            await WaitAsync(member, session, 1);

            var response = await BehindLockAsync(club, unit => unit.Pass.LockByUsersAsync([member.Id]), 1,
                () => UpdatedAsync(owner.Client, $"/enrollments/{booking}/cancel"),
                () => club.Factory.Clock.Advance(TimeSpan.FromSeconds(5)));
            response.GetProperty("refundedVisits").GetInt32().ShouldBe(0);
            var original = await club.Db.Enrollments.SingleAsync(x => x.ClassId == session.Id);
            original.Status.ShouldBe("cancelled");
            original.CancelledAt.ShouldBe(requestedAt);
            (await club.Db.WaitlistEntries.SingleAsync()).Status.ShouldBe(WaitlistStatus.Waiting);
            (await club.BalanceAsync(owner)).ShouldBe(0);
            (await club.BalanceAsync(member)).ShouldBe(1);
        });

    [TestMethod]
    public Task WaitingForTheClassCannotMoveTheTwoHourRefundBoundary() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 1);
            var requestedAt = club.Now;
            var session = await club.ClassAsync(1, requestedAt.AddHours(2));
            var booking = await BookAsync(owner, session, 1);

            var response = await BehindLockAsync(club, unit => unit.Class.LockAsync(session.Id), 1,
                () => UpdatedAsync(owner.Client, $"/enrollments/{booking}/cancel"),
                () => club.Factory.Clock.Advance(TimeSpan.FromTicks(1)));

            response.GetProperty("refundedVisits").GetInt32().ShouldBe(1);
            (await club.BalanceAsync(owner)).ShouldBe(1);
            (await club.Db.Enrollments.SingleAsync(x => x.Id == booking)).CancelledAt.ShouldBe(requestedAt);
        });

    [TestMethod]
    public Task JoiningUsesTheRequestTimeForEligibilityAndTheLockTimeForQueueOrder() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 1);
            var member = await club.MemberAsync(102, 1);
            var session = await club.ClassAsync(1, club.Now.AddSeconds(5));
            await BookAsync(owner, session, 1);

            var result = await BehindLockAsync(club, unit => unit.Class.LockAsync(session.Id), 1,
                () => CreatedAsync(member.Client, "/enrollments/waitlist",
                    new { classId = session.Id, seats = 1 }, "waiting"),
                () => club.Factory.Clock.Advance(TimeSpan.FromSeconds(5)));
            result.GetProperty("createdAt").GetDateTime().ShouldBe(session.StartsAt);
            (await club.Db.WaitlistEntries.SingleAsync()).CreatedAt.ShouldBe(session.StartsAt);
            (await club.BalanceAsync(member)).ShouldBe(1);
        });
}
