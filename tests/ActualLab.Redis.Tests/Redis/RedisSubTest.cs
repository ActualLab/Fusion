using ActualLab.Redis;
using StackExchange.Redis;

namespace ActualLab.Tests.Redis;

public class RedisSubTest(ITestOutputHelper @out) : RedisTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly TaskCompletionSource<IConnectionMultiplexer> _multiplexerSource =
        TaskCompletionSourceExt.New<IConnectionMultiplexer>();

    [Fact]
    public async Task GetShouldHonorCancellationOfFirstCaller()
    {
        // arrange
        var redisDb = NewRedisDb();
        using var cts = new CancellationTokenSource(100);

        // act + assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => redisDb.Subscriber.Get(cts.Token).AsTask().WaitAsync(Timeout));
    }

    [SkipOnGitHubFact]
    public async Task SubscribeShouldRetryAfterTimeout()
    {
        // arrange
        var redisDb = NewRedisDb();
        var messages = new ConcurrentQueue<string?>();
        await using var sub = new RedisActionSub(
            redisDb, "retry", (_, value) => messages.Enqueue(value), TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAsync<TimeoutException>(() => sub.WhenSubscribed!.WaitAsync(Timeout));

        // act
        await using var multiplexer = await ConnectionMultiplexer.ConnectAsync("127.0.0.1");
        _multiplexerSource.SetResult(multiplexer);
        await TestExt.When(() => sub.Subscribe(), Timeout);
        await redisDb.GetPub("retry").Publish("1");
        await redisDb.GetPub("retry").Publish("2");

        // assert
        sub.Subscribe().Should().BeSameAs(sub.WhenSubscribed);
        await TestExt.When(() => messages.Should().Contain(["1", "2"]), Timeout);
        messages.Should().HaveCount(2);
    }

    [Fact]
    public async Task HandlerShouldBeRemovedAfterFailedAttemptAndOnDispose()
    {
        // arrange
        var handlerCount = 0;
        var pendingSource = TaskCompletionSourceExt.New();
        var subscriber = new Mock<ISubscriber>();
        subscriber
            .Setup(x => x.SubscribeAsync(
                It.IsAny<RedisChannel>(), It.IsAny<Action<RedisChannel, RedisValue>>(), It.IsAny<CommandFlags>()))
            .Returns(() => Interlocked.Increment(ref handlerCount) == 1 && !pendingSource.Task.IsCompleted
                ? pendingSource.Task
                : Task.CompletedTask);
        subscriber
            .Setup(x => x.UnsubscribeAsync(
                It.IsAny<RedisChannel>(), It.IsAny<Action<RedisChannel, RedisValue>>(), It.IsAny<CommandFlags>()))
            .Returns(() => {
                Interlocked.Decrement(ref handlerCount);
                return Task.CompletedTask;
            });
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(x => x.GetSubscriber(It.IsAny<object>())).Returns(subscriber.Object);
        _multiplexerSource.SetResult(multiplexer.Object);

        // act + assert: failed attempt
        var sub = NewRedisDb().GetTaskSub("handler", TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAsync<TimeoutException>(() => sub.WhenSubscribed!.WaitAsync(Timeout));
        subscriber.Invocations.Select(x => x.Method.Name)
            .Should().Equal(nameof(ISubscriber.SubscribeAsync), nameof(ISubscriber.UnsubscribeAsync));
        handlerCount.Should().Be(0);

        // act + assert: retry
        pendingSource.TrySetResult();
        await sub.Subscribe().WaitAsync(Timeout);
        handlerCount.Should().Be(1);

        // act + assert: dispose
        await sub.DisposeAsync();
        handlerCount.Should().Be(0);
    }

    [Fact]
    public async Task DisposeShouldNotWaitForConnection()
    {
        // arrange
        var redisDb = NewRedisDb();
        var sub = redisDb.GetTaskSub("dispose");

        // act
        await sub.DisposeAsync().AsTask().WaitAsync(Timeout);

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sub.Subscribe().WaitAsync(Timeout));
    }

    [Fact]
    public async Task TypedRedisDbShouldNotReplaceUntypedConnector()
    {
        // arrange
        var services = new ServiceCollection()
            .AddRedisDb(() => _multiplexerSource.Task, "a")
            .AddRedisDb<RedisSubTest>(() => _multiplexerSource.Task, "b")
            .BuildServiceProvider();
        await using var _ = services;

        // act + assert
        var typedConnector = services.GetRequiredService<RedisConnector<RedisSubTest>>();
        services.GetRequiredService<RedisDb>().Connector.Should().NotBeSameAs(typedConnector);
        services.GetRequiredService<RedisDb<RedisSubTest>>().Connector.Should().BeSameAs(typedConnector);
    }

    [Fact]
    public async Task KeyedRedisDbShouldNotAffectUntypedConnector()
    {
        // arrange
        var services = new ServiceCollection()
            .AddKeyedSingleton("key", (_, _) => NewRedisDb())
            .AddRedisDb<RedisSubTest>(() => _multiplexerSource.Task, "a")
            .BuildServiceProvider();
        await using var _ = services;

        // act + assert
        var typedConnector = services.GetRequiredService<RedisConnector<RedisSubTest>>();
        services.GetRequiredService<RedisConnector>().Should().BeSameAs(typedConnector);
    }

    // Private methods

    private RedisDb NewRedisDb()
        => new(new RedisConnector(() => _multiplexerSource.Task), GetTestRedisKeyPrefix());
}
