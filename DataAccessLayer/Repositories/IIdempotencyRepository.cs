using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IIdempotencyRepository
{
    Task<IdempotencyRecord> ClaimAsync(IdempotencyRecord candidate, CancellationToken ct = default);
}
