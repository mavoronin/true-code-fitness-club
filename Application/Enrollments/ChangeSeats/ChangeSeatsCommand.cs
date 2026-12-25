using Application.Shared;
using Common.Messaging;

namespace Application.Enrollments.ChangeSeats;

public sealed record ChangeSeatsCommand(long UserId, long Id, int Seats, DateTime RequestedAt)
    : ICommand<Result<EnrollmentCard>>;
