using Application.Shared;
using Application.Shared.Booking;
using Application.Shared.Idempotency;
using Common.Messaging;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace Application.Waitlist.JoinWaitlist;

internal sealed class JoinWaitlistHandler(IUnitOfWork unit, IdempotencyService idempotency, TimeProvider clock)
    : ICommandHandler<JoinWaitlistCommand, Result<WaitlistJoined>>
{
    public async Task<Result<WaitlistJoined>> HandleAsync(JoinWaitlistCommand command, CancellationToken ct)
    {
        await using var tx = await unit.BeginTransactionAsync(ct);
        var result = await idempotency.ExecuteAsync(
            IdempotencyService.Waitlist, command, () => JoinAsync(command, ct), ct);

        if (result is Result<WaitlistJoined>.Success)
        {
            await unit.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return result;
    }

    private async Task<Result<WaitlistJoined>> JoinAsync(JoinWaitlistCommand command, CancellationToken ct)
    {
        var session = await unit.Class.LockAsync(command.ClassId, ct);
        if (session == null)
        {
            return new Result<WaitlistJoined>.NotFound();
        }

        if (BookingRules.ClassConflict(session, command.RequestedAt) is { } classConflict)
        {
            return new Result<WaitlistJoined>.Conflict(classConflict);
        }

        // решение: уже поданная заявка остаётся в очереди, даже если для новой заявки мест хватает.
        // Поэтому already-waiting имеет приоритет перед seats-available.
        var waiting = unit.Waitlist.Query().Where(x => x.ClassId == session.Id && x.Status == WaitlistStatus.Waiting);
        if (await waiting.AnyAsync(x => x.UserId == command.UserId, ct))
        {
            return new Result<WaitlistJoined>.Conflict("already-waiting");
        }

        var taken = await unit.Enrollment.CountActiveSeatsAsync(session.Id, ct);
        if (command.Seats <= session.Capacity - taken)
        {
            return new Result<WaitlistJoined>.Conflict("seats-available");
        }

        // решение: группа больше вместимости навсегда остановила бы очередь.
        if (command.Seats > session.Capacity)
        {
            return new Result<WaitlistJoined>.Conflict("request-exceeds-capacity");
        }

        // решение: не принимаем заведомо невыполнимую заявку. До выдачи посещения остаются доступны.
        var pass = (await unit.Pass.LockByUsersAsync([command.UserId], ct)).Single();
        if (BookingRules.PassConflict(pass, command.Seats, command.RequestedAt) is { } passConflict)
        {
            return new Result<WaitlistJoined>.Conflict(passConflict);
        }

        // решение: часы другого сервера могут отставать. Под блокировкой занятия берём время не раньше
        // последней ожидающей заявки. При равном времени порядок сохраняет id.
        var latest = await waiting.MaxAsync(x => (DateTime?)x.CreatedAt, ct);
        var now = clock.GetUtcNow().UtcDateTime.AtDatabasePrecision();
        var entry = await unit.Waitlist.CreateAsync(new WaitlistEntry
        {
            ClassId = session.Id,
            UserId = command.UserId,
            Seats = command.Seats,
            CreatedAt = latest is { } last && last > now ? last : now
        }, ct);
        await unit.SaveChangesAsync(ct);
        var position = await waiting.CountAsync(x => x.CreatedAt < entry.CreatedAt ||
            x.CreatedAt == entry.CreatedAt && x.Id <= entry.Id, ct);
        return new Result<WaitlistJoined>.Success(new WaitlistJoined(
            entry.Id, entry.ClassId, entry.Seats, position, entry.CreatedAt));
    }
}
