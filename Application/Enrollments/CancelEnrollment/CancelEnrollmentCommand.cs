using Application.Shared;
using Common.Messaging;

namespace Application.Enrollments.CancelEnrollment;

public sealed record CancelEnrollmentCommand(long UserId, long Id, DateTime RequestedAt)
    : ICommand<Result<EnrollmentCancelled>>;
