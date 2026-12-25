using Application.Shared;
using Common.Messaging;

namespace Application.Analytics.GetRoomLoad;

public sealed record GetRoomLoadQuery(DateOnly From, DateOnly To, long? RoomId) : IQuery<Result<RoomLoadReport>>;
