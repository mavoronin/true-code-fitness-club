using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.Seeding;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace WebApi.Tests.Storage;

[TestClass]
public class ConstraintTests
{
    private static Task WithSeedAsync(Func<ClubDbContext, Task> test) =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await db.Database.MigrateAsync();
            await DatabaseSeeder.SeedAsync(db);
            db.ChangeTracker.Clear();
            await test(db);
        });

    private static async Task RejectedAsync(ClubDbContext db, string constraint, FormattableString sql)
    {
        var error = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(sql));
        error.ConstraintName.ShouldBe(constraint);
    }

    [TestMethod]
    public Task EnrollmentAndPassConstraintsRejectInvalidState() =>
        WithSeedAsync(async db =>
        {
            var id = await db.Enrollments.Where(x => x.Status == EnrollmentStatus.Active && x.Seats == 2)
                .Select(x => x.Id).FirstAsync();

            await RejectedAsync(db, "ck_passes_balance", $"UPDATE passes SET remaining_visits = -1 WHERE user_id = 1");
            await RejectedAsync(db, "ck_enrollments_seats", $"UPDATE enrollments SET seats = 0 WHERE id = {id}");
            const string refund = "ck_enrollments_refund";
            await RejectedAsync(db, refund, $"UPDATE enrollments SET status = 'unknown' WHERE id = {id}");
            await RejectedAsync(db, refund, $"UPDATE enrollments SET refunded_visits = 0 WHERE id = {id}");
            await RejectedAsync(db, refund, $"UPDATE enrollments SET cancelled_at = now() WHERE id = {id}");
            await RejectedAsync(db, refund,
                $"UPDATE enrollments SET status = 'cancelled', refunded_visits = 2 WHERE id = {id}");
            await RejectedAsync(db, refund,
                $"UPDATE enrollments SET status = 'cancelled', cancelled_at = now() WHERE id = {id}");
            await RejectedAsync(db, refund, $"""
                UPDATE enrollments SET status = 'cancelled', cancelled_at = now(), refunded_visits = 1
                WHERE id = {id}
                """);
            (await db.Enrollments.SingleAsync(x => x.Id == id)).Status.ShouldBe(EnrollmentStatus.Active);
        });

    [TestMethod]
    public Task OnlyOneWaitingRequestIsAllowedAndPromotionLinksTheOwnersEnrollment() =>
        WithSeedAsync(async db =>
        {
            var entry = new WaitlistEntry { ClassId = 2, UserId = 1, Seats = 2, CreatedAt = DateTime.UtcNow };
            db.WaitlistEntries.Add(entry);
            await db.SaveChangesAsync();

            await RejectedAsync(db, "IX_waitlist_entries_class_id_user_id", $"""
                INSERT INTO waitlist_entries (class_id, user_id, seats, created_at, status)
                VALUES (2, 1, 1, now(), 'waiting')
                """);
            await RejectedAsync(db, "FK_waitlist_entries_classes_class_id",
                $"UPDATE waitlist_entries SET class_id = -1 WHERE id = {entry.Id}");
            await RejectedAsync(db, "FK_waitlist_entries_users_user_id",
                $"UPDATE waitlist_entries SET user_id = -1 WHERE id = {entry.Id}");
            await RejectedAsync(db, "ck_waitlist_seats", $"UPDATE waitlist_entries SET seats = -1 WHERE id = {entry.Id}");
            await RejectedAsync(db, "ck_waitlist_status",
                $"UPDATE waitlist_entries SET status = 'other' WHERE id = {entry.Id}");
            await RejectedAsync(db, "ck_waitlist_promotion",
                $"UPDATE waitlist_entries SET status = 'promoted' WHERE id = {entry.Id}");
            await RejectedAsync(db, "ck_waitlist_promotion",
                $"UPDATE waitlist_entries SET enrollment_id = 1 WHERE id = {entry.Id}");

            entry.Status = WaitlistStatus.Promoted;
            entry.Enrollment = new Enrollment
            {
                UserId = entry.UserId,
                ClassId = entry.ClassId,
                Seats = entry.Seats,
                Status = EnrollmentStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            await db.SaveChangesAsync();
            var issuedId = entry.Enrollment.Id;
            entry.EnrollmentId.ShouldBe(issuedId);

            const string link = "FK_waitlist_entries_enrollments_enrollment_id_class_id_user_id";
            await RejectedAsync(db, link, $"UPDATE waitlist_entries SET user_id = 2 WHERE id = {entry.Id}");
            await RejectedAsync(db, link, $"UPDATE waitlist_entries SET class_id = 3 WHERE id = {entry.Id}");
            await RejectedAsync(db, link, $"UPDATE waitlist_entries SET enrollment_id = -1 WHERE id = {entry.Id}");
            await RejectedAsync(db, "IX_waitlist_entries_enrollment_id_class_id_user_id", $"""
                INSERT INTO waitlist_entries (class_id, user_id, seats, created_at, status, enrollment_id)
                VALUES (2, 1, 2, now(), 'promoted', {issuedId})
                """);

            db.WaitlistEntries.Add(new WaitlistEntry
            {
                ClassId = entry.ClassId, UserId = entry.UserId, Seats = 1, CreatedAt = DateTime.UtcNow
            });
            entry.Enrollment.Seats = 1;
            await db.SaveChangesAsync();
            entry.Enrollment.Status = EnrollmentStatus.Cancelled;
            entry.Enrollment.CancelledAt = DateTime.UtcNow;
            entry.Enrollment.RefundedVisits = 1;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var history = await db.WaitlistEntries.Include(x => x.Enrollment).OrderBy(x => x.Id).ToListAsync();
            history.Select(x => x.Status).ShouldBe([WaitlistStatus.Promoted, WaitlistStatus.Waiting]);
            history[0].Seats.ShouldBe(2);
            history[0].EnrollmentId.ShouldBe(issuedId);
            history[0].Enrollment!.Seats.ShouldBe(1);
            history[0].Enrollment!.Status.ShouldBe(EnrollmentStatus.Cancelled);
        });

    [TestMethod]
    public Task IdempotencyRequiresKnownUserFullHashesAndUniqueIdentity() =>
        WithSeedAsync(async db =>
        {
            var record = new IdempotencyRecord
            {
                UserId = 1,
                Operation = "enrollment",
                KeyHash = new byte[32],
                RequestHash = new byte[32],
                CreatedAt = DateTime.UtcNow,
                ResponseJson = "{}"
            };
            db.IdempotencyRecords.Add(record);
            await db.SaveChangesAsync();

            await RejectedAsync(db, "FK_idempotency_records_users_user_id",
                $"UPDATE idempotency_records SET user_id = -1 WHERE id = {record.Id}");
            await RejectedAsync(db, "ck_idempotency_hashes",
                $"UPDATE idempotency_records SET key_hash = {new byte[31]} WHERE id = {record.Id}");
            await RejectedAsync(db, "ck_idempotency_hashes",
                $"UPDATE idempotency_records SET request_hash = {new byte[33]} WHERE id = {record.Id}");
            await RejectedAsync(db, "ux_idempotency_request", $"""
                INSERT INTO idempotency_records (user_id, operation, key_hash, request_hash, created_at, response_json)
                SELECT user_id, operation, key_hash, request_hash, created_at, response_json FROM idempotency_records
                """);
            (await db.IdempotencyRecords.CountAsync()).ShouldBe(1);
        });

    [TestMethod]
    public Task MigrationCreatesFilteredIndexesAndMatchesTheEfModel() =>
        TestDatabase.InNewDatabaseAsync(async db =>
        {
            await db.Database.MigrateAsync();
            db.Database.HasPendingModelChanges().ShouldBeFalse();
            var indexes = await db.Database.SqlQuery<string>($"""
                SELECT indexdef AS "Value" FROM pg_indexes WHERE schemaname = current_schema()
                """).ToListAsync();

            indexes.ShouldContain(x => x.Contains("(starts_at, id) WHERE (NOT is_cancelled)"));
            indexes.ShouldContain(x => x.Contains("(room_id, starts_at, id) WHERE (NOT is_cancelled)"));
            indexes.ShouldContain(x => x.Contains("(class_id, user_id) INCLUDE (seats) WHERE (status = 'active'"));
            indexes.ShouldContain(x => x.Contains("(class_id, created_at, id) WHERE (status = 'waiting'"));
            indexes.ShouldContain(x => x.Contains("UNIQUE") && x.Contains("(class_id, user_id) WHERE (status = 'waiting'"));
        });
}
