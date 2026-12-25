using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IEnrollmentRepository : IGenericRepository<Enrollment>
{
    Task<List<Enrollment>> GetByUserAsync(long userId, CancellationToken ct = default);

    Task<long?> GetOwnedClassIdAsync(long id, long userId, CancellationToken ct = default);

    Task<Enrollment?> GetOwnedAsync(long id, long userId, CancellationToken ct = default);

    Task<long> CountActiveSeatsAsync(long classId, CancellationToken ct = default);
}
