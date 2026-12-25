using Application.Shared.Booking;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace Application.Waitlist;

internal sealed class WaitlistProcessor(IUnitOfWork unit, TimeProvider clock)
{
    public async Task ReleaseAsync(Class session, long userId, int refund, CancellationToken ct)
    {
        List<WaitlistEntry> waiting = session.IsCancelled ? [] : await unit.Waitlist.GetWaitingAsync(session.Id, ct);
        await ProcessAsync(session, waiting, userId, refund, ct);
    }

    public async Task PromoteAfterExitAsync(Class session, WaitlistEntry departing, CancellationToken ct)
    {
        if (BookingRules.ClassConflict(session, clock.GetUtcNow().UtcDateTime) != null)
        {
            return;
        }

        // решение: только выход первого открывает доступ к уже свободным местам для следующей группы.
        var waiting = await unit.Waitlist.GetWaitingAsync(session.Id, ct);
        if (waiting.Count <= 1 || waiting[0].Id != departing.Id)
        {
            return;
        }

        waiting.RemoveAt(0);
        await ProcessAsync(session, waiting, departing.UserId, 0, ct);
    }

    private async Task ProcessAsync(
        Class session, IReadOnlyList<WaitlistEntry> waiting, long userId, int refund, CancellationToken ct)
    {
        // решение: после сохранения брони в текущей транзакции считаем все свободные места, включая прежние.
        var free = waiting.Count == 0 ? 0 : session.Capacity - await unit.Enrollment.CountActiveSeatsAsync(session.Id, ct);
        if (free <= 0 && refund == 0)
        {
            return;
        }

        // решение: инициатор тоже может ждать. Один экземпляр абонемента учитывает и возврат, и новое списание.
        var users = waiting.Select(x => x.UserId).Append(userId);
        var passes = (await unit.Pass.LockByUsersAsync(users, ct)).ToDictionary(x => x.UserId);
        passes[userId].RemainingVisits += refund;

        // решение: за время ожидания блокировок занятие может начаться или абонемент может истечь.
        var at = clock.GetUtcNow().UtcDateTime;
        if (BookingRules.ClassConflict(session, at) != null)
        {
            return;
        }

        foreach (var entry in waiting)
        {
            if (free <= 0)
            {
                break;
            }

            var pass = passes[entry.UserId];
            // решение: заявка без права на бронь не задерживает следующих, даже если группа не помещается.
            if (BookingRules.PassConflict(pass, entry.Seats, at) != null)
            {
                entry.Status = WaitlistStatus.Rejected;
                continue;
            }

            // решение: сохраняем порядок и выдаём места всей группе. Меньшие группы ждут своей очереди.
            if (entry.Seats > free)
            {
                break;
            }

            entry.Enrollment = EnrollmentFactory.Create(session.Id, entry.UserId, entry.Seats, at);
            entry.Status = WaitlistStatus.Promoted;
            pass.RemainingVisits -= entry.Seats;
            free -= entry.Seats;
        }
    }
}
