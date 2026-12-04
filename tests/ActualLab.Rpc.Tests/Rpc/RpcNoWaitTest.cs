using ActualLab.Rpc;

namespace ActualLab.Tests.Rpc;

public class RpcNoWaitTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void AllInstancesShouldBeEqual()
    {
        // arrange
        var a = default(RpcNoWait);
        var b = new RpcNoWait();

        // act
        var isEqual = a == b;
        var isNotEqual = a != b;

        // assert
        isEqual.Should().BeTrue();
        isNotEqual.Should().BeFalse();
        a.Equals((object)b).Should().BeTrue();
        a.Equals("other").Should().BeFalse();
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Fact]
    public async Task TasksFromShouldWaitForSourceTask()
    {
        // arrange
        var completedSource = Task.CompletedTask;
        var tcs = TaskCompletionSourceExt.New<int>();

        // act
        var fromCompleted = RpcNoWait.Tasks.From(completedSource);
        var fromPending = RpcNoWait.Tasks.From(tcs.Task);
        var wasPendingCompleted = fromPending.IsCompleted;
        tcs.SetResult(1);
        var result = await fromPending;

        // assert
        fromCompleted.Should().BeSameAs(RpcNoWait.Tasks.Completed);
        wasPendingCompleted.Should().BeFalse();
        result.Should().Be(default(RpcNoWait));
    }

    [Fact]
    public async Task TasksFromShouldPropagateError()
    {
        // arrange
        var failedTask = Task.FromException(new InvalidOperationException("Failed."));

        // act
        var task = RpcNoWait.Tasks.From(failedTask);

        // assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => task);
    }

    [Fact]
    public async Task ValueTasksFromShouldWaitForSourceTask()
    {
        // arrange
        var tcs = TaskCompletionSourceExt.New<int>();

        // act
        var fromCompleted = RpcNoWait.ValueTasks.From(default);
        var fromPending = RpcNoWait.ValueTasks.From(new ValueTask(tcs.Task));
        var wasPendingCompleted = fromPending.IsCompleted;
        tcs.SetResult(1);
        var result = await fromPending;

        // assert
        fromCompleted.IsCompletedSuccessfully.Should().BeTrue();
        wasPendingCompleted.Should().BeFalse();
        result.Should().Be(default(RpcNoWait));
        RpcNoWait.TaskSources.Completed.Task.IsCompletedSuccessfully.Should().BeTrue();
    }
}
