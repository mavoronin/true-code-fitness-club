using Application.Shared;
using Common.Messaging;

namespace Application.Schedule.GetSchedule;

public sealed record GetScheduleQuery(
    long UserId,
    DateTime From,
    DateTime To,
    long? RoomId,
    int Limit,
    ScheduleCursor? After) : IQuery<Result<SchedulePage>>;
