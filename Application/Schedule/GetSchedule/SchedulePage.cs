namespace Application.Schedule.GetSchedule;

public sealed record SchedulePage(IReadOnlyList<ScheduleItem> Items, string? ContinuationToken);
