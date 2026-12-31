using System.Reflection;

namespace ActualLab.Tests.Async;

public class AsyncTaskMethodBuilderExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task NewTest()
    {
        var b = AsyncTaskMethodBuilderExt.New();
        HasRunContinuationsAsynchronouslyStateFlag(b.Task).Should().BeTrue();
        b.SetResult();
        await b.Task;
    }

    [Fact]
    public async Task GenericNewTest()
    {
        var b = AsyncTaskMethodBuilderExt.New<int>();
        HasRunContinuationsAsynchronouslyStateFlag(b.Task).Should().BeTrue();
        b.SetResult(1);
        (await b.Task).Should().Be(1);
    }

#if NET8_0_OR_GREATER
    [Fact]
    public async Task FromTaskTest()
    {
        var b = AsyncTaskMethodBuilderExt.New();
        var task = b.Task;
        var b2 = AsyncTaskMethodBuilderExt.FromTask(task);
        b2.Task.Should().BeSameAs(task);
        b2.SetResult();
        await task;
    }

    [Fact]
    public async Task GenericFromTaskTest()
    {
        var b = AsyncTaskMethodBuilderExt.New<int>();
        var task = b.Task;
        var b2 = AsyncTaskMethodBuilderExt.FromTask(task);
        b2.Task.Should().BeSameAs(task);
        b2.SetResult(42);
        (await task).Should().Be(42);
    }
#endif

    private bool HasRunContinuationsAsynchronouslyStateFlag(Task task)
    {
        var stateFlags = GetStateFlags(task);
        return (stateFlags & (int)TaskContinuationOptions.RunContinuationsAsynchronously) != 0;
    }

    private int GetStateFlags(Task task)
        => (int)task.GetType()
            .GetField("m_stateFlags", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(task)!;

    [Theory]
    [InlineData("SetFromTask")]
    [InlineData("TrySetFromTask")]
    [InlineData("SetFromTaskAsync")]
    [InlineData("TrySetFromTaskAsync")]
    public async Task UntypedSetFromTaskShouldPropagateCancellation(string method)
    {
        // arrange
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var task = Task.FromCanceled(cts.Token);
        var target = AsyncTaskMethodBuilderExt.New();

        // act
        switch (method) {
        case "SetFromTask":
            target.SetFromTask(task);
            break;
        case "TrySetFromTask":
            target.TrySetFromTask(task);
            break;
        case "SetFromTaskAsync":
            _ = target.SetFromTaskAsync(task);
            break;
        default:
            _ = target.TrySetFromTaskAsync(task);
            break;
        }

        // assert
        await AssertCancelled(target.Task, cts.Token);
    }

    [Theory]
    [InlineData("SetFromTask")]
    [InlineData("TrySetFromTask")]
    [InlineData("SetFromTaskAsync")]
    [InlineData("TrySetFromTaskAsync")]
    public async Task TypedSetFromTaskShouldPropagateCancellation(string method)
    {
        // arrange
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var task = Task.FromCanceled<int>(cts.Token);
        var target = AsyncTaskMethodBuilderExt.New<int>();

        // act
        switch (method) {
        case "SetFromTask":
            target.SetFromTask(task);
            break;
        case "TrySetFromTask":
            target.TrySetFromTask(task);
            break;
        case "SetFromTaskAsync":
            _ = target.SetFromTaskAsync(task);
            break;
        default:
            _ = target.TrySetFromTaskAsync(task);
            break;
        }

        // assert
        await AssertCancelled(target.Task, cts.Token);
    }

    // Private methods

    private static async Task AssertCancelled(Task task, CancellationToken expectedToken)
    {
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => task.WaitAsync(TimeSpan.FromSeconds(10)));
        error.CancellationToken.Should().Be(expectedToken);
        task.IsCanceled.Should().BeTrue();
    }
}
