using System.Data.Common;
using System.Net;
using System.Text.Json;
using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace WebApi.Tests.Queries;

internal sealed class QueryApplicationFactory : ApiApplicationFactory
{
    public const string Member = "user191@club.test";
    public const string OtherMember = "user192@club.test";
    public const string Admin = "admin005@club.test";

    private int _commands;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddHttpContextAccessor();
            services.ConfigureDbContext<ClubDbContext>((provider, options) => options.AddInterceptors(
                new CommandCounter(provider.GetRequiredService<IHttpContextAccessor>(), this)));
        });
    }

    public async Task<JsonElement> GetAsync(HttpClient client, string path)
    {
        var before = _commands;
        using var response = await client.GetAsync(path);
        var json = await response.ReadJsonAsync(HttpStatusCode.OK);
        (_commands - before).ShouldBe(1, path);
        return json;
    }

    public async Task ShouldRejectAsync(HttpClient client, string path, HttpStatusCode expected)
    {
        await using var db = this.CreateDb();
        var state = from pass in db.Passes
                    join user in db.Users on pass.UserId equals user.Id
                    where user.Email == Member || user.Email == OtherMember || user.Email == Admin
                    orderby user.Id
                    select new
                    {
                        user.Id,
                        pass.RemainingVisits,
                        Seats = db.Enrollments.Where(x => x.UserId == user.Id && x.Status == EnrollmentStatus.Active)
                            .Sum(x => (long)x.Seats)
                    };
        var before = await state.ToArrayAsync();
        before.Length.ShouldBe(3);
        var commands = _commands;
        using var response = await client.GetAsync(path);
        if (expected is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
        {
            await response.ReadProblemAsync(expected);
        }
        else
        {
            response.StatusCode.ShouldBe(expected, path);
        }

        (_commands - commands).ShouldBe(expected == HttpStatusCode.NotFound ? 1 : 0, path);
        (await state.ToArrayAsync()).ShouldBe(before, path);
    }

    private sealed class CommandCounter(IHttpContextAccessor accessor, QueryApplicationFactory factory)
        : DbCommandInterceptor
    {
        public override InterceptionResult<DbCommand> CommandCreating(
            CommandCorrelatedEventData eventData, InterceptionResult<DbCommand> result)
        {
            if (accessor.HttpContext?.Request.Method == HttpMethods.Get)
            {
                Interlocked.Increment(ref factory._commands);
            }

            return result;
        }
    }
}
