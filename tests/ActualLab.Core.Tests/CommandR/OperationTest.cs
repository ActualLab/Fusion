using ActualLab.CommandR.Operations;

namespace ActualLab.Tests.CommandR;

public class OperationTest
{
    [Fact, Regression]
    public async Task ConcurrentAddCompletionHandlerShouldKeepEveryHandler()
    {
        // arrange
        const int threadCount = 8;
        const int handlerCount = 2000;
        var scope = new TestOperationScope();
        using var barrier = new Barrier(threadCount);

        // act
        var tasks = Enumerable.Range(0, threadCount)
            .Select(_ => Task.Factory.StartNew(AddHandlers, TaskCreationOptions.LongRunning))
            .ToArray();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));

        // assert
        scope.CompletionHandlers.Count.Should().Be(threadCount * handlerCount);
        return;

        void AddHandlers() {
            barrier.SignalAndWait();
            for (var i = 0; i < handlerCount; i++)
                scope.Operation.AddCompletionHandler(static _ => Task.CompletedTask);
        }
    }

    // Nested types

    private sealed class TestOperationScope : IOperationScope
    {
        public CommandContext CommandContext => null!;
        public Operation Operation { get; }
        public bool IsTransient => true;
        public bool IsUsed => true;
        public bool? IsCommitted => null;
        public OperationStoreMode? StoreMode { get; set; }
        public bool HasStoredOperation => false;
        public bool HasStoredEvents => false;
        public ImmutableList<Func<IOperationScope, Task>> CompletionHandlers { get; set; } = [];

        public TestOperationScope()
            => Operation = new Operation("uuid", "host") { Scope = this };

        public ValueTask DisposeAsync()
            => default;

        public Task Commit(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task TryCompleteStoredEvent(CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
