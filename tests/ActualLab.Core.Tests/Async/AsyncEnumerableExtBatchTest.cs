namespace ActualLab.Tests.Async;

public class AsyncEnumerableExtBatchTest
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(0.1);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private readonly ManualClock _clock = new();
    private readonly Channel<int> _source = Channel.CreateUnbounded<int>();
    private int _writtenCount;
    private int _processedCount;

    [Fact]
    public async Task ShouldReleaseItemsOfWindowAtOnce()
    {
        // arrange
        var enumerator = NewBatchedAndFlattened(10).GetAsyncEnumerator();

        // act & assert
        var whenMoved = enumerator.MoveNextAsync().AsTask();
        _clock.Advance(0.03); // The window starts from the first item
        Write(1);
        await _clock.WhenDelayed(0.13);
        _clock.Advance(0.06);
        Write(2, 3);
        await WhenProcessed();
        _clock.Advance(0.039);
        whenMoved.IsCompleted.Should().BeFalse();

        _clock.Advance(0.001);
        await AssertReleased(enumerator, whenMoved, 1, 2, 3);

        whenMoved = enumerator.MoveNextAsync().AsTask();
        _clock.Advance(0.07);
        Write(4);
        await _clock.WhenDelayed(0.3);
        _clock.Advance(0.1);
        await AssertReleased(enumerator, whenMoved, 4);
    }

    [Fact]
    public async Task ShouldReleaseFullBatchRightAway()
    {
        // arrange
        var enumerator = NewBatchedAndFlattened(3).GetAsyncEnumerator();
        Write(1, 2, 3, 4);

        // act & assert
        await AssertReleased(enumerator, enumerator.MoveNextAsync().AsTask(), 1, 2, 3);

        var whenMoved = enumerator.MoveNextAsync().AsTask();
        await _clock.WhenDelayed(0.1);
        whenMoved.IsCompleted.Should().BeFalse();
        _clock.Advance(0.1);
        await AssertReleased(enumerator, whenMoved, 4);
    }

    [Fact]
    public async Task ShouldLimitDelayWhenSourceNeverWaits()
    {
        // arrange
        var enumerator = Produce().BatchAndFlatten(NewOptions(100)).GetAsyncEnumerator();

        // act & assert
        await AssertReleased(enumerator, enumerator.MoveNextAsync().AsTask(), 0, 1, 2);
        await AssertReleased(enumerator, enumerator.MoveNextAsync().AsTask(), 3, 4, 5);
        return;

#pragma warning disable CS1998
        async IAsyncEnumerable<int> Produce()
#pragma warning restore CS1998
        {
            for (var i = 0;; i++) {
                _clock.Advance(0.05);
                yield return i;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShouldReleaseLastItemsWhenSourceEnds(bool mustFail)
    {
        // arrange
        var enumerator = NewBatchedAndFlattened(10).GetAsyncEnumerator();
        var whenMoved = enumerator.MoveNextAsync().AsTask();
        Write(1, 2);
        await _clock.WhenDelayed(0.1);

        // act
        _source.Writer.Complete(mustFail ? new InvalidOperationException("The source failed.") : null);

        // assert
        await AssertReleased(enumerator, whenMoved, 1, 2);
        var moveNext = () => enumerator.MoveNextAsync().AsTask();
        if (mustFail)
            await moveNext.Should().ThrowAsync<InvalidOperationException>().WithMessage("The source failed.");
        else
            (await moveNext()).Should().BeFalse();
    }

    [Fact]
    public async Task ShouldHandleEmptySource()
    {
        // arrange
        _source.Writer.Complete();

        // act
        var items = await NewBatchedAndFlattened(10).ToListAsync();

        // assert
        items.Should().BeEmpty();
    }

    [Fact]
    public async Task ShouldYieldAllItemsInOrderWithRealClock()
    {
        // act
        var items = await Produce().BatchAndFlatten(new(7, TimeSpan.FromMilliseconds(5))).ToListAsync();

        // assert
        items.Should().Equal(Enumerable.Range(0, 200));
        return;

        async IAsyncEnumerable<int> Produce()
        {
            for (var i = 0; i < 200; i++) {
                if (i % 10 == 0)
                    await Task.Delay(i % 20);
                yield return i;
            }
        }
    }

    [Fact]
    public async Task ShouldThrowOnCancellation()
    {
        // arrange
        using var cts = new CancellationTokenSource();
        var enumerator = NewBatchedAndFlattened(10).GetAsyncEnumerator(cts.Token);
        var whenMoved = enumerator.MoveNextAsync().AsTask();
        Write(1);
        await _clock.WhenDelayed(0.1);

        // act
        cts.Cancel();

        // assert
        var getResult = () => whenMoved.WaitAsync(TestTimeout);
        await getResult.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task ShouldStopWaitingSourceOnDispose()
    {
        // arrange
        var isStopped = false;
        var enumerator = Produce().BatchAndFlatten(NewOptions(10)).GetAsyncEnumerator();
        var whenMoved = enumerator.MoveNextAsync().AsTask();
        await _clock.WhenDelayed(0.1);
        _clock.Advance(0.1);
        await AssertReleased(enumerator, whenMoved, 1);

        // act
        await enumerator.DisposeAsync().AsTask().WaitAsync(TestTimeout);

        // assert
        isStopped.Should().BeTrue();
        return;

        async IAsyncEnumerable<int> Produce([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            try {
                yield return 1;

                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally {
                isStopped = true;
            }
        }
    }

    [Fact]
    public async Task BatchShouldReturnIndependentArraysOfExactSize()
    {
        // arrange
        var enumerator = NewSource().Batch(NewOptions(3)).GetAsyncEnumerator();
        Write(1, 2, 3, 4);

        // act
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        var batch1 = enumerator.Current;
        var whenMoved = enumerator.MoveNextAsync().AsTask();
        await _clock.WhenDelayed(0.1);
        _clock.Advance(0.1);
        (await whenMoved.WaitAsync(TestTimeout)).Should().BeTrue();
        var batch2 = enumerator.Current;
        _source.Writer.Complete();

        // assert
        batch1.Should().Equal(1, 2, 3);
        batch2.Should().Equal(4);
        (await enumerator.MoveNextAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task BatchShouldThrowSourceErrorAfterLastBatch()
    {
        // arrange
        var enumerator = NewSource().Batch(NewOptions(10)).GetAsyncEnumerator();
        Write(1, 2);
        _source.Writer.Complete(new InvalidOperationException("The source failed."));

        // act & assert
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        enumerator.Current.Should().Equal(1, 2);
        var moveNext = () => enumerator.MoveNextAsync().AsTask();
        await moveNext.Should().ThrowAsync<InvalidOperationException>().WithMessage("The source failed.");
    }

    [Fact]
    public async Task FlattenShouldConcatenateSequences()
    {
        // arrange
        int[][] arrays = [[1, 2], [], [3]];

        // act
        var fromArrays = await arrays.ToAsyncEnumerable().Flatten().ToListAsync();
        var fromLists = await arrays.Select(x => x.ToList()).ToAsyncEnumerable().Flatten().ToListAsync();
        var fromAsync = await arrays.Select(x => x.ToAsyncEnumerable()).ToAsyncEnumerable().Flatten().ToListAsync();
        var fromBatches = await arrays[0].ToAsyncEnumerable().Batch(new(1, MaxDelay)).Flatten().ToListAsync();

        // assert
        fromArrays.Should().Equal(1, 2, 3);
        fromLists.Should().Equal(1, 2, 3);
        fromAsync.Should().Equal(1, 2, 3);
        fromBatches.Should().Equal(1, 2);
    }

    [Fact]
    public async Task ShouldReleaseItemsOneByOneWithZeroDelay()
    {
        // arrange
        int[] items = [1, 2, 3];

        // act
        var batches = await items.ToAsyncEnumerable().Batch(NewOptions(10) with { MaxDelay = TimeSpan.Zero }).ToListAsync();

        // assert
        batches.Select(x => x.Length).Should().Equal(1, 1, 1);
    }

    [Fact]
    public async Task ShouldGrowBufferUpToMaxSize()
    {
        // arrange
        var items = Enumerable.Range(0, 250).ToArray();

        // act
        var batches = await items.ToAsyncEnumerable().Batch(NewOptions(100)).ToListAsync();

        // assert
        batches.Select(x => x.Length).Should().Equal(100, 100, 50);
        batches.SelectMany(x => x).Should().Equal(items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShouldStopSourceProperlyWhenDelayFails(bool mustFailSynchronously)
    {
        // arrange
        _clock.MustFailSynchronously = mustFailSynchronously;
        _clock.DelayError = new InvalidOperationException("The delay failed.");
        var source = new TestSource();

        // act
        var getItems = () => source.BatchAndFlatten(NewOptions(10)).ToListAsync().AsTask().WaitAsync(TestTimeout);

        // assert
        await getItems.Should().ThrowAsync<InvalidOperationException>().WithMessage("The delay failed.");
        source.IsDisposed.Should().BeTrue();
        source.IsDisposedWhileMoving.Should().BeFalse();
    }

    [Fact]
    public async Task ShouldReportDelayErrorWhenSourceHasNextItem()
    {
        // arrange
        _clock.DelayError = new InvalidOperationException("The delay failed.");
        _clock.Delaying = () => Write(2); // So both tasks are completed when the reader starts to wait for them
        Write(1);

        // act
        var getItems = () => NewBatchedAndFlattened(2).ToListAsync().AsTask().WaitAsync(TestTimeout);

        // assert
        await getItems.Should().ThrowAsync<InvalidOperationException>().WithMessage("The delay failed.");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ShouldStopOnCancellationInTheMiddleOfBatch(bool useSameToken, bool mustCancelArgument)
    {
        // arrange
        using var argumentCts = new CancellationTokenSource();
        using var enumeratorCts = new CancellationTokenSource();
        var enumeratorToken = useSameToken ? argumentCts.Token : enumeratorCts.Token;
        var items = NewSource().BatchAndFlatten(NewOptions(2), argumentCts.Token);
        var enumerator = items.GetAsyncEnumerator(enumeratorToken);
        Write(1, 2, 3);
        (await enumerator.MoveNextAsync()).Should().BeTrue();

        // act
        (mustCancelArgument || useSameToken ? argumentCts : enumeratorCts).Cancel();

        // assert
        var getRest = async () => {
            while (await enumerator.MoveNextAsync())
                enumerator.Current.Should().Be(2); // Only the items of the current batch may be still returned
        };
        await getRest.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShouldStopOnCancellationBeforeFirstItem(bool useBatchAndFlatten)
    {
        // arrange
        using var cts = new CancellationTokenSource();
        var whenCompleted = useBatchAndFlatten
            ? NewSource().BatchAndFlatten(NewOptions(2), cts.Token).ToListAsync().AsTask()
            : (Task)NewSource().Batch(NewOptions(2), cts.Token).ToListAsync().AsTask();

        // act
        cts.Cancel();

        // assert
        var getResult = () => whenCompleted.WaitAsync(TestTimeout);
        await getResult.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task BatchShouldStopSourceOnDispose()
    {
        // arrange
        var source = new TestSource();
        var enumerator = source.Batch(NewOptions(10)).GetAsyncEnumerator();
        var whenMoved = enumerator.MoveNextAsync().AsTask();
        await _clock.WhenDelayed(0.1);
        _clock.Advance(0.1);
        (await whenMoved.WaitAsync(TestTimeout)).Should().BeTrue();
        enumerator.Current.Should().Equal(1);

        // act
        await enumerator.DisposeAsync().AsTask().WaitAsync(TestTimeout);

        // assert
        source.IsDisposed.Should().BeTrue();
        source.IsDisposedWhileMoving.Should().BeFalse();
    }

    [Fact]
    public async Task ShouldThrowErrorOfSourceWithoutItems()
    {
        // arrange
        _source.Writer.Complete(new InvalidOperationException("The source failed."));

        // act
        var getItems = () => NewBatchedAndFlattened(2).ToListAsync().AsTask().WaitAsync(TestTimeout);

        // assert
        await getItems.Should().ThrowAsync<InvalidOperationException>().WithMessage("The source failed.");
    }

    [Fact]
    public async Task ShouldAcceptLongestDelay()
    {
        // arrange
        Write(1, 2);
        _source.Writer.Complete();
        var options = new BatchOptions(2, TimeSpan.FromMilliseconds(int.MaxValue));

        // act
        var items = await NewSource().BatchAndFlatten(options).ToListAsync().AsTask().WaitAsync(TestTimeout);

        // assert
        items.Should().Equal(1, 2);
    }

    [Fact]
    public async Task ShouldThrowSourceDisposalError()
    {
        // arrange
        var source = new TestSource() { MustFailToDispose = true };
        var enumerator = source.BatchAndFlatten(NewOptions(1)).GetAsyncEnumerator();
        (await enumerator.MoveNextAsync()).Should().BeTrue();

        // act
        var dispose = () => enumerator.DisposeAsync().AsTask().WaitAsync(TestTimeout);

        // assert
        await dispose.Should().ThrowAsync<InvalidOperationException>().WithMessage("The disposal failed.");
    }

    [Fact]
    public async Task ShouldStopSourceWhenCancellationCallbackThrows()
    {
        // arrange
        var source = new TestSource() { MustThrowOnCancel = true };
        var enumerator = source.BatchAndFlatten(NewOptions(10)).GetAsyncEnumerator();
        var whenMoved = enumerator.MoveNextAsync().AsTask();
        await _clock.WhenDelayed(0.1);
        _clock.Advance(0.1);
        await AssertReleased(enumerator, whenMoved, 1);

        // act
        await enumerator.DisposeAsync().AsTask().WaitAsync(TestTimeout);

        // assert
        source.IsDisposed.Should().BeTrue();
        source.IsDisposedWhileMoving.Should().BeFalse();
    }

    [Fact]
    public async Task ShouldReleaseTokenSourceWhenSourceCannotStart()
    {
        // arrange
        using var cts = new CancellationTokenSource();
        var source = new TestSource() { MustFailToStart = true };

        // act
        var getItems = () => source.BatchAndFlatten(NewOptions(10)).ToListAsync(cts.Token).AsTask();

        // assert
        await getItems.Should().ThrowAsync<InvalidOperationException>();
        cts.Cancel();
        source.IsCanceled.Should().BeFalse("its token source must be disposed already");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    [InlineData(1, 1L + int.MaxValue)]
    public void ShouldRejectInvalidLimits(int maxSize, long maxDelayMs)
    {
        // act
        var options = new BatchOptions(maxSize, TimeSpan.FromMilliseconds(maxDelayMs));
        var batch = () => NewSource().Batch(options);
        var batchAndFlatten = () => NewSource().BatchAndFlatten(options);

        // assert
        batch.Should().Throw<ArgumentOutOfRangeException>();
        batchAndFlatten.Should().Throw<ArgumentOutOfRangeException>();
    }

    // Private methods

    private BatchOptions NewOptions(int maxSize)
        => new(maxSize, MaxDelay) { Clock = _clock };

    private IAsyncEnumerable<int> NewBatchedAndFlattened(int maxSize)
        => NewSource().BatchAndFlatten(NewOptions(maxSize));

    private async IAsyncEnumerable<int> NewSource([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var item in _source.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false)) {
            yield return item;
            Interlocked.Increment(ref _processedCount); // The consumer wants the next item, so it's done with this one
        }
    }

    private void Write(params int[] items)
    {
        foreach (var item in items)
            _source.Writer.TryWrite(item).Should().BeTrue();
        _writtenCount += items.Length;
    }

    private Task WhenProcessed()
        => TestExt.When(() => Volatile.Read(ref _processedCount).Should().Be(_writtenCount), TestTimeout);

    // Only the first item of a batch may be awaited: the rest must be there already
    private static async Task AssertReleased(IAsyncEnumerator<int> enumerator, Task<bool> whenMoved, params int[] items)
    {
        (await whenMoved.WaitAsync(TestTimeout)).Should().BeTrue();
        enumerator.Current.Should().Be(items[0]);
        foreach (var item in items.Skip(1)) {
            var hasNextTask = enumerator.MoveNextAsync();
            hasNextTask.IsCompleted.Should().BeTrue();
            (await hasNextTask).Should().BeTrue();
            enumerator.Current.Should().Be(item);
        }
    }

    // Nested types

    // Yields 1, and then waits for cancellation
    private sealed class TestSource : IAsyncEnumerable<int>, IAsyncEnumerator<int>
    {
        private readonly TaskCompletionSource<bool> _whenCanceled = TaskCompletionSourceExt.New<bool>();
        private bool _isMoving;

        public bool MustFailToStart { get; init; }
        public bool MustFailToDispose { get; init; }
        public bool MustThrowOnCancel { get; init; }
        public bool IsCanceled { get; private set; }
        public bool IsDisposed { get; private set; }
        public bool IsDisposedWhileMoving { get; private set; }
        public int Current { get; private set; }

        public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            cancellationToken.Register(() => {
                IsCanceled = true;
                _ = Task.Delay(50, CancellationToken.None).ContinueWith(_ => {
                    _isMoving = false;
                    _whenCanceled.TrySetResult(false);
                }, TaskScheduler.Default);
                if (MustThrowOnCancel)
                    throw new InvalidOperationException("The callback failed.");
            });
            return MustFailToStart
                ? throw new InvalidOperationException("The source can't start.")
                : this;
        }

        public ValueTask DisposeAsync()
        {
            IsDisposedWhileMoving = _isMoving;
            IsDisposed = true;
            return MustFailToDispose
                ? throw new InvalidOperationException("The disposal failed.")
                : default;
        }

        public ValueTask<bool> MoveNextAsync()
        {
            if (Current == 0) {
                Current = 1;
                return new(true);
            }

            _isMoving = true;
            return new(_whenCanceled.Task);
        }
    }

    private sealed class ManualClock : MomentClock
    {
        private readonly List<(Moment EndsAt, TaskCompletionSource<Unit> Source)> _delays = new();
        private Moment _now = Moment.EpochStart;

        public Exception? DelayError { get; set; }
        public Action? Delaying { get; set; }
        public bool MustFailSynchronously { get; set; }

        public override Moment Now {
            get {
                lock (_delays)
                    return _now;
            }
        }

        public override Task Delay(TimeSpan dueIn, CancellationToken cancellationToken = default)
        {
            Delaying?.Invoke();
            if (DelayError is { } error)
                return MustFailSynchronously ? throw error : Task.FromException(error);

            if (dueIn <= TimeSpan.Zero)
                return Task.CompletedTask;

            var source = TaskCompletionSourceExt.New<Unit>();
            cancellationToken.Register(() => source.TrySetCanceled(cancellationToken));
            lock (_delays)
                _delays.Add((_now + dueIn, source));
            return source.Task;
        }

        public void Advance(double seconds)
        {
            lock (_delays) {
                _now += TimeSpan.FromSeconds(seconds);
                foreach (var (endsAt, source) in _delays)
                    if (endsAt <= _now)
                        source.TrySetResult(default);
            }
        }

        public Task WhenDelayed(double endsAt)
            => TestExt.When(() => {
                lock (_delays)
                    _delays.Should().Contain(x => x.EndsAt == Moment.EpochStart + TimeSpan.FromSeconds(endsAt));
            }, TestTimeout);
    }
}
