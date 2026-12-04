namespace ActualLab.Tests.Async;

public class ValueTaskExtTest
{
    [Fact]
    public void GetResultKindShouldReflectTaskState()
    {
        // arrange
        var incompleteSource = TaskCompletionSourceExt.New<int>();

        // act
        var kinds = new[] {
            ValueTaskExt.FromResult(1).GetResultKind(),
            ValueTaskExt.FromException<int>(new InvalidOperationException()).GetResultKind(),
            new ValueTask<int>(Task.FromCanceled<int>(CancellationTokenExt.Canceled)).GetResultKind(),
            new ValueTask<int>(incompleteSource.Task).GetResultKind(),
            ValueTaskExt.CompletedTask.GetResultKind(),
            new ValueTask(Task.FromException(new InvalidOperationException())).GetResultKind(),
            new ValueTask(Task.FromCanceled(CancellationTokenExt.Canceled)).GetResultKind(),
            new ValueTask(incompleteSource.Task).GetResultKind(),
        };

        // assert
        kinds.Should().Equal(
            TaskResultKind.Success, TaskResultKind.Error, TaskResultKind.Cancellation, TaskResultKind.Incomplete,
            TaskResultKind.Success, TaskResultKind.Error, TaskResultKind.Cancellation, TaskResultKind.Incomplete);
    }

    [Fact]
    public void IsCanceledOrFaultedWithOceShouldDetectBothForms()
    {
        // act
        var results = new[] {
            new ValueTask(Task.FromCanceled(CancellationTokenExt.Canceled)).IsCanceledOrFaultedWithOce(),
            new ValueTask(Task.FromException(new OperationCanceledException())).IsCanceledOrFaultedWithOce(),
            new ValueTask(Task.FromException(new InvalidOperationException())).IsCanceledOrFaultedWithOce(),
            ValueTaskExt.FromException<int>(new OperationCanceledException()).IsCanceledOrFaultedWithOce(),
            ValueTaskExt.FromResult(1).IsCanceledOrFaultedWithOce(),
        };

        // assert
        results.Should().Equal(true, true, false, true, false);
    }

    [Fact]
    public async Task ToResultAsyncShouldCaptureValueOrError()
    {
        // arrange
        var error = new InvalidOperationException();

        // act
        var success = await ValueTaskExt.FromResult(3).ToResultAsync();
        var failure = await ValueTaskExt.FromException<int>(error).ToResultAsync();
        var untypedSuccess = await ValueTaskExt.CompletedTask.ToResultAsync();
        var untypedFailure = await new ValueTask(Task.FromException(error)).ToResultAsync();

        // assert
        success.Value.Should().Be(3);
        failure.Error.Should().BeSameAs(error);
        untypedSuccess.HasError.Should().BeFalse();
        untypedFailure.Error.Should().BeSameAs(error);
    }
}
