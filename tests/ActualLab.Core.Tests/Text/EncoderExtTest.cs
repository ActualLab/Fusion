using System.Buffers;
using System.Text;

namespace ActualLab.Tests.Text;

public class EncoderExtTest
{
    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("\u20AC")]
    [InlineData("\uD83D\uDE00")]
    [InlineData("a\uD83D\uDE00\u20ACb")]
    public void ConvertShouldWorkWithExactSizeBuffers(string source)
    {
        // arrange
        var bytes = Encoding.UTF8.GetBytes(source);
        var byteWriter = new ExactSizeWriter<byte>();
        var charWriter = new ExactSizeWriter<char>();

        // act
        EncodingExt.Utf8NoBom.GetEncoder().Convert(source.AsSpan(), byteWriter);
        EncodingExt.Utf8NoBom.GetDecoder().Convert(bytes, charWriter);

        // assert
        byteWriter.Items.Should().Equal(bytes);
        new string(charWriter.Items.ToArray()).Should().Be(source);
        EncodingExt.Utf8NoBom.GetEncoder().Convert(source.AsSpan()).Should().Equal(bytes);
        EncodingExt.Utf8NoBom.GetDecoder().Convert(bytes).Should().Be(source);
    }

    [Fact]
    public void DecoderShouldKeepIncompleteSequenceBetweenCalls()
    {
        // arrange
        var bytes = Encoding.UTF8.GetBytes("\uD83D\uDE00");
        var decoder = EncodingExt.Utf8NoBom.GetDecoder();
        var writer = new ExactSizeWriter<char>();

        // act
        foreach (var b in bytes)
            decoder.Convert([b], writer, false);

        // assert
        new string(writer.Items.ToArray()).Should().Be("\uD83D\uDE00");
    }

    // Nested types

    private sealed class ExactSizeWriter<T> : IBufferWriter<T>
    {
        private T[] _buffer = [];

        public List<T> Items { get; } = new();

        public void Advance(int count)
            => Items.AddRange(_buffer.Take(count));

        public Memory<T> GetMemory(int sizeHint = 0)
            => _buffer = new T[Math.Max(1, sizeHint)];

        public Span<T> GetSpan(int sizeHint = 0)
            => GetMemory(sizeHint).Span;
    }
}
