using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Application.Shared.Booking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using WebApi.Auth;
using WebApi.Requests;
using WebApi.Tests.Queries;

namespace WebApi.Tests;

[TestClass]
public class RequestPolicyTests
{
    [TestMethod]
    public void MomentsNormalizeOffsetsAndDatesRejectTimes()
    {
        var expected = new DateTime(2026, 9, 21, 22, 0, 0, DateTimeKind.Utc);
        foreach (var value in new[]
                 {
                     "2026-09-21T22:00:00", "2026-09-21T22:00Z", "2026-09-22T01:00:00+03:00",
                     "2026-09-22T01:00:00+0300", "2026-09-21T19:00-03:00"
                 })
        {
            QueryDates.TryParseMoment(value, out var actual).ShouldBeTrue();
            actual.Kind.ShouldBe(DateTimeKind.Utc);
            actual.ShouldBe(expected);
        }

        QueryDates.TryParseMoment("2026-09-21T22:00:00.1Z", out var tenth).ShouldBeTrue();
        tenth.ShouldBe(expected.AddMilliseconds(100));
        QueryDates.TryParseMoment("2026-09-21T22:00:00.1234567Z", out var exact).ShouldBeTrue();
        exact.ShouldBe(expected.AddTicks(1234567));
        exact.AtDatabasePrecision().ShouldBe(expected.AddTicks(1234560));
        foreach (var value in new[]
                 {
                     "2026-09-22", "2026-09-22T01:00:00.", "2026-09-22T01:00:00.Z", "2026-09-22T01:00:00.+03:00",
                     "2026-09-22T01:00:00+3:00", "2026-09-22T01:00:00-3:00", "2026-09-22T01:00:00.12345678Z"
                 })
        {
            QueryDates.TryParseMoment(value, out _).ShouldBeFalse(value);
        }

        QueryDates.TryParseDate("2026-09-22", out var date).ShouldBeTrue();
        date.ShouldBe(new DateOnly(2026, 9, 22));
        QueryDates.TryParseDate("2026-9-22", out _).ShouldBeFalse();
        QueryDates.TryParseDate("2026-09-22T00:00:00Z", out _).ShouldBeFalse();
    }

    [TestMethod]
    public async Task LoginAndJwtValidationUseOnlyAnUnambiguousUserId()
    {
        await using var factory = new QueryApplicationFactory();
        using var client = factory.CreateClient();
        const string email = QueryApplicationFactory.Member;
        using var failed = await client.PostAsJsonAsync("/auth/login", new { email, password = Guid.NewGuid() });
        failed.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var loggedIn = await factory.LoginAsync(email);
        const string schedule = "/schedule?from=2030-03-07T10:00Z&to=2030-03-08T10:00Z";
        await factory.GetAsync(loggedIn, schedule);
        await factory.ShouldRejectAsync(client, schedule, HttpStatusCode.Unauthorized);
        var jwt = factory.Services.GetRequiredService<JwtOptions>();

        string Token(params string[] ids)
        {
            var credentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)), SecurityAlgorithms.HmacSha256);
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                jwt.Issuer, jwt.Audience, ids.Select(id => new Claim(ClaimTypes.NameIdentifier, id)),
                expires: DateTime.UtcNow.AddMinutes(2), signingCredentials: credentials));
        }

        var tampered = loggedIn.DefaultRequestHeaders.Authorization!.Parameter + "x";
        foreach (var token in new[] { tampered, Token(), Token("abc"), Token("1", "2") })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            await factory.ShouldRejectAsync(client, schedule, HttpStatusCode.Unauthorized);
        }
    }
}
