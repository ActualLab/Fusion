using System.Buffers;
using ActualLab.Serialization.Internal;

namespace ActualLab.Tests.Serialization;

public class NoneSerializerTest
{
    [Fact]
    public void NoneByteSerializerShouldThrowOnReadAndWrite()
    {
        // arrange
        var serializer = NoneByteSerializer.Instance;
        var typed = serializer.ToTyped<int>();
        using var buffer = new ArrayPoolBuffer<byte>(16, mustClear: false);

        // act
        var actions = new Action[] {
            () => serializer.Read(new byte[1], typeof(int), out _),
            () => serializer.Write(buffer, 1, typeof(int)),
            () => typed.Read(new byte[1], out _),
            () => typed.Write(buffer, 1),
        };

        // assert
        serializer.Root.Should().BeSameAs(serializer);
        typed.Should().BeSameAs(NoneByteSerializer<int>.Instance);
        typed.Root.Should().BeSameAs(serializer);
        foreach (var action in actions)
            Assert.Throws<NotSupportedException>(action);
    }

    [Fact]
    public void NoneTextSerializerShouldThrowOnReadAndWrite()
    {
        // arrange
        var serializer = NoneTextSerializer.Instance;
        var typed = serializer.ToTyped<int>();
        var byteSerializer = (IByteSerializer)serializer;
        using var buffer = new ArrayPoolBuffer<byte>(16, mustClear: false);
        var textWriter = new StringWriter();

        // act
        var actions = new Action[] {
            () => serializer.Read("1", typeof(int)),
            () => serializer.Read("1".AsMemory(), typeof(int)),
            () => serializer.Read(new byte[1], typeof(int), out _),
            () => serializer.Write(1, typeof(int)),
            () => serializer.Write(buffer, 1, typeof(int)),
            () => serializer.Write(textWriter, 1, typeof(int)),
            () => typed.Read("1"),
            () => typed.Read("1".AsMemory()),
            () => typed.Read(new byte[1], out _),
            () => typed.Write(1),
            () => typed.Write(buffer, 1),
            () => typed.Write(textWriter, 1),
        };

        // assert
        serializer.Root.Should().BeSameAs(serializer);
        byteSerializer.Root.Should().BeSameAs(serializer);
        byteSerializer.ToTyped<int>().Should().BeSameAs(NoneTextSerializer<int>.Instance);
        typed.Should().BeSameAs(NoneTextSerializer<int>.Instance);
        typed.Root.Should().BeSameAs(serializer);
        ((IByteSerializer<int>)typed).Root.Should().BeSameAs(serializer);
        foreach (var action in actions)
            Assert.Throws<NotSupportedException>(action);
    }
}
