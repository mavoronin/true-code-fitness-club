using DataAccessLayer.Entities;

namespace WebApi.Tests.Queries;

internal static class QueryData
{
    public static Class Session(Room room, DateTime startsAt, int capacity = 8, bool cancelled = false) => new()
    {
        Room = room,
        StartsAt = startsAt,
        Title = "Pilates",
        DurationMinutes = 45,
        Capacity = capacity,
        IsCancelled = cancelled
    };

    public static Enrollment Booking(Class session, long userId, int seats, bool cancelled = false) => new()
    {
        Class = session,
        UserId = userId,
        Seats = seats,
        CreatedAt = session.StartsAt.AddDays(-1),
        Status = cancelled ? EnrollmentStatus.Cancelled : EnrollmentStatus.Active,
        CancelledAt = cancelled ? session.StartsAt.AddHours(-2) : null,
        RefundedVisits = cancelled ? seats : null
    };
}
