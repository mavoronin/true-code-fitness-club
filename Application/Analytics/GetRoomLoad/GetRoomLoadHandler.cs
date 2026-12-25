using Application.Shared;
using Application.Shared.Rooms;
using Common.Messaging;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace Application.Analytics.GetRoomLoad;

internal sealed class GetRoomLoadHandler(IUnitOfWork unitOfWork) : IQueryHandler<GetRoomLoadQuery, Result<RoomLoadReport>>
{
    public async Task<Result<RoomLoadReport>> HandleAsync(GetRoomLoadQuery query, CancellationToken ct)
    {
        var from = query.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var classes = unitOfWork.Class.Query().AsNoTracking().Where(x => x.StartsAt >= from);

        // решение: сравнение с началом следующих суток сохраняет поиск по индексу. У последней даты нет следующих суток.
        if (query.To != DateOnly.MaxValue)
        {
            var end = query.To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            classes = classes.Where(x => x.StartsAt < end);
        }

        if (query.RoomId is { } roomId)
        {
            classes = classes.Where(x => x.RoomId == roomId);
        }

        // решение: сначала суммируем места по занятию, чтобы несколько броней не умножали его вместимость.
        var items = await classes.Select(x => new
            {
                Date = DateOnly.FromDateTime(x.StartsAt),
                x.RoomId,
                x.Room.Name,
                x.Capacity,
                Seats = x.Enrollments.Where(e => e.Status == EnrollmentStatus.Active).Sum(e => e.Seats)
            })
            .GroupBy(x => new { x.Date, x.RoomId, x.Name })
            .OrderBy(group => group.Key.Date).ThenBy(group => group.Key.RoomId)
            .Select(group => new RoomLoadItem(
                group.Key.Date,
                new RoomSummary(group.Key.RoomId, group.Key.Name),
                group.Count(),
                group.Sum(x => x.Capacity),
                group.Sum(x => x.Seats)))
            .ToListAsync(ct);

        return new Result<RoomLoadReport>.Success(new RoomLoadReport(items));
    }
}
