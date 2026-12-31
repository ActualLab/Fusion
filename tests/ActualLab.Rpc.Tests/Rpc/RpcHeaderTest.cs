using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcHeaderTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void TextHeaderShouldExposeOnlyText()
    {
        // act
        var header = new RpcHeader("h", "value");
        var slice = header.Slice(1, 3);

        // assert
        header.Format.Should().Be(DataFormat.Text);
        header.Text.ToString().Should().Be("value");
        header.AsText().Should().Be("value");
        slice.Text.ToString().Should().Be("alu");
        slice.AsText().Should().Be("alu");
        slice.Slice(1, 2).AsText().Should().Be("lu");
        slice.Slice(1).AsText().Should().Be("lu");
        slice.Slice(3).Length.Should().Be(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => slice.Slice(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => slice.Slice(-1));
        Assert.Throws<InvalidOperationException>(() => header.Bytes.Length);
    }

    [Fact]
    public void BinaryHeaderShouldExposeOnlyBytes()
    {
        // arrange
        var bytes = new byte[] { 1, 2, 3, 4 };

        // act
        var header = new RpcHeader("h", bytes);
        var slice = header.Slice(1, 2);

        // assert
        header.Format.Should().Be(DataFormat.Bytes);
        header.Bytes.ToArray().Should().Equal(bytes);
        header.AsBytes().Should().BeSameAs(bytes);
        header.AsText().Should().Be(Convert.ToBase64String(bytes));
        slice.Bytes.ToArray().Should().Equal(2, 3);
        slice.AsBytes().Should().Equal(2, 3);
        slice.AsText().Should().Be(Convert.ToBase64String([2, 3]));
        Assert.Throws<InvalidOperationException>(() => header.Text.Length);
    }

    [Fact]
    public void AsBytesShouldRevertAsText()
    {
        // arrange
        var bytes = new byte[] { 0, 255, 17 };
        var textHeader = new RpcHeader("h", new RpcHeader("h", bytes).AsText());

        // act + assert
        textHeader.AsBytes().Should().Equal(bytes);
        new RpcHeader("h", "not base64!").AsBytes().Should().BeEmpty();
        new RpcHeader("h", "").AsBytes().Should().BeEmpty();
        default(RpcHeader).AsText().Should().BeEmpty();
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 5)]
    [InlineData(5, 0)]
    [InlineData(2, 3)]
    [InlineData(1, -1)]
    [InlineData(1, int.MaxValue)]
    public void SliceShouldRejectInvalidRange(int start, int length)
    {
        // arrange
        var header = new RpcHeader("h", new byte[] { 1, 2, 3, 4, 5, 6 }).Slice(1, 4);

        // act + assert
        Assert.Throws<ArgumentOutOfRangeException>(() => header.Slice(start, length));
    }
}
