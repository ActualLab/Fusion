namespace ActualLab.Tests.Async;

public class WorkerBaseTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task RunShouldHandleCancellationThrownByOnStart()
    {
        // arrange
        await using var worker = new CancelledOnStartWorker();

        // act
        await worker.Run().WaitAsync(TimeSpan.FromSeconds(10));

        // assert
        worker.IsStopped.Should().BeTrue();
    }

    // Nested types

    private sealed class CancelledOnStartWorker : WorkerBase
    {
        public bool IsStopped { get; private set; }

        protected override Task OnStart(CancellationToken cancellationToken)
            => throw new OperationCanceledException(); // Its token isn't cancelled

        protected override Task OnRun(CancellationToken cancellationToken)
            => Task.CompletedTask;

        protected override Task OnStop()
        {
            IsStopped = true;
            return Task.CompletedTask;
        }
    }
}
