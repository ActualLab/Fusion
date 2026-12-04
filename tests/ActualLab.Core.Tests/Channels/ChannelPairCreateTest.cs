namespace ActualLab.Tests.Channels;

public class ChannelPairCreateTest
{
    [Fact]
    public async Task CreateShouldKeepEachChannelSeparate()
    {
        // arrange
        var options = new UnboundedChannelOptions();

        // act
        var pair = ChannelPair.Create<int>((ChannelOptions)options);
        await pair.Channel1.Writer.WriteAsync(1);
        await pair.Channel2.Writer.WriteAsync(2);

        // assert
        pair.Channel1.Reader.TryRead(out var item1).Should().BeTrue();
        item1.Should().Be(1);
        pair.Channel2.Reader.TryRead(out var item2).Should().BeTrue();
        item2.Should().Be(2);
    }

    [Fact]
    public async Task CreateWithBoundedOptionsShouldUseBoundedChannels()
    {
        // arrange
        var options = new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.Wait };

        // act
        var pair = ChannelPair.Create<int>((ChannelOptions)options);
        await pair.Channel1.Writer.WriteAsync(1);

        // assert
        pair.Channel1.Writer.TryWrite(2).Should().BeFalse("the channel holds just one item");
        pair.Channel2.Writer.TryWrite(2).Should().BeTrue();
    }

    [Fact]
    public async Task CreateTwistedShouldDeliverBothWays()
    {
        // arrange
        var options = new UnboundedChannelOptions();

        // act
        var pair = ChannelPair.CreateTwisted<int>((ChannelOptions)options);
        await pair.Channel1.Writer.WriteAsync(1);
        await pair.Channel2.Writer.WriteAsync(2);

        // assert
        pair.Channel2.Reader.TryRead(out var item1).Should().BeTrue();
        item1.Should().Be(1);
        pair.Channel1.Reader.TryRead(out var item2).Should().BeTrue();
        item2.Should().Be(2);
    }

    [Fact]
    public void CreateWithUnknownOptionsShouldThrow()
    {
        // arrange
        var options = new UnknownChannelOptions();

        // act
        var create = () => ChannelPair.Create<int>(options);
        var createTwisted = () => ChannelPair.CreateTwisted<int>(options);

        // assert
        Assert.Throws<ArgumentOutOfRangeException>(create);
        Assert.Throws<ArgumentOutOfRangeException>(createTwisted);
    }

    [Fact]
    public void NullPairShouldUseNullChannels()
    {
        // act
        var pair = ChannelPair<int>.Null;

        // assert
        pair.Channel1.Should().BeSameAs(NullChannel<int>.Instance);
        pair.Channel2.Should().BeSameAs(NullChannel<int>.Instance);
    }

    // Nested types

    private sealed class UnknownChannelOptions : ChannelOptions;
}
