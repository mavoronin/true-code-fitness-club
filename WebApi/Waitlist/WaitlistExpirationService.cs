using Application.Shared;
using Application.Waitlist.ExpireWaitlist;
using Application.Waitlist.FindExpirationCandidates;
using Common.Messaging;
using Microsoft.Extensions.Options;

namespace WebApi.Waitlist;

internal sealed class WaitlistExpirationService(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<WaitlistExpirationOptions> options,
    ILogger<WaitlistExpirationService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Waitlist scan failed with {Error}. Retrying at the next interval.", error.GetType().Name);
            }
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        long? after = null;
        while (await FindCandidatesAsync(after, ct) is { Length: > 0 } ids)
        {
            foreach (var id in ids)
            {
                // решение: у каждого занятия своя транзакция и область DI. При сбое продолжаем со следующего занятия.
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var handler = scope.ServiceProvider
                        .GetRequiredService<ICommandHandler<ExpireWaitlistCommand, Result<int>>>();
                    await handler.HandleAsync(new ExpireWaitlistCommand(id), ct);
                }
                catch (Exception error) when (!ct.IsCancellationRequested)
                {
                    logger.LogError("Waitlist expiration for class {ClassId} failed with {Error}.",
                        id, error.GetType().Name);
                }
            }

            after = ids[^1];
        }
    }

    private async Task<long[]> FindCandidatesAsync(long? after, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<IQueryHandler<FindExpirationCandidatesQuery, Result<long[]>>>();
        var result = await handler.HandleAsync(new FindExpirationCandidatesQuery(after), ct);
        return result is Result<long[]>.Success success ? success.Value : throw new InvalidOperationException();
    }
}
