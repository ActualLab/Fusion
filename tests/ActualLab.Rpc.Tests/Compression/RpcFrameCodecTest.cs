using ActualLab.Compression;
using ActualLab.Rpc;
using ActualLab.Rpc.Compression;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization;

namespace ActualLab.Tests.Compression;

// The frame-level contract: [int32 length|flags][body], a stored path for small frames that costs
// no bytes and no copy, and a context reset the decoder follows without any policy of its own.
public class RpcFrameCodecTest(ITestOutputHelper @out) : TestBase(@out)
{
    private const int Int32Size = sizeof(int);
    private const int MaxFrameSize = 1 << 20;

    [Fact]
    public void RoundTripTest()
    {
        // arrange
        using var encoder = NewEncoder();
        using var decoder = NewDecoder();

        // act + assert
        for (var i = 0; i < 20; i++) {
            var payload = NewPayload(i, 500);
            Decode(decoder, Encode(encoder, payload)).Should().Equal(payload);
        }
    }

    // A stored frame is the pre-compression frame, verbatim: same length, no extra byte
    [Fact]
    public void SmallFramesAreStoredTest()
    {
        // arrange
        using var encoder = NewEncoder();
        using var decoder = NewDecoder();
        var payload = NewPayload(0, RpcCompressionOptions.Default.MinCompressedFrameSize - 1);

        // act
        var frame = Encode(encoder, payload);

        // assert
        var header = frame.AsSpan().ReadLittleEndian();
        (header & RpcFrameCodec.CompressedFrameFlag).Should().Be(0);
        (header & RpcFrameCodec.FrameLengthMask).Should().Be(payload.Length);
        (frame.Length - Int32Size).Should().Be(payload.Length);
        Decode(decoder, frame).Should().Equal(payload);
    }

    [Fact]
    public void LargeFramesAreCompressedTest()
    {
        // arrange
        using var encoder = NewEncoder();
        using var decoder = NewDecoder();
        var payload = NewPayload(0, 4000);

        // act
        var frame = Encode(encoder, payload);

        // assert
        var header = frame.AsSpan().ReadLittleEndian();
        (header & RpcFrameCodec.CompressedFrameFlag).Should().Be(RpcFrameCodec.CompressedFrameFlag);
        (header & RpcFrameCodec.FrameLengthMask).Should().Be(frame.Length - Int32Size);
        frame.Length.Should().BeLessThan(payload.Length);
        Decode(decoder, frame).Should().Equal(payload);
    }

    // The first frame carries the handshake with the reconnect secret
    [Fact]
    public void FirstFrameShouldBeStored()
    {
        // arrange
        using var encoder = NewEncoderWithoutFirstFrame();
        using var decoder = NewDecoder();
        var payload = NewPayload(0, 4000);

        // act
        var firstFrame = Encode(encoder, payload);
        var secondFrame = Encode(encoder, payload);

        // assert
        (firstFrame.AsSpan().ReadLittleEndian() & RpcFrameCodec.CompressedFrameFlag).Should().Be(0);
        (secondFrame.AsSpan().ReadLittleEndian() & RpcFrameCodec.CompressedFrameFlag)
            .Should().Be(RpcFrameCodec.CompressedFrameFlag);
        Decode(decoder, firstFrame).Should().Equal(payload);
        Decode(decoder, secondFrame).Should().Equal(payload);
    }

    [Theory]
    [InlineData("msgpack7c-lz4")]
    [InlineData("msgpack6c-lz4")]
    public void CompressedVariantsShouldUseOptions(string formatKey)
    {
        // arrange
        var formats = new RpcWireFormatConfiguration();

        // act
        formats.AddCompressedVariants("lz4", LZ4ByteCodec.Default);
        formats.AddCompressedVariants("lz4x", LZ4ByteCodec.Default,
            options: new RpcCompressionOptions() { MinCompressedFrameSize = 100 });

        // assert
        formats[formatKey].CompressionFormat!.Options.MinCompressedFrameSize.Should().Be(32);
        formats[formatKey + "x"].CompressionFormat!.Options.MinCompressedFrameSize.Should().Be(100);
    }

    // Frames below MinCompressedFrameSize are stored before the selector sees them
    [Fact]
    public void SelectingCodecSeesOnlyCompressedFramesTest()
    {
        // arrange
        var selected = new List<int>();
        var codec = new SelectingByteCodec(
            frame => {
                selected.Add(frame.Length);
                return frame.Length < 2048 ? 0 : 1;
            },
            LZ4ByteCodec.Default, LZ4ByteCodec.Default with { BlockSize = 32 * 1024 });
        var minSize = RpcCompressionOptions.Default.MinCompressedFrameSize;
        using var encoder = new RpcFrameEncoder(codec.NewEncoder(), RpcCompressionOptions.Default, 1024, MaxFrameSize);
        Encode(encoder, [1]); // The first frame is never compressed
        using var decoder = new RpcFrameDecoder(codec.NewDecoder(), 1024, MaxFrameSize);

        // act + assert
        foreach (var (length, codecIndex) in ((int, int)[])[(minSize - 1, -1), (minSize, 0), (2047, 0), (5000, 1)]) {
            var payload = NewPayload(length, length);
            var frame = Encode(encoder, payload);
            var header = frame.AsSpan().ReadLittleEndian();
            if (codecIndex < 0)
                (header & RpcFrameCodec.CompressedFrameFlag).Should().Be(0);
            else
                frame[Int32Size].Should().Be((byte)codecIndex);
            Decode(decoder, frame).Should().Equal(payload);
        }
        selected.Should().Equal(minSize, 2047, 5000);
    }

