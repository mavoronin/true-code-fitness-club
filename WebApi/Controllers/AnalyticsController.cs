using Application.Analytics.GetRoomLoad;
using Application.Shared;
using Common.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using WebApi.RateLimiting;
using WebApi.Requests;

namespace WebApi.Controllers;

[Route("analytics")]
[EnableRateLimiting(BookingRateLimitPolicy.Name)]
public sealed class AnalyticsController : BaseApiController
{
    [HttpGet("load")]
    [Authorize(Roles = AdminRole)]
    [ProducesResponseType<RoomLoadReport>(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(void), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Load(
        [FromQuery, BindRequired, ModelBinder(typeof(QueryDateBinder))] DateOnly from,
        [FromQuery, BindRequired, ModelBinder(typeof(QueryDateBinder))] DateOnly to,
        [FromQuery] long? roomId,
        [FromServices] IQueryHandler<GetRoomLoadQuery, Result<RoomLoadReport>> handler,
        CancellationToken ct)
    {
        if (roomId == null && Request.Query.ContainsKey(nameof(roomId)))
        {
            return BadRequest();
        }

        var query = new GetRoomLoadQuery(from, to, roomId);
        return Respond(await handler.HandleAsync(query, ct));
    }
}
