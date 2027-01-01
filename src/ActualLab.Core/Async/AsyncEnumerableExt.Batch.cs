using System.Runtime.ExceptionServices;

namespace ActualLab.Async;

public static partial class AsyncEnumerableExt
{
    // Batch

    public static IAsyncEnumerable<T[]> Batch<T>(
        this IAsyncEnumerable<T> source,
        BatchOptions options,
        CancellationToken cancellationToken = default)
    {
        options.Validate();
        return BatchImpl(source, options, cancellationToken);
    }

    // Same as Batch(...).Flatten(), but allocates no arrays. All items of a batch become available at once,
    // so an RpcStream sends them together, as far as its BatchSize and AckAdvance allow that.
    public static IAsyncEnumerable<T> BatchAndFlatten<T>(
        this IAsyncEnumerable<T> source,
        BatchOptions options,
        CancellationToken cancellationToken = default)
    {
        options.Validate();
        return BatchAndFlattenImpl(source, options, cancellationToken);
    }

    // Flatten

    public static async IAsyncEnumerable<T> Flatten<T>(
        this IAsyncEnumerable<IEnumerable<T>> source,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var items in source.WithCancellation(cancellationToken).ConfigureAwait(false))
            foreach (var item in items)
                yield return item;
    }

    public static async IAsyncEnumerable<T> Flatten<T>(
        this IAsyncEnumerable<IAsyncEnumerable<T>> source,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var items in source.WithCancellation(cancellationToken).ConfigureAwait(false))
            await foreach (var item in items.WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return item;
    }

    // Private methods

    private static async IAsyncEnumerable<T[]> BatchImpl<T>(
        IAsyncEnumerable<T> source,
        BatchOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var reader = new BatchReader<T>(source, options, cancellationToken);
        await using var _ = reader.ConfigureAwait(false);

        while (await reader.Read().ConfigureAwait(false))
            yield return reader.Batch.WrittenSpan.ToArray();
    }

    private static async IAsyncEnumerable<T> BatchAndFlattenImpl<T>(
        IAsyncEnumerable<T> source,
        BatchOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var reader = new BatchReader<T>(source, options, cancellationToken);
        await using var _ = reader.ConfigureAwait(false);

        while (await reader.Read().ConfigureAwait(false))
            for (var i = 0; i < reader.Batch.Count; i++)
                yield return reader.Batch[i];
    }

    // Nested types

    /// <summary>
    /// Reads a sequence batch by batch into a single reusable buffer.
    /// </summary>
    private sealed class BatchReader<T> : IAsyncDisposable
    {
        private readonly BatchOptions _options;
        private readonly MomentClock _clock;
        private readonly CancellationToken _cancellationToken;
        private readonly CancellationTokenSource _stopTokenSource;
        private readonly IAsyncEnumerator<T> _enumerator;
        private Task<bool>? _hasNextTask;
        private ExceptionDispatchInfo? _error;
        private bool _isEnded;

        // Valid until the next Read call
        public ArrayPoolBuffer<T> Batch { get; }

        public BatchReader(IAsyncEnumerable<T> source, BatchOptions options, CancellationToken cancellationToken)
        {
            _options = options;
            _clock = options.Clock ?? MomentClockSet.Default.CpuClock;
            _cancellationToken = cancellationToken;
            _stopTokenSource = cancellationToken.CreateLinkedTokenSource();
            try {
                _enumerator = source.GetAsyncEnumerator(_stopTokenSource.Token);
            }
            catch {
                _stopTokenSource.Dispose();
                throw;
            }
            Batch = new ArrayPoolBuffer<T>(Math.Min(16, options.MaxSize));
        }

        public async ValueTask DisposeAsync()
        {
            try {
                // An enumerator can't be disposed while its MoveNextAsync is running
                _stopTokenSource.CancelSilently();
                if (_hasNextTask is not null)
                    await _hasNextTask.SilentAwait(false);
                await _enumerator.DisposeAsync().ConfigureAwait(false);
            }
            finally {
                _stopTokenSource.Dispose();
                Batch.Dispose();
            }
        }

        // Returns false when the source has ended; throws its error only after the items preceding it are returned
        public async ValueTask<bool> Read()
        {
            Batch.Clear();
            Batch.Reset();
            if (!_isEnded)
                await ReadItems().ConfigureAwait(false);
            _cancellationToken.ThrowIfCancellationRequested();
            if (Batch.Count > 0)
                return true;

            _error?.Throw();
            return false;
        }

        // Private methods

        private async ValueTask ReadItems()
        {
            var endsAt = default(Moment);
            var delayTask = (Task?)null;
            var delayTokenSource = (CancellationTokenSource?)null;
            try {
                while (Batch.Count < _options.MaxSize) {
#pragma warning disable MA0040
                    _hasNextTask ??= _enumerator.MoveNextAsync().AsTask();
#pragma warning restore MA0040
                    if (Batch.Count > 0 && !_hasNextTask.IsCompleted) {
                        if (delayTask is null) {
                            delayTokenSource = _cancellationToken.CreateLinkedTokenSource();
                            delayTask = _clock.Delay((endsAt - _clock.Now).Positive(), delayTokenSource.Token);
                        }
                        var completedTask = await Task.WhenAny(delayTask, _hasNextTask).ConfigureAwait(false);
                        if (completedTask == delayTask)
                            await delayTask.ConfigureAwait(false); // It may fail
                        if (!_hasNextTask.IsCompleted)
                            return;
                    }

                    var hasNext = await _hasNextTask.ConfigureAwait(false);
                    _hasNextTask = null;
                    if (!hasNext) {
                        _isEnded = true;
                        return;
                    }

                    Batch.Add(_enumerator.Current);
                    var now = _clock.Now;
                    if (Batch.Count == 1)
                        endsAt = now + _options.MaxDelay;
                    if (now >= endsAt)
                        return;
                }
            }
            catch (Exception e) {
                // _hasNextTask may be still running here, so DisposeAsync has to await it
                _isEnded = true;
                _error = ExceptionDispatchInfo.Capture(e);
            }
            finally {
                delayTokenSource.CancelAndDisposeSilently();
            }
        }
    }
}
