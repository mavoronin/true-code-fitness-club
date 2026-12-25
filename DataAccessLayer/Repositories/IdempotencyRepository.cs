using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public sealed class IdempotencyRepository(ClubDbContext db) : IIdempotencyRepository
{
    public async Task<IdempotencyRecord> ClaimAsync(IdempotencyRecord candidate, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction == null)
        {
            throw new InvalidOperationException("Claiming a request requires an active transaction.");
        }

        var ids = await db.Database.SqlQuery<long>($"""
            INSERT INTO idempotency_records (user_id, operation, key_hash, request_hash, created_at)
            VALUES ({candidate.UserId}, {candidate.Operation}, {candidate.KeyHash}, {candidate.RequestHash}, {candidate.CreatedAt})
            ON CONFLICT (user_id, operation, key_hash, request_hash) DO NOTHING
            RETURNING id AS "Value"
            """).ToListAsync(ct);
        if (ids.Count != 0)
        {
            candidate.Id = ids.Single();
            db.IdempotencyRecords.Attach(candidate);
            return candidate;
        }

        // решение: после ожидания конкурентной вставки отдельный SELECT видит зафиксированный ответ.
        return await db.IdempotencyRecords.AsNoTracking().SingleAsync(x =>
            x.UserId == candidate.UserId && x.Operation == candidate.Operation &&
            x.KeyHash == candidate.KeyHash && x.RequestHash == candidate.RequestHash && x.ResponseJson != null, ct);
    }
}
