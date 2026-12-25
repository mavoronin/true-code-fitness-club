using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using Application.Enrollments.CreateEnrollment;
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
}
