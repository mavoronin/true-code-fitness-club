using Application.Shared;
using Common.Messaging;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace Application.Waitlist.ExpireWaitlist;

internal sealed class ExpireWaitlistHandler(IUnitOfWork unit, TimeProvider clock)
    : ICommandHandler<ExpireWaitlistCommand, Result<int>>
{
    public async Task<Result<int>> HandleAsync(ExpireWaitlistCommand command, CancellationToken ct)
    {
        await using var transaction = await unit.BeginTransactionAsync(ct);
        var lesson = await unit.Class.LockAsync(command.ClassId, ct);
        if (lesson is null || !lesson.IsCancelled && lesson.StartsAt > clock.GetUtcNow().UtcDateTime)
        {
            await transaction.CommitAsync(ct);
            return new Result<int>.Success(0);
        }

        // решение: после захвата блокировки читаем только тех, кто ещё ждёт. Выход или выдача уже могли завершиться.
        var entries = await unit.Waitlist.GetWaitingAsync(lesson.Id, ct);

        // решение: отмена клубом необратима. Сохраняем эту причину и после времени начала занятия.
        var status = lesson.IsCancelled ? WaitlistStatus.ClassCancelled : WaitlistStatus.Expired;
        foreach (var entry in entries)
        {
            entry.Status = status;
        }

        await unit.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new Result<int>.Success(entries.Count);
    }
}
