using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class WaitlistRepository(DbSet<WaitlistEntry> dbSet) : GenericRepository<WaitlistEntry>(dbSet), IWaitlistRepository
{
    public Task<long?> GetOwnedClassIdAsync(long id, long userId, CancellationToken ct = default) =>
        _dbSet.AsNoTracking().Where(x => x.Id == id && x.UserId == userId)
            .Select(x => (long?)x.ClassId).SingleOrDefaultAsync(ct);

    public Task<WaitlistEntry?> GetOwnedAsync(long id, long userId, CancellationToken ct = default) =>
        _dbSet.AsTracking().SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);

    public Task<List<WaitlistEntry>> GetWaitingAsync(long classId, CancellationToken ct = default) =>
        _dbSet.AsTracking().Where(x => x.ClassId == classId && x.Status == WaitlistStatus.Waiting)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(ct);
}
