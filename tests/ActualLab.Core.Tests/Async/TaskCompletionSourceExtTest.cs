using ActualLab.Rpc;

namespace ActualLab.Tests.Async;

public class TaskCompletionSourceExtTest
{
    [Fact]
    public void SetFromTaskShouldCopySuccessErrorAndCancellation()
    {
        // arrange
        var success = TaskCompletionSourceExt.New<int>();
        var failure = TaskCompletionSourceExt.New<int>();
        var cancellation = TaskCompletionSourceExt.New<int>();
        var error = new InvalidOperationException();

        // act
        success.SetFromTask(Task.FromResult(1));
        failure.SetFromTask(Task.FromException<int>(error));
        cancellation.SetFromTask(Task.FromCanceled<int>(CancellationTokenExt.Canceled), CancellationTokenExt.Canceled);

        // assert
        success.Task.Result.Should().Be(1);
        failure.Task.Exception!.GetBaseException().Should().BeSameAs(error);
        cancellation.Task.IsCanceled.Should().BeTrue();
    }

    [Fact]
    public void TrySetFromTaskShouldCopyOnlyOnce()
    {
        // arrange
        var target = TaskCompletionSourceExt.New<int>();
        var cancellation = TaskCompletionSourceExt.New<int>();

        // act
        var isSet = target.TrySetFromTask(Task.FromResult(1));
        var isSetAgain = target.TrySetFromTask(Task.FromException<int>(new InvalidOperationException()));
        var isCancelled = cancellation.TrySetFromTask(Task.FromCanceled<int>(CancellationTokenExt.Canceled));

        // assert
        isSet.Should().BeTrue();
        isSetAgain.Should().BeFalse();
        isCancelled.Should().BeTrue();
        target.Task.Result.Should().Be(1);
        cancellation.Task.IsCanceled.Should().BeTrue();
    }

    [Fact]
    public async Task SetFromTaskAsyncShouldCompleteWhenSourceCompletes()
    {
        // arrange
        var source = TaskCompletionSourceExt.New<int>();
        var target1 = TaskCompletionSourceExt.New<int>();
        var target2 = TaskCompletionSourceExt.New<int>();
        var whenTarget1 = target1.SetFromTaskAsync(source.Task);
        var whenTarget2 = target2.TrySetFromTaskAsync(source.Task);

        // act
        var isCompletedEarly = whenTarget1.IsCompleted || whenTarget2.IsCompleted;
        source.SetResult(5);
        await Task.WhenAll(whenTarget1, whenTarget2);

        // assert
        isCompletedEarly.Should().BeFalse();
        target1.Task.Result.Should().Be(5);
        target2.Task.Result.Should().Be(5);
    }

    [Fact]
    public void SetFromResultShouldMapValueErrorAndCancellation()
    {
        // arrange
        var error = new InvalidOperationException();
        var rerouteError = RpcRerouteException.MustReroute();
        var targets = Enumerable.Range(0, 8).Select(_ => TaskCompletionSourceExt.New<int>()).ToArray();

        // act
        targets[0].SetFromResult(Result.New(1));
        targets[1].SetFromResult(Result.NewError<int>(error));
        targets[2].SetFromResult(Result.NewError<int>(new OperationCanceledException()));
        targets[3].SetFromResult(Result.New(2), CancellationToken.None);
        targets[4].SetFromResult(Result.NewError<int>(error), CancellationToken.None);
        targets[5].SetFromResult(Result.NewError<int>(new OperationCanceledException()), CancellationTokenExt.Canceled);
        targets[6].SetFromResult(Result.NewError<int>(rerouteError));
        targets[7].SetFromResult(Result.NewError<int>(rerouteError), CancellationTokenExt.Canceled);

        // assert
        targets[0].Task.Result.Should().Be(1);
        targets[1].Task.Exception!.InnerException.Should().BeSameAs(error);
        targets[2].Task.IsCanceled.Should().BeTrue();
        targets[3].Task.Result.Should().Be(2);
        targets[4].Task.Exception!.InnerException.Should().BeSameAs(error);
        targets[5].Task.IsCanceled.Should().BeTrue();
        targets[6].Task.Exception!.InnerException.Should().BeSameAs(rerouteError, "reroute isn't a cancellation");
        targets[7].Task.Exception!.InnerException.Should().BeSameAs(rerouteError, "reroute isn't a cancellation");
    }

    [Fact]
    public void WithExceptionAndWithCancellationShouldCompleteTask()
    {
        // arrange
        var error = new InvalidOperationException();

        // act
        var failed = TaskCompletionSourceExt.New<int>().WithException(error);
        var cancelledByToken = TaskCompletionSourceExt.New<int>().WithCancellation(CancellationTokenExt.Canceled);
        var cancelled = TaskCompletionSourceExt.New<int>().WithCancellation(CancellationToken.None);

        // assert
        failed.Task.Exception!.InnerException.Should().BeSameAs(error);
        cancelledByToken.Task.IsCanceled.Should().BeTrue();
        cancelled.Task.IsCanceled.Should().BeTrue();
    }

    [Fact]
    public void IsCancellationShouldMatchOperationCanceledExceptionExceptReroute()
    {
        // act
        var isOce = TaskCompletionSourceExt.IsCancellation(new TaskCanceledException());
        var isOther = TaskCompletionSourceExt.IsCancellation(new InvalidOperationException());
        var isReroute = TaskCompletionSourceExt.IsCancellation(RpcRerouteException.MustReroute());

        // assert
        isOce.Should().BeTrue();
        isOther.Should().BeFalse();
        isReroute.Should().BeFalse();
    }
}
