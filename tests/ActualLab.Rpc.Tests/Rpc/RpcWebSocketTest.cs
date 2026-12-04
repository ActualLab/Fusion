using ActualLab.Fusion.Extensions;
using ActualLab.Rpc;

namespace ActualLab.Tests.Rpc;

public class RpcWebSocketTest : RpcTestBase
{
    public RpcWebSocketTest(ITestOutputHelper @out) : base(@out)
        => ExposeBackend = true;

    protected override void ConfigureServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureServices(services, isClient);
        AddTestServices(services, isClient);
    }

    public static void AddTestServices(IServiceCollection services, bool isClient)
    {
        var rpc = services.AddRpc();
        var commander = services.AddCommander();
        if (isClient) {
            rpc.AddClient<ITestRpcServiceClient>(nameof(ITestRpcService));
            commander.AddService<ITestRpcServiceClient>();
            rpc.AddClient<ITestRpcBackend>();
            commander.AddService<ITestRpcBackend>();
        }
        else {
            rpc.AddServer<ITestRpcService, TestRpcService>();
            commander.AddService<TestRpcService>();
            rpc.AddServer<ITestRpcBackend, TestRpcBackend>();
            commander.AddService<TestRpcBackend>();
        }
    }

    // Every input stream length from 0 to 99; the conformance suite's StreamInput scenario runs a few of them
    [Fact]
    [Slow]
    public async Task StreamInputTest()
    {
        // arrange
        await ResetClientServices();
        await using var _ = await WebHost.Serve();
        var services = ClientServices;
        var peer = services.RpcHub().GetClientPeer(ClientPeerRef);
        var client = services.RpcHub().GetClient<ITestRpcServiceClient>();

        using var cts = new CancellationTokenSource();

        // act + assert
        for (var length = 0; length < 100; length++) {
            var seq = Enumerable.Range(0, length);
            var count = await client.Count(RpcStream.New(seq), cts.Token);
            count.Should().Be(length);
        }
    }

    // A client calling a method the server doesn't have, e.g. after a version skew
    [Fact]
    public async Task EndpointNotFoundTest()
    {
        // arrange
        await ResetClientServices();
        await using var _ = await WebHost.Serve();
        var services = ClientServices;
        var peer = services.RpcHub().GetClientPeer(ClientPeerRef);
        var client = services.RpcHub().GetClient<ITestRpcServiceClient>();

        // act + assert
        try {
            await client.NoSuchMethod(1, 2, 3, 4);
            Assert.Fail("RpcException wasn't thrown.");
        }
        catch (RpcException e) {
            WriteLine(e.Message);
            e.Message.Should().StartWith("Endpoint not found:");
            e.Message.Should().ContainAny("NoSuchMethod", "Service.Method<");
        }

        await AssertNoCalls(peer, Out);
    }

    [Fact]
    public async Task StreamDebugTest()
    {
        // arrange
        RpcFrameDelayerFactory = default;
        await ResetClientServices();
        await using var _ = await WebHost.Serve();
        var services = ClientServices;
        var peer = services.RpcHub().GetClientPeer(ClientPeerRef);
        var client = services.RpcHub().GetClient<ITestRpcServiceClient>();

        // act
        var tasks = new Task<List<int>>[3];
        for (var i = 0; i < tasks.Length; i++) {
            var taskIndex = i;
            tasks[i] = Task.Run(async () => {
                var stream = await client.StreamInt32(100_000);
                var list = new List<int>();
                await foreach (var j in stream.ConfigureAwait(false)) {
                    if (j % 1000 == 0)
                        WriteLine($"{taskIndex}: {j}");
                    list.Add(j);
                }
                return list;
            }, CancellationToken.None);
        }
        await Task.WhenAll(tasks);

        // assert
        await AssertNoCalls(peer, Out);
    }

    [Fact]
    public async Task UnsupportedFormatTest()
    {
        // arrange
        // Client requests a format key unknown to the server. The server should close
        // with code 4001 and the client peer should terminate with RpcWireFormatException.
        await using var _ = await WebHost.Serve();

        // Create a fake format with a key the server doesn't know,
        // reusing json5's serializers so the client can construct its peer.
        var bogusFormat = new RpcWireFormat("bogus-format",
            () => RpcDefaultWireFormats.SystemJsonV5.ArgumentListSerializer,
            RpcDefaultWireFormats.SystemJsonV5.MessageSerializerFactory,
            DataFormat.Text);
        var formats = new[] { bogusFormat };

        var clientServices = new ServiceCollection();
        clientServices.AddSingleton<TestServiceProviderTag>();
        ConfigureServices(clientServices, isClient: true);
        var clientFormats = new RpcWireFormatConfiguration();
        clientFormats.Clear();
        clientFormats.Add(formats);
        clientFormats.DefaultFormat = bogusFormat;
        clientServices.AddSingleton(new RpcWireFormatResolver(clientFormats));
        await using var sp = clientServices.BuildServiceProvider();

        var peer = sp.RpcHub().GetClientPeer(ClientPeerRef);

        // act
        // Wait for the peer to reach a terminal state — WhenNext throws when final state has an error
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var connectionState = peer.ConnectionState;
        try {
            while (!connectionState.IsFinal)
                connectionState = await connectionState.WhenNext(cts.Token).ConfigureAwait(false);
        }
        catch (RpcWireFormatException) {
            // Expected — SetFinal(error) makes WhenNext throw
        }

        // assert
        peer.ConnectionState.IsFinal.Should().BeTrue();
        peer.ConnectionState.Value.Error.Should().BeOfType<RpcWireFormatException>();
    }

    [Fact]
    public async Task UnsupportedFormatTest_PeerStateMonitor()
    {
        // arrange
        // Same scenario, but verifies the error surfaces through RpcPeerStateMonitor.State.LastError.
        await using var _ = await WebHost.Serve();

        var bogusFormat = new RpcWireFormat("bogus-format",
            () => RpcDefaultWireFormats.SystemJsonV5.ArgumentListSerializer,
            RpcDefaultWireFormats.SystemJsonV5.MessageSerializerFactory,
            DataFormat.Text);
        var formats = new[] { bogusFormat };

        var clientServices = new ServiceCollection();
        clientServices.AddSingleton<TestServiceProviderTag>();
        ConfigureServices(clientServices, isClient: true);
        var clientFormats = new RpcWireFormatConfiguration();
        clientFormats.Clear();
        clientFormats.Add(formats);
        clientFormats.DefaultFormat = bogusFormat;
        clientServices.AddSingleton(new RpcWireFormatResolver(clientFormats));
        clientServices.AddFusion(); // Required for RpcPeerStateMonitor
        await using var c = clientServices.BuildServiceProvider();

        var peer = c.RpcHub().GetClientPeer(ClientPeerRef);
        var monitor = new RpcPeerStateMonitor(c.RpcHub(), peer.Ref);
        var state = monitor.State;

        // act + assert
        // The monitor should eventually report the terminal error
        await state.Computed
            .When(x => x.LastError is RpcWireFormatException)
            .WaitAsync(TimeSpan.FromSeconds(10));
        state.Value.IsConnected.Should().BeFalse();
    }
}
