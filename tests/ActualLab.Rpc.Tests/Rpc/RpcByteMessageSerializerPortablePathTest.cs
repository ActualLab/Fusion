using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization;

namespace ActualLab.Tests.Rpc;

// On little-endian hardware ReadFunc / WriteFunc pick the NativeLittleEndian methods,
// so the portable Read / Write (big-endian hosts' path) run only when called directly
public class RpcByteMessageSerializerPortablePathTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData("msgpack5")]
    [InlineData("msgpack5c")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    public void PortablePathShouldMatchNativeLittleEndianPath(string formatKey)
    {
        // arrange
        var (peer, services) = NewPeer(formatKey);
        using var _ = services;
        var serializer = peer.MessageSerializer;
        serializer.SupportsNativeLittleEndian.Should().BeTrue("tests run on little-endian hardware");
        var method = services.RpcHub().ServiceRegistry[typeof(IRpcSystemCalls)]["AckEnd:1"];
        RpcHeader[] headers = [new("h1", "v1"), new("h2", "значение")];
        var context = new RpcOutboundContext(peer) {
            Arguments = ArgumentList.New(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff")),
            MethodDef = method,
        };
        var messages = new[] {
            new RpcOutboundMessage(context, method, 3, false, headers),
            new RpcOutboundMessage(context, method, 300, false, headers, new byte[] { 1, 2, 3 }),
            new RpcOutboundMessage(context, method, 5, false, null, new byte[] { 4 }),
        };

        foreach (var message in messages) {
            using var portableBuffer = new ArrayPoolBuffer<byte>(256, mustClear: false);
            using var nativeBuffer = new ArrayPoolBuffer<byte>(256, mustClear: false);

            // act
            serializer.Write(portableBuffer, message);
            serializer.WriteNativeLittleEndian(nativeBuffer, message);
            var portable = serializer.Read(portableBuffer.WrittenMemory, out var portableReadLength);
            var native = serializer.ReadNativeLittleEndian(portableBuffer.WrittenMemory, out var nativeReadLength);

            // assert
            portableBuffer.WrittenSpan.ToArray().Should().Equal(nativeBuffer.WrittenSpan.ToArray(),
                $"{formatKey}: both paths must produce the same wire bytes");
            portableReadLength.Should().Be(portableBuffer.WrittenCount);
            nativeReadLength.Should().Be(portableBuffer.WrittenCount);
            foreach (var read in new[] { portable, native }) {
                read.CallTypeId.Should().Be(message.CallTypeId);
                read.RelatedId.Should().Be(message.RelatedId);
                read.MethodRef.HashCode.Should().Be(method.Ref.HashCode);
                read.Headers.OrEmpty().Select(h => (h.Name, h.Value))
                    .Should().Equal(message.Headers.OrEmpty().Select(h => (h.Name, h.Value)));
                if (message.HasArgumentData)
                    read.ArgumentData.ToArray().Should().Equal(message.ArgumentData.ToArray());
                else
                    read.ArgumentData.IsEmpty.Should().BeFalse("the arguments are serialized in place");
            }
        }
    }

    // Private methods

    private static (RpcClientPeer Peer, ServiceProvider Services) NewPeer(string formatKey)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddRpc().AddTestFormats();
        var serviceProvider = services.BuildServiceProvider();
        var rpcRef = RpcRef.NewClient("portable-path-test", formatKey);
        return (new RpcClientPeer(serviceProvider.RpcHub(), rpcRef.Route), serviceProvider);
    }
}
