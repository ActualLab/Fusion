#if !NETFRAMEWORK
using System.IO.Compression;
using ActualLab.Compression;
using ActualLab.Rpc;
using ActualLab.Rpc.Compression;

namespace ActualLab.Tests.Compression;

public class DeflateByteEncoderTest(ITestOutputHelper @out) : ByteEncoderTestBase(@out)
{
    protected override ByteEncoder NewEncoder()
        => new DeflateByteEncoder();
    protected override ByteDecoder NewDecoder()
        => new DeflateByteDecoder();

    [Theory]
    [InlineData(CompressionLevel.Optimal)]
    [InlineData(CompressionLevel.SmallestSize)]
    [InlineData(CompressionLevel.NoCompression)]
    public void AnyLevelShouldBeDecodable(CompressionLevel level)
    {
        // arrange
        var codec = DeflateByteCodec.Default with { Level = level };
        using var pair = new CodecPair(codec.NewEncoder(), DeflateByteCodec.Default.NewDecoder());

        // act + assert
        for (var i = 0; i < 50; i++) {
            var source = LZ4DictionaryTest.NewMessages(i, 1 + i * 211 % 10_000);
            pair.RoundTrip(source).Should().Equal(source);
        }
    }

    // Bytes >= 144 are the worst case for the fastest level: it encodes each of them with 9 bits
    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(65_535)]
    [InlineData(65_536)]
    [InlineData(1_000_000)]
    public void IncompressibleFrameShouldBeStored(int length)
    {
        // arrange
        using var pair = NewPair();
        var source = new byte[length];
        new Random(length).NextBytes(source);
        for (var i = 0; i < length; i++)
            source[i] |= 0x90;
        var text = LZ4DictionaryTest.NewMessages(1, 2000);

        // act + assert
        pair.RoundTrip(text).Should().Equal(text);
        pair.RoundTrip(source).Should().Equal(source);
        pair.LastCompressedSize.Should().BeLessThanOrEqualTo(pair.Encoder.GetMaxEncodedLength(length));
        pair.LastCompressedSize.Should().BeLessThanOrEqualTo(length + 6 + 5 * (1 + length / 65_535));
        // Both the stored data and the data before it must stay referable
        var tail = source[^Math.Min(length, 1000)..];
        pair.RoundTrip(tail).Should().Equal(tail);
        pair.RoundTrip(text).Should().Equal(text);
    }

    [Fact]
    public void FrameWithExtraDataShouldBeRejected()
    {
        // arrange
        using var pair = NewPair();
        var compressed = pair.Encode(LZ4DictionaryTest.NewMessages(1, 100));
        compressed[0].Should().Be(100, "a frame starts with the length of its data");
        compressed[0]--;

        // act + assert
        Assert.Throws<FormatException>(() => pair.Decode(compressed, MaxLength));
    }

    [Fact]
    public void DictionaryShouldNotBeSupported()
    {
        var codec = DeflateByteCodec.Default with { DictionaryData = new byte[100] };
        Assert.Throws<NotSupportedException>(() => codec.NewEncoder());
        Assert.Throws<NotSupportedException>(() => new RpcCompressionFormat(codec));
    }

    [Fact]
    public void DeflateVariantsShouldTakeCodec()
    {
        // arrange
        var formats = new RpcWireFormatConfiguration();

        // act
        formats.AddCompressedVariants("d", DeflateByteCodec.Default);
        formats.AddCompressedVariants("df",
            DeflateByteCodec.Default with { Level = CompressionLevel.Optimal }, RpcCompressionMode.Full);

        // assert
        formats["msgpack6c-d"].CompressionFormat.Should().BeSameAs(RpcCompressionFormat.Deflate);
        formats["msgpack6c-df"].CompressionMode.Should().Be(RpcCompressionMode.Full);
        formats["msgpack7c-df"].CompressionFormat!.Options.MinCompressedFrameSize.Should().Be(32);
        formats.Values.Should().NotContain(x => x.DataFormat == DataFormat.Text && x.CompressionFormat != null);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => formats.AddCompressedVariants("d", LZ4ByteCodec.Default));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => formats.AddCompressedVariants("df", DeflateByteCodec.Default));
    }
}
#endif
