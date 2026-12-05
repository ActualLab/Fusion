using System.Text;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using MessagePack;

namespace ActualLab.Tests.Rpc;

public class RpcStreamMessagePackFormatterTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void StreamShouldKeepItsWireFormat()
    {
        // arrange
        using var services = NewServices();
        var peer = NewPeer(services);
        var stream = new RpcStream<int>(AsyncEnumerable.Empty<int>()) {
            AckPeriod = 7,
            AckAdvance = 300,
            AllowReconnect = false,
            IsRealTime = true,
        };
        var previousContext = RpcInboundContext.Current;
        RpcInboundContext.Current = NewInboundContext(services, peer);
        try {
            using var _ = new RpcOutboundContext(peer).Activate();
            var serializers = new[] { MessagePackByteSerializer.Default, MessagePackByteSerializer.DefaultKeyed };
            foreach (var serializer in serializers) {
                // act
                using var buffer = serializer.Write(stream);
                var data = buffer.WrittenMemory;
                var read = serializer.Read<RpcStream<int>>(ref data);

                // assert
                // The layout MessagePack's source generator wrote when RpcStream<T> was a [MessagePackObject(true)]
                var expected = new List<byte> { 0x85 };
                AddKey(expected, "AckPeriod");
                expected.Add(0x07);
                AddKey(expected, "AckAdvance");
                expected.AddRange([0xcd, 0x01, 0x2c]);
                AddKey(expected, "SerializedId");
                using (var idBuffer = serializer.Write(stream.Id, typeof(RpcObjectId)))
                    expected.AddRange(idBuffer.WrittenMemory.ToArray());
                AddKey(expected, "AllowReconnect");
                expected.Add(0xc2);
                AddKey(expected, "IsRealTime");
                expected.Add(0xc3);
                buffer.WrittenMemory.ToArray().Should().Equal(expected);
                read.Id.Should().Be(stream.Id);
                read.AckPeriod.Should().Be(7);
                read.AckAdvance.Should().Be(300);
                read.AllowReconnect.Should().BeFalse();
                read.IsRealTime.Should().BeTrue();
            }
        }
        finally {
            RpcInboundContext.Current = previousContext;
        }
    }

    [Fact]
    public void DuplicateOrNonStringKeysShouldBeRejected()
    {
        // arrange
        var serializer = MessagePackByteSerializer.Default;
        var duplicateKey = new List<byte> { 0x82 };
        AddKey(duplicateKey, "AckPeriod");
        duplicateKey.Add(0x07);
        AddKey(duplicateKey, "AckPeriod");
        duplicateKey.Add(0x08);
        byte[] nonStringKey = [0x81, 0x01, 0x07];

        // act
        var readDuplicateKey = () => Read(duplicateKey.ToArray());
        var readNonStringKey = () => Read(nonStringKey);

        // assert
        readDuplicateKey.Should().Throw<MessagePackSerializationException>().WithMessage("Duplicate key*");
        readNonStringKey.Should().Throw<Exception>();
        return;

        RpcStream<int> Read(byte[] bytes) {
            var data = new ReadOnlyMemory<byte>(bytes);
            return serializer.Read<RpcStream<int>>(ref data);
        }
    }

    // Private methods

    private static ServiceProvider NewServices()
        => new ServiceCollection()
            .AddLogging(b => b.SetMinimumLevel(LogLevel.Warning))
            .AddRpc().Services
            .BuildServiceProvider();

    private static RpcClientPeer NewPeer(ServiceProvider services)
        => new(services.RpcHub(), RpcRef.NewClient("stream-formatter-test").Route);

    // Reading a stream binds it to the inbound context's peer
    private static RpcInboundContext NewInboundContext(ServiceProvider services, RpcPeer peer)
    {
        var method = services.RpcHub().ServiceRegistry[typeof(IRpcSystemCalls)]["AckEnd:1"];
        var message = new RpcInboundMessage(RpcCallTypeIds.Regular, 1, method.Ref, default, null);
        return new RpcInboundContext(peer, message, default);
    }

    private static void AddKey(List<byte> bytes, string key)
    {
        bytes.Add((byte)(0xa0 | key.Length));
        bytes.AddRange(Encoding.UTF8.GetBytes(key));
    }
}
