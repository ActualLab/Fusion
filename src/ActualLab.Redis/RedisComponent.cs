using StackExchange.Redis;

namespace ActualLab.Redis;

/// <summary>
/// Lazily resolves and caches a Redis component of type <typeparamref name="T"/>
/// (such as <see cref="IDatabase"/> or <see cref="ISubscriber"/>) from a
/// <see cref="RedisConnector"/>.
/// </summary>
public sealed class RedisComponent<T>(RedisConnector connector, Func<IConnectionMultiplexer, T> factory)
{
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private Task<T>? _resultTask; // Written under _lock

    public RedisComponent(RedisDb redisDb, Func<IConnectionMultiplexer, T> factory)
        : this(redisDb.Connector, factory)
    { }

    public ValueTask<T> Get(CancellationToken cancellationToken = default)
    {
        var resultTask = Volatile.Read(ref _resultTask);
        if (resultTask is null || resultTask.IsFaultedOrCancelled())
            lock (_lock) {
                resultTask = _resultTask;
                if (resultTask is null || resultTask.IsFaultedOrCancelled()) {
                    resultTask = Create();
                    Volatile.Write(ref _resultTask, resultTask);
                }
            }

        return resultTask.IsCompletedSuccessfully
            ? new ValueTask<T>(resultTask.GetAwaiter().GetResult())
            : new ValueTask<T>(resultTask.WaitAsync(cancellationToken));
    }

    // Private methods

    private async Task<T> Create()
        => factory.Invoke(await connector.GetMultiplexer().ConfigureAwait(false));
}
