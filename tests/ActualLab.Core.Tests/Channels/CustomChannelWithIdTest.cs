namespace ActualLab.Tests.Channels;

public class CustomChannelWithIdTest
{
    [Fact]
    public async Task ChannelShouldExposeIdAndPassItemsThrough()
    {
        // arrange
        var source = Channel.CreateUnbounded<int>();

        // act
        var channel = source.WithId("channel-1");
        await channel.Writer.WriteAsync(1);

        // assert
        channel.Id.Should().Be("channel-1");
        ((IHasId<string>)channel).Id.Should().Be("channel-1");
        channel.Reader.Should().BeSameAs(source.Reader);
        channel.Writer.Should().BeSameAs(source.Writer);
        source.Reader.TryRead(out var item).Should().BeTrue();
        item.Should().Be(1);
    }

    [Fact]
    public async Task ChannelWithDistinctItemTypesShouldWriteOneAndReadTheOther()
    {
        // arrange
        var writes = Channel.CreateUnbounded<int>();
        var reads = Channel.CreateUnbounded<string>();
        var channel = new CustomChannelWithId<long, int, string>(42L, reads.Reader, writes.Writer);

        // act
        await channel.Writer.WriteAsync(1);
        await reads.Writer.WriteAsync("a");

        // assert
        channel.Id.Should().Be(42L);
        writes.Reader.TryRead(out var written).Should().BeTrue();
        written.Should().Be(1);
        channel.Reader.TryRead(out var read).Should().BeTrue();
        read.Should().Be("a");
    }
}
