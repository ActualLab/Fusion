namespace ActualLab.Tests.Channels;

public class NullChannelTest
{
    [Fact]
    public async Task WritesShouldBeDroppedAndReadsShouldYieldNothing()
    {
        // arrange
        var channel = NullChannel<int>.Instance;

        // act
        var isWritten = channel.Writer.TryWrite(1);
        var canWrite = await channel.Writer.WaitToWriteAsync();
        var isRead = channel.Reader.TryRead(out var item);
        var canRead = await channel.Reader.WaitToReadAsync();

        // assert
        isWritten.Should().BeTrue();
        canWrite.Should().BeTrue();
        isRead.Should().BeFalse();
        item.Should().Be(0);
        canRead.Should().BeFalse();
    }

    [Fact]
    public void ChannelShouldNeverComplete()
    {
        // arrange
        var channel = NullChannel<int>.Instance;

        // act
        var isCompleted = channel.Writer.TryComplete();

        // assert
        isCompleted.Should().BeFalse();
        channel.Reader.Completion.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task WaitMethodsShouldHonorCancelledToken()
    {
        // arrange
        var channel = NullChannel<int>.Instance;
        var cancellationToken = new CancellationToken(canceled: true);

        // act
        var waitToRead = () => channel.Reader.WaitToReadAsync(cancellationToken).AsTask();
        var waitToWrite = () => channel.Writer.WaitToWriteAsync(cancellationToken).AsTask();

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(waitToRead);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(waitToWrite);
    }
}
