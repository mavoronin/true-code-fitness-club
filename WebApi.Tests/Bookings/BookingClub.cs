using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace WebApi.Tests.Bookings;

internal sealed class BookingClub(ApiApplicationFactory factory, ClubDbContext db)
{
    internal sealed record Member(long Id, HttpClient Client);

    public ApiApplicationFactory Factory => factory;

    public ClubDbContext Db => db;

    public DateTime Now => factory.Clock.GetUtcNow().UtcDateTime;

    public static Task InClubAsync(Func<BookingClub, Task> scenario) =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await using var application = new ApiApplicationFactory
            {
                Clock = new FakeTimeProvider(new DateTimeOffset(2030, 3, 7, 10, 0, 0, TimeSpan.Zero).AddTicks(1234560)),
                PostgresConnectionString = db.Database.GetConnectionString()!
            };
            _ = application.Services;
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            await scenario(new BookingClub(application, db));
        });

    public async Task<Member> MemberAsync(int number, int visits, int validDays = 0, bool admin = false)
    {
        var email = admin ? $"admin{number:D3}@club.test" : $"user{number:D3}@club.test";
        var id = await db.Users.Where(x => x.Email == email).Select(x => x.Id).SingleAsync();
        var until = DateOnly.FromDateTime(Now).AddDays(validDays);
        (await db.Passes.Where(x => x.UserId == id).ExecuteUpdateAsync(setters =>
            setters.SetProperty(x => x.RemainingVisits, visits)
                .SetProperty(x => x.ValidUntil, until))).ShouldBe(1);

        return new Member(id, await factory.LoginAsync(email));
    }

    public async Task<Class> ClassAsync(int capacity, DateTime? startsAt = null, bool cancelled = false)
    {
        var session = new Class
        {
            Title = "Group training",
            RoomId = await db.Rooms.MinAsync(x => x.Id),
            Capacity = capacity,
            DurationMinutes = 60,
            StartsAt = startsAt ?? Now.AddMonths(1),
            IsCancelled = cancelled
        };
        db.Classes.Add(session);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return session;
    }

    public static async Task<long> BookAsync(Member member, Class session, int seats)
    {
        var result = await CreatedAsync(member.Client, "/enrollments",
            new { classId = session.Id, seats }, Guid.NewGuid().ToString());
        return result.GetProperty("id").GetInt64();
    }

    public static async Task<long> WaitAsync(Member member, Class session, int seats)
    {
        var result = await CreatedAsync(member.Client, "/enrollments/waitlist",
            new { classId = session.Id, seats }, Guid.NewGuid().ToString());
        return result.GetProperty("id").GetInt64();
    }

    public Task<int> BalanceAsync(Member member) =>
        db.Passes.Where(x => x.UserId == member.Id).Select(x => x.RemainingVisits).SingleAsync();

    public Task<string> SnapshotAsync() =>
        db.Database.SqlQuery<string>($"""
            SELECT jsonb_build_array(
                (SELECT jsonb_agg(p ORDER BY id) FROM passes p),
                (SELECT jsonb_agg(e ORDER BY id) FROM enrollments e),
                (SELECT jsonb_agg(w ORDER BY id) FROM waitlist_entries w),
                (SELECT jsonb_agg(r ORDER BY id) FROM idempotency_records r)
            )::text AS "Value"
            """).SingleAsync();

    public async Task RejectedAsync(HttpClient client, string path, object? body, HttpStatusCode expected,
        string? reason = null, string? key = null)
    {
        var before = await SnapshotAsync();
        using var response = await PostAsync(client, path, body, key);
        if (expected == HttpStatusCode.Unauthorized)
        {
            response.StatusCode.ShouldBe(expected);
        }
        else
        {
            await response.ReadProblemAsync(expected, reason);
        }

        string.Equals(await SnapshotAsync(), before, StringComparison.Ordinal).ShouldBeTrue();
    }

    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object? body, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = body switch
            {
                null => null,
                HttpContent content => content,
                string raw => new StringContent(raw, Encoding.UTF8, "application/json"),
                _ => JsonContent.Create(body)
            }
        };
        if (key != null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key).ShouldBeTrue();
        }

        return await client.SendAsync(request);
    }

    public static async Task<JsonElement> UpdatedAsync(HttpClient client, string path, object? body = null)
    {
        using var response = await PostAsync(client, path, body);
        return await response.ReadJsonAsync(HttpStatusCode.OK);
    }

    public static async Task<JsonElement> CreatedAsync(HttpClient client, string path, object body, string key)
    {
        using var response = await PostAsync(client, path, body, key);
        return await response.ReadJsonAsync(HttpStatusCode.Created);
    }

    public static async Task<T[]> StartTogetherAsync<T>(params Func<Task<T>>[] calls)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = calls.Select(async call =>
        {
            await start.Task;
            return await call();
        }).ToArray();
        start.SetResult();
        return await Task.WhenAll(pending);
    }
}
