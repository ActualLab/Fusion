using ActualLab.Rpc;
using ActualLab.Rpc.Clients;

namespace ActualLab.Tests.Rpc;

/// <summary>
/// A client that treats <see cref="RpcWireFormatException"/> as a transient error must keep its peer,
/// calls and streams while the server rejects its wire format, e.g. during a rolling update.
/// </summary>
public class RpcWireFormatRejectionTest(ITestOutputHelper @out) : RpcTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private volatile int _connectCount;
    private volatile int _rejectUntil;
    private volatile int _rejectionCount;

    protected override void ConfigureServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureServices(services, isClient);
        var rpc = services.AddRpc();
        var commander = services.AddCommander();
        if (!isClient) {
            rpc.AddServer<ITestRpcService, TestRpcService>();
            commander.AddService<TestRpcService>();
            return;
        }

        rpc.AddClient<ITestRpcService>();
        commander.AddService<ITestRpcService>();
        services.AddSingleton(c => new RpcClientPeerReconnectDelayer(c) {
            Delays = RetryDelaySeq.Fixed(0.05),
        });
        services.AddSingleton(_ => RpcPeerOptions.Default with {
            TerminalErrorDetector = (_, error) => {
                if (error is RpcWireFormatException)
                    Interlocked.Increment(ref _rejectionCount);
                return error is RpcReconnectFailedException;
            },
        });
        // The server rejects the format it doesn't know with close code 4001
        services.AddSingleton(_ => RpcWebSocketClientOptions.Default with {
            ConnectionUriResolver = peer => {
                var mustReject = Interlocked.Increment(ref _connectCount) <= _rejectUntil;
                var format = mustReject ? "unknown-format" : WireFormat;
                return new Uri($"ws://{WebHost.ServerUri.Authority}/rpc/ws?clientId={peer.ClientId}&f={format}");
            },
        });
    }

    [Fact]
    public async Task ShouldCompleteCallMadeWhileFormatIsRejected()
    {
        // arrange
        await using var _ = await WebHost.Serve();
        _rejectUntil = 3;
        var hub = ClientServices.RpcHub();
        var client = hub.GetClient<ITestRpcService>();

        // act
        var result = await client.Div(6, 2).WaitAsync(Timeout);

        // assert
        result.Should().Be(3);
        _connectCount.Should().Be(4);
        _rejectionCount.Should().BeGreaterThanOrEqualTo(3);
        hub.GetClientPeer(ClientPeerRef).ConnectionState.Value.IsConnected().Should().BeTrue();
    }

    [Fact]
    public async Task ShouldKeepSentCallAndStreamWhileFormatIsRejected()
    {
        // arrange
        await using var _ = await WebHost.Serve();
        var hub = ClientServices.RpcHub();
        var client = hub.GetClient<ITestRpcService>();
        await client.Div(6, 2).WaitAsync(Timeout);
        var peer = hub.GetClientPeer(ClientPeerRef);
        var callTask = client.Delay(TimeSpan.FromSeconds(1));
        var stream = await client.StreamInt32(100, -1, TimeSpan.FromMilliseconds(10)).WaitAsync(Timeout);
        var items = new List<int>();
        var whenStreaming = TaskCompletionSourceExt.New<Unit>();
        var streamTask = Task.Run(async () => {
            await foreach (var item in stream) {
                items.Add(item);
                whenStreaming.TrySetResult(default);
            }
        });
        await whenStreaming.Task.WaitAsync(Timeout);

        // act
        _rejectUntil = _connectCount + 3;
        await peer.Disconnect();
        await callTask.WaitAsync(Timeout);
        await streamTask.WaitAsync(Timeout);

        // assert
        items.Should().Equal(Enumerable.Range(0, 100));
        _connectCount.Should().Be(5);
        _rejectionCount.Should().BeGreaterThanOrEqualTo(3);
        hub.GetClientPeer(ClientPeerRef).Should().BeSameAs(peer);
    }
}
