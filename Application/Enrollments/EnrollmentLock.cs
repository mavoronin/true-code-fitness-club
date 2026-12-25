using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace Application.Enrollments;

internal static class EnrollmentLock
{
    public static async Task<(Class Session, Enrollment Booking)?> LockOwnedAsync(
        IUnitOfWork unit, long id, long userId, CancellationToken ct)
    {
        // решение: до блокировки читаем только номер занятия. Состояние брони могло измениться за время ожидания.
        var classId = await unit.Enrollment.GetOwnedClassIdAsync(id, userId, ct);
        if (classId == null)
        {
            return null;
        }

        var session = await unit.Class.LockAsync(classId.Value, ct);
        var booking = await unit.Enrollment.GetOwnedAsync(id, userId, ct);
        return session == null || booking == null ? null : (session, booking);
    }
}
