namespace WebApi.Middleware;

internal sealed class RequestTimeMiddleware(RequestDelegate next, TimeProvider clock)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Features.Set(new RequestTime(clock.GetUtcNow().UtcDateTime));
        return next(context);
    }
}
