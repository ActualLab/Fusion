namespace ActualLab.Tests.Async;

public class CancellationTokenExtTest
{
    [Fact]
    public async Task ShouldCancelLinkedAfterDelay()
    {
        using var parent = new CancellationTokenSource();
        using var cts = parent.Token.CreateLinkedTokenSource(TimeSpan.FromMilliseconds(10));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(3000, cts.Token));
        cts.IsCancellationRequested.Should().BeTrue();
        parent.IsCancellationRequested.Should().BeFalse();
    }

    [Fact]
    public async Task ShouldNotCancelLinkedAfterDelayWhenTimeoutNotPassed()
    {
        using var parent = new CancellationTokenSource(TimeSpan.FromMilliseconds(10));
        using var linked = parent.Token.CreateLinkedTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(3000, linked.Token));
        linked.IsCancellationRequested.Should().BeTrue();
        parent.IsCancellationRequested.Should().BeTrue();
    }

    [Fact]
    public void InfiniteDelayShouldNeverCancel()
    {
        // arrange
        using var parent = new CancellationTokenSource();
        using var other = new CancellationTokenSource();

        // act
        using var cts1 = parent.Token.CreateLinkedTokenSource(TimeSpanExt.Infinite);
        using var cts2 = parent.Token.LinkWith(other.Token, TimeSpan.MaxValue);

        // assert
        cts1.IsCancellationRequested.Should().BeFalse();
        cts2.IsCancellationRequested.Should().BeFalse();
        parent.Cancel();
        cts1.IsCancellationRequested.Should().BeTrue();
        cts2.IsCancellationRequested.Should().BeTrue();
    }
}
