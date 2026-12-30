using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcFrameDecoderLifetimeTest
{
    [Fact]
    public async Task ClosedTransportShouldKeepTheDecoderWhileItIsUsed()
    {
        // arrange
        await using var services = new ServiceCollection()
            .AddRpc().AddTestFormats().Services
            .BuildServiceProvider();
        var peer = new RpcClientPeer(services.RpcHub(), RpcRef.NewClient("test", "msgpack6c-lz4").Route);
        var transport = new TestTransport(peer);
        transport.HasDecoder.Should().BeTrue();
        transport.TryAcquire().Should().BeTrue(); // This is what ReadAll does

        // act
        await transport.DisposeAsync();
        await transport.WhenClosed.WaitAsync(TimeSpan.FromSeconds(5));

        // assert
        transport.TryAcquire().Should().BeTrue("the 1st reference is still held");
        transport.Release();
        transport.Release();
        transport.TryAcquire().Should().BeFalse("the decoder is disposed with its last reference");
    }

    // Nested types

    private sealed class TestTransport : RpcFrameBasedTransport
    {
        private static readonly MeterSet TestMeters = new();

        public bool HasDecoder => HasFrameDecoder;

        public TestTransport(RpcPeer peer)
            : base(peer, null, 1 << 20, 4096, 1 << 22, 1 << 20, null, new UnboundedChannelOptions(), TestMeters)
            => Start();

        public bool TryAcquire()
            => TryAcquireFrameDecoder();
        public void Release()
            => TryReleaseFrameDecoder();

        protected override Task WriteFrame(ReadOnlyMemory<byte> frame)
            => Task.CompletedTask;

        protected override async IAsyncEnumerable<RpcInboundMessage> ReadAll(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        private sealed class MeterSet() : FrameMeterSet("decoder-lifetime-test", "DecoderLifetimeTest");
    }
}
