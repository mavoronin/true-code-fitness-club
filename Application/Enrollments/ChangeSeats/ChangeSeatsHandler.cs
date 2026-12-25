using Application.Shared;
using Application.Shared.Booking;
using Application.Waitlist;
using Common.Messaging;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace Application.Enrollments.ChangeSeats;

internal sealed class ChangeSeatsHandler(IUnitOfWork unit, WaitlistProcessor waitlist)
    : ICommandHandler<ChangeSeatsCommand, Result<EnrollmentCard>>
{
    public async Task<Result<EnrollmentCard>> HandleAsync(ChangeSeatsCommand command, CancellationToken ct)
    {
        await using var tx = await unit.BeginTransactionAsync(ct);
        var target = await EnrollmentLock.LockOwnedAsync(unit, command.Id, command.UserId, ct);
        if (target == null)
        {
            return new Result<EnrollmentCard>.NotFound();
        }

        var (session, booking) = target.Value;
        if (booking.Status == EnrollmentStatus.Cancelled)
        {
            return new Result<EnrollmentCard>.Conflict("enrollment-cancelled");
        }

        if (BookingRules.ClassConflict(session, command.RequestedAt) is { } classConflict)
        {
            return new Result<EnrollmentCard>.Conflict(classConflict);
        }

        var delta = command.Seats - booking.Seats;
        if (delta > 0 && await SeatCharge.TryChargeAsync(
                unit, session, command.UserId, delta, command.RequestedAt, ct) is { } conflict)
        {
            return new Result<EnrollmentCard>.Conflict(conflict);
        }

        booking.Seats = command.Seats;
        await unit.SaveChangesAsync(ct);
        if (delta < 0)
        {
            await waitlist.ReleaseAsync(session, command.UserId, -delta, ct);
            await unit.SaveChangesAsync(ct);
        }

        // решение: читаем карточку в транзакции после выдачи мест, чтобы показать остаток с учётом новых списаний.
        var result = await EnrollmentCardReader.ReadAsync(unit, command.Id, command.UserId, ct);
        if (result is Result<EnrollmentCard>.Success)
        {
            await tx.CommitAsync(ct);
        }

        return result;
    }
}
