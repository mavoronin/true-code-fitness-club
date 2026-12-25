using System.Net;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class LeaveWaitlistTests
{
    private static string Path(long id) => $"/enrollments/waitlist/{id}/cancel";

    private static void AssertLeft(JsonElement result, long id)
    {
        result.ShouldHaveFields("id", "status");
        result.GetProperty("id").GetInt64().ShouldBe(id);
        result.GetProperty("status").GetString().ShouldBe("cancelled");
    }

    [TestMethod]
    public Task OnlyTheFirstDepartureRestartsIssuanceAndAFormerMemberCanJoinAgain() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 3);
            var first = await club.MemberAsync(102, 3);
            var middle = await club.MemberAsync(1, 1, admin: true);
            var last = await club.MemberAsync(103, 1);
            var session = await club.ClassAsync(3);
            var booking = await BookAsync(owner, session, 3);
            var firstId = await WaitAsync(first, session, 3);
            var middleId = await WaitAsync(middle, session, 1);
            await WaitAsync(last, session, 1);
            await UpdatedAsync(owner.Client, $"/enrollments/{booking}/seats", new { seats = 2 });
            await BookAsync(first, await club.ClassAsync(3), 3);

            AssertLeft(await UpdatedAsync(middle.Client, Path(middleId)), middleId);
            var states = await club.Db.WaitlistEntries.OrderBy(x => x.Id).Select(x => x.Status).ToArrayAsync();
            states.ShouldBe(["waiting", "cancelled", "waiting"]);
            (await club.BalanceAsync(last)).ShouldBe(1);

            AssertLeft(await UpdatedAsync(first.Client, Path(firstId)), firstId);
            var after = await club.Db.WaitlistEntries.OrderBy(x => x.Id).ToArrayAsync();
            after.Select(x => x.Status).ShouldBe(["cancelled", "cancelled", "promoted"]);
            after[2].EnrollmentId.ShouldNotBeNull();
            (await club.BalanceAsync(last)).ShouldBe(0);
            (await club.BalanceAsync(middle)).ShouldBe(1);
            (await club.BalanceAsync(first)).ShouldBe(0);
            var newId = await WaitAsync(middle, session, 1);
            newId.ShouldNotBe(middleId);
            var snapshot = await club.SnapshotAsync();
            AssertLeft(await UpdatedAsync(middle.Client, Path(middleId)), middleId);
            (await club.SnapshotAsync()).ShouldBe(snapshot);
        });

    [TestMethod]
    public Task OnlyTheOwnerCanLeaveAndAllTerminalReasonsExceptPromotionArePreserved() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 1);
            var member = await club.MemberAsync(102, 1);
            var other = await club.MemberAsync(1, 1, admin: true);
            var session = await club.ClassAsync(1);
            await BookAsync(owner, session, 1);
            var id = await WaitAsync(member, session, 1);
            using var anonymous = club.Factory.CreateClient();
            await club.RejectedAsync(anonymous, Path(id), null, HttpStatusCode.Unauthorized);
            await club.RejectedAsync(other.Client, Path(id) + "?userId=" + member.Id, null, HttpStatusCode.NotFound);
            await club.RejectedAsync(member.Client, Path(-1), null, HttpStatusCode.NotFound);
            await club.RejectedAsync(member.Client, "/enrollments/waitlist/abc/cancel", null, HttpStatusCode.BadRequest);

            foreach (var status in new[] { "expired", "rejected", "class-cancelled", "cancelled" })
            {
                await club.Db.WaitlistEntries.Where(x => x.Id == id)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, status));
                var before = await club.SnapshotAsync();
                AssertLeft(await UpdatedAsync(member.Client, Path(id)), id);
                (await club.SnapshotAsync()).ShouldBe(before);
            }
        });

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task LeavingBeforePeriodicCleanupOfACancelledOrStartedClassCannotIssueSeats(bool cancelled) =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 2);
            var first = await club.MemberAsync(102, 2);
            var second = await club.MemberAsync(103, 1);
            var session = await club.ClassAsync(2);
            var booking = await BookAsync(owner, session, 2);
            var id = await WaitAsync(first, session, 2);
            await WaitAsync(second, session, 1);
            await UpdatedAsync(owner.Client, $"/enrollments/{booking}/seats", new { seats = 1 });
            var startsAt = cancelled ? session.StartsAt : club.Now;
            await club.Db.Classes.Where(x => x.Id == session.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.StartsAt, startsAt).SetProperty(x => x.IsCancelled, cancelled));

            AssertLeft(await UpdatedAsync(first.Client, Path(id)), id);
            var states = await club.Db.WaitlistEntries.OrderBy(x => x.Id).Select(x => x.Status).ToArrayAsync();
            states.ShouldBe(["cancelled", "waiting"]);
            (await club.Db.Enrollments.SingleAsync(x => x.ClassId == session.Id)).Id.ShouldBe(booking);
            (await club.BalanceAsync(second)).ShouldBe(1);
        });

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task PromotionAndExitSerializeInEitherOrderAndReplayKeepsTheOriginalThirdPosition(bool exitFirst) =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 3);
            var first = await club.MemberAsync(102, 1);
            var second = await club.MemberAsync(103, 1);
            var third = await club.MemberAsync(104, 1);
            var session = await club.ClassAsync(3);
            var booking = await BookAsync(owner, session, 3);
            await WaitAsync(first, session, 1);
            await WaitAsync(second, session, 1);
            var body = new { classId = session.Id, seats = 1 };
            const string join = "/enrollments/waitlist";
            var initial = await CreatedAsync(third.Client, join, body, "third");
            initial.GetProperty("position").GetInt32().ShouldBe(3);
            var id = initial.GetProperty("id").GetInt64();

            Task<HttpResponseMessage> Cancel() => PostAsync(owner.Client, $"/enrollments/{booking}/cancel", null);
            Task<HttpResponseMessage> Exit() => PostAsync(third.Client, Path(id), null);
            var responses = exitFirst
                ? await BookingRace.InOrderAsync(club, session.Id, Exit, Cancel)
                : await BookingRace.InOrderAsync(club, session.Id, Cancel, Exit);
            using var cancelled = responses[exitFirst ? 1 : 0];
            using var left = responses[exitFirst ? 0 : 1];
            (await cancelled.ReadJsonAsync(HttpStatusCode.OK)).GetProperty("refundedVisits").GetInt32().ShouldBe(3);
            if (exitFirst)
            {
                AssertLeft(await left.ReadJsonAsync(HttpStatusCode.OK), id);
            }
            else
            {
                var problem = await left.ReadJsonAsync(HttpStatusCode.Conflict);
                problem.GetProperty("reason").GetString().ShouldBe("waitlist-promoted");
            }

            var target = await club.Db.WaitlistEntries.SingleAsync(x => x.Id == id);
            target.Status.ShouldBe(exitFirst ? "cancelled" : "promoted");
            var active = await club.Db.Enrollments.Where(x => x.ClassId == session.Id && x.Status == "active").ToArrayAsync();
            active.Length.ShouldBe(exitFirst ? 2 : 3);
            (active.SingleOrDefault(x => x.UserId == third.Id)?.Id).ShouldBe(target.EnrollmentId);
            (await club.BalanceAsync(third)).ShouldBe(exitFirst ? 1 : 0);
            (await club.BalanceAsync(first)).ShouldBe(0);
            (await club.BalanceAsync(second)).ShouldBe(0);
            var snapshot = await club.SnapshotAsync();
            if (exitFirst)
            {
                AssertLeft(await UpdatedAsync(third.Client, Path(id)), id);
            }
            else
            {
                await club.RejectedAsync(third.Client, Path(id), null, HttpStatusCode.Conflict, "waitlist-promoted");
            }

            var replay = await CreatedAsync(third.Client, join, body, "third");
            replay.GetRawText().ShouldBe(initial.GetRawText());
            (await club.SnapshotAsync()).ShouldBe(snapshot);
        });
}
