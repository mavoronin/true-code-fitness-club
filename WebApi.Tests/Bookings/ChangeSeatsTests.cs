using System.Net;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class ChangeSeatsTests
{
    [TestMethod]
    public Task ResizeUsesOnlyTheDifferenceAndRepeatingTheCurrentSizeLeavesTheDatabaseUnchanged() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 3);
            var other = await club.MemberAsync(102, 3);
            var session = await club.ClassAsync(3);
            var create = new { classId = session.Id, seats = 2 };
            var first = await CreatedAsync(owner.Client, "/enrollments", create, "initial");
            var id = first.GetProperty("id").GetInt64();
            var path = $"/enrollments/{id}/seats";
            await WaitAsync(other, session, 2);

            var card = await UpdatedAsync(owner.Client, path, new { seats = 3, userId = other.Id, classId = 0 });
            card.ShouldHaveFields("id", "status", "seats", "createdAt", "class", "pass");
            card.GetProperty("id").GetInt64().ShouldBe(id);
            card.GetProperty("seats").GetInt32().ShouldBe(3);
            card.GetProperty("status").GetString().ShouldBe("active");
            card.GetProperty("createdAt").GetDateTime().ShouldBe(club.Now);
            var details = card.GetProperty("class");
            details.ShouldHaveFields("id", "title", "startsAt", "durationMinutes", "isCancelled", "room");
            details.GetProperty("id").GetInt64().ShouldBe(session.Id);
            details.GetProperty("title").GetString().ShouldBe(session.Title);
            details.GetProperty("startsAt").GetDateTime().ShouldBe(session.StartsAt);
            details.GetProperty("durationMinutes").GetInt32().ShouldBe(session.DurationMinutes);
            details.GetProperty("isCancelled").GetBoolean().ShouldBeFalse();
            var room = details.GetProperty("room");
            room.ShouldHaveFields("id", "name");
            room.GetProperty("id").GetInt64().ShouldBe(session.RoomId);
            room.GetProperty("name").GetString().ShouldBe((await club.Db.Rooms.SingleAsync(x => x.Id == session.RoomId)).Name);
            var pass = card.GetProperty("pass");
            pass.ShouldHaveFields("remainingVisits", "validUntil");
            pass.GetProperty("remainingVisits").GetInt32().ShouldBe(0);
            pass.GetProperty("validUntil").GetString().ShouldBe("2030-03-07");
            (await club.BalanceAsync(owner)).ShouldBe(0);
            (await club.BalanceAsync(other)).ShouldBe(3);

            await club.Db.Passes.Where(x => x.UserId == owner.Id).ExecuteUpdateAsync(setters =>
                setters.SetProperty(x => x.ValidUntil, DateOnly.FromDateTime(club.Now).AddDays(-1)));
            var before = await club.SnapshotAsync();
            var same = await UpdatedAsync(owner.Client, path, new { seats = 3 });
            same.GetProperty("pass").GetProperty("validUntil").GetString().ShouldBe("2030-03-06");
            var replay = await CreatedAsync(owner.Client, "/enrollments", create, "initial");
            replay.GetRawText().ShouldBe(first.GetRawText());
            (await club.SnapshotAsync()).ShouldBe(before);

            var smaller = await UpdatedAsync(owner.Client, path, new { seats = 1 });
            smaller.GetProperty("seats").GetInt32().ShouldBe(1);
            smaller.GetProperty("pass").GetProperty("remainingVisits").GetInt32().ShouldBe(2);
            (await club.BalanceAsync(owner)).ShouldBe(2);
            (await club.BalanceAsync(other)).ShouldBe(1);
            (await club.Db.WaitlistEntries.SingleAsync()).Status.ShouldBe("promoted");
            using var read = await owner.Client.GetAsync($"/enrollments/{id}");
            (await read.ReadJsonAsync(HttpStatusCode.OK)).GetRawText().ShouldBe(smaller.GetRawText());
        });

    [TestMethod]
    public Task ReducingAGroupReturnsTheBalanceAfterTheOwnerReceivesAnotherBooking() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 3);
            var session = await club.ClassAsync(2);
            var id = await BookAsync(owner, session, 2);
            await WaitAsync(owner, session, 1);
            await BookAsync(owner, await club.ClassAsync(1), 1);
            (await club.BalanceAsync(owner)).ShouldBe(0);

            var card = await UpdatedAsync(owner.Client, $"/enrollments/{id}/seats", new { seats = 1 });
            card.GetProperty("id").GetInt64().ShouldBe(id);
            card.GetProperty("seats").GetInt32().ShouldBe(1);
            card.GetProperty("pass").GetProperty("remainingVisits").GetInt32().ShouldBe(0);
            (await club.BalanceAsync(owner)).ShouldBe(0);
            var entry = await club.Db.WaitlistEntries.SingleAsync();
            entry.Status.ShouldBe("promoted");
            entry.EnrollmentId.ShouldNotBe(id);
            var groups = await club.Db.Enrollments.Where(x => x.ClassId == session.Id).ToArrayAsync();
            groups.Length.ShouldBe(2);
            groups.All(x => x.Seats == 1 && x.Status == "active").ShouldBeTrue();
        });

    [TestMethod]
    public Task InvalidInputAndOtherOwnersNeverReachTheChange() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 4);
            var other = await club.MemberAsync(1, 4, admin: true);
            var session = await club.ClassAsync(4);
            var id = await BookAsync(owner, session, 2);
            var path = $"/enrollments/{id}/seats";
            var body = new { seats = 1 };
            using var anonymous = club.Factory.CreateClient();
            await club.RejectedAsync(anonymous, path, body, HttpStatusCode.Unauthorized);
            await club.RejectedAsync(other.Client, path, body, HttpStatusCode.NotFound);
            await club.RejectedAsync(owner.Client, "/enrollments/-1/seats", body, HttpStatusCode.NotFound);
            await club.RejectedAsync(owner.Client, "/enrollments/oops/seats", body, HttpStatusCode.BadRequest);
            await club.RejectedAsync(owner.Client, "/enrollments/9223372036854775808/seats", body, HttpStatusCode.BadRequest);
            foreach (var invalid in new object?[]
                     {
                         null, "", "{", "{}", "null", new { seats = (int?)null }, new { seats = "2" }, new { seats = -1 },
                         new { seats = 0 }, new { seats = 1.5 }, new { seats = (long)int.MaxValue + 1 }
                     })
            {
                await club.RejectedAsync(owner.Client, path, invalid, HttpStatusCode.BadRequest);
            }

            using var plain = new StringContent("{}");
            await club.RejectedAsync(owner.Client, path, plain, HttpStatusCode.UnsupportedMediaType);
        });

    [TestMethod]
    public Task CancelledBookingPrecedesCancelledClassAndStartedClassThenCapacityAndPassChecks() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 2);
            var other = await club.MemberAsync(1, 1, admin: true);
            var session = await club.ClassAsync(4);
            var id = await BookAsync(owner, session, 2);
            var path = $"/enrollments/{id}/seats";
            Task Reject(int seats, string reason) =>
                club.RejectedAsync(owner.Client, path, new { seats }, HttpStatusCode.Conflict, reason);

            await Reject(3, "pass-exhausted");
            await club.Db.Passes.Where(x => x.UserId == owner.Id).ExecuteUpdateAsync(setters =>
                setters.SetProperty(x => x.ValidUntil, DateOnly.FromDateTime(club.Now).AddDays(-1)));
            await Reject(3, "pass-expired");
            await Reject(int.MaxValue, "capacity-exceeded");
            await club.Db.Classes.Where(x => x.Id == session.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.StartsAt, club.Now));
            await Reject(2, "class-started");
            await Reject(1, "class-started");
            await club.Db.Classes.Where(x => x.Id == session.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsCancelled, true));
            await Reject(3, "class-cancelled");
            await Reject(2, "class-cancelled");
            await club.Db.Enrollments.Where(x => x.Id == id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.Status, EnrollmentStatus.Cancelled)
                .SetProperty(x => x.CancelledAt, club.Now)
                .SetProperty(x => x.RefundedVisits, 0));
            await Reject(2, "enrollment-cancelled");
            await club.RejectedAsync(other.Client, path, new { seats = 2 }, HttpStatusCode.NotFound);
        });
}
