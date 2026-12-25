using Application.Shared;
using Application.Shared.Rooms;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace Application.Enrollments;

internal static class EnrollmentCardReader
{
    public static async Task<Result<EnrollmentCard>> ReadAsync(
        IUnitOfWork unitOfWork, long id, long userId, CancellationToken ct)
    {
        // решение: читаем карточку без кэша одним запросом, чтобы учесть списания и возвраты по другим броням.
        // Фильтр занятий скрывает отмену клубом, поэтому отключаем его и явно проверяем владельца брони.
        var cards =
            from enrollment in unitOfWork.Enrollment.Query().AsNoTracking().IgnoreQueryFilters()
            join pass in unitOfWork.Pass.Query().AsNoTracking() on enrollment.UserId equals pass.UserId
            where enrollment.Id == id && enrollment.UserId == userId
            select new EnrollmentCard(
                enrollment.Id,
                enrollment.Status,
                enrollment.Seats,
                enrollment.CreatedAt,
                new EnrollmentClass(
                    enrollment.ClassId,
                    enrollment.Class.Title,
                    enrollment.Class.StartsAt,
                    enrollment.Class.DurationMinutes,
                    enrollment.Class.IsCancelled,
                    new RoomSummary(enrollment.Class.RoomId, enrollment.Class.Room.Name)),
                new EnrollmentPass(pass.RemainingVisits, pass.ValidUntil));

        var card = await cards.SingleOrDefaultAsync(ct);
        return card == null
            ? new Result<EnrollmentCard>.NotFound()
            : new Result<EnrollmentCard>.Success(card);
    }
}
