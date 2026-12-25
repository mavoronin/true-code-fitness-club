using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using Application.Shared;
using Application.Waitlist.JoinWaitlist;
using Application.Waitlist.LeaveWaitlist;
using Common.Messaging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using WebApi.RateLimiting;
using WebApi.Requests;

namespace WebApi.Controllers;

[Route("enrollments/waitlist")]
[EnableRateLimiting(BookingRateLimitPolicy.Name)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, MediaTypeNames.Application.ProblemJson)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, MediaTypeNames.Application.ProblemJson)]
public sealed class WaitlistController : BaseApiController
{
    [HttpPost]
    [ProducesResponseType<WaitlistJoined>(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status415UnsupportedMediaType, MediaTypeNames.Application.ProblemJson)]
    public async Task<IActionResult> Join(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow), Required] CreateEnrollmentRequest body,
        [FromHeader(Name = "Idempotency-Key"), Required] string key,
        [FromServices] ICommandHandler<JoinWaitlistCommand, Result<WaitlistJoined>> handler,
        CancellationToken ct)
    {
        var command = new JoinWaitlistCommand(CurrentUserId, body.ClassId, body.Seats, key, RequestedAt);
        return Respond(await handler.HandleAsync(command, ct), StatusCodes.Status201Created);
    }

    [HttpPost("{id}/cancel")]
    [ProducesResponseType<WaitlistCancelled>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Leave(
        [FromRoute] long id,
        [FromServices] ICommandHandler<LeaveWaitlistCommand, Result<WaitlistCancelled>> handler,
        CancellationToken ct)
    {
        return Respond(await handler.HandleAsync(new LeaveWaitlistCommand(CurrentUserId, id), ct));
    }
}
