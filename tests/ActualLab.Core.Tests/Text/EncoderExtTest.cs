using System.Text;
using Cysharp.Text;
using ActualLab.IO.Internal;

namespace ActualLab.Tests.Text;

public class EncoderExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("текст")]
    public void ConvertRoundTripTest(string text)
    {
        // act + assert: encode to an array
        var bytes = EncodingExt.Utf8NoBom.GetEncoder().Convert(text.AsSpan());
        bytes.Should().Equal(Encoding.UTF8.GetBytes(text));

        // act + assert: encode to a buffer
        using var buffer = new ArrayPoolBuffer<byte>(ArrayPools.SharedBytePool, 16, mustClear: false);
        EncodingExt.Utf8NoBom.GetEncoder().Convert(text.AsSpan(), buffer);
        buffer.WrittenSpan.ToArray().Should().Equal(bytes);

        // act + assert: decode
        EncodingExt.Utf8NoBom.GetDecoder().Convert(bytes).Should().Be(text);
    }

    [Fact]
    public void EmptyInputFlushesEncoderTest()
    {
        // arrange
        var encoder = EncodingExt.Utf8NoBom.GetEncoder();
        using var buffer = new ArrayPoolBuffer<byte>(ArrayPools.SharedBytePool, 16, mustClear: false);

        // act + assert: no flush
        encoder.Convert("\ud800".AsSpan(), buffer, flush: false); // A dangling high surrogate
        buffer.WrittenCount.Should().Be(0);

        // act + assert: flush
        encoder.Convert(ReadOnlySpan<char>.Empty, buffer, flush: true);
        buffer.WrittenSpan.ToArray().Should().Equal(0xEF, 0xBF, 0xBD); // U+FFFD
    }

    [Fact]
    public void EmptyInputIntoFullBuilderTest()
    {
        // arrange
        var sb = ZString.CreateUtf8StringBuilder();
        try {
            sb.Advance(sb.GetSpan(0).Length);
            sb.GetSpan(0).IsEmpty.Should().BeTrue();
            var length = sb.Length;

            // act
            EncodingExt.Utf8NoBom.GetEncoder().Convert(ReadOnlySpan<char>.Empty, ref sb);

            // assert
            sb.Length.Should().Be(length);
        }
        finally {
            sb.Dispose();
        }
    }

    [Fact]
    public void EmptyInputFlushesDecoderTest()
    {
        // arrange
        var decoder = EncodingExt.Utf8NoBom.GetDecoder();
        using var buffer = new ArrayPoolBuffer<char>(ArrayPools.SharedCharPool, 16, mustClear: false);

        // act + assert: no flush
        decoder.Convert(new byte[] { 0xD0 }, buffer, flush: false); // The first byte of a 2-byte sequence
        buffer.WrittenCount.Should().Be(0);

        // act + assert: flush
        decoder.Convert(ReadOnlySpan<byte>.Empty, buffer, flush: true);
        buffer.WrittenSpan.ToString().Should().Be("�");
    }
}
