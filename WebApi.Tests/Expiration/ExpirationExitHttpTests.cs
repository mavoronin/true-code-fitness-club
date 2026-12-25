using System.Net;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using WebApi.Tests.Bookings;

namespace WebApi.Tests.Expiration;

[TestClass]
public class ExpirationExitHttpTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task ExitAndTimerKeepTheFirstCommittedStatus(bool exitFirst) =>
        BookingClub.InClubAsync(async club =>
        {
            var lesson = await club.ClassAsync(1, club.Now.AddMinutes(1));
            var member = await club.MemberAsync(1, 8);
            using var owner = member.Client;
            var next = await club.MemberAsync(2, 8);
            using var other = next.Client;
            var body = new { classId = lesson.Id, seats = 1 };
            await BookingClub.CreatedAsync(owner, "/enrollments", body, "book");
            var entry = await BookingClub.CreatedAsync(owner, "/enrollments/waitlist", body, "wait");
            await BookingClub.CreatedAsync(other, "/enrollments/waitlist", body, "next");
            var id = entry.GetProperty("id").GetInt64();
            var path = $"/enrollments/waitlist/{id}/cancel";
            await using var observer = club.Factory.CreateDb();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            async Task WaitForBlockedSessionsAsync(int count)
            {
                while (await observer.Database.SqlQuery<int>($"""
                           SELECT COUNT(*)::int AS "Value" FROM pg_stat_activity
                           WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0
                           """).SingleAsync(limit.Token) != count)
                {
                    await Task.Delay(10, limit.Token);
                }
            }

            // решение: удерживаем заявку, чтобы первый обработчик ждал при сохранении, а второй ждал занятие.
            await using var hold = await club.Db.Database.BeginTransactionAsync();
            await club.Db.Database.ExecuteSqlAsync($"SELECT id FROM waitlist_entries WHERE id = {id} FOR UPDATE");
            Task<HttpResponseMessage>? exit = null;
            try
            {
                if (exitFirst)
                {
                    exit = BookingClub.PostAsync(owner, path, null);
                    await WaitForBlockedSessionsAsync(1);
                }

                club.Factory.Clock.Advance(TimeSpan.FromMinutes(1));
                if (!exitFirst)
                {
                    await WaitForBlockedSessionsAsync(1);
                    exit = BookingClub.PostAsync(owner, path, null);
                }

                await WaitForBlockedSessionsAsync(2);
            }
            finally
            {
                await hold.CommitAsync();
            }

            using var response = await exit!;
            var result = await response.ReadJsonAsync(HttpStatusCode.OK);
            result.ShouldHaveFields("id", "status");
            result.GetProperty("id").GetInt64().ShouldBe(id);
            result.GetProperty("status").GetString().ShouldBe(WaitlistStatus.Cancelled);
            var queue = observer.WaitlistEntries.Where(x => x.ClassId == lesson.Id);
            while (!await queue.AnyAsync(x => x.UserId == next.Id && x.Status == WaitlistStatus.Expired, limit.Token))
            {
                await Task.Delay(10, limit.Token);
            }

            (await queue.OrderBy(x => x.Id).Select(x => x.Status).ToArrayAsync())
                .ShouldBe([exitFirst ? WaitlistStatus.Cancelled : WaitlistStatus.Expired, WaitlistStatus.Expired]);
            (await observer.Enrollments.CountAsync(x => x.ClassId == lesson.Id)).ShouldBe(1);
            (await club.BalanceAsync(member)).ShouldBe(7);
            (await club.BalanceAsync(next)).ShouldBe(8);
        });
}
