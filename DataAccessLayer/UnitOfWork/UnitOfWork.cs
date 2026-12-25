using System.Data;
using Common.Database.UnitOfWork;
using DataAccessLayer.Entities;
using DataAccessLayer.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DataAccessLayer.UnitOfWork;

public interface IUnitOfWork : IUnitOfWorkBase
{
    IRoomRepository Room { get; }

    IClassRepository Class { get; }

    IEnrollmentRepository Enrollment { get; }

    IPassRepository Pass { get; }

    IWaitlistRepository Waitlist { get; }

    IIdempotencyRepository Idempotency { get; }

    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default);
}

public class UnitOfWork : UnitOfWorkBase, IUnitOfWork
{
    public UnitOfWork(ClubDbContext dbContext)
        : base(dbContext)
    {
        Idempotency = new IdempotencyRepository(dbContext);
    }

    public IRoomRepository Room => GetRepository<Room, IRoomRepository>(set => new RoomRepository(set));

    public IClassRepository Class => GetRepository<Class, IClassRepository>(set => new ClassRepository(set));

    public IEnrollmentRepository Enrollment =>
        GetRepository<Enrollment, IEnrollmentRepository>(set => new EnrollmentRepository(set));

    public IPassRepository Pass => GetRepository<Pass, IPassRepository>(set => new PassRepository(set));

    public IWaitlistRepository Waitlist =>
        GetRepository<WaitlistEntry, IWaitlistRepository>(set => new WaitlistRepository(set));

    public IIdempotencyRepository Idempotency { get; }

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default) =>
        DbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
}
