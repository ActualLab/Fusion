namespace ActualLab.Tests.Async;

public class AsyncDisposableBaseTest
{
    [Fact]
    public void DisposeShouldRunOnlySyncPart()
    {
        // arrange
        var target = new RecordingDisposable();

        // act
        target.Dispose();

        // assert
        target.Log.Should().Equal("Dispose(True)");
    }

    [Fact]
    public async Task DisposeAsyncShouldRunAsyncPartThenSyncPart()
    {
        // arrange
        var target = new RecordingDisposable();

        // act
        await target.DisposeAsync();

        // assert
        target.Log.Should().Equal("DisposeAsyncCore", "Dispose(False)");
    }

    // Nested types

    private sealed class RecordingDisposable : AsyncDisposableBase
    {
        public List<string> Log { get; } = [];

        protected override async ValueTask DisposeAsyncCore()
        {
            await Task.Yield();
            Log.Add(nameof(DisposeAsyncCore));
        }

        protected override void Dispose(bool disposing)
            => Log.Add($"Dispose({disposing})");
    }
}
