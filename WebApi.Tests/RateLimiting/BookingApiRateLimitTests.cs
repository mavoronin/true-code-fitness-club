using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Enrollments.CreateEnrollment;
using Application.Shared;
using Common.Messaging;
using DataAccessLayer.Seeding;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;
using StackExchange.Redis;
using WebApi.Tests.Bookings;

namespace WebApi.Tests.RateLimiting;

[TestClass]
public class BookingApiRateLimitTests
{
    private const string Schedule = "/schedule?from=2030-03-07T10:00Z&to=2030-03-08T10:00Z";
    private const string Analytics = "/analytics/load?from=2030-03-07&to=2030-03-08";

    private static readonly (string Method, string Path)[] Endpoints =
    [
        ("post", "/enrollments"), ("get", "/enrollments/{id}"),
        ("post", "/enrollments/{id}/seats"), ("post", "/enrollments/{id}/cancel"),
        ("post", "/enrollments/waitlist"), ("post", "/enrollments/waitlist/{id}/cancel"),
        ("get", "/schedule"), ("get", "/analytics/load")
    ];

    [TestMethod]
    public Task AllEightRoutesChargeOnceAcrossTwoHostsAndCompeteForTheLastPermit() =>
        BookingClub.InClubAsync(async club =>
        {
            await using var peer = new ApiApplicationFactory
            {
                Clock = new FakeTimeProvider(club.Now),
                PostgresConnectionString = club.Factory.PostgresConnectionString,
                RedisPrefix = club.Factory.RedisPrefix
            };
            var member = await club.MemberAsync(1, 8);
            using var first = member.Client;
            using var second = await peer.LoginAsync("user001@club.test");
            using var anonymous = peer.CreateClient();
            var database = club.Factory.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
            var key = club.Factory.RedisPrefix + member.Id;
            var count = 0;

            async Task CheckSingleChargeAsync()
            {
                count++;
                (await database.SortedSetLengthAsync(key)).ShouldBe(count);
            }

            async Task CountedAsync(Task<HttpResponseMessage> request, HttpStatusCode expected)
            {
                using var response = await request;
                response.StatusCode.ShouldBe(expected);
                await CheckSingleChargeAsync();
            }

            foreach (var (method, path) in Endpoints)
            {
                using var request = new HttpRequestMessage(HttpMethod.Parse(method), path.Replace("{id}", "1"));
                using var missing = await anonymous.SendAsync(request);
                missing.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            }

            anonymous.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", first.DefaultRequestHeaders.Authorization!.Parameter + "invalid");
            using var invalid = await anonymous.GetAsync(Schedule);
            invalid.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using var login = await first.PostAsJsonAsync("/auth/login",
                new { email = "user001@club.test", password = DatabaseSeeder.DefaultPassword });
            login.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await second.GetStringAsync("/health")).ShouldBe("Healthy");
            (await database.KeyExistsAsync(key)).ShouldBeFalse();

            var lesson = await club.ClassAsync(1);
            var body = new { classId = lesson.Id, seats = 1 };
            var booking = await BookingClub.CreatedAsync(first, "/enrollments", body, "booking");
            await CheckSingleChargeAsync();
            var card = "/enrollments/" + booking.GetProperty("id").GetInt64();
            await CountedAsync(BookingClub.PostAsync(second, "/enrollments", body, "booking"), HttpStatusCode.Created);
            await CountedAsync(first.GetAsync(card), HttpStatusCode.OK);
            await CountedAsync(BookingClub.PostAsync(second, card + "/seats", new { seats = 1 }), HttpStatusCode.OK);
            var entry = await BookingClub.CreatedAsync(first, "/enrollments/waitlist", body, "wait");
            await CheckSingleChargeAsync();
            var leave = "/enrollments/waitlist/" + entry.GetProperty("id").GetInt64() + "/cancel";
            await CountedAsync(BookingClub.PostAsync(second, leave, null), HttpStatusCode.OK);
            await CountedAsync(BookingClub.PostAsync(first, card + "/cancel", null), HttpStatusCode.OK);
            await CountedAsync(second.GetAsync(Schedule), HttpStatusCode.OK);
            await CountedAsync(first.GetAsync(Analytics), HttpStatusCode.Forbidden);
            await CountedAsync(second.GetAsync("/schedule"), HttpStatusCode.BadRequest);

            while (count < 59)
            {
                await CountedAsync(first.GetAsync(card), HttpStatusCode.OK);
            }

            var before = await club.SnapshotAsync();
            var replies = await BookingClub.StartTogetherAsync(() => first.GetAsync(card), () => second.GetAsync(Schedule));
            using var one = replies[0];
            using var two = replies[1];
            replies.Select(x => x.StatusCode).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.TooManyRequests]);
            using var denied = await BookingClub.PostAsync(second, "/enrollments", body, "new");
            await CheckDenialAsync(denied, HttpStatusCode.TooManyRequests);
            using var forbidden = await first.GetAsync(Analytics);
            forbidden.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            (await database.SortedSetLengthAsync(key)).ShouldBe(60);
            string.Equals(await club.SnapshotAsync(), before, StringComparison.Ordinal).ShouldBeTrue();

            var other = await club.MemberAsync(2, 8);
            using var client = other.Client;
            using var independent = await client.GetAsync(Schedule);
            independent.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await database.SortedSetLengthAsync(club.Factory.RedisPrefix + other.Id)).ShouldBe(1);
        });

    [TestMethod]
    public Task RedisFailureStopsDispatchBeforeTheHandlerAndRoleCheck() =>
        BookingClub.InClubAsync(async club =>
        {
            var member = await club.MemberAsync(1, 8);
            using var owner = member.Client;
            var handler = new Mock<ICommandHandler<CreateEnrollmentCommand, Result<EnrollmentCreated>>>(MockBehavior.Strict);
            await using var app = club.Factory.WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services => services.AddSingleton(handler.Object)));
            using var client = app.CreateClient();
            client.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;
            var database = app.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
            var key = club.Factory.RedisPrefix + member.Id;
            // решение: неверный тип отдельного ключа вызывает ошибку Lua без остановки общего Redis.
            await database.StringSetAsync(key, "wrong-type");
            var lesson = await club.ClassAsync(1);
            var before = await club.SnapshotAsync();
            using var denied = await BookingClub.PostAsync(client, "/enrollments",
                new { classId = lesson.Id, seats = 1 }, "blocked");
            await CheckDenialAsync(denied, HttpStatusCode.ServiceUnavailable);
            using var analytics = await client.GetAsync(Analytics);
            await CheckDenialAsync(analytics, HttpStatusCode.ServiceUnavailable);
            handler.Invocations.ShouldBeEmpty();
            string.Equals(await club.SnapshotAsync(), before, StringComparison.Ordinal).ShouldBeTrue();
            (await client.GetStringAsync("/health")).ShouldBe("Healthy");
        });

    private static async Task CheckDenialAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        var problem = await response.ReadJsonAsync(status);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        problem.GetProperty("title").GetString().ShouldBe(
            status == HttpStatusCode.TooManyRequests ? "Too Many Requests" : "Service Unavailable");
        problem.EnumerateObject().Select(x => x.Name).ShouldAllBe(name =>
            name == "status" || name == "title" || name == "type" || name == "traceId");
    }
}
