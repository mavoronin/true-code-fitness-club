namespace Application.Analytics.GetRoomLoad;

public sealed record RoomLoadReport(IReadOnlyList<RoomLoadItem> Items);
