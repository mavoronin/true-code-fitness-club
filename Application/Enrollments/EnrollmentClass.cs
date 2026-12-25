using Application.Shared.Rooms;

namespace Application.Enrollments;

public sealed record EnrollmentClass(
    long Id,
    string Title,
    DateTime StartsAt,
    int DurationMinutes,
    bool IsCancelled,
    RoomSummary Room);
