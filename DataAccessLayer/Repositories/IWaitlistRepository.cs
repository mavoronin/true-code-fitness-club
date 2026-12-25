using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IWaitlistRepository : IGenericRepository<WaitlistEntry>
{
    Task<long?> GetOwnedClassIdAsync(long id, long userId, CancellationToken ct = default);

    Task<WaitlistEntry?> GetOwnedAsync(long id, long userId, CancellationToken ct = default);

    Task<List<WaitlistEntry>> GetWaitingAsync(long classId, CancellationToken ct = default);
}
