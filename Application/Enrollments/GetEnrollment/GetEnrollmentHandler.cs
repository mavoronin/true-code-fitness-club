using Application.Shared;
using Common.Messaging;
using DataAccessLayer.UnitOfWork;

namespace Application.Enrollments.GetEnrollment;

internal sealed class GetEnrollmentHandler(IUnitOfWork unitOfWork)
    : IQueryHandler<GetEnrollmentQuery, Result<EnrollmentCard>>
{
    public Task<Result<EnrollmentCard>> HandleAsync(GetEnrollmentQuery query, CancellationToken ct) =>
        EnrollmentCardReader.ReadAsync(unitOfWork, query.Id, query.UserId, ct);
}
