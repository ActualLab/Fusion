namespace ActualLab.Tests.Collections;

public class SpanExtVarIntTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(63, 1)]
    [InlineData(-64, 1)]
    [InlineData(64, 2)]
    [InlineData(-65, 2)]
    [InlineData(int.MaxValue, 5)]
    [InlineData(int.MinValue, 5)]
    public void VarInt32ShouldRoundTrip(int value, int expectedSize)
    {
        // act
        var buffer = new byte[16];
        var size = buffer.AsSpan().WriteVarInt32(value);
        var (readValue, readSize) = ((ReadOnlySpan<byte>)buffer).ReadVarInt32();

        // assert
        size.Should().Be(expectedSize);
        readSize.Should().Be(expectedSize);
        readValue.Should().Be(value);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(63, 1)]
    [InlineData(-64, 1)]
    [InlineData(64, 2)]
    [InlineData(-65, 2)]
    [InlineData(long.MaxValue, 10)]
    [InlineData(long.MinValue, 10)]
    public void VarInt64ShouldRoundTrip(long value, int expectedSize)
    {
        // act
        var buffer = new byte[16];
        var size = buffer.AsSpan().WriteVarInt64(value);
        var (readValue, readSize) = ((ReadOnlySpan<byte>)buffer).ReadVarInt64();

        // assert
        size.Should().Be(expectedSize);
        readSize.Should().Be(expectedSize);
        readValue.Should().Be(value);
    }
}
