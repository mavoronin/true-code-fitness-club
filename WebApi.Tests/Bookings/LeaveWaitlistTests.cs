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
}
