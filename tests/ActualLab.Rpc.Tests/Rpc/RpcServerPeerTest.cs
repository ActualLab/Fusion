using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

public class RpcServerPeerTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task PoolShouldEvictTheLongestDisconnectedPeerOfTheSameKind()
    {
        // arrange
        await using var services = NewServices(new() { ShortLivingCapacity = 2, LongLivingCapacity = 1 });
        var hub = services.RpcHub();
        var pool = hub.ServerPeerPool;

        // act
        var longPeer = await NewDisconnectedPeer("long-1");
        var peer1 = await NewDisconnectedPeer("short-1");
        var peer2 = await NewDisconnectedPeer("short-2");
        var peer3 = await NewDisconnectedPeer("short-3");
        await WhenFinal(peer1);

        // assert
        longPeer.ConnectionState.IsFinal.Should().BeFalse();
        peer2.ConnectionState.IsFinal.Should().BeFalse();
        peer3.ConnectionState.IsFinal.Should().BeFalse();
        pool.ShortLivingCount.Should().Be(2);
        pool.LongLivingCount.Should().Be(1);
        return;

        async Task<RpcServerPeer> NewDisconnectedPeer(string clientId) {
            var count = pool.ShortLivingCount + pool.LongLivingCount;
            var mustGrow = !clientId.EndsWith("-3", StringComparison.Ordinal);
            var peer = hub.GetServerPeer(RpcRef.NewServer(clientId));
            if (mustGrow)
                await TestExt.When(
                    () => (pool.ShortLivingCount + pool.LongLivingCount).Should().Be(count + 1), Timeout);
            return peer;
        }
    }

    [Fact]
    public async Task EvictionShouldBeFinalWithCustomTerminalErrorDetector()
    {
        // arrange
        await using var services = NewServices(
            new() { ShortLivingCapacity = 1 },
            o => o with { TerminalErrorDetector = (peer, _) => peer.StopToken.IsCancellationRequested });
        var hub = services.RpcHub();
        var peer1 = hub.GetServerPeer(RpcRef.NewServer("short-1"));
        await TestExt.When(() => hub.ServerPeerPool.ShortLivingCount.Should().Be(1), Timeout);

        // act
        var peer2 = hub.GetServerPeer(RpcRef.NewServer("short-2"));
        await WhenFinal(peer1);

        // assert
        await Task.Delay(100);
        peer2.ConnectionState.IsFinal.Should().BeFalse("the evicted peer must not re-enter the pool");
        hub.ServerPeerPool.ShortLivingCount.Should().Be(1);
    }

    [Fact]
    public async Task ConnectingPeerShouldLeaveThePool()
    {
        // arrange
        await using var services = NewServices(new());
        var hub = services.RpcHub();
        var peer = hub.GetServerPeer(RpcRef.NewServer("short"));
        await TestExt.When(() => hub.ServerPeerPool.ShortLivingCount.Should().Be(1), Timeout);

        // act
        await peer.SetNextConnection(new RpcConnection(new TestTransport(peer)));

        // assert
        await TestExt.When(() => hub.ServerPeerPool.ShortLivingCount.Should().Be(0), Timeout);
    }

    [Fact]
    public async Task PoolShouldIgnoreBackendPeers()
    {
        // arrange
        await using var services = NewServices(new());
        var hub = services.RpcHub();
        var timeoutProvider = services.GetRequiredService<RpcPeerOptions>().ServerPeerShutdownTimeoutProvider;

        // act
        var peer = hub.GetServerPeer(RpcRef.NewServer("backend", isBackend: true));

        // assert
        hub.ServerPeerPool.MustPool(peer).Should().BeFalse();
        timeoutProvider.Invoke(peer).Should().Be(TimeSpan.FromMinutes(3));
    }

    [Fact]
    public async Task DefaultShutdownTimeoutShouldDependOnPeerKind()
    {
        // arrange
        await using var services = NewServices(new());
        var hub = services.RpcHub();
        var timeoutProvider = services.GetRequiredService<RpcPeerOptions>().ServerPeerShutdownTimeoutProvider;

        // act + assert
        timeoutProvider.Invoke(hub.GetServerPeer(RpcRef.NewServer("short"))).Should().Be(TimeSpan.FromMinutes(1));
        timeoutProvider.Invoke(hub.GetServerPeer(RpcRef.NewServer("long"))).Should().Be(TimeSpan.FromMinutes(3));
    }

    [Fact]
    public async Task TotalConnectedTimeShouldAccumulateOverReconnects()
    {
        // arrange
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddLogging();
        serviceCollection.AddRpc().AddTestClient();
        await using var services = serviceCollection.BuildServiceProvider();
        var connection = services.GetRequiredService<RpcTestClient>().CreateDefaultConnection();
        var (clientPeer, serverPeer) = (connection.ClientPeer, connection.ServerPeer);

        // act
        await connection.Connect();
        await clientPeer.WhenConnected(Timeout);
        await Task.Delay(100);
        await connection.Reconnect();
        await clientPeer.WhenConnected(Timeout);
        await TestExt.When(() => serverPeer.TotalConnectedTime.Should().BePositive(), Timeout);
        var time1 = serverPeer.TotalConnectedTime;
        await Task.Delay(100);
        await connection.Disconnect();

        // assert
        time1.Should().BeGreaterThan(TimeSpan.FromMilliseconds(50));
        await TestExt.When(
            () => serverPeer.TotalConnectedTime.Should().BeGreaterThan(time1 + TimeSpan.FromMilliseconds(50)),
            Timeout);
    }

    [Fact]
    public async Task StoppedPeerShouldRejectAndDisposeConnection()
    {
        // arrange
        await using var services = NewServices(new());
        var peer = services.RpcHub().GetServerPeer(RpcRef.NewServer("short"));
        await peer.DisposeAsync();
        var transport = new TestTransport(peer);

        // act
        var setNextConnection = () => peer.SetNextConnection(new RpcConnection(transport));

        // assert
        await setNextConnection.Should().ThrowAsync<ChannelClosedException>();
        await transport.WhenCompleted.WaitAsync(Timeout);
    }

    [Fact]
    public async Task NeverStartedPeerShouldDisposeQueuedConnection()
    {
        // arrange
        await using var services = NewServices(new());
        var peer = new RpcServerPeer(services.RpcHub(), RpcRef.NewServer("short").Route);
        var transport = new TestTransport(peer);
        await peer.SetNextConnection(new RpcConnection(transport));

        // act
        await peer.DisposeAsync();

        // assert
        await transport.WhenCompleted.WaitAsync(Timeout);
    }

    [Fact]
    public async Task AbandonedReaderShouldBeDisposed()
    {
        // arrange
        await using var services = NewServices(new());
        var hub = services.RpcHub();
        var peer = hub.GetServerPeer(RpcRef.NewServer("short"));
        var method = hub.ServiceRegistry[typeof(IRpcSystemCalls)]["AckEnd:1"];
        // It isn't a handshake, so the peer stops reading while the reader is suspended at its yield
        var message = new RpcInboundMessage(method.CallType.Id, 0, method.Ref, default, null);
        var transport = new TestTransport(peer, message);

        // act
        await peer.SetNextConnection(new RpcConnection(transport));

        // assert
        await transport.WhenReaderDisposed.WaitAsync(Timeout);
    }

    // Private methods

    private static ServiceProvider NewServices(
        RpcServerPeerPool.Options poolOptions,
        Func<RpcPeerOptions, RpcPeerOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRpc();
        var options = RpcPeerOptions.Default with { ServerPeerPoolFactory = _ => new TestPool(poolOptions) };
        services.AddSingleton(_ => configure?.Invoke(options) ?? options);
        return services.BuildServiceProvider();
    }

    private static async Task WhenFinal(RpcPeer peer)
        => await TestExt.When(() => peer.ConnectionState.IsFinal.Should().BeTrue(), Timeout);

    // Nested types

    private sealed class TestPool(RpcServerPeerPool.Options settings) : RpcServerPeerPool(settings)
    {
        public override bool IsLongLiving(RpcServerPeer peer)
            => peer.Ref.HostInfo.StartsWith("long", StringComparison.Ordinal);
    }

    private sealed class TestTransport(RpcPeer peer, RpcInboundMessage? message = null) : RpcTransport(peer, null)
    {
        private readonly TaskCompletionSource<Unit> _whenCompletedSource = TaskCompletionSourceExt.New<Unit>();
        private readonly TaskCompletionSource<Unit> _whenReaderDisposedSource = TaskCompletionSourceExt.New<Unit>();

        public override Task WhenCompleted => _whenCompletedSource.Task;
        public Task WhenReaderDisposed => _whenReaderDisposedSource.Task;

        public override void Send(RpcOutboundMessage message, CancellationToken cancellationToken = default)
            => CompleteSend(message);

        public override bool TryComplete(Exception? error = null)
            => _whenCompletedSource.TrySetResult(default);

        public override IAsyncEnumerator<RpcInboundMessage> GetAsyncEnumerator(
            CancellationToken cancellationToken = default)
            => ReadAll(cancellationToken).GetAsyncEnumerator(cancellationToken);

        protected override Task DisposeAsyncCore()
        {
            TryComplete();
            return Task.CompletedTask;
        }

        private async IAsyncEnumerable<RpcInboundMessage> ReadAll(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            try {
                if (message is not null)
                    yield return message;

                await TaskExt.NeverEnding(cancellationToken);
            }
            finally {
                _whenReaderDisposedSource.TrySetResult(default);
            }
        }
    }
}
