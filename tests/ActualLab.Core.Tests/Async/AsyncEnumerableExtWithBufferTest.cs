namespace ActualLab.Tests.Async;

public class AsyncEnumerableExtWithBufferTest
{
    [Fact]
    public async Task WithBufferShouldYieldAllItemsInOrder()
    {
        // arrange
        var source = Enumerable.Range(0, 20).ToAsyncEnumerable();

        // act
        var items = await source.WithBuffer(4).ToListAsync();
        var itemsWithOptions = await source.WithBuffer(new BoundedChannelOptions(3)).ToListAsync();

        // assert
        items.Should().Equal(Enumerable.Range(0, 20));
        itemsWithOptions.Should().Equal(Enumerable.Range(0, 20));
    }

    [Fact]
    public void WithBufferShouldReturnSourceForNonPositiveSize()
    {
        // arrange
        var source = Enumerable.Range(0, 3).ToAsyncEnumerable();

        // act
        var buffered = source.WithBuffer(0);

        // assert
        buffered.Should().BeSameAs(source);
    }

    [Fact]
    public async Task WithBufferShouldReadAheadUpToBufferSize()
    {
        // arrange
        var producedCount = 0;
        var buffered = Produce().WithBuffer(2, allowSynchronousContinuations: false);

        // act
        await using var enumerator = buffered.GetAsyncEnumerator();
        await enumerator.MoveNextAsync();
        var first = enumerator.Current;
        await TestExt.When(() => Volatile.Read(ref producedCount).Should().BeGreaterThanOrEqualTo(3),
            TimeSpan.FromSeconds(5));

        // assert
        first.Should().Be(0);
        Volatile.Read(ref producedCount).Should().BeLessThanOrEqualTo(4,
            "1 item is read, 2 are buffered, and 1 waits for buffer space");
        return;

        async IAsyncEnumerable<int> Produce()
        {
            for (var i = 0; i < 10; i++) {
                await Task.Yield();
                Interlocked.Increment(ref producedCount);
                yield return i;
            }
        }
    }
}
