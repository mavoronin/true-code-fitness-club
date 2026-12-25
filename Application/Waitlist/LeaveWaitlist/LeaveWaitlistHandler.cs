using Application.Shared;
using Common.Messaging;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace Application.Waitlist.LeaveWaitlist;

internal sealed class LeaveWaitlistHandler(IUnitOfWork unit, WaitlistProcessor waitlist)
    : ICommandHandler<LeaveWaitlistCommand, Result<WaitlistCancelled>>
{
    public async Task<Result<WaitlistCancelled>> HandleAsync(LeaveWaitlistCommand command, CancellationToken ct)
    {
        await using var tx = await unit.BeginTransactionAsync(ct);
        var classId = await unit.Waitlist.GetOwnedClassIdAsync(command.Id, command.UserId, ct);
        if (classId == null)
        {
            return new Result<WaitlistCancelled>.NotFound();
        }

        var session = await unit.Class.LockAsync(classId.Value, ct);
        var entry = await unit.Waitlist.GetOwnedAsync(command.Id, command.UserId, ct);
        if (session == null || entry == null)
        {
            return new Result<WaitlistCancelled>.NotFound();
        }

        // решение: после выдачи клиент должен отменять саму бронь. Выход не меняет ни её, ни списание.
        if (entry.Status == WaitlistStatus.Promoted)
        {
            return new Result<WaitlistCancelled>.Conflict("waitlist-promoted");
        }

        // решение: если ожидание завершилось без брони, подтверждаем выход и сохраняем причину завершения.
        if (entry.Status == WaitlistStatus.Waiting)
        {
            await waitlist.PromoteAfterExitAsync(session, entry, ct);
            entry.Status = WaitlistStatus.Cancelled;
        }

        await unit.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new Result<WaitlistCancelled>.Success(new WaitlistCancelled(entry.Id, WaitlistStatus.Cancelled));
    }
}
