namespace ActualLab.Tests.Async;

public class CancellationTokenExtHelpersTest
{
    [Fact]
    public void CanceledAndFormatShouldDescribeTokens()
    {
        // arrange
        using var cts = new CancellationTokenSource();

        // act
        var noneText = CancellationToken.None.Format();
        var ctsText = cts.Token.Format();

        // assert
        CancellationTokenExt.Canceled.IsCancellationRequested.Should().BeTrue();
        noneText.Should().Be("ct-none");
        ctsText.Should().StartWith("ct-").And.NotBe("ct-none");
    }

    [Fact]
    public void LinkWithShouldCancelWhenEitherTokenIsCancelled()
    {
        // arrange
        using var cts1 = new CancellationTokenSource();
        using var cts2 = new CancellationTokenSource();
        using var linked = cts1.Token.LinkWith(cts2.Token);
        using var linkedWithTimeout = cts1.Token.LinkWith(cts2.Token, (TimeSpan?)TimeSpan.FromMinutes(10));

        // act
        var isCancelledEarly = linked.IsCancellationRequested || linkedWithTimeout.IsCancellationRequested;
        cts2.Cancel();

        // assert
        isCancelledEarly.Should().BeFalse();
        linked.IsCancellationRequested.Should().BeTrue();
        linkedWithTimeout.IsCancellationRequested.Should().BeTrue();
        cts1.IsCancellationRequested.Should().BeFalse();
    }

    [Fact]
    public void CreateDelayedTokenSourceShouldDelayCancellationOnlyForPositiveDelay()
    {
        // arrange
        using var cts = new CancellationTokenSource();
        using var delayed = cts.Token.CreateDelayedTokenSource(TimeSpan.FromMinutes(10));
        using var immediate = cts.Token.CreateDelayedTokenSource(TimeSpan.Zero);

        // act
        cts.Cancel();

        // assert
        delayed.IsCancellationRequested.Should().BeFalse();
        immediate.IsCancellationRequested.Should().BeTrue();
    }

    [Fact]
    public async Task FromTaskShouldCancelWhenTaskCompletes()
    {
        // arrange
        var source = TaskCompletionSourceExt.New<int>();
        using var cts = new CancellationTokenSource();
        var token = CancellationTokenExt.FromTask(source.Task);
        var linkedToken = CancellationTokenExt.FromTask(source.Task, cts.Token);
        using var whenCancelled = token.ToTask();
        using var whenLinkedCancelled = linkedToken.ToTask<int>();

        // act
        var isCancelledEarly = token.IsCancellationRequested || linkedToken.IsCancellationRequested;
        source.SetResult(1);
        var error1 = await Record.ExceptionAsync(() => whenCancelled.Resource.WaitAsync(TimeSpan.FromSeconds(10)));
        var error2 = await Record.ExceptionAsync(
            () => whenLinkedCancelled.Resource.WaitAsync(TimeSpan.FromSeconds(10)));

        // assert
        isCancelledEarly.Should().BeFalse();
        error1.Should().BeAssignableTo<OperationCanceledException>();
        error2.Should().BeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public void ToTaskShouldBeCancelledOnDispose()
    {
        // arrange
        using var cts = new CancellationTokenSource();
        var whenCancelled = cts.Token.ToTask();
        var task = whenCancelled.Resource;

        // act
        var isCompletedEarly = task.IsCompleted;
        whenCancelled.Dispose();

        // assert
        isCompletedEarly.Should().BeFalse();
        task.IsCanceled.Should().BeTrue();
        cts.IsCancellationRequested.Should().BeFalse();
    }
}
