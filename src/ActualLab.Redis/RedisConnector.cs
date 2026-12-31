using StackExchange.Redis;

namespace ActualLab.Redis;

/// <summary>
/// Creates the Redis connection shared by <see cref="RedisDb"/> components,
/// retrying until the first connect succeeds. StackExchange.Redis restores
/// a lost connection and its subscriptions by itself.
/// </summary>
public class RedisConnector
{
#if NET9_0_OR_GREATER
    protected readonly Lock Lock = new();
#else
    protected readonly object Lock = new();
#endif
    protected readonly Func<Task<IConnectionMultiplexer>> MultiplexerFactory;
    private Task<IConnectionMultiplexer>? _multiplexerTask; // Written under Lock

    public RetryDelaySeq ConnectRetryDelays { get; init; } = RetryDelaySeq.Exp(0.5, 3, 0.33);
    public MomentClock Clock { get; init; } = CpuClock.Instance;
    public ILogger? Log { get; init; }

    public RedisConnector(string configuration, bool mustStart = true)
        : this(async () => await ConnectionMultiplexer.ConnectAsync(configuration).ConfigureAwait(false), mustStart)
    { }

    public RedisConnector(ConfigurationOptions configuration, bool mustStart = true)
        : this(async () => await ConnectionMultiplexer.ConnectAsync(configuration).ConfigureAwait(false), mustStart)
    { }

    // mustStart = false makes the first GetMultiplexer call connect
    public RedisConnector(Func<Task<IConnectionMultiplexer>> multiplexerFactory, bool mustStart = true)
    {
        MultiplexerFactory = multiplexerFactory;
        if (mustStart)
            _ = GetMultiplexer();
    }

    public Task<IConnectionMultiplexer> GetMultiplexer(CancellationToken cancellationToken = default)
    {
        var multiplexerTask = Volatile.Read(ref _multiplexerTask);
        if (multiplexerTask is null)
            lock (Lock) {
                multiplexerTask = _multiplexerTask;
                if (multiplexerTask is null) {
                    multiplexerTask = CreateMultiplexer();
                    Volatile.Write(ref _multiplexerTask, multiplexerTask);
                }
            }

        return multiplexerTask.WaitAsync(cancellationToken);
    }

    // Protected methods

    protected virtual async Task<IConnectionMultiplexer> CreateMultiplexer()
    {
        await Task.Yield(); // To make sure the task is created quickly inside the lock
        for (var tryIndex = 1;; tryIndex++) {
            try {
                return await MultiplexerFactory.Invoke().ConfigureAwait(false);
            }
            catch (Exception e) {
                var delay = ConnectRetryDelays[tryIndex];
                Log?.LogError(e, "Failed to connect to Redis, will retry in {Delay}", delay.ToShortString());
                await Clock.Delay(delay, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// A <see cref="RedisConnector"/> scoped by <typeparamref name="TContext"/>
/// for multi-context dependency injection.
/// </summary>
public sealed class RedisConnector<TContext> : RedisConnector
{
    public RedisConnector(string configuration, bool mustStart = true)
        : base(configuration, mustStart)
    { }

    public RedisConnector(ConfigurationOptions configuration, bool mustStart = true)
        : base(configuration, mustStart)
    { }

    public RedisConnector(Func<Task<IConnectionMultiplexer>> multiplexerFactory, bool mustStart = true)
        : base(multiplexerFactory, mustStart)
    { }
}
