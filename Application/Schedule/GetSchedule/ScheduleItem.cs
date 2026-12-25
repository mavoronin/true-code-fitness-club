using Application.Shared.Rooms;

namespace Application.Schedule.GetSchedule;

public sealed record ScheduleItem(
    long ClassId,
    string Title,
    DateTime StartsAt,
    int DurationMinutes,
    RoomSummary Room,
    int Capacity,
    int FreeSeats,
    int MySeats);
