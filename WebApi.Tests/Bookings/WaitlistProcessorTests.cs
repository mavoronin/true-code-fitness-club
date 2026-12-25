using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class WaitlistProcessorTests
{
    [TestMethod]
    public Task AWholeGroupWaitsUntilPreviouslyFreeSeatsAndNewSeatsCoverItAndTheNextGroup() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 5);
            var first = await club.MemberAsync(102, 2);
            var next = await club.MemberAsync(103, 1);
            var last = await club.MemberAsync(104, 1);
            var session = await club.ClassAsync(5);
            var original = await BookAsync(owner, session, 5);
            await WaitAsync(first, session, 2);
            await WaitAsync(next, session, 1);
            await WaitAsync(last, session, 1);

            await UpdatedAsync(owner.Client, $"/enrollments/{original}/seats", new { seats = 4 });
            (await club.Db.WaitlistEntries.CountAsync(x => x.Status == WaitlistStatus.Waiting)).ShouldBe(3);
            (await club.Db.Enrollments.SingleAsync(x => x.ClassId == session.Id)).Seats.ShouldBe(4);
            (await club.BalanceAsync(first)).ShouldBe(2);
            (await club.BalanceAsync(next)).ShouldBe(1);

            club.Factory.Clock.Advance(TimeSpan.FromSeconds(1));
            await UpdatedAsync(owner.Client, $"/enrollments/{original}/seats", new { seats = 2 });
            var queue = await club.Db.WaitlistEntries.Include(x => x.Enrollment).OrderBy(x => x.Id).ToArrayAsync();
            queue.Select(x => x.Status).ShouldBe(["promoted", "promoted", "waiting"]);
            foreach (var entry in queue.Take(2))
            {
                var booking = entry.Enrollment.ShouldNotBeNull();
                booking.Id.ShouldNotBe(original);
                booking.UserId.ShouldBe(entry.UserId);
                booking.Seats.ShouldBe(entry.Seats);
                booking.Status.ShouldBe("active");
                booking.CreatedAt.ShouldBe(club.Now);
            }

            queue[2].EnrollmentId.ShouldBeNull();
            (await club.BalanceAsync(owner)).ShouldBe(3);
            (await club.BalanceAsync(first)).ShouldBe(0);
            (await club.BalanceAsync(next)).ShouldBe(0);
            (await club.BalanceAsync(last)).ShouldBe(1);
            (await club.Db.Enrollments.Where(x => x.ClassId == session.Id).SumAsync(x => x.Seats)).ShouldBe(5);
        });

    [TestMethod]
    public Task ExpiredAndExhaustedGroupsAreRemovedBeforeCheckingTheirSize() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 4);
            var expired = await club.MemberAsync(102, 4);
            var exhausted = await club.MemberAsync(103, 3);
            var eligible = await club.MemberAsync(104, 1);
            var session = await club.ClassAsync(4);
            var original = await BookAsync(owner, session, 4);
            await WaitAsync(expired, session, 4);
            await WaitAsync(exhausted, session, 3);
            await WaitAsync(eligible, session, 1);

            await club.Db.Passes.Where(x => x.UserId == expired.Id).ExecuteUpdateAsync(setters =>
                setters.SetProperty(x => x.ValidUntil, DateOnly.FromDateTime(club.Now).AddDays(-1)));
            await BookAsync(exhausted, await club.ClassAsync(1), 1);
            await UpdatedAsync(owner.Client, $"/enrollments/{original}/seats", new { seats = 3 });

            var queue = await club.Db.WaitlistEntries.OrderBy(x => x.Id).ToArrayAsync();
            queue.Select(x => x.Status).ShouldBe(["rejected", "rejected", "promoted"]);
            queue[0].EnrollmentId.ShouldBeNull();
            queue[1].EnrollmentId.ShouldBeNull();
            queue[2].EnrollmentId.ShouldNotBeNull();
            (await club.BalanceAsync(expired)).ShouldBe(4);
            (await club.BalanceAsync(exhausted)).ShouldBe(2);
            (await club.BalanceAsync(eligible)).ShouldBe(0);
        });
}
