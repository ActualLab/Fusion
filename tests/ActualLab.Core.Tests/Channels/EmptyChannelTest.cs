namespace ActualLab.Tests.Channels;

public class EmptyChannelTest
{
    [Fact]
    public async Task ChannelShouldBeCompletedAndEmpty()
    {
        // arrange
        var channel = EmptyChannel<int>.Instance;

        // act
        var canRead = await channel.Reader.WaitToReadAsync();
        var isWritten = channel.Writer.TryWrite(1);

        // assert
        channel.Should().BeAssignableTo<IEmptyChannel>();
        channel.Reader.Completion.IsCompletedSuccessfully.Should().BeTrue();
        canRead.Should().BeFalse();
        isWritten.Should().BeFalse();
        channel.Reader.TryRead(out _).Should().BeFalse();
    }
}
