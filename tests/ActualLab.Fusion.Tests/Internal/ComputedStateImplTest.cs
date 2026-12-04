using ActualLab.Fusion.Internal;

namespace ActualLab.Fusion.Tests.Internal;

public class ComputedStateImplTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task GetComputeTaskIfDisposedShouldReturnCancelledTaskOnlyAfterDispose()
    {
        // arrange
        var stateFactory = CreateServices().StateFactory();
        var state = stateFactory.NewComputed(_ => Task.FromResult(1));

        // act
        var taskBeforeDispose = ComputedStateImpl.GetComputeTaskIfDisposed(state);
        state.Dispose();
        var taskAfterDispose = ComputedStateImpl.GetComputeTaskIfDisposed(state);

        // assert
        taskBeforeDispose.Should().BeNull();
        taskAfterDispose.Should().NotBeNull();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => taskAfterDispose!.WaitAsync(TimeSpan.FromSeconds(5)));
        taskAfterDispose!.IsCanceled.Should().BeTrue();
    }
}
