using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using WebApi.Tests.Bookings;
using static WebApi.Tests.Queries.QueryApplicationFactory;
using static WebApi.Tests.Queries.QueryData;

namespace WebApi.Tests.Queries;

[TestClass]
public class EnrollmentCardTests
{
    [TestMethod]
    public async Task CardReadsAllBookingAndClassStatusesInOneStatement()
    {
        await using var factory = new QueryApplicationFactory();
        using var member = await factory.LoginAsync(Member);
        await using var db = factory.CreateDb();
        var owner = (await db.Users.SingleAsync(x => x.Email == Member)).Id;
        var pass = await db.Passes.SingleAsync(x => x.UserId == owner);
        var room = new Room { Name = "Card" };
        var start = new DateTime(2182, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddTicks(1234560);
        var open = Session(room, start);
        var cancelled = Session(room, start.AddDays(1), cancelled: true);
        var enrollments = new[]
        {
            Booking(open, owner, 1), Booking(open, owner, 2, cancelled: true),
            Booking(cancelled, owner, 3), Booking(cancelled, owner, 4, cancelled: true)
        };
        db.Enrollments.AddRange(enrollments);
        await db.SaveChangesAsync();

        foreach (var enrollment in enrollments)
        {
            var json = await factory.GetAsync(member, $"/enrollments/{enrollment.Id}");
            AssertCard(json, enrollment, pass);
        }
    }

    [TestMethod]
    public Task AnotherBookingChangesThePassShownOnAnExistingCard() =>
        BookingClub.InClubAsync(async club =>
        {
            var owner = await club.MemberAsync(1, 2, admin: true);
            using var client = owner.Client;
            var first = await club.ClassAsync(1, club.Now.AddDays(1));
            var second = await club.ClassAsync(1, club.Now.AddDays(2));
            var id = await BookingClub.BookAsync(owner, first, 1);

            async Task<int> RemainingVisitsAsync()
            {
                using var response = await client.GetAsync($"/enrollments/{id}");
                var card = await response.ReadJsonAsync(HttpStatusCode.OK);
                card.GetProperty("id").GetInt64().ShouldBe(id);
                return card.GetProperty("pass").GetProperty("remainingVisits").GetInt32();
            }

            (await RemainingVisitsAsync()).ShouldBe(1);
            await BookingClub.BookAsync(owner, second, 1);
            (await RemainingVisitsAsync()).ShouldBe(0);
        });

    [TestMethod]
    public async Task MissingAndForeignCardsAreHiddenEvenFromAdmins()
    {
        await using var factory = new QueryApplicationFactory();
        using var other = await factory.LoginAsync(OtherMember);
        using var admin = await factory.LoginAsync(Admin);
        await using var db = factory.CreateDb();
        var owner = (await db.Users.SingleAsync(x => x.Email == Member)).Id;
        var session = Session(new Room { Name = "Card access" },
            new DateTime(2182, 3, 1, 0, 0, 0, DateTimeKind.Utc), cancelled: true);
        var foreign = Booking(session, owner, 2, cancelled: true);
        db.Enrollments.Add(foreign);
        await db.SaveChangesAsync();

        foreach (var client in new[] { other, admin })
        {
            await factory.ShouldRejectAsync(client, $"/enrollments/{foreign.Id}?userId={owner}", HttpStatusCode.NotFound);
            await factory.ShouldRejectAsync(client, $"/enrollments/{long.MaxValue}", HttpStatusCode.NotFound);
            await factory.ShouldRejectAsync(client, "/enrollments/-1", HttpStatusCode.NotFound);
        }
    }

    [TestMethod]
    public async Task CardRequiresJwtAndBindsThePathAsALong()
    {
        await using var factory = new QueryApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var member = await factory.LoginAsync(Member);
        await factory.ShouldRejectAsync(anonymous, "/enrollments/1", HttpStatusCode.Unauthorized);
        anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid");
        await factory.ShouldRejectAsync(anonymous, "/enrollments/1", HttpStatusCode.Unauthorized);
        await factory.ShouldRejectAsync(member, "/enrollments/abc", HttpStatusCode.BadRequest);
        await factory.ShouldRejectAsync(member, "/enrollments/9223372036854775808", HttpStatusCode.BadRequest);
    }

    private static void AssertCard(JsonElement json, Enrollment enrollment, Pass pass)
    {
        json.ShouldHaveFields("id", "status", "seats", "createdAt", "class", "pass");
        json.GetProperty("id").GetInt64().ShouldBe(enrollment.Id);
        json.GetProperty("status").GetString().ShouldBe(enrollment.Status);
        json.GetProperty("seats").GetInt32().ShouldBe(enrollment.Seats);
        json.GetProperty("createdAt").GetDateTime().Kind.ShouldBe(DateTimeKind.Utc);
        json.GetProperty("createdAt").GetDateTime().ShouldBe(enrollment.CreatedAt);

        var session = json.GetProperty("class");
        session.ShouldHaveFields("id", "title", "startsAt", "durationMinutes", "isCancelled", "room");
        session.GetProperty("id").GetInt64().ShouldBe(enrollment.ClassId);
        session.GetProperty("title").GetString().ShouldBe(enrollment.Class.Title);
        session.GetProperty("startsAt").GetDateTime().Kind.ShouldBe(DateTimeKind.Utc);
        session.GetProperty("startsAt").GetDateTime().ShouldBe(enrollment.Class.StartsAt);
        session.GetProperty("durationMinutes").GetInt32().ShouldBe(enrollment.Class.DurationMinutes);
        session.GetProperty("isCancelled").GetBoolean().ShouldBe(enrollment.Class.IsCancelled);

        var room = session.GetProperty("room");
        room.ShouldHaveFields("id", "name");
        room.GetProperty("id").GetInt64().ShouldBe(enrollment.Class.RoomId);
        room.GetProperty("name").GetString().ShouldBe(enrollment.Class.Room.Name);

        var membership = json.GetProperty("pass");
        membership.ShouldHaveFields("remainingVisits", "validUntil");
        membership.GetProperty("remainingVisits").GetInt32().ShouldBe(pass.RemainingVisits);
        membership.GetProperty("validUntil").GetString()
            .ShouldBe(pass.ValidUntil.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
}
