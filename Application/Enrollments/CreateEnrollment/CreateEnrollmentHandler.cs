using Application.Shared;
using Application.Shared.Booking;
using Application.Shared.Idempotency;
using Common.Messaging;
using DataAccessLayer.UnitOfWork;

namespace Application.Enrollments.CreateEnrollment;

internal sealed class CreateEnrollmentHandler(IUnitOfWork unit, IdempotencyService idempotency)
    : ICommandHandler<CreateEnrollmentCommand, Result<EnrollmentCreated>>
{
    public async Task<Result<EnrollmentCreated>> HandleAsync(CreateEnrollmentCommand command, CancellationToken ct)
    {
        await using var tx = await unit.BeginTransactionAsync(ct);
        var result = await idempotency.ExecuteAsync(
            IdempotencyService.Enrollment, command, () => CreateAsync(command, ct), ct);

        if (result is Result<EnrollmentCreated>.Success)
        {
            await unit.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return result;
    }

    private async Task<Result<EnrollmentCreated>> CreateAsync(CreateEnrollmentCommand command, CancellationToken ct)
    {
        var session = await unit.Class.LockAsync(command.ClassId, ct);
        if (session == null)
        {
            return new Result<EnrollmentCreated>.NotFound();
        }

        var reason = BookingRules.ClassConflict(session, command.RequestedAt) ??
            await SeatCharge.TryChargeAsync(unit, session, command.UserId, command.Seats, command.RequestedAt, ct);
        if (reason != null)
        {
            return new Result<EnrollmentCreated>.Conflict(reason);
        }

        var booking = await unit.Enrollment.CreateAsync(
            EnrollmentFactory.Create(session.Id, command.UserId, command.Seats, command.RequestedAt), ct);
        await unit.SaveChangesAsync(ct);

        return new Result<EnrollmentCreated>.Success(new EnrollmentCreated(
            booking.Id, booking.ClassId, booking.Seats, booking.Status, booking.CreatedAt));
    }
}
