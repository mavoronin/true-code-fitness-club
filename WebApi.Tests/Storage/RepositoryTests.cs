using System.Data;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace WebApi.Tests.Storage;

[TestClass]
public class RepositoryTests
{
    [TestMethod]
    public Task WaitingForTheClassPrecedesReadingSeatsAndReloadingTheOwnedBooking() =>
        DatabaseRace.WithConnectionsAsync(async (first, second) =>
        {
            var owner = new UnitOfWork(first);
            var contender = new UnitOfWork(second);
            var booking = await first.Enrollments.FirstAsync(x =>
                x.Status == EnrollmentStatus.Active && !x.Class.IsCancelled && x.Seats > 1);
            var classId = booking.ClassId;
            var before = await owner.Enrollment.CountActiveSeatsAsync(classId);
            await using var holding = await owner.BeginTransactionAsync();
            await using var waiting = await contender.BeginTransactionAsync();
            waiting.GetDbTransaction().IsolationLevel.ShouldBe(IsolationLevel.ReadCommitted);
            (await owner.Class.LockAsync(classId)).ShouldNotBeNull();

            (await contender.Enrollment.GetOwnedClassIdAsync(booking.Id, booking.UserId)).ShouldBe(classId);
            second.ChangeTracker.Entries().ShouldBeEmpty();
            var blocked = contender.Class.LockAsync(classId);
            try
            {
                await DatabaseRace.WaitForBlockAsync(first, second, blocked);
                booking.Seats--;
                await owner.SaveChangesAsync();
            }
            finally
            {
                await holding.CommitAsync();
            }

            (await blocked).ShouldNotBeNull();
            (await contender.Enrollment.CountActiveSeatsAsync(classId)).ShouldBe(before - 1);
            var current = await contender.Enrollment.GetOwnedAsync(booking.Id, booking.UserId);
            current.ShouldNotBeNull();
            current.Seats.ShouldBe(booking.Seats);
            second.Entry(current).State.ShouldBe(EntityState.Unchanged);
        });

    [TestMethod]
    public Task PassLocksAreOrderedTrackedAndObserveTheLastCommit() =>
        DatabaseRace.WithConnectionsAsync(async (first, second) =>
        {
            var owner = new UnitOfWork(first);
            var contender = new UnitOfWork(second);
            await using var holding = await owner.BeginTransactionAsync();
            await using var waiting = await contender.BeginTransactionAsync();
            var pass = (await owner.Pass.LockByUsersAsync([2])).Single();
            var blocked = contender.Pass.LockByUsersAsync([3, 2, 1, 3]);
            try
            {
                await DatabaseRace.WaitForBlockAsync(first, second, blocked);
                pass.RemainingVisits++;
                await owner.SaveChangesAsync();
            }
            finally
            {
                await holding.CommitAsync();
            }

            var passes = await blocked;
            passes.Select(x => x.UserId).ShouldBe([1L, 2L, 3L]);
            passes[1].RemainingVisits.ShouldBe(pass.RemainingVisits);
            (await contender.Pass.LockByUsersAsync([2])).Single().ShouldBeSameAs(passes[1]);
            passes[1].RemainingVisits--;
            await contender.SaveChangesAsync();
            await waiting.CommitAsync();

            first.ChangeTracker.Clear();
            (await owner.Pass.GetByUserAsync(2))!.RemainingVisits.ShouldBe(pass.RemainingVisits - 1);
        });

    [TestMethod]
    public Task CancelledClassAndOrderedWaitlistAreVisibleWithoutBypassingOwnership() =>
        DatabaseRace.WithConnectionsAsync(async (first, second) =>
        {
            var id = await first.Classes.IgnoreQueryFilters().Where(x => x.IsCancelled).Select(x => x.Id).FirstAsync();
            var booking = new Enrollment
            {
                ClassId = id,
                UserId = 1,
                CreatedAt = DateTime.UtcNow,
                Seats = 1,
                Status = EnrollmentStatus.Active
            };
            var now = DateTime.UtcNow;
            var entries = new[]
            {
                new WaitlistEntry { ClassId = id, UserId = 1, CreatedAt = now, Seats = 2 },
                new WaitlistEntry { ClassId = id, UserId = 2, CreatedAt = now, Seats = 1 },
                new WaitlistEntry { ClassId = id, UserId = 3, CreatedAt = now.AddMinutes(-1), Seats = 1 },
                new WaitlistEntry { ClassId = id, UserId = 1, CreatedAt = now, Seats = 1, Status = WaitlistStatus.Cancelled }
            };
            first.Enrollments.Add(booking);
            first.WaitlistEntries.AddRange(entries);
            await first.SaveChangesAsync();

            var unit = new UnitOfWork(second);
            await using var transaction = await unit.BeginTransactionAsync();
            (await unit.Class.GetByIdAsync(id)).ShouldBeNull();
            (await unit.Enrollment.GetOwnedClassIdAsync(booking.Id, 2)).ShouldBeNull();
            (await unit.Waitlist.GetOwnedClassIdAsync(entries[0].Id, 2)).ShouldBeNull();
            (await unit.Waitlist.GetOwnedClassIdAsync(entries[0].Id, 1)).ShouldBe(id);
            second.ChangeTracker.Entries().ShouldBeEmpty();
            (await unit.Class.LockAsync(id))!.IsCancelled.ShouldBeTrue();

            (await unit.Enrollment.GetOwnedAsync(booking.Id, 2)).ShouldBeNull();
            (await unit.Enrollment.GetOwnedAsync(booking.Id, 1))!.ClassId.ShouldBe(id);
            (await unit.Waitlist.GetOwnedAsync(entries[0].Id, 2)).ShouldBeNull();
            var own = await unit.Waitlist.GetOwnedAsync(entries[0].Id, 1);
            own.ShouldNotBeNull();
            var queue = await unit.Waitlist.GetWaitingAsync(id);
            queue.Select(x => x.Id).ShouldBe(entries.Take(3).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Select(x => x.Id));
            queue.Single(x => x.UserId == 1).ShouldBeSameAs(own);
            second.ChangeTracker.Entries<WaitlistEntry>().Count().ShouldBe(3);
        });
}
