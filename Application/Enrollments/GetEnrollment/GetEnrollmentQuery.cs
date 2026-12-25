using Application.Shared;
using Common.Messaging;

namespace Application.Enrollments.GetEnrollment;

public sealed record GetEnrollmentQuery(long UserId, long Id) : IQuery<Result<EnrollmentCard>>;
