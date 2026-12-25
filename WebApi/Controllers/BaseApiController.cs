using System.Globalization;
using System.Net.Mime;
using System.Security.Claims;
using Application.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Middleware;

namespace WebApi.Controllers;

[ApiController]
[Authorize]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, MediaTypeNames.Application.ProblemJson)]
[ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, MediaTypeNames.Application.ProblemJson)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, MediaTypeNames.Application.ProblemJson)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, MediaTypeNames.Application.ProblemJson)]
public abstract class BaseApiController : ControllerBase
{
    protected const string AdminRole = "admin";

    protected long CurrentUserId =>
        long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);

    protected DateTime RequestedAt => HttpContext.Features.Get<RequestTime>()!.UtcNow;

    protected bool IsAdmin => User.IsInRole(AdminRole);

    protected IActionResult Respond<T>(Result<T> result, int successStatus = StatusCodes.Status200OK)
    {
        return result switch
        {
            Result<T>.Success success => StatusCode(successStatus, success.Value),
            Result<T>.Invalid invalid => ValidationProblem(new ValidationProblemDetails(invalid.Errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid request"
            }),
            Result<T>.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found"),
            Result<T>.Conflict conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict",
                extensions: new Dictionary<string, object?> { ["reason"] = conflict.Reason }),
            _ => throw new InvalidOperationException()
        };
    }
}
