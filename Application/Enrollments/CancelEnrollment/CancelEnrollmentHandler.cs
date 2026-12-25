using Application.Shared;
using Application.Shared.Booking;
using Application.Waitlist;
using Common.Messaging;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace Application.Enrollments.CancelEnrollment;

internal sealed class CancelEnrollmentHandler(IUnitOfWork unit, WaitlistProcessor waitlist)
    : ICommandHandler<CancelEnrollmentCommand, Result<EnrollmentCancelled>>
{
    public async Task<Result<EnrollmentCancelled>> HandleAsync(CancelEnrollmentCommand command, CancellationToken ct)
    {
        await using var tx = await unit.BeginTransactionAsync(ct);
        var target = await EnrollmentLock.LockOwnedAsync(unit, command.Id, command.UserId, ct);
        if (target == null)
        {
            return new Result<EnrollmentCancelled>.NotFound();
        }

        var (session, booking) = target.Value;
        if (booking.Status == EnrollmentStatus.Active)
        {
            var untilStart = session.StartsAt - command.RequestedAt;
            if (!session.IsCancelled && untilStart <= TimeSpan.Zero)
            {
                return new Result<EnrollmentCancelled>.Conflict("class-started");
            }

            // решение: сохраняем фактический возврат. Повтор не зависит от новой брони и последующей отмены клубом.
            var refund = session.IsCancelled || untilStart >= TimeSpan.FromHours(2) ? booking.Seats : 0;
            booking.Status = EnrollmentStatus.Cancelled;
            booking.CancelledAt = command.RequestedAt.AtDatabasePrecision();
            booking.RefundedVisits = refund;
            await unit.SaveChangesAsync(ct);
            await waitlist.ReleaseAsync(session, command.UserId, refund, ct);
        }

        await unit.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new Result<EnrollmentCancelled>.Success(
            new EnrollmentCancelled(booking.Id, booking.Status, booking.RefundedVisits!.Value));
    }
}
