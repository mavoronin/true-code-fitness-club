using DataAccessLayer.Entities;

namespace Application.Shared.Booking;

internal static class EnrollmentFactory
{
    public static Enrollment Create(long classId, long userId, int seats, DateTime at) =>
        new()
        {
            ClassId = classId,
            UserId = userId,
            Seats = seats,
            Status = EnrollmentStatus.Active,
            CreatedAt = at.AtDatabasePrecision()
        };
}
