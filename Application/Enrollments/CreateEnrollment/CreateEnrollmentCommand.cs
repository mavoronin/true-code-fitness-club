using Application.Shared;
using Application.Shared.Booking;
using Common.Messaging;

namespace Application.Enrollments.CreateEnrollment;

public sealed record CreateEnrollmentCommand(long UserId, long ClassId, int Seats, string? Key, DateTime RequestedAt)
    : ICreationRequest, ICommand<Result<EnrollmentCreated>>;
