using System.Threading.Tasks.Sources;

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

    [Fact]
    public async Task AsTaskSafelyShouldKeepValueTaskUsable()
    {
        // arrange
        // A channel reader's pooled source throws when its result is requested twice
        var channel = Channel.CreateUnbounded<int>(new UnboundedChannelOptions { SingleReader = true });
        var valueTask = channel.Reader.WaitToReadAsync();
        var untypedSource = new ManualSource();
        var untypedValueTask = new ValueTask(untypedSource, 0);

        // act
        var task = valueTask.AsTaskSafely();
        var untypedTask = untypedValueTask.AsTaskSafely();
        await channel.Writer.WriteAsync(1);
        untypedSource.Complete();

        // assert
        (await task).Should().BeTrue();
        (await valueTask).Should().BeTrue();
        valueTask.AsTask().Should().BeSameAs(task);
        await untypedTask;
        await untypedValueTask;
        untypedValueTask.AsTask().Should().BeSameAs(untypedTask);
        untypedSource.GetResultCount.Should().Be(1);
    }

    // Nested types

    private sealed class ManualSource : IValueTaskSource
    {
        private ManualResetValueTaskSourceCore<Unit> _core;

        public int GetResultCount { get; private set; }

        public void Complete()
            => _core.SetResult(default);

        public ValueTaskSourceStatus GetStatus(short token)
            => _core.GetStatus(token);

        public void OnCompleted(
            Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
            => _core.OnCompleted(continuation, state, token, flags);

        public void GetResult(short token)
        {
            GetResultCount++;
            _core.GetResult(token);
        }
    }
}
