using System.Buffers;
using ActualLab.Serialization.Internal;

namespace ActualLab.Tests.Serialization;

public class NullSerializerTest
{
    [Fact]
    public void NullByteSerializerShouldReadDefaultAndWriteNothing()
    {
        // arrange
        var serializer = NullByteSerializer.Instance;
        var typed = serializer.ToTyped<int>();
        using var buffer = new ArrayPoolBuffer<byte>(16, mustClear: false);

        // act
        var untypedValue = serializer.Read(new byte[] { 1, 2 }, typeof(int), out var untypedReadLength);
        var typedValue = typed.Read(new byte[] { 1, 2 }, out var typedReadLength);
        serializer.Write(buffer, 1, typeof(int));
        typed.Write(buffer, 1);

        // assert
        untypedValue.Should().BeNull();
        untypedReadLength.Should().Be(0);
        typedValue.Should().Be(0);
        typedReadLength.Should().Be(0);
        buffer.WrittenCount.Should().Be(0);
        serializer.Root.Should().BeSameAs(serializer);
        typed.Should().BeSameAs(NullByteSerializer<int>.Instance);
        typed.Root.Should().BeSameAs(serializer);
    }

    [Fact]
    public void NullTextSerializerShouldReadDefaultAndWriteNothing()
    {
        // arrange
        var serializer = NullTextSerializer.Instance;
        var typed = serializer.ToTyped<int>();
        var byteSerializer = (IByteSerializer)serializer;
        using var buffer = new ArrayPoolBuffer<byte>(16, mustClear: false);
        var textWriter = new StringWriter();

        // act
        var untypedValues = new[] {
            serializer.Read("1", typeof(int)),
            serializer.Read("1".AsMemory(), typeof(int)),
            serializer.Read(new byte[] { 1 }, typeof(int), out var untypedReadLength),
        };
        var typedValues = new[] {
            typed.Read("1"),
            typed.Read("1".AsMemory()),
            typed.Read(new byte[] { 1 }, out var typedReadLength),
        };
        var untypedText = serializer.Write(1, typeof(int));
        var typedText = typed.Write(1);
        serializer.Write(buffer, 1, typeof(int));
        serializer.Write(textWriter, 1, typeof(int));
        typed.Write(buffer, 1);
        typed.Write(textWriter, 1);

        // assert
        untypedValues.Should().OnlyContain(x => x == null);
        untypedReadLength.Should().Be(0);
        typedValues.Should().OnlyContain(x => x == 0);
        typedReadLength.Should().Be(0);
        untypedText.Should().BeEmpty();
        typedText.Should().BeEmpty();
        buffer.WrittenCount.Should().Be(0);
        textWriter.ToString().Should().BeEmpty();
        serializer.Root.Should().BeSameAs(serializer);
        byteSerializer.Root.Should().BeSameAs(serializer);
        byteSerializer.ToTyped<int>().Should().BeSameAs(NullTextSerializer<int>.Instance);
        typed.Should().BeSameAs(NullTextSerializer<int>.Instance);
        typed.Root.Should().BeSameAs(serializer);
        ((IByteSerializer<int>)typed).Root.Should().BeSameAs(serializer);
    }
}
