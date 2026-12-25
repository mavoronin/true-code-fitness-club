using System.Diagnostics;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Moq;
using StackExchange.Redis;
using StackExchange.Redis.Profiling;
using WebApi.RateLimiting;

namespace WebApi.Tests.RateLimiting;

[TestClass]
public class RedisSlidingWindowRateLimiterTests
{
    private readonly string _prefix = $"{TestDatabase.RedisPrefix}{Guid.NewGuid():N}:";

    private string Key => _prefix + "42";

    [TestMethod]
    public async Task ExactLeftEdgeExpiresButNextMicrosecondAndSimultaneousRequestsRemain()
    {
        using var redis = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var database = redis.GetDatabase();
        var transaction = database.CreateTransaction();
        using var limiter = CreateLimiter(transaction, 3);

        // решение: внутри MULTI/EXEC Redis возвращает одно время для подготовки данных и проверки лимита.
        var timestamp = transaction.ScriptEvaluateAsync("""
            local time = redis.call('TIME')
            local now = time[1] * 1000000 + time[2]
            local edge = now - 60000000
            redis.call('ZADD', KEYS[1], edge - 1, 'older', edge, 'edge', edge + 1, 'inside')
            return now
            """, [Key]);
        var first = limiter.AcquireAsync();
        var second = limiter.AcquireAsync();
        var third = limiter.AcquireAsync();
        (await transaction.ExecuteAsync()).ShouldBeTrue();

        var now = (long)await timestamp;
        using var one = await first;
        using var two = await second;
        using var three = await third;
        one.IsAcquired.ShouldBeTrue();
        two.IsAcquired.ShouldBeTrue();
        three.IsAcquired.ShouldBeFalse();

        var entries = await database.SortedSetRangeByRankWithScoresAsync(Key);
        entries.Select(entry => entry.Score).ShouldBe(new double[] { now - 59_999_999, now, now });
        entries[0].Element.ToString().ShouldBe("inside");
        entries.Select(entry => entry.Element).Distinct().Count().ShouldBe(3);
    }

    [TestMethod]
    public async Task ParallelRequestsOnIndependentConnectionsShareTheBudget()
    {
        using var first = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        using var second = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        using var left = CreateLimiter(first.GetDatabase(), 7);
        using var right = CreateLimiter(second.GetDatabase(), 7);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, 48).Select(async index =>
        {
            await start.Task;
            using var lease = await (index % 2 == 0 ? left : right).AcquireAsync();
            return lease.IsAcquired;
        }).ToArray();

        start.SetResult();
        var admitted = await Task.WhenAll(requests);

