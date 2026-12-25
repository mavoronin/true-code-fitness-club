using System.Threading.RateLimiting;
using StackExchange.Redis;

namespace WebApi.RateLimiting;

internal sealed class RedisSlidingWindowRateLimiter(
    IDatabaseAsync database,
    RedisKey key,
    BookingRateLimitOptions options,
    TimeProvider clock) : RateLimiter
{
    // решение: все экземпляры приложения используют время Redis и меняют окно одной командой.
    // Срок ключа округляем вверх до миллисекунды, чтобы сохранить последнюю микросекунду окна.
    private const string AcquireScript = """
        local time = redis.call('TIME')
        local now = time[1] * 1000000 + time[2]
        local window = tonumber(ARGV[1])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', now - window)
        if redis.call('ZCARD', KEYS[1]) >= tonumber(ARGV[2]) then
            return 0
        end
        if ARGV[3] ~= '' then
            redis.call('ZADD', KEYS[1], now, ARGV[3])
            redis.call('PEXPIRE', KEYS[1], math.ceil((window + now % 1000) / 1000))
        end
        return 1
        """;

    internal static readonly MetadataName<bool> LimitExceeded = new("LimitExceeded");

    private static readonly Lease Deferred = new(false);
    private static readonly Lease Exhausted = new(false, limitExceeded: true);
    private static readonly Lease Unavailable = new(false, limitExceeded: false);

    private readonly Lock _lock = new();
    private long _idleSince = clock.GetTimestamp();
    private int _active;

    public override TimeSpan? IdleDuration
    {
        get
        {
            lock (_lock)
            {
                return _active == 0 ? clock.GetElapsedTime(_idleSince) : null;
            }
        }
    }

    public override RateLimiterStatistics? GetStatistics() => null;

    // решение: после отказа в AttemptAcquire ASP.NET Core вызывает AcquireAsync.
    // Только второй вызов обращается к Redis, чтобы один запрос расходовал одно разрешение.
    protected override RateLimitLease AttemptAcquireCore(int permitCount) => Deferred;

    protected override async ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(permitCount, 1);

        lock (_lock)
        {
            _active++;
        }

        var acquired = false;
        try
        {
            // решение: разные идентификаторы сохраняют оба запроса даже при совпадении времени.
            var member = permitCount == 0 ? string.Empty : Guid.NewGuid().ToString("N");
            var result = await database.ScriptEvaluateAsync(
                AcquireScript,
                [key],
                [options.Window.Ticks / TimeSpan.TicksPerMicrosecond, options.PermitLimit, member],
                CommandFlags.NoScriptCache).WaitAsync(cancellationToken);

            acquired = (long)result == 1;
            return acquired ? new Lease(true, this) : Exhausted;
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException or RedisCommandException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Unavailable;
        }
        finally
        {
            if (!acquired)
            {
                Complete();
            }
        }
    }

    // решение: после ответа раздел можно освободить. Бюджет хранится в Redis до конца окна.
    private void Complete()
    {
        lock (_lock)
        {
            if (--_active == 0)
            {
                _idleSince = clock.GetTimestamp();
            }
        }
    }

    private sealed class Lease(bool acquired, RedisSlidingWindowRateLimiter? owner = null, bool? limitExceeded = null)
        : RateLimitLease
    {
        private RedisSlidingWindowRateLimiter? _owner = owner;

        public override bool IsAcquired => acquired;

        public override IEnumerable<string> MetadataNames => limitExceeded.HasValue ? [LimitExceeded.Name] : [];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = metadataName == LimitExceeded.Name ? limitExceeded : null;
            return metadata is not null;
        }

        protected override void Dispose(bool disposing)
        {
            Interlocked.Exchange(ref _owner, null)?.Complete();
        }
    }
}
