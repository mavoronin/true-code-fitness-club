using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Queries.QueryApplicationFactory;
using static WebApi.Tests.Queries.QueryData;

namespace WebApi.Tests.Queries;

[TestClass]
public class RoomLoadTests
{
    private const string Period = "from=2181-01-02&to=2181-01-03";

    [TestMethod]
    public async Task RowsUseUtcStartDateAndCountEachClassOnlyOnce()
    {
        await using var factory = new QueryApplicationFactory();
        using var admin = await factory.LoginAsync(Admin);
        await using var db = factory.CreateDb();
        var owner = (await db.Users.SingleAsync(x => x.Email == Member)).Id;
        var other = (await db.Users.SingleAsync(x => x.Email == OtherMember)).Id;
        var start = new DateTime(2181, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var rooms = new[] { new Room { Name = "Load B" }, new Room { Name = "Load A" } };
        db.Rooms.AddRange(rooms);
        await db.SaveChangesAsync();
        var first = rooms.MinBy(x => x.Id)!;
        var second = rooms.MaxBy(x => x.Id)!;
        var morning = Session(first, start, 10);
        var evening = Session(first, start.AddDays(1).AddMinutes(-10));
        var cancelled = Session(first, start.AddHours(6), cancelled: true);
        var overnight = Session(second, start.AddDays(1).AddMicroseconds(-1), 5);
        var midnight = Session(second, start.AddDays(1), 12);
        db.Classes.AddRange(midnight, overnight, evening, morning, cancelled,
            Session(first, start.AddMicroseconds(-1)), Session(first, start.AddDays(2)),
            Session(first, start.AddDays(1), cancelled: true));
        db.Enrollments.AddRange(
            Booking(morning, owner, 2), Booking(morning, other, 3), Booking(morning, owner, 4, cancelled: true),
            Booking(cancelled, owner, 3), Booking(overnight, other, 1));
        await db.SaveChangesAsync();

        var rows = Items(await factory.GetAsync(admin, "/analytics/load?" + Period));
        rows.Length.ShouldBe(3);
        AssertRow(rows[0], "2181-01-02", first, 2, 18, 5);
        AssertRow(rows[1], "2181-01-02", second, 1, 5, 1);
        AssertRow(rows[2], "2181-01-03", second, 1, 12, 0);
    }

    [TestMethod]
    public async Task SingleDayAndRoomKeepOnlyMatchingClassesIncludingUnbookedOnes()
    {
        await using var factory = new QueryApplicationFactory();
        using var admin = await factory.LoginAsync(Admin);
        await using var db = factory.CreateDb();
        var start = new DateTime(2181, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var room = new Room { Name = "Load single" };
        db.Classes.AddRange(
            Session(room, start.AddDays(1).AddMicroseconds(-1), 7),
            Session(room, start.AddDays(1), 12),
            Session(new Room { Name = "Load other" }, start, 5),
            Session(room, start.AddHours(1), 6, cancelled: true));
        await db.SaveChangesAsync();

        const string path = "/analytics/load?from=2181-02-01&to=2181-02-01&roomId=";
        var row = Items(await factory.GetAsync(admin, path + room.Id)).Single();
        AssertRow(row, "2181-02-01", room, 1, 7, 0);
        Items(await factory.GetAsync(admin, path + long.MaxValue)).ShouldBeEmpty();
        Items(await factory.GetAsync(admin, path + "-1")).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task LastCalendarDayIncludesItsFinalMicrosecond()
    {
        await using var factory = new QueryApplicationFactory();
        using var admin = await factory.LoginAsync(Admin);
        await using var db = factory.CreateDb();
        var room = new Room { Name = "Load last day" };
        var last = DateTime.SpecifyKind(DateTime.MaxValue.AddTicks(-9), DateTimeKind.Utc);
        db.Classes.AddRange(Session(room, last, 4), Session(room, last.AddDays(-1), 3));
        await db.SaveChangesAsync();

        var path = $"/analytics/load?from=9999-12-31&to=9999-12-31&roomId={room.Id}";
        AssertRow(Items(await factory.GetAsync(admin, path)).Single(), "9999-12-31", room, 1, 4, 0);
    }

    [TestMethod]
    public async Task InvalidCalendarDatesAndRoomsDoNotQueryOrChangeBookings()
    {
        await using var factory = new QueryApplicationFactory();
        using var admin = await factory.LoginAsync(Admin);
        foreach (var parameters in new[]
                 {
                     "", "from=2181-01-02", "to=2181-01-03", "from=&to=2181-01-03", "from=2181-01-02&to=",
                     "from=2181-01-03&to=2181-01-02", "from=2181-01-02T00:00Z&to=2181-01-03",
                     "from=2181-01-02&to=2181-01-03T00:00:00", "from=2181-1-2&to=2181-01-03",
                     "from=2181-02-29&to=2181-03-01", "from=2181-01-02&to=bad",
                     Period + "&roomId=", Period + "&roomId=x", Period + "&roomId=9223372036854775808"
                 })
        {
            await factory.ShouldRejectAsync(admin, "/analytics/load?" + parameters, HttpStatusCode.BadRequest);
        }
    }

    [TestMethod]
    public async Task OnlyAdminsMayRequestLoad()
    {
        await using var factory = new QueryApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var member = await factory.LoginAsync(Member);
        const string path = "/analytics/load?" + Period;
        await factory.ShouldRejectAsync(anonymous, path, HttpStatusCode.Unauthorized);
        anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid");
        await factory.ShouldRejectAsync(anonymous, path, HttpStatusCode.Unauthorized);
        await factory.ShouldRejectAsync(member, path, HttpStatusCode.Forbidden);
        await factory.ShouldRejectAsync(member, "/analytics/load", HttpStatusCode.Forbidden);
    }

    private static JsonElement[] Items(JsonElement json)
    {
        json.ShouldHaveFields("items");
        return json.GetProperty("items").EnumerateArray().ToArray();
    }

    private static void AssertRow(JsonElement row, string date, Room room, int classes, int capacity, int seats)
    {
        row.ShouldHaveFields("date", "room", "classesCount", "totalCapacity", "bookedSeats");
        row.GetProperty("date").GetString().ShouldBe(date);
        var nested = row.GetProperty("room");
        nested.ShouldHaveFields("id", "name");
        nested.GetProperty("id").GetInt64().ShouldBe(room.Id);
        nested.GetProperty("name").GetString().ShouldBe(room.Name);
        row.GetProperty("classesCount").GetInt32().ShouldBe(classes);
        row.GetProperty("totalCapacity").GetInt32().ShouldBe(capacity);
        row.GetProperty("bookedSeats").GetInt32().ShouldBe(seats);
    }
}
