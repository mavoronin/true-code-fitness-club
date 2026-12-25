using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using static WebApi.Tests.Queries.QueryApplicationFactory;
using static WebApi.Tests.Queries.QueryData;

namespace WebApi.Tests.Queries;

[TestClass]
public class ScheduleTests
{
    private const string Period = "from=2180-11-01T00:00Z&to=2180-11-02T00:00Z";

    [TestMethod]
    public async Task ScheduleIncludesStartedClassesAndCountsOnlyActiveSeatsOfTheJwtUser()
    {
        await using var factory = new QueryApplicationFactory();
        using var member = await factory.LoginAsync(Member);
        using var admin = await factory.LoginAsync(Admin);
        await using var db = factory.CreateDb();
        var owner = (await db.Users.SingleAsync(x => x.Email == Member)).Id;
        var other = (await db.Users.SingleAsync(x => x.Email == OtherMember)).Id;
        var start = new DateTime(2001, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        var room = new Room { Name = "Schedule A" };
        var first = Session(room, start);
        var full = Session(room, start.AddHours(1), 2);
        db.Classes.AddRange(Session(room, start.AddMinutes(-1)), first, full,
            Session(room, start.AddMinutes(30), cancelled: true), Session(room, start.AddHours(2)));
        db.Enrollments.AddRange(Booking(first, owner, 1), Booking(first, owner, 2),
            Booking(first, owner, 2, cancelled: true), Booking(first, other, 4), Booking(full, other, 3));
        await db.SaveChangesAsync();

        var path = $"/schedule?from=2001-03-10T03:00%2B03:00&to=2001-03-10T02:00&userId={other}";
        var rows = Page(await factory.GetAsync(member, path), out var token);
        rows.Length.ShouldBe(2);
        AssertItem(rows[0], first, 1, 3);
        AssertItem(rows[1], full, 0, 0);
        token.ShouldBeNull();

        var adminRows = Page(await factory.GetAsync(admin, path), out _);
        AssertItem(adminRows[0], first, 1, 0);
    }

    [TestMethod]
    public async Task BothBoundsKeepTheSeventhDigitAgainstMicrosecondStorage()
    {
        await using var factory = new QueryApplicationFactory();
        using var client = await factory.LoginAsync(Member);
        await using var db = factory.CreateDb();
        var start = new DateTime(2180, 10, 1, 12, 0, 0, DateTimeKind.Utc).AddTicks(1234560);
        var room = new Room { Name = "Schedule precision" };
        var first = Session(room, start);
        var next = Session(room, start.AddMicroseconds(1));
        var last = Session(room, DateTime.SpecifyKind(DateTime.MaxValue.AddTicks(-9), DateTimeKind.Utc));
        db.Classes.AddRange(first, next, last);
        await db.SaveChangesAsync();

        async Task<long[]> Ids(string from, string to)
        {
            var json = await factory.GetAsync(client, $"/schedule?from={from}&to={to}&roomId={room.Id}");
            var rows = Page(json, out var token);
            token.ShouldBeNull();
            return rows.Select(x => x.GetProperty("classId").GetInt64()).ToArray();
        }

        const string time = "2180-10-01T12:00:00.";
        (await Ids(time + "1234561Z", time + "1234571Z")).ShouldBe([next.Id]);
        (await Ids(time + "123456", time + "1234561")).ShouldBe([first.Id]);
        (await Ids(time + "1234561", time + "1234569")).ShouldBeEmpty();
        (await Ids("9999-12-31T23:59:59.999999Z", "9999-12-31T23:59:59.9999999Z")).ShouldBe([last.Id]);
    }

    [TestMethod]
    public async Task CursorResumesAfterATieAndReappliesTheCurrentFiltersAndIdentity()
    {
        await using var factory = new QueryApplicationFactory();
        using var member = await factory.LoginAsync(Member);
        using var other = await factory.LoginAsync(OtherMember);
        await using var db = factory.CreateDb();
        var owner = (await db.Users.SingleAsync(x => x.Email == Member)).Id;
        var start = new DateTime(2180, 11, 1, 12, 0, 0, DateTimeKind.Utc).AddMicroseconds(1);
        var room = new Room { Name = "Schedule cursor A" };
        var secondRoom = new Room { Name = "Schedule cursor B" };
        var later = Session(room, start.AddMinutes(1));
        var sameTime = new[] { Session(room, start), Session(room, start), Session(room, start) };
        db.Classes.Add(later);
        db.Classes.AddRange(sameTime);
        await db.SaveChangesAsync();
        var ordered = sameTime.OrderBy(x => x.Id).ToArray();
        ordered[1].Room = secondRoom;
        db.Enrollments.Add(Booking(ordered[1], owner, 2));
        db.WaitlistEntries.Add(new WaitlistEntry
        {
            UserId = owner, ClassId = ordered[1].Id, Seats = 1, CreatedAt = start.AddDays(-1)
        });
        await db.SaveChangesAsync();

        var path = $"/schedule?{Period}&limit=1";
        var first = Page(await factory.GetAsync(member, path), out var token).Single();
        AssertItem(first, ordered[0], 8, 0);
        token.ShouldBe(Encode(FormattableString.Invariant($"{start.Ticks}:{ordered[0].Id}")));

        var after = path + "&continuationToken=" + token;
        var second = Page(await factory.GetAsync(member, after), out var nextToken).Single();
        AssertItem(second, ordered[1], 6, 2);
        nextToken.ShouldNotBeNullOrEmpty();
        var another = Page(await factory.GetAsync(other, after), out _).Single();
        AssertItem(another, ordered[1], 6, 0);
        var filtered = Page(await factory.GetAsync(member, after + $"&roomId={room.Id}"), out _).Single();
        AssertItem(filtered, ordered[2], 8, 0);

        ordered[1].IsCancelled = true;
        await db.SaveChangesAsync();
        var current = Page(await factory.GetAsync(member, after), out _).Single();
        AssertItem(current, ordered[2], 8, 0);
    }

    [TestMethod]
    public async Task DefaultAndMaximumPageSizesStopAtTheLastFullPage()
    {
        await using var factory = new QueryApplicationFactory();
        using var member = await factory.LoginAsync(Member);
        await using var db = factory.CreateDb();
        var room = new Room { Name = "Schedule pages" };
        var start = new DateTime(2180, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var classes = Enumerable.Range(0, 100).Select(i => Session(room, start.AddMinutes(99 - i))).ToArray();
        db.Classes.AddRange(classes);
        await db.SaveChangesAsync();
        var expected = classes.OrderBy(x => x.StartsAt).Select(x => x.Id).ToArray();
        var path = $"/schedule?from=2180-12-01T00:00&to=2180-12-02T00:00&roomId={room.Id}";

        var all = Page(await factory.GetAsync(member, path + "&limit=100"), out var token);
        all.Select(x => x.GetProperty("classId").GetInt64()).ShouldBe(expected);
        token.ShouldBeNull();
        for (var index = 0; index < 5; index++)
        {
            var page = path + (token == null ? "" : "&continuationToken=" + token);
            var rows = Page(await factory.GetAsync(member, page), out token);
            rows.Select(x => x.GetProperty("classId").GetInt64()).ShouldBe(expected.Skip(index * 20).Take(20));
            if (index < 4)
            {
                token.ShouldNotBeNullOrEmpty();
            }
        }
        token.ShouldBeNull();
        var missing = await factory.GetAsync(member, $"/schedule?{Period}&roomId={long.MaxValue}");
        Page(missing, out token).ShouldBeEmpty();
        token.ShouldBeNull();
    }

    [TestMethod]
    public async Task InvalidPeriodsAndParametersFailBeforeReadingTheDatabase()
    {
        await using var factory = new QueryApplicationFactory();
        using var member = await factory.LoginAsync(Member);
        foreach (var parameters in new[]
                 {
                     "", "from=2180-11-01T00:00", "to=2180-11-02T00:00", "from=&to=2180-11-02T00:00",
                     "from=2180-11-01T00:00&to=", "from=2180-11-01&to=2180-11-02T00:00",
                     "from=2180-11-01T00:00&to=2180-11-01T00:00:00.Z", "from=2180-11-01T00:00&to=bad",
                     "from=2180-11-01T00:00&to=2180-11-01T00:00", "from=2180-11-02T00:00&to=2180-11-01T00:00",
                     Period + "&roomId=", Period + "&roomId=x", Period + "&roomId=9223372036854775808",
                     Period + "&limit=", Period + "&limit=-1", Period + "&limit=0", Period + "&limit=101",
                     Period + "&limit=2.1", Period + "&limit=abc"
                 })
        {
            await factory.ShouldRejectAsync(member, "/schedule?" + parameters, HttpStatusCode.BadRequest);
        }
    }

    [TestMethod]
    public async Task InvalidBase64UrlAndNonCanonicalPositionsAreRejected()
    {
        await using var factory = new QueryApplicationFactory();
        using var member = await factory.LoginAsync(Member);
        foreach (var token in new[]
                 {
                     "", " ", "not/valid+", "x", new string('A', 100), Encode("10:10") + "=", Encode("01:1"),
                     Encode("10"), Encode("10:2:1"), Encode("-10:1"), Encode("1:2"), Encode("10:x"),
                     Encode("3155378976000000000:1"), Encode("10:9223372036854775808"), Encode("10:01")
                 })
        {
            await factory.ShouldRejectAsync(member, $"/schedule?{Period}&continuationToken={Uri.EscapeDataString(token)}",
                HttpStatusCode.BadRequest);
        }
    }

    private static string Encode(string value) => Base64Url.EncodeToString(Encoding.ASCII.GetBytes(value));

    private static JsonElement[] Page(JsonElement json, out string? token)
    {
        json.ShouldHaveFields("items", "continuationToken");
        token = json.GetProperty("continuationToken").GetString();
        return json.GetProperty("items").EnumerateArray().ToArray();
    }

    private static void AssertItem(JsonElement row, Class session, int freeSeats, int mySeats)
    {
        row.ShouldHaveFields("classId", "title", "startsAt", "durationMinutes", "room", "capacity", "freeSeats", "mySeats");
        row.GetProperty("classId").GetInt64().ShouldBe(session.Id);
        row.GetProperty("title").GetString().ShouldBe(session.Title);
        row.GetProperty("startsAt").GetDateTime().Kind.ShouldBe(DateTimeKind.Utc);
        row.GetProperty("startsAt").GetDateTime().ShouldBe(session.StartsAt);
        row.GetProperty("durationMinutes").GetInt32().ShouldBe(session.DurationMinutes);
        var room = row.GetProperty("room");
        room.ShouldHaveFields("id", "name");
        room.GetProperty("id").GetInt64().ShouldBe(session.RoomId);
        room.GetProperty("name").GetString().ShouldBe(session.Room.Name);
        row.GetProperty("capacity").GetInt32().ShouldBe(session.Capacity);
        row.GetProperty("freeSeats").GetInt32().ShouldBe(freeSeats);
        row.GetProperty("mySeats").GetInt32().ShouldBe(mySeats);
    }
}
