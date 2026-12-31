using StackExchange.Redis;

namespace ActualLab.Redis;

/// <summary>
/// Abstract base class for Redis pub/sub subscribers, managing subscription
/// lifecycle, timeout handling, and message dispatch.
/// </summary>
public abstract class RedisSubBase : ProcessorBase
{
    public static TimeSpan DefaultSubscribeTimeout { get; set; } = TimeSpan.FromSeconds(10);

    private readonly Action<RedisChannel, RedisValue> _onMessage;
    private Task? _whenSubscribed; // Written under Lock
    private ISubscriber? _subscriber; // Written only by the current SubscribeOnce call

    public RedisDb RedisDb { get; }
    public string Key { get; }
    public RedisChannel.PatternMode PatternMode { get; }
    public string FullKey { get; }
    public TimeSpan SubscribeTimeout { get; }
    public RedisComponent<ISubscriber> Subscriber => RedisDb.Subscriber;
    public RedisChannel RedisChannel { get; }
    public Task? WhenSubscribed => Volatile.Read(ref _whenSubscribed);

    protected RedisSubBase(
        RedisDb redisDb, RedisSubKey key,
        TimeSpan? subscribeTimeout = null,
        bool subscribe = true)
    {
        RedisDb = redisDb;
        Key = key.Key;
        PatternMode = key.PatternMode;
        FullKey = RedisDb.FullKey(Key);
        SubscribeTimeout = subscribeTimeout ?? DefaultSubscribeTimeout;
        RedisChannel = new RedisChannel(FullKey, PatternMode);
        _onMessage = OnMessage;
        if (subscribe)
            _ = Subscribe();
    }

    protected override async Task DisposeAsyncCore()
    {
        var whenSubscribed = WhenSubscribed;
        if (whenSubscribed is null)
            return;

        await whenSubscribed.SilentAwait(false);
        if (_subscriber is { } subscriber)
            Unsubscribe(subscriber);
    }

    public Task Subscribe()
    {
        var whenSubscribed = WhenSubscribed;
        if (whenSubscribed is not null && !IsFailed(whenSubscribed))
            return whenSubscribed;

        lock (Lock) {
            whenSubscribed = _whenSubscribed;
            if (whenSubscribed is not null && !IsFailed(whenSubscribed))
                return whenSubscribed;
            if (StopToken.IsCancellationRequested)
                return whenSubscribed ?? Task.FromCanceled(StopToken);

            whenSubscribed = Task.Run(SubscribeOnce, default);
            Volatile.Write(ref _whenSubscribed, whenSubscribed);
            return whenSubscribed;
        }
    }

    protected abstract void OnMessage(RedisChannel redisChannel, RedisValue redisValue);

    // Private methods

    private async Task SubscribeOnce()
    {
        using var timeoutCts = StopToken.CreateLinkedTokenSource();
        var timeoutToken = timeoutCts.Token;
        timeoutCts.CancelAfter(SubscribeTimeout);
        try {
            var subscriber = await Subscriber.Get(timeoutToken).ConfigureAwait(false);
            _subscriber = subscriber;
            await subscriber
                .SubscribeAsync(RedisChannel, _onMessage)
                .WaitAsync(timeoutToken)
                .ConfigureAwait(false);
        }
        catch (Exception e) {
            // SubscribeAsync adds the handler first, so without this the next attempt would add it twice
            if (_subscriber is { } subscriber) {
                _subscriber = null;
                Unsubscribe(subscriber);
            }
            if (e.IsCancellationOfTimeoutToken(timeoutToken, StopToken))
                throw new TimeoutException($"Timeout while subscribing in {GetType().GetName()}.");

            throw;
        }
    }

    private void Unsubscribe(ISubscriber subscriber)
    {
        try {
            _ = subscriber
                .UnsubscribeAsync(RedisChannel, _onMessage, CommandFlags.FireAndForget)
                .SuppressExceptions();
        }
        catch {
            // Intended: the connection may be closed already
        }
    }

    private static bool IsFailed(Task task)
        => task.IsCompleted && !task.IsCompletedSuccessfully;
}
