using Application.Shared;
using Common.Messaging;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace Application.Waitlist.FindExpirationCandidates;

internal sealed class FindExpirationCandidatesHandler(IUnitOfWork unit, TimeProvider clock)
    : IQueryHandler<FindExpirationCandidatesQuery, Result<long[]>>
{
    public async Task<Result<long[]>> HandleAsync(FindExpirationCandidatesQuery query, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var waiting = unit.Waitlist.Query().AsNoTracking()
            .Where(x => x.Status == WaitlistStatus.Waiting);

        // решение: после обработки заявки выбывают из выборки. Продолжаем с последнего занятия без смещения.
        if (query.AfterClassId is { } after)
        {
            waiting = waiting.Where(x => x.ClassId > after);
        }

        var candidates = from entry in waiting
                         join lesson in unit.Class.Query().IgnoreQueryFilters().AsNoTracking()
                             on entry.ClassId equals lesson.Id
                         where lesson.IsCancelled || lesson.StartsAt <= now
                         select entry.ClassId;

        var ids = await candidates.Distinct().OrderBy(id => id).Take(100).ToArrayAsync(ct);
        return new Result<long[]>.Success(ids);
    }
}
