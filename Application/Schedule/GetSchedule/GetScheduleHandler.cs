using Application.Shared;
using Application.Shared.Rooms;
using Common.Messaging;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace Application.Schedule.GetSchedule;

internal sealed class GetScheduleHandler(IUnitOfWork unitOfWork) : IQueryHandler<GetScheduleQuery, Result<SchedulePage>>
{
    public async Task<Result<SchedulePage>> HandleAsync(GetScheduleQuery query, CancellationToken ct)
    {
        var from = RoundUpToMicrosecond(query.From);
        var to = RoundUpToMicrosecond(query.To);
        var classes = unitOfWork.Class.Query().AsNoTracking()
            .Where(x => x.StartsAt >= from && x.StartsAt < to);

        if (query.RoomId is { } roomId)
        {
            classes = classes.Where(x => x.RoomId == roomId);
        }

        if (query.After is { } after)
        {
            // решение: сравнение пары полей позволяет перейти по индексу сразу за последнюю строку страницы.
            classes = classes.Where(x => EF.Functions.GreaterThan(
                ValueTuple.Create(x.StartsAt, x.Id), ValueTuple.Create(after.StartsAt, after.ClassId)));
        }

        var items = await classes.OrderBy(x => x.StartsAt).ThenBy(x => x.Id)
            .Take(query.Limit + 1)
            .Select(x => new ScheduleItem(
                x.Id,
                x.Title,
                x.StartsAt,
                x.DurationMinutes,
                new RoomSummary(x.RoomId, x.Room.Name),
                x.Capacity,
                (int)Math.Max(0L, x.Capacity - x.Enrollments
                    .Where(e => e.Status == EnrollmentStatus.Active).Sum(e => (long)e.Seats)),
                x.Enrollments.Where(e => e.Status == EnrollmentStatus.Active && e.UserId == query.UserId)
                    .Sum(e => e.Seats)))
            .ToListAsync(ct);

        string? token = null;
        if (items.Count > query.Limit)
        {
            items.RemoveAt(query.Limit);
            var last = items[^1];
            token = new ScheduleCursor(last.StartsAt, last.ClassId).Encode();
        }

        return new Result<SchedulePage>.Success(new SchedulePage(items, token));
    }

    // решение: обе границы полуинтервала округляем вверх до точности PostgreSQL.
    // При усечении седьмой цифры запрос может захватить лишнее занятие слева или потерять последнее справа.
    private static DateTime RoundUpToMicrosecond(DateTime value)
    {
        const long step = TimeSpan.TicksPerMicrosecond;
        var ticks = (value.Ticks + step - 1) / step * step;
        return new DateTime(Math.Min(ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
    }
}
