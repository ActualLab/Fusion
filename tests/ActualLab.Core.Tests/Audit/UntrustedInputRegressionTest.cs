using ActualLab.Collections.Internal;
using ActualLab.Compression;
using ActualLab.IO.Internal;
using ActualLab.Text.Internal;
using MemoryPack;
using MessagePack;

namespace ActualLab.Tests.Audit;

[Regression]
public partial class UntrustedInputRegressionTest
{
    [Fact]
    public void MemoryPackFormattersShouldRejectNegativeMemberLength()
    {
        // arrange
        byte[] data = [2, 0, 0xFF]; // 2 members: the 1st one is empty, the 2nd one has length = -1

        // act
        var readBytesObject = () => {
            var state = MemoryPackReaderOptionalStatePool.Rent(MemoryPackSerializerOptions.Default);
            var reader = new MemoryPackReader(data, state);
            ActualLab.Serialization.Internal.MemoryPackFormatterExt.TryReadBytesObject(ref reader, out _);
        };
        var readSymbolString = () => {
            var state = MemoryPackReaderOptionalStatePool.Rent(MemoryPackSerializerOptions.Default);
            var reader = new MemoryPackReader(data, state);
            string? value = null;
            StringAsSymbolMemoryPackFormatter.Default.Deserialize(ref reader, ref value);
        };

        // assert
        readBytesObject.Should().Throw<SerializationException>();
        readSymbolString.Should().Throw<SerializationException>();
    }

    [Fact]
    public void DeeplyNestedEnvelopesShouldNotOverflowTheStack()
    {
        // act
        var node = ReadEnvelopes(NewNestedEnvelopes(3));
        var error = Assert.ThrowsAny<Exception>(
            () => ReadEnvelopes(NewNestedEnvelopes(20_000)));

        // assert
        node.Next.Value.Next.Value.Next.Value.Should().NotBeNull();
        while (error.InnerException is { } innerError)
            error = innerError;
        error.Should().BeOfType<InsufficientExecutionStackException>();
    }

    [Fact]
    public void LZ4DecoderShouldRejectZeroMatchOffset()
    {
        // arrange
        using var decoder = new LZ4ByteDecoder();
        using var target = new ArrayPoolBuffer<byte>(256, mustClear: false);
        // 1 literal, then a 4-byte match with offset = 0, then 5 literals
        byte[] block = [0x10, 1, 0, 0, 0x50, 2, 3, 4, 5, 6];
        byte[] data = [(byte)block.Length, 0, ..block];

        // act
        var decode = () => decoder.Decode(data, target, 1024);

        // assert
        decode.Should().Throw<Exception>();
    }

    [Fact]
    public void SpanWriterAndMemoryReaderShouldCheckLengthBeforeAccess()
    {
        // arrange
        var buffer = new byte[16];

        // act + assert
        Assert.ThrowsAny<Exception>(() => new SpanWriter(buffer.AsSpan(0, 3)).WriteNativeUInt32(uint.MaxValue));
        Assert.ThrowsAny<Exception>(() => new SpanWriter(buffer.AsSpan(0, 7)).WriteNativeUInt64(ulong.MaxValue));
        Assert.ThrowsAny<Exception>(() => new SpanWriter(buffer.AsSpan(0, 1)).WriteNativeL2Span([1, 1]));
        Assert.ThrowsAny<Exception>(() => new SpanWriter(buffer.AsSpan(0, 3)).WriteNativeL4Span([1, 1]));
        buffer.Should().OnlyContain(x => x == 0);
        Assert.ThrowsAny<Exception>(() => new MemoryReader(buffer.AsMemory(0, 3)).ReadNativeUInt32());
        Assert.ThrowsAny<Exception>(() => new MemoryReader(buffer.AsMemory(0, 7)).ReadNativeUInt64());
    }

    [Fact]
    public void ExactTypeDecoratorShouldRespectTypeFilter()
    {
        // arrange
        var serializer = new TypeDecoratingTextSerializer(TextSerializer.Default, t => t != typeof(string));
        var data = TypeDecoratingTextSerializer.Default.Write("x", typeof(string));

        // act
        var read = () => serializer.Read(data, typeof(string));

        // assert
        data.Should().StartWith("/* @type . */");
        read.Should().Throw<SerializationException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void PropertyBagShouldRejectItemsWithoutKey(string? key)
    {
        // arrange
        var items = PropertyBag.Empty.Set("a", 1).Items.ToList();
        items.Add(items[0] with { Key = key! });

        // act
        var create = () => new PropertyBag(items.ToArray());

        // assert
        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    // Private methods

    private static EnvelopeNode ReadEnvelopes(byte[] data)
        => (EnvelopeNode)((IByteSerializer)MessagePackByteSerializer.Default).Read(data, typeof(EnvelopeNode), out _)!;

    private static byte[] NewNestedEnvelopes(int depth)
    {
        const int headerSize = 7; // [ [ bin32(length)
        var data = new byte[(depth * headerSize) + 2];
        var span = data.AsSpan();
        for (var i = 0; i < depth; i++) {
            span[0] = 0x91;
            span[1] = 0x91;
            span[2] = 0xC6;
            span = span[headerSize..];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(
                data.AsSpan((i * headerSize) + 3), span.Length);
        }
        span[0] = 0x91; // The last node: [ nil ]
        span[1] = 0xC0;
        return data;
    }

    // Nested types

    [DataContract, MessagePackObject]
    public sealed partial class EnvelopeNode
    {
        [DataMember(Order = 0), Key(0)]
        public UniSerialized<EnvelopeNode> Next { get; init; }
    }
}
