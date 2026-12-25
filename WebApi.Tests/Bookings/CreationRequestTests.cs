using System.Net;
using System.Net.Http.Headers;
using static WebApi.Tests.Bookings.BookingClub;

namespace WebApi.Tests.Bookings;

[TestClass]
public class CreationRequestTests
{
    [TestMethod]
    [DataRow("/enrollments")]
    [DataRow("/enrollments/waitlist")]
    public Task MissingBodyAndUnsupportedContentTypeHaveDifferentResponses(string path) =>
        InClubAsync(async club =>
        {
            var member = await club.MemberAsync(101, 2);
            await club.RejectedAsync(member.Client, path, null, HttpStatusCode.BadRequest, key: "missing");
            await club.RejectedAsync(member.Client, path, "", HttpStatusCode.BadRequest, key: "empty");

            using var plain = new StringContent("{}");
            await club.RejectedAsync(member.Client, path, plain, HttpStatusCode.UnsupportedMediaType, key: "plain");
        });

    [TestMethod]
    [DataRow("/enrollments")]
    [DataRow("/enrollments/waitlist")]
    public Task JwtKeyAndBothNumbersAreRequiredBeforeAnyChanges(string path) =>
        InClubAsync(async club =>
        {
            var member = await club.MemberAsync(101, 2);
            var session = await club.ClassAsync(1);
            var body = new { classId = session.Id, seats = 1 };
            using var anonymous = club.Factory.CreateClient();
            await club.RejectedAsync(anonymous, path, body, HttpStatusCode.Unauthorized, key: "attempt");
            anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid");
            await club.RejectedAsync(anonymous, path, body, HttpStatusCode.Unauthorized, key: "attempt");

            foreach (var key in new[] { null, "", "   " })
            {
                await club.RejectedAsync(member.Client, path, body, HttpStatusCode.BadRequest, key: key);
            }

            foreach (var invalid in new object?[]
                     {
                         "{", "null", "{}", new { classId = session.Id }, new { seats = 1 },
                         new { classId = (long?)null, seats = 1 }, new { classId = session.Id, seats = (int?)null },
                         new { classId = "bad", seats = 1 }, new { classId = "1", seats = 1 },
                         new { classId = session.Id, seats = "1" },
                         new { classId = session.Id, seats = -1 }, new { classId = session.Id, seats = 1.5 },
                         new { classId = session.Id, seats = (long)int.MaxValue + 1 },
                         new { classId = (ulong)long.MaxValue + 1, seats = 1 }
                     })
            {
                await club.RejectedAsync(member.Client, path, invalid, HttpStatusCode.BadRequest, key: "attempt");
            }

            var before = await club.SnapshotAsync();
            using var invalidSeats = await PostAsync(member.Client, path, new { classId = session.Id, seats = 0 }, "attempt");
            var problem = await invalidSeats.ReadProblemAsync(HttpStatusCode.BadRequest);
            problem.GetProperty("errors").GetProperty("Seats")[0].GetString().ShouldNotBeNullOrWhiteSpace();
            (await club.SnapshotAsync()).ShouldBe(before);

            foreach (var classId in new long[] { 0, -1, long.MaxValue })
            {
                await club.RejectedAsync(member.Client, path, new { classId, seats = 1 },
                    HttpStatusCode.NotFound, key: "attempt");
            }
        });
}
