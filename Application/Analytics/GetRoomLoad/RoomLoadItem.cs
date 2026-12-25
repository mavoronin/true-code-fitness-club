using Application.Shared.Rooms;

namespace Application.Analytics.GetRoomLoad;

public sealed record RoomLoadItem(DateOnly Date, RoomSummary Room, int ClassesCount, int TotalCapacity, int BookedSeats);
