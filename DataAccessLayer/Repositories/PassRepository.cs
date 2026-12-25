using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class PassRepository : GenericRepository<Pass>, IPassRepository
{
    public PassRepository(DbSet<Pass> dbSet)
        : base(dbSet)
    {
    }

    public async Task<Pass?> GetByUserAsync(long userId, CancellationToken ct = default)
    {
        return await _dbSet.FirstOrDefaultAsync(x => x.UserId == userId, ct);
    }

    public Task<List<Pass>> LockByUsersAsync(IEnumerable<long> userIds, CancellationToken ct = default)
    {
        // решение: при выдаче мест на разных занятиях захватываем общие абонементы в одном порядке.
        var ids = userIds.Distinct().ToArray();
        return _dbSet.FromSql($"SELECT * FROM passes WHERE user_id = ANY({ids}) ORDER BY user_id FOR UPDATE")
            .AsTracking().ToListAsync(ct);
    }
}
