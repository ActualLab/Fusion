namespace ActualLab.Tests.Async;

public class AsyncDisposableAdapterTest
{
    [Fact]
    public async Task ConfiguredAdapterShouldDisposeTarget()
    {
        // arrange
        var target = new DisposeCounter();

        // act
        await using (target.ToAsyncDisposableAdapter().ConfigureAwait(false)) { }

        // assert
        target.DisposeCount.Should().Be(1);
    }

    [Fact]
    public async Task ConfiguredAdapterShouldIgnoreNullTarget()
    {
        // arrange
        var adapter = ((DisposeCounter?)null).ToAsyncDisposableAdapter().ConfigureAwait(false);

        // act
        await adapter.DisposeAsync();

        // assert
        adapter.Target.Should().BeNull();
    }

    // Nested types

    private sealed class DisposeCounter : IAsyncDisposable, IDisposable
    {
        public int DisposeCount;

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return default;
        }

        public void Dispose()
            => DisposeCount++;
    }
}
