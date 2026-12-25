using System.Net;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class CancelEnrollmentTests
{
    private static void AssertCancelled(JsonElement json, long id, int refund)
    {
        json.ShouldHaveFields("id", "status", "refundedVisits");
        json.GetProperty("id").GetInt64().ShouldBe(id);
        json.GetProperty("status").GetString().ShouldBe("cancelled");
        json.GetProperty("refundedVisits").GetInt32().ShouldBe(refund);
    }

    [TestMethod]
    [DataRow(0, 2)]
    [DataRow(-1, 0)]
    public Task TwoHourBoundaryOnlyAffectsTheRefundAndRepeatsIgnoreLaterClubCancellation(
        int offsetMicroseconds, int expectedRefund) =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(1, 2, admin: true);
            var next = await club.MemberAsync(102, 2);
            var start = club.Now.AddHours(2).AddTicks(offsetMicroseconds * TimeSpan.TicksPerMicrosecond);
            var session = await club.ClassAsync(2, start);
            var id = await BookAsync(owner, session, 2);
            await WaitAsync(next, session, 2);
            var path = $"/enrollments/{id}/cancel";

            var result = await UpdatedAsync(owner.Client, path);
            AssertCancelled(result, id, expectedRefund);
            var booking = await club.Db.Enrollments.SingleAsync(x => x.Id == id);
            booking.Status.ShouldBe("cancelled");
            booking.Seats.ShouldBe(2);
            booking.CancelledAt.ShouldBe(club.Now);
            booking.RefundedVisits.ShouldBe(expectedRefund);
            (await club.BalanceAsync(owner)).ShouldBe(expectedRefund);
            (await club.BalanceAsync(next)).ShouldBe(0);
            var entry = await club.Db.WaitlistEntries.Include(x => x.Enrollment).SingleAsync();
            entry.Status.ShouldBe("promoted");
            entry.Enrollment!.Seats.ShouldBe(2);

            await club.Db.Classes.Where(x => x.Id == session.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.IsCancelled, true).SetProperty(x => x.StartsAt, club.Now));
            var before = await club.SnapshotAsync();
            (await UpdatedAsync(owner.Client, path)).GetRawText().ShouldBe(result.GetRawText());
            (await club.SnapshotAsync()).ShouldBe(before);
        });

    [TestMethod]
    public Task OnlyTheOwnerCanCancelAndClubCancellationAfterStartRefundsWithoutIssuingSeats() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 2);
            var other = await club.MemberAsync(1, 2, admin: true);
            var session = await club.ClassAsync(2);
            var id = await BookAsync(owner, session, 2);
            await WaitAsync(other, session, 2);
            var path = $"/enrollments/{id}/cancel";
            using var anonymous = club.Factory.CreateClient();
            await club.RejectedAsync(anonymous, path, null, HttpStatusCode.Unauthorized);
            await club.RejectedAsync(owner.Client, "/enrollments/abc/cancel", null, HttpStatusCode.BadRequest);
            await club.RejectedAsync(owner.Client, "/enrollments/0/cancel", null, HttpStatusCode.NotFound);

            await club.Db.Classes.Where(x => x.Id == session.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.StartsAt, club.Now));
            await club.RejectedAsync(other.Client, path + "?userId=" + owner.Id, null, HttpStatusCode.NotFound);
            await club.RejectedAsync(owner.Client, path, null, HttpStatusCode.Conflict, "class-started");

            await club.Db.Classes.Where(x => x.Id == session.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.IsCancelled, true).SetProperty(x => x.StartsAt, club.Now.AddHours(-1)));
            (await club.BalanceAsync(owner)).ShouldBe(0);
            (await club.Db.Enrollments.SingleAsync(x => x.Id == id)).Status.ShouldBe("active");
            AssertCancelled(await UpdatedAsync(owner.Client, path), id, 2);
            (await club.BalanceAsync(owner)).ShouldBe(2);
            (await club.BalanceAsync(other)).ShouldBe(2);
            (await club.Db.WaitlistEntries.SingleAsync()).Status.ShouldBe("waiting");
            (await club.Db.Enrollments.SingleAsync(x => x.ClassId == session.Id)).Status.ShouldBe("cancelled");
            await club.RejectedAsync(other.Client, path, null, HttpStatusCode.NotFound);
        });

    [TestMethod]
    public Task ConcurrentCancellationCreditsOnceEvenWhenTheOwnerAlsoReceivesTheFreedSeats() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 3);
            var session = await club.ClassAsync(2);
            var id = await BookAsync(owner, session, 2);
            await WaitAsync(owner, session, 1);
            await BookAsync(owner, await club.ClassAsync(1), 1);
            var path = $"/enrollments/{id}/cancel";

            var results = await StartTogetherAsync(
                () => UpdatedAsync(owner.Client, path),
                () => UpdatedAsync(owner.Client, path));
            foreach (var result in results)
            {
                AssertCancelled(result, id, 2);
            }

            var bookings = await club.Db.Enrollments.Where(x => x.ClassId == session.Id).OrderBy(x => x.Id).ToArrayAsync();
            bookings.Select(x => x.Status).ShouldBe(["cancelled", "active"]);
            bookings.Select(x => x.Seats).ShouldBe([2, 1]);
            (await club.Db.WaitlistEntries.SingleAsync()).EnrollmentId.ShouldBe(bookings[1].Id);
            (await club.BalanceAsync(owner)).ShouldBe(1);
        });

    [TestMethod]
    public Task ARejectedCreationCanReuseItsKeyAfterAnotherMemberCancels() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 1);
            var other = await club.MemberAsync(102, 1);
            var session = await club.ClassAsync(1);
            var id = await BookAsync(owner, session, 1);
            var body = new { classId = session.Id, seats = 1 };
            await club.RejectedAsync(other.Client, "/enrollments", body,
                HttpStatusCode.Conflict, "capacity-exceeded", "retry");

            AssertCancelled(await UpdatedAsync(owner.Client, $"/enrollments/{id}/cancel"), id, 1);
            var result = await CreatedAsync(other.Client, "/enrollments", body, "retry");
            var active = await club.Db.Enrollments.SingleAsync(x => x.ClassId == session.Id && x.Status == "active");
            active.Id.ShouldBe(result.GetProperty("id").GetInt64());
            active.UserId.ShouldBe(other.Id);
            (await club.BalanceAsync(owner)).ShouldBe(1);
            (await club.BalanceAsync(other)).ShouldBe(0);
        });

    [TestMethod]
    public Task FailureSavingTheRefundRollsBackTheEarlierCancellationAndPromotion() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 2);
            var other = await club.MemberAsync(102, 2);
            var session = await club.ClassAsync(2);
            var id = await BookAsync(owner, session, 2);
            await WaitAsync(other, session, 2);
            var path = $"/enrollments/{id}/cancel";

            await club.Db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE passes ADD CONSTRAINT test_abort_refund CHECK (remaining_visits <= 1) NOT VALID");
            var before = await club.SnapshotAsync();
            using var failed = await PostAsync(owner.Client, path, null);
            var problem = await failed.ReadJsonAsync(HttpStatusCode.InternalServerError);
            problem.GetProperty("status").GetInt32().ShouldBe(500);
            problem.GetProperty("title").GetString().ShouldNotBeNullOrWhiteSpace();
            problem.GetRawText().ShouldNotContain("test_abort_refund");
            problem.GetRawText().ShouldNotContain("Npgsql");
            (await club.SnapshotAsync()).ShouldBe(before);

            await club.Db.Database.ExecuteSqlRawAsync("ALTER TABLE passes DROP CONSTRAINT test_abort_refund");
            AssertCancelled(await UpdatedAsync(owner.Client, path), id, 2);
            (await club.BalanceAsync(owner)).ShouldBe(2);
            (await club.BalanceAsync(other)).ShouldBe(0);
            (await club.Db.WaitlistEntries.SingleAsync()).Status.ShouldBe(WaitlistStatus.Promoted);
        });
}
