using Application.Schedule.GetSchedule;
using Application.Shared;
using Common.Messaging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using WebApi.RateLimiting;
using WebApi.Requests;

namespace WebApi.Controllers;

[Route("schedule")]
[EnableRateLimiting(BookingRateLimitPolicy.Name)]
public sealed class ScheduleController : BaseApiController
{
    [HttpGet]
    [ProducesResponseType<SchedulePage>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(
        [FromQuery, BindRequired, ModelBinder(typeof(QueryDateBinder))] DateTime from,
        [FromQuery, BindRequired, ModelBinder(typeof(QueryDateBinder))] DateTime to,
        [FromQuery] long? roomId,
        [FromQuery] string? continuationToken,
        [FromServices] IQueryHandler<GetScheduleQuery, Result<SchedulePage>> handler,
        [FromQuery] int limit = 20,
        CancellationToken ct = default)
    {
        ScheduleCursor? after = null;
        if (roomId == null && Request.Query.ContainsKey(nameof(roomId)) ||
            Request.Query.ContainsKey(nameof(continuationToken)) && !ScheduleCursor.TryParse(continuationToken, out after))
        {
            return BadRequest();
        }

        var query = new GetScheduleQuery(CurrentUserId, from, to, roomId, limit, after);
        return Respond(await handler.HandleAsync(query, ct));
    }
}