        admitted.Count(success => success).ShouldBe(7);
        (await first.GetDatabase().SortedSetLengthAsync(Key)).ShouldBe(7);
    }

    [TestMethod]
    public async Task RejectionPreservesTheMembersAndTheExactDeadline()
    {
        using var redis = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var database = redis.GetDatabase();
        using var limiter = CreateLimiter(database, 2, TimeSpan.FromSeconds(15));

        using (var first = await limiter.AcquireAsync())
        {
            first.IsAcquired.ShouldBeTrue();
        }
        var initialDeadline = (long)await database.ExecuteAsync("PEXPIRETIME", Key);
        await Task.Delay(10);
        using (var second = await limiter.AcquireAsync())
        {
            second.IsAcquired.ShouldBeTrue();
        }

        var entries = await database.SortedSetRangeByRankWithScoresAsync(Key);
        entries.Length.ShouldBe(2);
        var deadline = (long)await database.ExecuteAsync("PEXPIRETIME", Key);
        deadline.ShouldBeGreaterThan(initialDeadline);
        deadline.ShouldBe(((long)entries.Last().Score + 999) / 1000 + 15_000);
        await Task.Delay(10);
        using var denied = await limiter.AcquireAsync();

        denied.IsAcquired.ShouldBeFalse();
        (await database.SortedSetRangeByRankWithScoresAsync(Key)).ShouldBe(entries);
        ((long)await database.ExecuteAsync("PEXPIRETIME", Key)).ShouldBe(deadline);
    }

    [TestMethod]
    public async Task AnInactiveKeyExpiresAndTheNextRequestStartsANewWindow()
    {
        using var redis = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var database = redis.GetDatabase();
        using var limiter = CreateLimiter(database, 1, TimeSpan.FromMilliseconds(100));

        using var first = await limiter.AcquireAsync();
        first.IsAcquired.ShouldBeTrue();
        await Task.Delay(150);

        (await database.KeyExistsAsync(Key)).ShouldBeFalse();
        using var next = await limiter.AcquireAsync();
        next.IsAcquired.ShouldBeTrue();
    }

    [TestMethod]
    public async Task SynchronousAttemptSkipsRedisAndTheAsyncCallUsesOneCommand()
    {
        using var redis = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var database = redis.GetDatabase();
        using var limiter = CreateLimiter(database, 1);
        var profile = new ProfilingSession();
        redis.RegisterProfiler(() => profile);

        using var attempt = limiter.AttemptAcquire();
        attempt.IsAcquired.ShouldBeFalse();
        profile.FinishProfiling().ShouldBeEmpty();

        using var acquired = await limiter.AcquireAsync();
        acquired.IsAcquired.ShouldBeTrue();
        profile.FinishProfiling().Count().ShouldBe(1);
        (await database.SortedSetLengthAsync(Key)).ShouldBe(1);
    }

    [TestMethod]
    public async Task AZeroPermitProbeChecksAvailabilityWithoutSpendingTheBudget()
    {
        using var redis = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var database = redis.GetDatabase();
        using var limiter = CreateLimiter(database, 1);
        using var available = await limiter.AcquireAsync(0);
        available.IsAcquired.ShouldBeTrue();
        (await database.KeyExistsAsync(Key)).ShouldBeFalse();

        using var admitted = await limiter.AcquireAsync();
        using var unavailable = await limiter.AcquireAsync(0);

        admitted.IsAcquired.ShouldBeTrue();
        unavailable.IsAcquired.ShouldBeFalse();
    }

    [TestMethod]
    public async Task IdleTimeStartsWhenTheLastRequestCompletes()
    {
        using var redis = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var transaction = redis.GetDatabase().CreateTransaction();
        var clock = new FakeTimeProvider();
        using var limiter = CreateLimiter(transaction, 2, clock: clock);
        var first = limiter.AcquireAsync();
        var second = limiter.AcquireAsync();
        clock.Advance(TimeSpan.FromMinutes(1));
        limiter.IdleDuration.ShouldBeNull();

        (await transaction.ExecuteAsync()).ShouldBeTrue();
        using var one = await first;
        using var two = await second;
        one.IsAcquired.ShouldBeTrue();
        two.IsAcquired.ShouldBeTrue();
        one.Dispose();
        one.Dispose();
        clock.Advance(TimeSpan.FromMinutes(1));
        limiter.IdleDuration.ShouldBeNull();

        two.Dispose();
        clock.Advance(TimeSpan.FromSeconds(5));
        limiter.IdleDuration.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public async Task PartitionManagerReclaimsIdleLimitersWithoutResettingRedis()
    {
        using var redis = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var clock = new FakeTimeProvider();
        var created = 0;
        using var partitions = PartitionedRateLimiter.Create<string, string>(key =>
            RateLimitPartition.Get(key, _ =>
            {
                created++;
                return CreateLimiter(redis.GetDatabase(), 1, clock: clock);
            }));
        using (var first = await partitions.AcquireAsync(Key))
        {
            first.IsAcquired.ShouldBeTrue();
        }
        created.ShouldBe(1);
        clock.Advance(TimeSpan.FromMinutes(1));

        var wait = Stopwatch.StartNew();
        while (created == 1 && wait.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(100);
            using var probe = partitions.AttemptAcquire(Key);
        }

        created.ShouldBe(2);
        using var next = await partitions.AcquireAsync(Key);
        next.IsAcquired.ShouldBeFalse();
    }

    [TestMethod]
    public async Task DisabledScriptCommandReportsAnUnavailableCheck()
    {
        var settings = ConfigurationOptions.Parse(TestDatabase.RedisConnectionString);
        settings.CommandMap = CommandMap.Create(["EVAL"], available: false);
        using var redis = await ConnectionMultiplexer.ConnectAsync(settings);
        using var limiter = CreateLimiter(redis.GetDatabase(), 1);

        using var lease = await limiter.AcquireAsync();

        lease.IsAcquired.ShouldBeFalse();
        lease.GetAllMetadata().Single().Value.ShouldBe(false);
        limiter.IdleDuration.ShouldNotBeNull();
    }

    [TestMethod]
    public async Task LostRedisResponseDoesNotRepeatTheCommand()
    {
        var database = new Mock<IDatabaseAsync>();
        database.Setup(db => db.ScriptEvaluateAsync(It.IsAny<string>(), It.IsAny<RedisKey[]>(),
                It.IsAny<RedisValue[]>(), It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisTimeoutException("Timeout", CommandStatus.Sent));
        using var limiter = CreateLimiter(database.Object, 1);

        using var lease = await limiter.AcquireAsync();

        lease.IsAcquired.ShouldBeFalse();
        lease.GetAllMetadata().Single().Value.ShouldBe(false);
        limiter.IdleDuration.ShouldNotBeNull();
        database.Invocations.Count.ShouldBe(1);
    }

    [TestMethod]
    public async Task PendingCancellationDoesNotBecomeAStorageFailure()
    {
        using var redis = await ConnectionMultiplexer.ConnectAsync(TestDatabase.RedisConnectionString);
        var transaction = redis.GetDatabase().CreateTransaction();
        using var limiter = CreateLimiter(transaction, 1);
        using var cancellation = new CancellationTokenSource();

        var pending = limiter.AcquireAsync(cancellationToken: cancellation.Token).AsTask();
        cancellation.Cancel();
        await Should.ThrowAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
        limiter.IdleDuration.ShouldNotBeNull();
        (await transaction.ExecuteAsync()).ShouldBeTrue();
    }

    private RateLimiter CreateLimiter(IDatabaseAsync database, int limit, TimeSpan? window = null, TimeProvider? clock = null)
    {
        var options = new BookingRateLimitOptions
        {
            KeyPrefix = _prefix,
            PermitLimit = limit,
            Window = window ?? TimeSpan.FromMinutes(1)
        };
        var policy = new BookingRateLimitPolicy(database, options, clock ?? TimeProvider.System);
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")], "test"))
        };
        var partition = policy.GetPartition(context);
        return partition.Factory(partition.PartitionKey);
    }
}
