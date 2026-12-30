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

    [Fact]
    public async Task ReceivedStreamShouldFailWhenItsAckAdvanceExceedsLimit()
    {
        // arrange
        await using var senderServices = NewServices(RpcLimits.Default with { MaxAckAdvance = 5000 });
        await using var services = NewServices();
        var peer = NewPeer(services);
        var data = Write(senderServices, new RpcStream<int>(AsyncEnumerable.Empty<int>()) { AckAdvance = 2049 });
        var stream = Read(services, peer, data);

        // act
        var enumerate = async () => await stream.ToListAsync();

        // assert
        await enumerate.Should().ThrowAsync<RpcResourceLimitExceededException>();
        peer.RemoteObjects.Get(stream.Id.LocalId).Should().BeNull();
    }

#if NET8_0_OR_GREATER
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NerdbankShouldReadAndWriteTheSameLayout(bool isRealTime, bool allowReconnect)
    {
        // arrange
        using var services = NewServices();
        var peer = NewPeer(services);
        var stream = new RpcStream<int>(AsyncEnumerable.Empty<int>()) {
            AckPeriod = 7,
            AckAdvance = 300,
            IsRealTime = isRealTime,
            AllowReconnect = allowReconnect,
        };

        // act
        var data = Write(services, stream);
        var nerdbankData = Write(services, stream, NerdbankMessagePackByteSerializer.Default);
        var read = Read(services, peer, data, NerdbankMessagePackByteSerializer.Default);

        // assert
        nerdbankData.Should().Equal(data);
        read.Id.Should().Be(stream.Id);
        read.AckPeriod.Should().Be(7);
        read.AckAdvance.Should().Be(300);
        read.IsRealTime.Should().Be(isRealTime);
        read.AllowReconnect.Should().Be(allowReconnect);
    }

    [Fact]
    public void NerdbankShouldReadStreamsWithoutFlags()
    {
        // arrange
        // Older Nerdbank converters wrote just the first 3 keys
        using var services = NewServices();
        var peer = NewPeer(services);
        var stream = new RpcStream<int>(AsyncEnumerable.Empty<int>()) { AckPeriod = 7, AckAdvance = 9 };
        var data = Write(services, stream);
        var allowReconnectKey = new List<byte>();
        AddKey(allowReconnectKey, "AllowReconnect");
        data[0] = 0x83;
        data = data[..data.AsSpan().IndexOf(allowReconnectKey.ToArray())];

        // act
        var read = Read(services, peer, data, NerdbankMessagePackByteSerializer.Default);

        // assert
        read.Id.Should().Be(stream.Id);
        read.AckPeriod.Should().Be(7);
        read.AckAdvance.Should().Be(9);
        read.IsRealTime.Should().BeFalse();
        read.AllowReconnect.Should().BeTrue();
    }
#endif

    // Private methods

    private static byte[] Write(ServiceProvider services, RpcStream<int> stream, IByteSerializer? serializer = null)
    {
        using var _ = new RpcOutboundContext(NewPeer(services)).Activate();
        using var buffer = (serializer ?? MessagePackByteSerializer.Default).Write(stream);
        return buffer.WrittenMemory.ToArray();
    }

    private static RpcStream<int> Read(
        ServiceProvider services, RpcPeer peer, ReadOnlyMemory<byte> data, IByteSerializer? serializer = null)
    {
        var previousContext = RpcInboundContext.Current;
        RpcInboundContext.Current = NewInboundContext(services, peer);
        try {
            return (serializer ?? MessagePackByteSerializer.Default).Read<RpcStream<int>>(ref data);
        }
        finally {
            RpcInboundContext.Current = previousContext;
        }
    }

    private static ServiceProvider NewServices(RpcLimits? limits = null)
    {
        var services = new ServiceCollection()
            .AddLogging(b => b.SetMinimumLevel(LogLevel.Warning))
            .AddRpc().Services;
        if (limits is not null)
            services.AddSingleton(limits);
        return services.BuildServiceProvider();
    }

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
