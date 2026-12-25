using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class BookingLifecycleTests
{
    [TestMethod]
    public Task ReleasePromotesTheWaitingGroupAndImmediatelyUpdatesBothCardsScheduleAndRoomLoad() =>
        InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(101, 3);
            var member = await club.MemberAsync(102, 3);
            var admin = await club.MemberAsync(1, 1, admin: true);
            var session = await club.ClassAsync(4, new DateTime(2180, 4, 7, 11, 0, 0, DateTimeKind.Utc));
            var original = await BookAsync(owner, session, 3);
            var existing = await BookAsync(member, session, 1);
            var request = await WaitAsync(member, session, 2);

            static async Task<JsonElement> Get(Member user, string path)
            {
                using var response = await user.Client.GetAsync(path);
                return await response.ReadJsonAsync(HttpStatusCode.OK);
            }

            async Task CheckViews(int mySeats, int freeSeats, int bookedSeats, int visits)
            {
                var card = await Get(member, $"/enrollments/{existing}");
                card.GetProperty("pass").GetProperty("remainingVisits").GetInt32().ShouldBe(visits);
                var schedule = await Get(member,
                    $"/schedule?from=2180-04-07T00:00Z&to=2180-04-08T00:00Z&roomId={session.RoomId}");
                var item = schedule.GetProperty("items").EnumerateArray().Single();
                item.GetProperty("classId").GetInt64().ShouldBe(session.Id);
                item.GetProperty("mySeats").GetInt32().ShouldBe(mySeats);
                item.GetProperty("freeSeats").GetInt32().ShouldBe(freeSeats);
                var report = await Get(admin, $"/analytics/load?from=2180-04-07&to=2180-04-07&roomId={session.RoomId}");
                var row = report.GetProperty("items").EnumerateArray().Single();
                row.GetProperty("classesCount").GetInt32().ShouldBe(1);
                row.GetProperty("totalCapacity").GetInt32().ShouldBe(4);
                row.GetProperty("bookedSeats").GetInt32().ShouldBe(bookedSeats);
            }

            await CheckViews(1, 0, 4, 2);
            var cancelled = await UpdatedAsync(owner.Client, $"/enrollments/{original}/cancel");
            cancelled.GetProperty("refundedVisits").GetInt32().ShouldBe(3);
            await CheckViews(3, 1, 3, 0);

            var entry = await club.Db.WaitlistEntries.SingleAsync(x => x.Id == request);
            entry.Status.ShouldBe("promoted");
            var promoted = await Get(member, $"/enrollments/{entry.EnrollmentId}");
            promoted.GetProperty("seats").GetInt32().ShouldBe(2);
            promoted.GetProperty("status").GetString().ShouldBe("active");
            var prior = await Get(owner, $"/enrollments/{original}");
            prior.GetProperty("status").GetString().ShouldBe("cancelled");
            prior.GetProperty("pass").GetProperty("remainingVisits").GetInt32().ShouldBe(3);
            (await club.BalanceAsync(member)).ShouldBe(0);
            (await club.BalanceAsync(owner)).ShouldBe(3);
        });
}
