using System.Net;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class JoinWaitlistTests
{
    private const string Path = "/enrollments/waitlist";

    [TestMethod]
    public Task ASlowerServerCannotMoveALaterArrivalAheadOfTheFirstGroup() =>
        InClubAsync(async club =>
        {
            await using var slower = new ApiApplicationFactory
            {
                PostgresConnectionString = club.Factory.PostgresConnectionString,
                RedisPrefix = club.Factory.RedisPrefix,
                Clock = new FakeTimeProvider(club.Factory.Clock.GetUtcNow().AddSeconds(-1))
            };
            var owner = await club.MemberAsync(101, 1);
            var first = await club.MemberAsync(102, 1);
            var second = await new BookingClub(slower, club.Db).MemberAsync(103, 1);
            var session = await club.ClassAsync(1);
            var booking = await BookAsync(owner, session, 1);
            var body = new { classId = session.Id, seats = 1 };

            var earlier = await CreatedAsync(first.Client, Path, body, "first");
            var later = await CreatedAsync(second.Client, Path, body, "second");
            await UpdatedAsync(owner.Client, $"/enrollments/{booking}/cancel");

            var winner = await club.Db.Enrollments.SingleAsync(x =>
                x.ClassId == session.Id && x.Status == EnrollmentStatus.Active);
            var positions = (earlier.GetProperty("position").GetInt32(), later.GetProperty("position").GetInt32());
            positions.ShouldBe((1, 2));
            later.GetProperty("createdAt").GetDateTime().ShouldBe(earlier.GetProperty("createdAt").GetDateTime());
            winner.UserId.ShouldBe(first.Id);
            (await club.BalanceAsync(first)).ShouldBe(0);
            (await club.BalanceAsync(second)).ShouldBe(1);
            var queue = await club.Db.WaitlistEntries.OrderBy(x => x.Id).ToArrayAsync();
            queue.Select(x => x.Status).ShouldBe(["promoted", "waiting"]);
            queue[0].EnrollmentId.ShouldBe(winner.Id);
        });

    [TestMethod]
    public Task TiedPositionsUseIdsAndIgnoreEndedRequestsWithoutReservingSeatsOrVisits() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 4);
            var next = await club.MemberAsync(1, 3, admin: true);
            var last = await club.MemberAsync(102, 2);
            var session = await club.ClassAsync(3);
            var body = new { classId = session.Id, seats = 2, userId = next.Id };
            await CreatedAsync(owner.Client, "/enrollments", body, "shared");
            var createdAt = club.Now;
            club.Factory.Clock.Advance(TimeSpan.FromTicks(7));

            var first = await CreatedAsync(owner.Client, Path, body, "shared");
            first.ShouldHaveFields("id", "classId", "seats", "position", "createdAt");
            first.GetProperty("classId").GetInt64().ShouldBe(session.Id);
            first.GetProperty("seats").GetInt32().ShouldBe(2);
            first.GetProperty("position").GetInt32().ShouldBe(1);
            first.GetProperty("createdAt").GetDateTime().ShouldBe(createdAt);
            first.GetProperty("createdAt").GetDateTime().Kind.ShouldBe(DateTimeKind.Utc);
            var firstId = first.GetProperty("id").GetInt64();

            var second = await CreatedAsync(next.Client, Path, body, "shared");
            second.GetProperty("position").GetInt32().ShouldBe(2);
            second.GetProperty("id").GetInt64().ShouldBeGreaterThan(firstId);
            var waiting = await club.Db.WaitlistEntries.OrderBy(x => x.Id).ToArrayAsync();
            waiting.Select(x => x.UserId).ShouldBe([owner.Id, next.Id]);
            waiting.All(x => x.CreatedAt == createdAt && x.Status == WaitlistStatus.Waiting &&
                x.Seats == 2 && x.EnrollmentId == null).ShouldBeTrue();
            (await club.BalanceAsync(owner)).ShouldBe(2);
            (await club.BalanceAsync(next)).ShouldBe(3);
            (await club.Db.Enrollments.SingleAsync(x => x.ClassId == session.Id)).Seats.ShouldBe(2);

            await CreatedAsync(owner.Client, "/enrollments", new { classId = session.Id, seats = 1 }, "extra");
            (await club.BalanceAsync(owner)).ShouldBe(1);
            await UpdatedAsync(owner.Client, $"/enrollments/waitlist/{firstId}/cancel");
            var third = await CreatedAsync(last.Client, Path, body, "shared");
            third.GetProperty("position").GetInt32().ShouldBe(2);
            var before = await club.SnapshotAsync();
            var replay = await CreatedAsync(next.Client, Path, new { seats = 2, classId = session.Id }, "shared");
            replay.GetRawText().ShouldBe(second.GetRawText());
            (await club.SnapshotAsync()).ShouldBe(before);
        });

    [TestMethod]
    public Task JoinRejectsIneligibleAndDuplicateRequestsInPriorityOrder() =>
        InClubAsync(async club =>
        {
            var expired = await club.MemberAsync(101, 0, -1);
            var current = await club.MemberAsync(102, 1);
            var owner = await club.MemberAsync(103, 2);
            var cancelled = await club.ClassAsync(1, club.Now, true);
            var started = await club.ClassAsync(1, club.Now);
            var session = await club.ClassAsync(2);

            Task Reject(Member member, Class target, int seats, string reason) =>
                club.RejectedAsync(member.Client, Path, new { classId = target.Id, seats },
                    HttpStatusCode.Conflict, reason, "retry");

            await Reject(expired, cancelled, 3, "class-cancelled");
            await Reject(expired, started, 3, "class-started");
            await Reject(expired, session, 2, "seats-available");
            await Reject(current, session, 1, "seats-available");
            await Reject(expired, session, int.MaxValue, "request-exceeds-capacity");
            await CreatedAsync(owner.Client, "/enrollments", new { classId = session.Id, seats = 2 }, "fill");
            await Reject(expired, session, 1, "pass-expired");
            await Reject(current, session, 2, "pass-exhausted");
            await CreatedAsync(current.Client, Path, new { classId = session.Id, seats = 1 }, "retry");
            await Reject(current, session, 3, "already-waiting");
            await club.Db.Classes.Where(x => x.Id == session.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Capacity, 4));
            await Reject(current, session, 2, "already-waiting");
            await club.Db.Classes.Where(x => x.Id == session.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsCancelled, true));
            await Reject(current, session, 2, "class-cancelled");
        });

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task ConcurrentJoinsCreateOneEntryAndOnlyReplayAnIdenticalKey(bool replay) =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 1);
            var member = await club.MemberAsync(102, 1);
            var session = await club.ClassAsync(1);
            var body = new { classId = session.Id, seats = 1 };
            await CreatedAsync(owner.Client, "/enrollments", body, "fill");

            var responses = await StartTogetherAsync(
                () => PostAsync(member.Client, Path, body, "one"),
                () => PostAsync(member.Client, Path, body, replay ? "one" : "two"));
            using var success = responses.First(x => x.IsSuccessStatusCode);
            using var other = responses.Single(x => x != success);
            var first = await success.ReadJsonAsync(HttpStatusCode.Created);
            if (replay)
            {
                (await other.ReadJsonAsync(HttpStatusCode.Created)).GetRawText().ShouldBe(first.GetRawText());
            }
            else
            {
                var failure = await other.ReadJsonAsync(HttpStatusCode.Conflict);
                failure.GetProperty("reason").GetString().ShouldBe("already-waiting");
            }

            var waiting = await club.Db.WaitlistEntries.SingleAsync();
            waiting.Id.ShouldBe(first.GetProperty("id").GetInt64());
            waiting.Status.ShouldBe(WaitlistStatus.Waiting);
            waiting.UserId.ShouldBe(member.Id);
            (await club.BalanceAsync(member)).ShouldBe(1);
            (await club.Db.IdempotencyRecords.CountAsync()).ShouldBe(2);
        });
}
