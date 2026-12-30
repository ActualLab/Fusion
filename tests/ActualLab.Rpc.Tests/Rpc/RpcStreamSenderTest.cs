using System.Runtime.CompilerServices;
using System.Threading.Tasks.Sources;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;
using ActualLab.Testing;

namespace ActualLab.Tests.Rpc;

public class RpcStreamSenderTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddSingleton<StreamFactory>();
        services.AddRpc().AddServerAndClient<IStreamSenderTestService, StreamSenderTestService>();
    }

    // Source errors

    [Theory]
    [InlineData(SourceFailure.GetAsyncEnumerator, 0)]
    [InlineData(SourceFailure.SyncMoveNext, 0)]
    [InlineData(SourceFailure.SyncMoveNext, 3)]
    [InlineData(SourceFailure.CompletedMoveNext, 0)]
    [InlineData(SourceFailure.CompletedMoveNext, 3)]
    [InlineData(SourceFailure.PendingMoveNext, 0)]
    [InlineData(SourceFailure.PendingMoveNext, 3)]
    public async Task SourceErrorShouldReachConsumer(SourceFailure failure, int itemCount)
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var source = new FailingSource(failure, itemCount);
        var stream = await GetStream(services, () => new RpcStream<int>(source));

        // act
        var (items, error) = await Consume(stream, cts.Token);

        // assert
        items.Should().Equal(Enumerable.Range(0, itemCount));
        error.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be(FailingSource.ErrorMessage);
        await AssertReleased(services, stream);
        if (failure != SourceFailure.GetAsyncEnumerator)
            await TestExt.When(() => source.DisposeCount.Should().Be(1), Timeout); // It's disposed after the release
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanSkipToErrorShouldReachConsumer(bool isLateError)
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        // The first call checks the first item after the initial reset, the later ones compact the unsent items
        var callCount = 0;
        var stream = await GetStream(services, () => new RpcStream<int>(Range(1000)) {
            IsRealTime = true,
            AckPeriod = 2,
            AckAdvance = 4,
            CanSkipTo = _ => Interlocked.Increment(ref callCount) > (isLateError ? 1 : 0)
                ? throw new InvalidOperationException("CanSkipTo failed.")
                : true,
        });

        // act
        var (items, error) = await Consume(stream, cts.Token);

        // assert
        items.Should().BeInAscendingOrder();
        items.Any().Should().Be(isLateError);
        error.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("CanSkipTo failed.");
        await AssertReleased(services, stream);
    }

    // Pending source

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposalShouldStopPendingSource(bool isRealTime)
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var source = new GatedSource();
        source.Write(0);
        var stream = await GetStream(services, () => new RpcStream<int>(source.Read()) { IsRealTime = isRealTime });
        var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        source.WhenCompleted.IsCompleted.Should().BeFalse();

        // act
        await enumerator.DisposeAsync();

        // assert
        await source.WhenCompleted.WaitAsync(Timeout);
        source.CompletionCount.Should().Be(1);
        await AssertReleased(services, stream);
    }

    [Fact]
    public async Task DisposalShouldReleaseStreamWhenSourceIgnoresCancellation()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var source = new GatedSource { MustIgnoreCancellation = true };
        source.Write(0);
        var stream = await GetStream(services, () => new RpcStream<int>(source.Read()));
        var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();

        // act
        await enumerator.DisposeAsync();

        // assert
        await AssertReleased(services, stream);
        // The source must not be disposed while its MoveNextAsync is running
        source.WhenCompleted.IsCompleted.Should().BeFalse();
        source.Write(1);
        await source.WhenCompleted.WaitAsync(Timeout);
        source.CompletionCount.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LostItemsShouldBeResentWhileSourceIsPending(bool isPooled)
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var connection = GetConnection(services);
        var gatedSource = new GatedSource();
        var pooledSource = new PooledSource();
        gatedSource.Write(0);
        pooledSource.Write(0);
        var stream = await GetStream(services, () => new RpcStream<int>(isPooled ? pooledSource : gatedSource.Read()));
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        enumerator.Current.Should().Be(0);

        // act
        for (var i = 1; i <= 6; i += 2) {
            // These items are lost, and the source has nothing else after that
            await connection.Disconnect();
            Write(i);
            Write(i + 1);
            await Task.Delay(50);
            await connection.Connect();

            // assert
            for (var j = i; j <= i + 1; j++) {
                (await enumerator.MoveNextAsync()).Should().BeTrue();
                enumerator.Current.Should().Be(j);
            }
        }
        pooledSource.InvalidUseCount.Should().Be(0);
        return;

        void Write(int item) {
            gatedSource.Write(item);
            pooledSource.Write(item);
        }
    }

    // Acks

    [Fact]
    public async Task SlowConsumerShouldSurviveReconnects()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var connection = GetConnection(services);
        const int count = 100;
        var stream = await GetStream(
            services, () => new RpcStream<int>(Range(count)) { AckPeriod = 3, AckAdvance = 5 });
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        var items = new List<int> { enumerator.Current };

        // act
        // Every reset used to let the sender run AckAdvance items further, and nothing is consumed here
        for (var i = 0; i < 5; i++) {
            await connection.Disconnect();
            await connection.Connect();
            await Task.Delay(50);
        }
        while (await enumerator.MoveNextAsync())
            items.Add(enumerator.Current);

        // assert
        items.Should().Equal(Enumerable.Range(0, count));
    }

    [Fact]
    public async Task AckOfUnsentItemShouldDropStream()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var source = new GatedSource();
        source.Write(0);
        var stream = await GetStream(services, () => new RpcStream<int>(source.Read()));
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();

        // act
        var peer = stream.Peer!;
        peer.Hub.Services.GetRequiredService<RpcSystemCallSender>().Ack(peer, stream.Id.LocalId, 1000, default);

        // assert
        await source.WhenCompleted.WaitAsync(Timeout);
        await AssertReleased(services, stream);
    }

    [Fact]
    public async Task LateSmallerAckShouldNotRewindSender()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        const int count = 200;
        var stream = await GetStream(
            services, () => new RpcStream<int>(Range(count)) { AckPeriod = 2, AckAdvance = 4 });
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);
        var peer = stream.Peer!;
        var items = new List<int>();

        // act
        while (await enumerator.MoveNextAsync()) {
            items.Add(enumerator.Current);
            peer.Hub.Services.GetRequiredService<RpcSystemCallSender>()
                .Ack(peer, stream.Id.LocalId, items.Count / 2, default);
        }

        // assert
        items.Should().Equal(Enumerable.Range(0, count));
    }

    [Fact]
    public async Task RealTimeSearchShouldStopOnDisposal()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var callCount = 0;
        var whenSearchingSource = AsyncTaskMethodBuilderExt.New();
        var stream = await GetStream(services, () => new RpcStream<int>(Range(int.MaxValue)) {
            IsRealTime = true,
            CanSkipTo = _ => {
                if (Interlocked.Increment(ref callCount) == 100)
                    whenSearchingSource.TrySetResult();
                return false;
            },
        });
        var enumerator = stream.GetAsyncEnumerator(CancellationToken.None);
        var moveNextTask = enumerator.MoveNextAsync().AsTask();
        await whenSearchingSource.Task.WaitAsync(Timeout);

        // act
        var peer = stream.Peer!;
        peer.Hub.Services.GetRequiredService<RpcSystemCallSender>().AckEnd(peer, stream.Id.LocalId, stream.Id.HostId);

        // assert
        await AssertReleased(services, stream);
        stream.Disconnect();
        await ((Func<Task>)(() => moveNextTask)).Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task ReconnectShouldNotDropStreamOfNewConnection()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        const int count = 100;
        await GetStream(services, () => new RpcStream<int>(Range(1))); // Ensures there is a connection
        var connection = GetConnection(services);
        await connection.Disconnect();
        var blocker = new BlockingRemoteObject();
        connection.ClientPeer.RemoteObjects.Register(blocker);

        // act
        // The blocker holds the processing of the objects to reconnect until the new stream is registered
        await connection.Connect();
        await blocker.WhenBlockedSource.Task.WaitAsync(Timeout);
        IAsyncEnumerator<int> enumerator;
        try {
            var stream = await GetStream(services, () => new RpcStream<int>(Range(count)) { AllowReconnect = false });
            enumerator = stream.GetAsyncEnumerator(cts.Token);
        }
        finally {
            blocker.UnblockedEvent.Set();
        }
        await using var _ = enumerator;
        await blocker.WhenUnblockedSource.Task.WaitAsync(Timeout);
        await Task.Delay(50);
        var items = new List<int>();
        while (await enumerator.MoveNextAsync())
            items.Add(enumerator.Current);

        // assert
        items.Should().Equal(Enumerable.Range(0, count));
    }

    // Validation

    [Theory]
    [InlineData(30, 2048, true)]
    [InlineData(1024, 2048, true)]
    [InlineData(5, 5, true)]
    [InlineData(30, 2049, false)]
    [InlineData(1025, 2048, false)]
    [InlineData(6, 5, false)]
    public async Task AckSettingsShouldBeValidatedOnSharing(int ackPeriod, int ackAdvance, bool isValid)
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);

        // act
        var consume = async () => {
            var stream = await GetStream(services, () => new RpcStream<int>(Range(3)) {
                AckPeriod = ackPeriod,
                AckAdvance = ackAdvance,
            });
            return await stream.ToListAsync(cts.Token);
        };

        // assert
        if (isValid)
            (await consume()).Should().Equal(0, 1, 2);
        else
            await consume.Should().ThrowAsync<Exception>().WithMessage("*Ack*");
    }

    [Fact]
    public async Task DisconnectedStreamShouldFailOnEnumeration()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var stream = await GetStream(services, () => new RpcStream<int>(Range(3)));
        stream.Disconnect();

        // act
        var (items, error) = await Consume(stream, cts.Token);

        // assert
        items.Should().BeEmpty();
        error.Should().BeOfType<RpcStreamNotFoundException>();
    }

    // Item types

    [Theory]
    [InlineData("json5")]
    [InlineData("msgpack6")]
    public async Task PolymorphicStreamShouldKeepValueTypeItems(string wireFormat)
    {
        // arrange
        WireFormat = wireFormat;
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        object?[] expected = [1, 2, "a", "b", null, 3, null, "c", 4, 5];
        services.GetRequiredService<StreamFactory>().NewObjectStream =
            () => new RpcStream<object?>(expected.ToAsyncEnumerable());
        var stream = await services.RpcHub().GetClient<IStreamSenderTestService>().GetObjectStream(cts.Token);

        // act
        var items = await stream.ToListAsync(cts.Token);

        // assert
        items.Should().Equal(expected);
    }

    // Private methods

    private static RpcTestConnection GetConnection(IServiceProvider services)
        => services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);

    private static Task<RpcStream<int>> GetStream(IServiceProvider services, Func<RpcStream<int>> streamFactory)
    {
        services.GetRequiredService<StreamFactory>().NewStream = streamFactory;
        return services.RpcHub().GetClient<IStreamSenderTestService>().GetStream();
    }

    private static async Task<(List<int> Items, Exception? Error)> Consume(
        RpcStream<int> stream, CancellationToken cancellationToken)
    {
        var items = new List<int>();
        try {
            await foreach (var item in stream.WithCancellation(cancellationToken))
                items.Add(item);
            return (items, null);
        }
        catch (Exception e) {
            return (items, e);
        }
    }

    private static Task AssertReleased(IServiceProvider services, RpcStream stream)
    {
        var sharedObjects = GetConnection(services).ServerPeer.SharedObjects;
        return TestExt.When(() => sharedObjects.Get(stream.Id.LocalId).Should().BeNull(), Timeout);
    }

    private static async IAsyncEnumerable<int> Range(
        int count,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < count; i++) {
            cancellationToken.ThrowIfCancellationRequested();
            if (i % 7 == 0)
                await Task.Yield();
            yield return i;
        }
    }

    // Nested types

    public enum SourceFailure
    {
        GetAsyncEnumerator,
        SyncMoveNext, // MoveNextAsync itself throws
        CompletedMoveNext, // MoveNextAsync returns a failed task
        PendingMoveNext, // The task fails later
    }

    private sealed class FailingSource(SourceFailure failure, int itemCount)
        : IAsyncEnumerable<int>, IAsyncEnumerator<int>
    {
        public const string ErrorMessage = "The source failed.";

        public int DisposeCount;
        public int Current { get; private set; } = -1;

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref DisposeCount);
            return default;
        }

        public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => failure == SourceFailure.GetAsyncEnumerator ? throw NewError() : this;

        public ValueTask<bool> MoveNextAsync()
        {
            if (Current + 1 < itemCount) {
                Current++;
                return new ValueTask<bool>(true);
            }

            return failure switch {
                SourceFailure.SyncMoveNext => throw NewError(),
                SourceFailure.CompletedMoveNext => new ValueTask<bool>(Task.FromException<bool>(NewError())),
                _ => new ValueTask<bool>(FailLater()),
            };
        }

        // Private methods

        private static async Task<bool> FailLater()
        {
            await Task.Delay(50);
            throw NewError();
        }

        private static Exception NewError()
            => new InvalidOperationException(ErrorMessage);
    }

    private sealed class GatedSource
    {
        private readonly Channel<int> _items = Channel.CreateUnbounded<int>();
        private readonly AsyncTaskMethodBuilder _whenCompletedSource = AsyncTaskMethodBuilderExt.New();
        private int _completionCount;

        public bool MustIgnoreCancellation { get; init; }
        public int CompletionCount => Volatile.Read(ref _completionCount);
        public Task WhenCompleted => _whenCompletedSource.Task;

        public void Write(int item)
            => _items.Writer.TryWrite(item);

        public async IAsyncEnumerable<int> Read([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            try {
                while (true)
                    yield return await _items.Reader
                        .ReadAsync(MustIgnoreCancellation ? default : cancellationToken)
                        .ConfigureAwait(false);
            }
            finally {
                Interlocked.Increment(ref _completionCount);
                _whenCompletedSource.TrySetResult();
            }
        }
    }

    // Reuses the same IValueTaskSource, so every result can be consumed just once
    private sealed class PooledSource : IAsyncEnumerable<int>, IAsyncEnumerator<int>, IValueTaskSource<bool>
    {
        private readonly object _lock = new();
        private readonly Queue<int> _items = new();
        private ManualResetValueTaskSourceCore<bool> _core = new() { RunContinuationsAsynchronously = true };
        private bool _isPending;
        private int _consumedVersion = -1;
        private int _invalidUseCount;

        public int InvalidUseCount => Volatile.Read(ref _invalidUseCount);
        public int Current { get; private set; }

        public ValueTask DisposeAsync()
            => default;

        public void Write(int item)
        {
            lock (_lock) {
                _items.Enqueue(item);
                TryCompleteFromLock();
            }
        }

        public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            cancellationToken.Register(() => {
                lock (_lock) {
                    if (_isPending) {
                        _isPending = false;
                        _core.SetException(new OperationCanceledException(cancellationToken));
                    }
                }
            });
            return this;
        }

        public ValueTask<bool> MoveNextAsync()
        {
            lock (_lock) {
                _core.Reset();
                _isPending = true;
                var moveNextTask = new ValueTask<bool>(this, _core.Version);
                TryCompleteFromLock();
                return moveNextTask;
            }
        }

        public bool GetResult(short token)
        {
            // _core itself allows to read the same result twice until the next Reset
            if (Interlocked.Exchange(ref _consumedVersion, token) == token)
                Interlocked.Increment(ref _invalidUseCount);
            try {
                return _core.GetResult(token);
            }
            catch (InvalidOperationException) {
                Interlocked.Increment(ref _invalidUseCount);
                throw;
            }
        }

        public ValueTaskSourceStatus GetStatus(short token)
            => _core.GetStatus(token);

        public void OnCompleted(
            Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
            => _core.OnCompleted(continuation, state, token, flags);

        // Private methods

        private void TryCompleteFromLock()
        {
            if (!_isPending || _items.Count == 0)
                return;

            _isPending = false;
            Current = _items.Dequeue();
            _core.SetResult(true);
        }
    }

    // It's enumerated before any stream: its LocalId maps to the first bucket of RpcRemoteObjectTracker's dictionary
    private sealed class BlockingRemoteObject : IRpcObject
    {
        public readonly ManualResetEventSlim UnblockedEvent = new();
        public readonly AsyncTaskMethodBuilder WhenBlockedSource = AsyncTaskMethodBuilderExt.New();
        public readonly AsyncTaskMethodBuilder WhenUnblockedSource = AsyncTaskMethodBuilderExt.New();
        public RpcObjectId Id { get; } = new(Guid.NewGuid(), 0);
        public RpcObjectKind Kind => RpcObjectKind.Remote;
        public bool AllowReconnect => true;

        public Task Reconnect(CancellationToken cancellationToken)
            => Task.CompletedTask;

        public void Disconnect()
        {
            // The tracker calls it because Id.HostId isn't the server peer's one
            WhenBlockedSource.TrySetResult();
            UnblockedEvent.Wait(Timeout);
            WhenUnblockedSource.TrySetResult();
        }
    }

    public sealed class StreamFactory
    {
        public Func<RpcStream<int>> NewStream { get; set; } = null!;
        public Func<RpcStream<object?>> NewObjectStream { get; set; } = null!;
    }
}

public interface IStreamSenderTestService : IRpcService
{
    Task<RpcStream<int>> GetStream(CancellationToken cancellationToken = default);
    Task<RpcStream<object?>> GetObjectStream(CancellationToken cancellationToken = default);
}

public class StreamSenderTestService(RpcStreamSenderTest.StreamFactory streamFactory) : IStreamSenderTestService
{
    public Task<RpcStream<int>> GetStream(CancellationToken cancellationToken = default)
        => Task.FromResult(streamFactory.NewStream.Invoke());

    public Task<RpcStream<object?>> GetObjectStream(CancellationToken cancellationToken = default)
        => Task.FromResult(streamFactory.NewObjectStream.Invoke());
}
