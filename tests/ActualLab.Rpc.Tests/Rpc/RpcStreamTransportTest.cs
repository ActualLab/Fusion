using System.IO.Pipelines;
using ActualLab.Compression;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization;

namespace ActualLab.Tests.Rpc;

public class RpcStreamTransportTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddCommander().AddService<TestRpcService>();
        services.AddRpc().AddServerAndClient<ITestRpcService, TestRpcService>();
        services.AddSingleton(c => new StreamRpcClient(c));
        services.AddAlias<RpcClient, StreamRpcClient>();
    }

    protected override void StartServices(IServiceProvider services)
    { }

    [Fact]
    public async Task CallsShouldRoundTripOverStreams()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestRpcService>();
        var timeout = TimeSpan.FromSeconds(10);
        // ~100 KB in each direction, which is far more than one read buffer (16 KB)
        var payload = string.Concat(Enumerable.Range(0, 20_000).Select(i => $"{i:x4}|"));

        // act
        var sum = await client.Div(6, 2).WaitAsync(timeout);
        await client.MaybeSet("payload", payload).AsTask().WaitAsync(timeout);
        var echo = await WhenPayloadStored(client).WaitAsync(timeout);
        var divideByZero = () => client.Div(1, 0).WaitAsync(timeout);

        // assert
        sum.Should().Be(3);
        echo.Should().Be(payload);
        await divideByZero.Should().ThrowAsync<DivideByZeroException>();
        services.GetRequiredService<StreamRpcClient>().ConnectCount.Should().BeGreaterThan(0);
        return;

        // MaybeSet is a no-wait call, so the value may land after the next call is sent
        static async Task<string> WhenPayloadStored(ITestRpcService client) {
            while (true) {
                if (await client.Get("payload").ConfigureAwait(false) is { } value)
                    return value;
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EndOfStreamShouldCloseTransportAndDisposeOwnerOnlyWhenOwned(bool ownsOwner)
    {
        // arrange
        await using var services = new ServiceCollection().AddRpc().Services.BuildServiceProvider();
        var peer = new RpcClientPeer(services.RpcHub(), RpcRef.NewClient("stream-test").Route);
        var owner = new DisposeTracker();
        var transport = new RpcStreamTransport(
            RpcStreamTransport.Options.Default, peer, new MemoryStream(), new MemoryStream()) {
            Owner = owner,
            OwnsOwner = ownsOwner,
        };
        await using var reader = transport.GetAsyncEnumerator();

        // act
        var hasMessage = await reader.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        var whenDisposed = transport.WhenDisposed;
        if (whenDisposed is not null)
            await whenDisposed.WaitAsync(TimeSpan.FromSeconds(5));

        // assert
        hasMessage.Should().BeFalse();
        whenDisposed.Should().NotBeNull(because: "the read loop disposes the transport once the stream ends");
        transport.WhenClosed.IsCompleted.Should().BeTrue();
        owner.IsDisposed.Should().Be(ownsOwner);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(RpcFrameBasedTransport.DefaultMaxPreHandshakeFrameSize + 1)]
    public async Task ReaderShouldRejectInvalidFrameLength(int frameLength)
    {
        // arrange
        await using var services = new ServiceCollection().AddRpc().Services.BuildServiceProvider();
        var peer = new RpcClientPeer(services.RpcHub(), RpcRef.NewClient("stream-test").Route);
        var readerStream = new MemoryStream(BitConverter.GetBytes(frameLength));
        var transport = new RpcStreamTransport(
            RpcStreamTransport.Options.Default, peer, readerStream, new MemoryStream());
        await using var _ = transport;
        await using var reader = transport.GetAsyncEnumerator();

        // act
        var moveNext = () => reader.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        // assert
        await moveNext.Should().ThrowAsync<SerializationException>();
    }

    [Fact]
    public async Task ReaderShouldLimitDecompressedSizeBeforeHandshake()
    {
        // arrange
        await using var services = new ServiceCollection()
            .AddRpc().AddTestFormats().Services
            .BuildServiceProvider();
        // The client decodes what the server compresses, and vice versa
        var peer = new RpcClientPeer(services.RpcHub(), RpcRef.NewClient("stream-test", "msgpack6c-lz4").Route);
        using var encoder = new LZ4ByteEncoder();
        using var body = new ArrayPoolBuffer<byte>(4096, mustClear: false);
        encoder.Encode(new byte[RpcFrameBasedTransport.DefaultMaxPreHandshakeFrameSize * 4], body);
        body.WrittenCount.Should().BeLessThan(RpcFrameBasedTransport.DefaultMaxPreHandshakeFrameSize);
        var header = RpcFrameCodec.CompressedFrameFlag | RpcFrameCodec.ContextResetFrameFlag | body.WrittenCount;
        var readerStream = new MemoryStream([..BitConverter.GetBytes(header), ..body.WrittenSpan.ToArray()]);
        var transport = new RpcStreamTransport(
            RpcStreamTransport.Options.Default, peer, readerStream, new MemoryStream());
        await using var _ = transport;
        await using var reader = transport.GetAsyncEnumerator();

        // act
        var moveNext = () => reader.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        // assert
        (await moveNext.Should().ThrowAsync<Exception>()).Which.Message.Should().Contain("Decompressed frame");
    }

    // Nested types

    private sealed class StreamRpcClient(IServiceProvider services) : RpcClient(services)
    {
        private int _connectCount;

        public int ConnectCount => Volatile.Read(ref _connectCount);

        public override async Task<RpcConnection> ConnectRemote(
            RpcClientPeer clientPeer,
            RpcPeerConnectionState connectionState,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _connectCount);
            var serverPeerRef = RpcRef.NewServer(
                clientPeer.Ref.HostInfo, clientPeer.WireFormat.Key, clientPeer.Ref.IsBackend);
            var serverPeer = Hub.GetServerPeer(serverPeerRef);
            var pipes = new PipePair();
            var options = RpcStreamTransport.Options.Default;

            var serverTransport = new RpcStreamTransport(
                options, serverPeer, pipes.ClientToServer.Reader.AsStream(), pipes.ServerToClient.Writer.AsStream()) {
                Owner = pipes,
            };
            await serverPeer.SetNextConnection(new RpcConnection(serverTransport), cancellationToken)
                .ConfigureAwait(false);

            var clientTransport = new RpcStreamTransport(
                options, clientPeer, pipes.ServerToClient.Reader.AsStream(), pipes.ClientToServer.Writer.AsStream()) {
                Owner = pipes,
            };
            return new RpcConnection(clientTransport);
        }
    }

    // Closing either transport ends the other one's read loop
    private sealed class PipePair : IDisposable
    {
        public Pipe ClientToServer { get; } = new();
        public Pipe ServerToClient { get; } = new();

        public void Dispose()
        {
            ClientToServer.Writer.Complete();
            ServerToClient.Writer.Complete();
        }
    }

    private sealed class DisposeTracker : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose()
            => IsDisposed = true;
    }
}
