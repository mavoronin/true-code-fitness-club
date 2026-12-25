using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class EnrollmentRepository : GenericRepository<Enrollment>, IEnrollmentRepository
{
    public EnrollmentRepository(DbSet<Enrollment> dbSet)
        : base(dbSet)
    {
    }

    public async Task<List<Enrollment>> GetByUserAsync(long userId, CancellationToken ct = default)
    {
        return await _dbSet
            .Where(x => x.UserId == userId)
            .ToListAsync(ct);
    }

    public Task<long?> GetOwnedClassIdAsync(long id, long userId, CancellationToken ct = default) =>
        _dbSet.AsNoTracking().Where(x => x.Id == id && x.UserId == userId)
            .Select(x => (long?)x.ClassId).SingleOrDefaultAsync(ct);

    public Task<Enrollment?> GetOwnedAsync(long id, long userId, CancellationToken ct = default) =>
        _dbSet.AsTracking().SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);

    public Task<long> CountActiveSeatsAsync(long classId, CancellationToken ct = default) =>
        _dbSet.Where(x => x.ClassId == classId && x.Status == EnrollmentStatus.Active)
            .SumAsync(x => (long)x.Seats, ct);
}
