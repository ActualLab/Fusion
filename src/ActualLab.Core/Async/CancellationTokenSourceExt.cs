namespace ActualLab.Async;

/// <summary>
/// Extension methods for <see cref="CancellationTokenSource"/>.
/// </summary>
public static class CancellationTokenSourceExt
{
    private static readonly TimeSpan MaxDisposeDelay = TimeSpan.FromSeconds(10);

#if USE_UNSAFE_ACCESSORS
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_disposed")]
    private static extern ref bool IsDisposedGetter(CancellationTokenSource @this);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_IsCancellationCompleted")]
    private static extern bool IsCancellationCompletedGetter(CancellationTokenSource @this);
#else
    private static readonly Func<CancellationTokenSource, bool> IsDisposedGetter;
    private static readonly Func<CancellationTokenSource, bool> IsCancellationCompletedGetter;

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "See DynamicDependency below")]
    [UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "See DynamicDependency below")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(CancellationTokenSource))]
    static CancellationTokenSourceExt()
    {
        var tCts = typeof(CancellationTokenSource);
        var fIsDisposed =
            tCts.GetField("_disposed", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? tCts.GetField("m_disposed", BindingFlags.Instance | BindingFlags.NonPublic);
        IsDisposedGetter = fIsDisposed!.GetGetter<CancellationTokenSource, bool>().Func;
        var mIsCancellationCompleted = tCts
            .GetProperty("IsCancellationCompleted", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetGetMethod(nonPublic: true);
        IsCancellationCompletedGetter = mIsCancellationCompleted is null
            ? static _ => true // Disposes right away
            : (Func<CancellationTokenSource, bool>)mIsCancellationCompleted
                .CreateDelegate(typeof(Func<CancellationTokenSource, bool>));
    }
#endif

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsDisposed(this CancellationTokenSource cancellationTokenSource)
        => IsDisposedGetter(cancellationTokenSource);

    // Dispose drops the callbacks that Cancel hasn't started yet, so when Cancel is still running
    // on another thread (or up the stack), the disposal is postponed until it completes
    public static void CancelAndDisposeSilently(this CancellationTokenSource? cancellationTokenSource)
    {
        if (cancellationTokenSource is null)
            return;

        cancellationTokenSource.CancelSilently();
        if (!cancellationTokenSource.IsCancellationRequested || IsCancellationCompletedGetter(cancellationTokenSource))
            cancellationTokenSource.DisposeSilently();
        else {
            using var _1 = ExecutionContextExt.TrySuppressFlow(); // It may outlive the caller
            _ = DisposeWhenCancellationCompleted(cancellationTokenSource);
        }
    }

    public static void CancelSilently(this CancellationTokenSource? cancellationTokenSource)
    {
        if (cancellationTokenSource is null)
            return;

        try {
            if (cancellationTokenSource.IsCancellationRequested || IsDisposedGetter(cancellationTokenSource))
                return;

            cancellationTokenSource.Cancel();
        }
        catch {
            // Intended
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DisposeSilently(this CancellationTokenSource? cancellationTokenSource)
    {
        if (cancellationTokenSource is null)
            return;

        try {
            cancellationTokenSource.Dispose();
        }
        catch {
            // Intended
        }
    }

    // Private methods

    // Gives up after MaxDisposeDelay and leaves the source to GC: a callback may hang, and CancelAsync
    // never marks the cancellation of a source w/o callbacks as completed
    private static async Task DisposeWhenCancellationCompleted(CancellationTokenSource cancellationTokenSource)
    {
        var startedAt = CpuTimestamp.Now;
        do {
            await TickSource.Default.WhenNextTick().ConfigureAwait(false);
            if (IsCancellationCompletedGetter(cancellationTokenSource)) {
                cancellationTokenSource.DisposeSilently();
                return;
            }
        } while (startedAt.Elapsed < MaxDisposeDelay);
    }
}
