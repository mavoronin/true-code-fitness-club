using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using Application.Enrollments;
using Application.Enrollments.CancelEnrollment;
using Application.Enrollments.ChangeSeats;
using Application.Enrollments.CreateEnrollment;
using Application.Enrollments.GetEnrollment;
using Application.Shared;
using Common.Messaging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using WebApi.RateLimiting;
using WebApi.Requests;

namespace WebApi.Controllers;

[Route("enrollments")]
[EnableRateLimiting(BookingRateLimitPolicy.Name)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, MediaTypeNames.Application.ProblemJson)]
public sealed class EnrollmentsController : BaseApiController
{
    // решение: каждый метод получает свой обработчик. При чтении карточки контейнер не создаёт обработчики команд.
    [HttpGet("{id}")]
    [ProducesResponseType<EnrollmentCard>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(
        [FromRoute] long id,
        [FromServices] IQueryHandler<GetEnrollmentQuery, Result<EnrollmentCard>> handler,
        CancellationToken ct)
    {
        var query = new GetEnrollmentQuery(CurrentUserId, id);
        return Respond(await handler.HandleAsync(query, ct));
    }

    [HttpPost]
    [ProducesResponseType<EnrollmentCreated>(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, MediaTypeNames.Application.ProblemJson)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status415UnsupportedMediaType, MediaTypeNames.Application.ProblemJson)]
    public async Task<IActionResult> Create(
        // решение: без тела и Content-Type MVC может вернуть 415. Передаём отсутствие тела проверке Required.
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow), Required] CreateEnrollmentRequest body,
        [FromHeader(Name = "Idempotency-Key"), Required] string key,
        [FromServices] ICommandHandler<CreateEnrollmentCommand, Result<EnrollmentCreated>> handler,
        CancellationToken ct)
    {
        var command = new CreateEnrollmentCommand(CurrentUserId, body.ClassId, body.Seats, key, RequestedAt);
        return Respond(await handler.HandleAsync(command, ct), StatusCodes.Status201Created);
    }

    [HttpPost("{id}/seats")]
    [ProducesResponseType<EnrollmentCard>(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, MediaTypeNames.Application.ProblemJson)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status415UnsupportedMediaType, MediaTypeNames.Application.ProblemJson)]
    public async Task<IActionResult> Resize(
        [FromRoute] long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow), Required] ChangeSeatsRequest body,
        [FromServices] ICommandHandler<ChangeSeatsCommand, Result<EnrollmentCard>> handler,
        CancellationToken ct)
    {
        var command = new ChangeSeatsCommand(CurrentUserId, id, body.Seats, RequestedAt);
        return Respond(await handler.HandleAsync(command, ct));
    }

    [HttpPost("{id}/cancel")]
    [ProducesResponseType<EnrollmentCancelled>(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, MediaTypeNames.Application.ProblemJson)]
    public async Task<IActionResult> Cancel(
        [FromRoute] long id,
        [FromServices] ICommandHandler<CancelEnrollmentCommand, Result<EnrollmentCancelled>> handler,
        CancellationToken ct)
    {
        var command = new CancelEnrollmentCommand(CurrentUserId, id, RequestedAt);
        return Respond(await handler.HandleAsync(command, ct));
    }
}