    // Mixing stored and compressed frames must not desynchronize the pair: a stored frame is
    // deliberately never fed to either codec.
    [Fact]
    public void MixedStoredAndCompressedTest()
    {
        // arrange
        using var encoder = NewEncoder();
        using var decoder = NewDecoder();

        // act + assert
        for (var i = 0; i < 30; i++) {
            var payload = NewPayload(i, i % 2 == 0 ? 20 : 3000);
            Decode(decoder, Encode(encoder, payload)).Should().Equal(payload);
        }
    }

    // The reset is driven by the sender and signalled per frame, so the receiver follows it
    // without any policy of its own.
    [Fact]
    public void ContextResetTest()
    {
        // arrange
        using var encoder = NewEncoder(RpcCompressionOptions.Default with { ContextResetFrames = 4 });
        using var decoder = NewDecoder();

        // act + assert
        var resetCount = 0;
        for (var i = 0; i < 30; i++) {
            var payload = NewPayload(i, 2000);
            var frame = Encode(encoder, payload);
            if ((frame.AsSpan().ReadLittleEndian() & RpcFrameCodec.ContextResetFrameFlag) != 0)
                resetCount++;
            Decode(decoder, frame).Should().Equal(payload);
        }

        // assert: reset count
        resetCount.Should().BeGreaterThan(4);
    }

    // What WebSocket transmits: only the header's most significant byte, which carries both flags
    // and - below 16 MiB - no length bits at all.
    [Fact]
    public void HighByteCarriesTheFlagsTest()
    {
        // arrange
        using var encoder = NewEncoder();
        using var decoder = NewDecoder();
        var payload = NewPayload(0, 4000);
        var frame = Encode(encoder, payload);

        // act + assert
        var highByte = frame[Int32Size - 1];
        (highByte << 24).Should().Be(RpcFrameCodec.CompressedFrameFlag);
        // Decoding off the high byte alone must give the same result as off the full header
        var (array, offset, end) = decoder.Decode(
            highByte << 24, frame, Int32Size, frame.Length, MaxFrameSize);
        array.AsSpan(offset, end - offset).ToArray().Should().Equal(payload);
    }

    [Fact]
    public void FrameSizeLimitIsUnderTheFlagBitsTest()
    {
        RpcFrameCodec.MaxFrameSize.Should().Be(0x3FFF_FFFF);
        RpcFrameCodec.FrameLengthMask.Should().Be(RpcFrameCodec.MaxFrameSize);
        // The two flags must not overlap the length bits, nor each other
        (RpcFrameCodec.CompressedFrameFlag & RpcFrameCodec.FrameLengthMask).Should().Be(0);
        (RpcFrameCodec.ContextResetFrameFlag & RpcFrameCodec.FrameLengthMask).Should().Be(0);
        (RpcFrameCodec.CompressedFrameFlag & RpcFrameCodec.ContextResetFrameFlag).Should().Be(0);
        // ...and the default transport limit stays well under them
        RpcFrameBasedTransport.DefaultMaxFrameSize.Should().BeLessThanOrEqualTo(RpcFrameCodec.MaxFrameSize);
    }

    // Private methods

    private static RpcFrameEncoder NewEncoder(RpcCompressionOptions? settings = null)
    {
        var encoder = NewEncoderWithoutFirstFrame(settings);
        Encode(encoder, [1]); // The first frame is never compressed
        return encoder;
    }

    private static RpcFrameEncoder NewEncoderWithoutFirstFrame(RpcCompressionOptions? settings = null)
        => new(new LZ4ByteEncoder(), settings ?? RpcCompressionOptions.Default, 1024, MaxFrameSize);

    private static RpcFrameDecoder NewDecoder()
        => new(new LZ4ByteDecoder(), 1024, MaxFrameSize);

    private static byte[] Encode(RpcFrameEncoder encoder, byte[] payload)
    {
        var frame = new byte[Int32Size + payload.Length];
        payload.CopyTo(frame, Int32Size);
        return encoder.Encode(frame).ToArray();
    }

    private static byte[] Decode(RpcFrameDecoder decoder, byte[] frame)
    {
        var header = frame.AsSpan().ReadLittleEndian();
        var (array, offset, end) = decoder.Decode(header, frame, Int32Size, frame.Length, MaxFrameSize);
        return array.AsSpan(offset, end - offset).ToArray();
    }

    private static byte[] NewPayload(int seed, int length)
    {
        var text = $"{{\"m\":\"ITestService.Compute\",\"a\":[{seed},\"abcdefghij\"],\"id\":";
        var result = new byte[length];
        for (var i = 0; i < length; i++)
            result[i] = (byte)text[i % text.Length];
        return result;
    }
}
