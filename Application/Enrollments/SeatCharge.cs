using Application.Shared.Booking;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace Application.Enrollments;

internal static class SeatCharge
{
    public static async Task<string?> TryChargeAsync(
        IUnitOfWork unit, Class session, long userId, int seats, DateTime at, CancellationToken ct)
    {
        // решение: при нехватке мест ещё не нужен абонемент. Очередь не резервирует свободные места.
        var taken = await unit.Enrollment.CountActiveSeatsAsync(session.Id, ct);
        if (seats > session.Capacity - taken)
        {
            return "capacity-exceeded";
        }

        var pass = (await unit.Pass.LockByUsersAsync([userId], ct)).Single();
        if (BookingRules.PassConflict(pass, seats, at) is { } reason)
        {
            return reason;
        }

        pass.RemainingVisits -= seats;
        return null;
    }
}
