using System.Net;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class CreateEnrollmentTests
{
    private const string Path = "/enrollments";

    [TestMethod]
    public Task EachGroupGetsItsOwnBookingAndOnlyRecognizedFieldsDetermineReplay() =>
        InClubAsync(async club =>
        {
            var member = await club.MemberAsync(101, 5);
            var other = await club.MemberAsync(1, 2, admin: true);
            var session = await club.ClassAsync(5);
            var createdAt = club.Now;
            club.Factory.Clock.Advance(TimeSpan.FromTicks(7));
            var key = new string('k', 10_000);
            var body = new { classId = session.Id, seats = 1, userId = other.Id, requestedAt = session.StartsAt };
            var first = await CreatedAsync(member.Client, Path + "?userId=" + other.Id, body, key);
            first.ShouldHaveFields("id", "classId", "seats", "status", "createdAt");
            first.GetProperty("classId").GetInt64().ShouldBe(session.Id);
            first.GetProperty("seats").GetInt32().ShouldBe(1);
            first.GetProperty("status").GetString().ShouldBe("active");
            first.GetProperty("createdAt").GetDateTime().ShouldBe(createdAt);
            first.GetProperty("createdAt").GetDateTime().Kind.ShouldBe(DateTimeKind.Utc);
            var firstId = first.GetProperty("id").GetInt64();
            firstId.ShouldBePositive();

            var guests = await CreatedAsync(member.Client, Path, new { classId = session.Id, seats = 2 }, key);
            guests.GetProperty("id").GetInt64().ShouldNotBe(firstId);
            var extra = await CreatedAsync(member.Client, Path, body, key + "x");
            extra.GetProperty("id").GetInt64().ShouldNotBe(firstId);
            var admin = await CreatedAsync(other.Client, Path, body, key);
            admin.GetProperty("id").GetInt64().ShouldNotBe(firstId);

            var before = await club.SnapshotAsync();
            var reordered = $$""" { "seats" : 1, "other" : {"value": null}, "classId" : {{session.Id}} } """;
            var replay = await CreatedAsync(member.Client, Path, reordered, key);
            replay.GetRawText().ShouldBe(first.GetRawText());
            (await club.SnapshotAsync()).ShouldBe(before);

            var stored = await club.Db.Enrollments.Where(x => x.ClassId == session.Id).OrderBy(x => x.Id).ToArrayAsync();
            stored.Select(x => x.Seats).ShouldBe([1, 2, 1, 1]);
            stored.Select(x => x.UserId).ShouldBe([member.Id, member.Id, member.Id, other.Id]);
            stored[0].Id.ShouldBe(firstId);
            stored.All(x => x.CreatedAt == createdAt && x.Status == EnrollmentStatus.Active).ShouldBeTrue();
            (await club.BalanceAsync(member)).ShouldBe(1);
            (await club.BalanceAsync(other)).ShouldBe(1);
            (await club.Db.IdempotencyRecords.CountAsync()).ShouldBe(4);
            (await club.Db.WaitlistEntries.AnyAsync()).ShouldBeFalse();
        });

    [TestMethod]
    public Task ConflictsFollowClassCapacityAndPassOrderAndLeaveNoQueueOrFailedClaim() =>
        InClubAsync(async club =>
        {
            var expired = await club.MemberAsync(101, 0, -1);
            var current = await club.MemberAsync(102, 1);
            var cancelled = await club.ClassAsync(1, club.Now, true);
            var started = await club.ClassAsync(1, club.Now);
            var upcoming = await club.ClassAsync(2);

            Task Reject(Member member, Class session, int seats, string reason) =>
                club.RejectedAsync(member.Client, Path, new { classId = session.Id, seats },
                    HttpStatusCode.Conflict, reason, "retry");

            await Reject(expired, cancelled, 2, "class-cancelled");
            await Reject(expired, started, 2, "class-started");
            await Reject(expired, upcoming, int.MaxValue, "capacity-exceeded");
            await Reject(expired, upcoming, 2, "pass-expired");
            await Reject(current, upcoming, 2, "pass-exhausted");
            await CreatedAsync(current.Client, Path, new { classId = upcoming.Id, seats = 1 }, "book");
            await Reject(expired, upcoming, int.MaxValue, "capacity-exceeded");
            await Reject(current, upcoming, 2, "capacity-exceeded");
            await Reject(current, upcoming, 1, "pass-exhausted");

            await club.Db.Classes.Where(x => x.Id == upcoming.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Capacity, 3));
            await club.Db.Passes.Where(x => x.UserId == current.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.RemainingVisits, 2));
            await CreatedAsync(current.Client, Path, new { classId = upcoming.Id, seats = 2 }, "retry");
            (await club.BalanceAsync(current)).ShouldBe(0);
            (await club.Db.WaitlistEntries.AnyAsync()).ShouldBeFalse();
            (await club.Db.IdempotencyRecords.CountAsync()).ShouldBe(2);
        });

    [TestMethod]
    public Task ReplayReturnsTheOriginalBookingAfterCancellationPassExpiryAndClassStart() =>
        InClubAsync(async club =>
        {
            var member = await club.MemberAsync(101, 1);
            var session = await club.ClassAsync(1, club.Now.AddHours(1));
            var body = new { classId = session.Id, seats = 1 };
            var first = await CreatedAsync(member.Client, Path, body, "booking");
            var id = first.GetProperty("id").GetInt64();
            var cancelled = await UpdatedAsync(member.Client, $"/enrollments/{id}/cancel");
            cancelled.GetProperty("status").GetString().ShouldBe("cancelled");
            (await club.BalanceAsync(member)).ShouldBe(0);
            club.Factory.Clock.Advance(TimeSpan.FromDays(3));

            var before = await club.SnapshotAsync();
            var replay = await CreatedAsync(member.Client, Path, body, "booking");
            replay.GetRawText().ShouldBe(first.GetRawText());
            (await club.SnapshotAsync()).ShouldBe(before);
        });

    [TestMethod]
    [DataRow("same")]
    [DataRow("capacity-exceeded")]
    [DataRow("pass-exhausted")]
    public Task ConcurrentCreatesUseOnlyOneSeatAndOneVisit(string outcome) =>
        InClubAsync(async club =>
        {
            var first = await club.MemberAsync(101, 1);
            var second = outcome == "capacity-exceeded" ? await club.MemberAsync(102, 1) : first;
            var session = await club.ClassAsync(1);
            var other = outcome == "pass-exhausted" ? await club.ClassAsync(1) : session;
            var responses = await StartTogetherAsync(
                () => PostAsync(first.Client, Path, new { classId = session.Id, seats = 1 }, "one"),
                () => PostAsync(second.Client, Path, new { classId = other.Id, seats = 1 }, "one"));
            using var winner = responses.First(x => x.IsSuccessStatusCode);
            using var contender = responses.Single(x => x != winner);
            var booked = await winner.ReadJsonAsync(HttpStatusCode.Created);
            if (outcome == "same")
            {
                var repeated = await contender.ReadJsonAsync(HttpStatusCode.Created);
                repeated.GetRawText().ShouldBe(booked.GetRawText());
            }
            else
            {
                var refused = await contender.ReadJsonAsync(HttpStatusCode.Conflict);
                refused.GetProperty("reason").GetString().ShouldBe(outcome);
            }

            var stored = await club.Db.Enrollments.SingleAsync(x => x.ClassId == session.Id || x.ClassId == other.Id);
            stored.Id.ShouldBe(booked.GetProperty("id").GetInt64());
            stored.Seats.ShouldBe(1);
            stored.Status.ShouldBe(EnrollmentStatus.Active);
            (await club.BalanceAsync(first)).ShouldBe(stored.UserId == first.Id ? 0 : 1);
            (await club.BalanceAsync(second)).ShouldBe(stored.UserId == second.Id ? 0 : 1);
            (await club.Db.IdempotencyRecords.CountAsync()).ShouldBe(1);
            (await club.Db.WaitlistEntries.AnyAsync()).ShouldBeFalse();
        });
}
