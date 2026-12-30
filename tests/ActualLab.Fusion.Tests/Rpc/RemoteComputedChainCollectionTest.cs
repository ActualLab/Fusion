using ActualLab.DependencyInjection;
using ActualLab.Fusion.Client;
using ActualLab.Rpc;
using ActualLab.Rpc.Testing;
using ActualLab.Testing.Collections;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests.Rpc;

/// <summary>
/// Verifies that a client state keeps the whole client -> frontend -> backend chain of computeds alive,
/// and that every host releases its part of the chain once the client is gone.
/// </summary>
[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
[Regression]
public sealed class RemoteComputedChainCollectionTest(ITestOutputHelper @out) : TestBase(@out)
{
    private const string Key = "a";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task ClientStateShouldKeepTheWholeChain()
    {
        // arrange
        await using var chain = new Chain(Out);
        var holder = new List<ComputedState<string>>();
        await chain.AddState(holder);
        var refs = chain.GetRefs();

        // act + assert: the state is the only thing that references the chain
        await CollectRepeatedly();
        refs.AssertAlive();
        chain.AssertCallCounts(1);
        chain.AssertComputeCounts(1);

        // act + assert: the change reaches the client, and the new chain is kept as well
        chain.Backend.Set(Key, "new");
        await TestExt.When(() => holder[0].Value.Should().Be("View of new"), Timeout);
        await TestExt.When(() => {
            Collect();
            refs.AssertCollected();
        }, Timeout);
        refs = chain.GetRefs();
        await CollectRepeatedly();
        refs.AssertAlive();
        chain.AssertCallCounts(1);
        chain.AssertComputeCounts(2);

        // act + assert: the client is still connected, but nothing references its state
        holder.Clear();
        await TestExt.When(() => {
            Collect();
            refs.AssertCollected();
            chain.AssertCallCounts(0);
        }, Timeout);
        chain.AssertComputeCounts(2);
    }

    [Fact]
    public async Task DisconnectedClientShouldReleaseFrontendAndBackendComputeds()
    {
        // arrange
        await using var chain = new Chain(Out);
        var holder = new List<ComputedState<string>>();
        await chain.AddState(holder);
        var refs = chain.GetRefs();
        var frontendPeer = chain.GetFrontendServerPeer();

        // act + assert: the client may reconnect yet, so the frontend keeps its calls
        var whenDisconnected = frontendPeer.ConnectionState.Value.WhenDisconnected;
        chain.Network.Cut(Chain.ClientHost, Chain.FrontendHost);
        await whenDisconnected.WaitAsync(Timeout);
        await CollectRepeatedly();
        refs.AssertAlive();
        chain.AssertCallCounts(1);

        // act + assert: it reconnects in time, so nothing is recomputed
        chain.Network.Heal(Chain.ClientHost, Chain.FrontendHost);
        await TestExt.When(() => frontendPeer.ConnectionState.Value.IsConnected().Should().BeTrue(), Timeout);
        await CollectRepeatedly();
        refs.AssertAlive();
        chain.AssertCallCounts(1);
        chain.AssertComputeCounts(1);

        // act + assert: the frontend gives up on the client, so its computeds go first
        chain.ServerPeerShutdownTimeout = TimeSpan.FromMilliseconds(100);
        chain.Network.Cut(Chain.ClientHost, Chain.FrontendHost);
        await TestExt.When(() => frontendPeer.ConnectionState.IsFinal.Should().BeTrue(), Timeout);
        await TestExt.When(() => {
            Collect();
            refs.FrontendView.IsAlive.Should().BeFalse("nothing uses FrontendView");
            refs.FrontendItem.IsAlive.Should().BeFalse("nothing uses FrontendItem");
        }, Timeout);
        await TestExt.When(() => {
            Collect();
            refs.BackendItem.IsAlive.Should().BeFalse("nothing uses BackendItem");
            chain.GetBackendCallCount().Should().Be(0);
        }, Timeout);
        chain.AssertComputeCounts(1);

        // The client still holds its part, so the disconnect is the only reason for the release
        refs.ClientView.IsAlive.Should().BeTrue("ClientView is still in use");
        holder[0].Value.Should().Be("View of v-a");

        // act + assert: the chain is re-created on reconnect, so the client gets the change it missed
        chain.Backend.Set(Key, "new");
        chain.Network.Heal(Chain.ClientHost, Chain.FrontendHost);
        await TestExt.When(() => holder[0].Value.Should().Be("View of new"), Timeout);
        refs = chain.GetRefs();
        await CollectRepeatedly();
        refs.AssertAlive();
        chain.AssertCallCounts(1);
    }

    // Private methods

    private static async Task CollectRepeatedly()
    {
        for (var i = 0; i < 5; i++) {
            Collect();
            await Task.Delay(20);
        }
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // Nested types

    public interface IItemsBackend : IComputeService
    {
        [ComputeMethod, RemoteComputeMethod(CacheMode = RemoteComputedCacheMode.NoCache, MinCacheDuration = 0)]
        public Task<string> Get(string key, CancellationToken cancellationToken = default);
    }

    public interface IItemViews : IComputeService
    {
        [ComputeMethod, RemoteComputeMethod(CacheMode = RemoteComputedCacheMode.NoCache, MinCacheDuration = 0)]
        public Task<string> GetView(string key, CancellationToken cancellationToken = default);
    }

    public class ItemsBackend : IItemsBackend
    {
        private readonly ConcurrentDictionary<string, string> _values = new();
        private int _computeCount;

        public int ComputeCount => Volatile.Read(ref _computeCount);

        public virtual Task<string> Get(string key, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _computeCount);
            return Task.FromResult(_values.GetValueOrDefault(key) ?? "v-" + key);
        }

        public void Set(string key, string value)
        {
            _values[key] = value;
            using (Invalidation.Begin())
                _ = Get(key);
        }
    }

    public class ItemViews(IItemsBackend itemsBackend) : IItemViews
    {
        private int _computeCount;

        public int ComputeCount => Volatile.Read(ref _computeCount);

        public virtual async Task<string> GetView(string key, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _computeCount);
            var item = await itemsBackend.Get(key, cancellationToken).ConfigureAwait(false);
            return "View of " + item;
        }
    }

    private sealed record ChainRefs(
        WeakReference ClientView,
        WeakReference FrontendView,
        WeakReference FrontendItem,
        WeakReference BackendItem)
    {
        public void AssertAlive()
        {
            BackendItem.IsAlive.Should().BeTrue("BackendItem is still in use");
            FrontendItem.IsAlive.Should().BeTrue("FrontendItem is still in use");
            FrontendView.IsAlive.Should().BeTrue("FrontendView is still in use");
            ClientView.IsAlive.Should().BeTrue("ClientView is still in use");
        }

        public void AssertCollected()
        {
            ClientView.IsAlive.Should().BeFalse("nothing uses ClientView");
            FrontendView.IsAlive.Should().BeFalse("nothing uses FrontendView");
            FrontendItem.IsAlive.Should().BeFalse("nothing uses FrontendItem");
            BackendItem.IsAlive.Should().BeFalse("nothing uses BackendItem");
        }
    }

    /// <summary>
    /// Three hosts with their own containers: the client calls the frontend, and the frontend calls the backend.
    /// </summary>
    private sealed class Chain : IAsyncDisposable
    {
        public const string BackendHost = "backend";
        public const string FrontendHost = "frontend";
        public const string ClientHost = "client";

        private readonly ServiceProvider _backendServices;
        private readonly ServiceProvider _frontendServices;
        private readonly ServiceProvider _clientServices;

        public RpcTestNetwork Network { get; } = new();
        // How long a host waits for a disconnected client before it drops the client's calls
        public TimeSpan ServerPeerShutdownTimeout { get; set; } = TimeSpan.FromMinutes(10);
        public ItemsBackend Backend { get; }
        public ItemViews Frontend { get; }

        public Chain(ITestOutputHelper @out)
        {
            _backendServices = NewHost(@out, BackendHost, BackendHost,
                fusion => fusion.AddServer<IItemsBackend, ItemsBackend>());
            _frontendServices = NewHost(@out, FrontendHost, BackendHost,
                fusion => fusion.AddServer<IItemViews, ItemViews>().AddClient<IItemsBackend>());
            _clientServices = NewHost(@out, ClientHost, FrontendHost,
                fusion => fusion.AddClient<IItemViews>());
            Backend = (ItemsBackend)_backendServices.GetRequiredService<IItemsBackend>();
            Frontend = (ItemViews)_frontendServices.GetRequiredService<IItemViews>();
        }

        public async ValueTask DisposeAsync()
        {
            await _clientServices.DisposeAsync();
            await _frontendServices.DisposeAsync();
            await _backendServices.DisposeAsync();
        }

        // Nothing but the holder references the state
        [MethodImpl(MethodImplOptions.NoInlining)]
        public async Task AddState(List<ComputedState<string>> holder)
        {
            var itemViews = _clientServices.GetRequiredService<IItemViews>();
            var state = _clientServices.StateFactory().NewComputed<string>(
                FixedDelayer.NextTick,
                async cancellationToken => await itemViews.GetView(Key, cancellationToken));
            await state.Update().AsTask().WaitAsync(Timeout);
            state.Value.Should().Be("View of v-a");
            holder.Add(state);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public ChainRefs GetRefs()
        {
            var clientViews = _clientServices.GetRequiredService<IItemViews>();
            var frontendItems = _frontendServices.GetRequiredService<IItemsBackend>();
            var clientView = Computed.GetExisting(() => clientViews.GetView(Key));
            var frontendView = Computed.GetExisting(() => Frontend.GetView(Key));
            var frontendItem = Computed.GetExisting(() => frontendItems.Get(Key));
            var backendItem = Computed.GetExisting(() => Backend.Get(Key));
            clientView.Should().BeAssignableTo<IRemoteComputed>();
            frontendView.Should().NotBeNull().And.NotBeAssignableTo<IRemoteComputed>();
            frontendItem.Should().BeAssignableTo<IRemoteComputed>();
            backendItem.Should().NotBeNull().And.NotBeAssignableTo<IRemoteComputed>();
            return new ChainRefs(
                new WeakReference(clientView),
                new WeakReference(frontendView),
                new WeakReference(frontendItem),
                new WeakReference(backendItem));
        }

        public RpcServerPeer GetFrontendServerPeer()
            => GetServerPeer(_clientServices, FrontendHost, _frontendServices);

        public int GetFrontendCallCount()
            => GetFrontendServerPeer().InboundCalls.Count;

        public int GetBackendCallCount()
            => GetServerPeer(_frontendServices, BackendHost, _backendServices).InboundCalls.Count;

        public void AssertCallCounts(int expected)
        {
            GetFrontendCallCount().Should().Be(expected, "frontend");
            GetBackendCallCount().Should().Be(expected, "backend");
        }

        public void AssertComputeCounts(int expected)
        {
            Frontend.ComputeCount.Should().Be(expected);
            Backend.ComputeCount.Should().Be(expected);
        }

        // Private methods

        private ServiceProvider NewHost(
            ITestOutputHelper @out, string host, string targetHost, Action<FusionBuilder> configure)
        {
            var targetRef = RpcRef.NewClient(targetHost);
            var services = new ServiceCollection();
            services.AddSingleton<TestServiceProviderTag>();
            services.AddTestLogging(@out, TestLogOptions.Default);
            var fusion = services.AddFusion();
            fusion.Rpc.AddTestNetworkClient(Network, _ => RpcTestNetworkClientOptions.Default with { HostName = host });
            services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
                RouterFactory = _ => _ => targetRef,
            });
            services.AddSingleton(_ => RpcPeerOptions.Default with {
                UseRandomHandshakeIndex = true,
                ServerPeerShutdownTimeoutProvider = _ => ServerPeerShutdownTimeout,
            });
            configure.Invoke(fusion);
            var c = services.BuildServiceProvider();
            Network.AddHost(host, c.RpcHub());
            return c;
        }

        private static RpcServerPeer GetServerPeer(
            IServiceProvider callerServices, string targetHost, IServiceProvider targetServices)
        {
            var clientPeer = callerServices.RpcHub().GetClientPeer(RpcRef.NewClient(targetHost));
            var serverPeerRef = RpcRef.NewServer(clientPeer.ClientId, clientPeer.WireFormat.Key);
            return targetServices.RpcHub().GetServerPeer(serverPeerRef);
        }
    }
}
