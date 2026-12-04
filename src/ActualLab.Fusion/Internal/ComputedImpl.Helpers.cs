using ActualLab.Collections.Slim;
using ActualLab.Resilience;
using ActualLab.Rpc;

namespace ActualLab.Fusion.Internal;

public static partial class ComputedImpl
{
    // Appends every transitive dependency of computed once, in breadth-first order
    public static void CopyAllDependenciesTo(Computed computed, ref ArrayBuffer<Computed> buffer)
    {
        var dependencies = ArrayBuffer<Computed>.Lease(false);
        try {
            computed.CopyDependenciesTo(ref dependencies);
            if (dependencies.Count == 0)
                return;

            var visited = new HashSet<Computed>(ReferenceEqualityComparer<Computed>.Instance) { computed };
            var startCount = buffer.Count;
            for (var i = startCount;; i++) {
                foreach (var dependency in dependencies)
                    if (visited.Add(dependency))
                        buffer.Add(dependency);
                if (i >= buffer.Count)
                    break;

                dependencies.Count = 0;
                buffer[i].CopyDependenciesTo(ref dependencies);
            }
        }
        finally {
            dependencies.Release();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryUseExisting(Computed? existing, ComputeContext context)
    {
        if (context.CallOptions != 0) // Way less frequent path
            return TryUseExistingWithCallOptions(existing, context);

        // The most frequent path
        if (existing is not { ConsistencyState: ConsistencyState.Consistent })
            return false;

        // Inlined UseExisting(existing, context), but w/o TryCapture (since context.CallOptions == 0)
        context.Computed?.AddDependency(existing);
        existing.RenewTimeouts(false);
        // context.TryCapture(computed);
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryUseExistingWithCallOptions(Computed? existing, ComputeContext context) {
        var callOptions = context.CallOptions;
        var mustGetExisting = callOptions.HasFlag(CallOptions.GetExisting);
        if (existing is null)
            return mustGetExisting;

        var mustInvalidate = callOptions.HasFlag(CallOptions.Invalidate);
        if (mustInvalidate) {
            // CallOptions.Invalidate is:
            // - always paired with CallOptions.GetExisting
            // - never paired with CallOptions.Capture
            if (existing is IHasInvalidationTarget invalidationTarget)
                invalidationTarget.InvalidationTarget?.Invalidate(immediately: false, context.InvalidationSource);
            else
                existing.Invalidate(immediately: false, context.InvalidationSource);
            return true;
        }

        // CallOptions.GetExisting | CallOptions.Capture can be intact from here
        if (mustGetExisting) {
            context.TryCapture(existing);
            existing.RenewTimeouts(false);
            return true;
        }

        // Only CallOptions.Capture can be intact from here

        // The remaining part of this method matches exactly to TryUseExistingFromLock
        if (!existing.IsConsistent())
            return false;

        UseExisting(existing, context);
        return true;
    }

    public static bool TryUseExistingFromLock(Computed? existing, ComputeContext context)
    {
        // We know that:
        // - CallOptions.GetExisting is unused here - it always leads to true in TryUseExisting,
        //   so we simply won't get to this method if it was used
        // - Since CallOptions.Invalidate implies GetExisting, it also can't be used here
        // So the only possible option is CallOptions.Capture
        if (existing is null || !existing.IsConsistent())
            return false;

        UseExisting(existing, context);
        return true;
    }

    public static void UseNew(Computed computed, ComputeContext context)
    {
        context.Computed?.AddDependency(computed);
        computed.RenewTimeouts(true);
        context.TryCapture(computed);
    }

    public static void UseExisting(Computed computed, ComputeContext context)
    {
        context.Computed?.AddDependency(computed);
        computed.RenewTimeouts(false);
        context.TryCapture(computed);
    }

    public static T GetValueOrDefault<T>(Computed<T>? computed, ComputeContext context)
        => computed is null || CallOptions.GetExisting == (context.CallOptions & CallOptions.GetExisting)
            ? default!
            : computed.Value;

    public static object? GetValueOrDefaultUntyped(Computed? computed, ComputeContext context, Type outputType)
        => computed is null || CallOptions.GetExisting == (context.CallOptions & CallOptions.GetExisting)
            ? outputType.GetDefaultValue()!
            : computed.Value;

    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "We assume Task<T> constructors are preserved")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task GetValueOrDefaultAsTask(Computed? computed, ComputeContext context, Type outputType)
        => computed is null || CallOptions.GetExisting == (context.CallOptions & CallOptions.GetExisting)
            ? TaskExt.FromDefaultResult(outputType)
            : computed.GetValuePromise();

    // Recompute of a disposed input never runs its code: it takes ComputedSourceDisposePolicy.ErrorDelay
    // (unless the caller cancels it), and then fails with SourceDisposedException.
    public static async Task<SourceDisposedException> WhenSourceDisposedError(
        ComputedInput input, ILogger log, CancellationToken cancellationToken)
    {
        var requester = Computed.Current;
        await Task.Delay(ComputedSourceDisposePolicy.ErrorDelay, cancellationToken).ConfigureAwait(false);
        var error = Errors.SourceDisposed(input);
        if (requester?.Input.IsDisposed != true)
            log.LogWarning(
                "Disposed {Category} was requested by {Requester}, failing with {ErrorType}",
                input.Category, requester?.Input.Category ?? "<no computed>", error.GetType().Name);
        return error;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task FinalizeAndTryReprocessInternalCancellation(
        string methodName,
        Computed computed,
        Exception error,
        CpuTimestamp startedAt,
        ref int tryIndex,
        ILogger log,
        CancellationToken cancellationToken)
        => FinalizeAndTryReprocessInternalCancellation(
            methodName, computed, error, startedAt, ref tryIndex, log, cancellationToken, default);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Task FinalizeAndTryReprocessInternalCancellation(
        string methodName,
        Computed computed,
        Exception error,
        CpuTimestamp startedAt,
        ref int tryIndex,
        ILogger log,
        CancellationToken primaryCancellationToken,
        CancellationToken secondaryCancellationToken)
    {
        if (error is not OperationCanceledException) {
            // Not a cancellation
            computed.TrySetError(error);
            return SpecialTasks.MustReturn;
        }

        if (primaryCancellationToken.IsCancellationRequested
            || secondaryCancellationToken.IsCancellationRequested
            || error is RpcRerouteException) {
            // !!! Cancellation of our own token & RpcRerouteException always passes through
            computed.Invalidate(immediately: true, InvalidationSource.Cancellation); // Instant invalidation on cancellation
            computed.TrySetError(error);
            return SpecialTasks.MustThrow;
        }

        var cancellationReprocessingOptions = computed.Input.GetComputedOptions().CancellationReprocessing;
        if (++tryIndex > cancellationReprocessingOptions.MaxTryCount
            || startedAt.Elapsed > cancellationReprocessingOptions.MaxDuration) {
            // All of reprocessing attempts are exhauseted
            computed.TrySetError(error);
            return SpecialTasks.MustReturn;
        }

        // If we're here:
        // - it's an internal cancellation (via CT other than the two we got)
        // - we must reprocess it w/ a delay.

        computed.Invalidate(immediately: true, InvalidationSource.Cancellation); // Instant invalidation on cancellation
        computed.TrySetError(error);
        var delay = cancellationReprocessingOptions.RetryDelays[tryIndex];
        log.LogWarning(error,
            "{Method} #{TryIndex} for {Category} was cancelled internally, will retry in {Delay}",
            methodName, tryIndex, computed.Input.Category, delay.ToShortString());
        // Only primaryCancellationToken aborts the delay - linking both per retry isn't worth it:
        // if secondaryCancellationToken fires meanwhile, the next attempt classifies it right away.
        return delay <= TimeSpan.Zero
            ? Task.CompletedTask
            : Task.Delay(delay, primaryCancellationToken);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool FinalizeAndTryReturnComputed(
        Computed computed,
        Exception error,
        CancellationToken cancellationToken)
    {
        if (error is not OperationCanceledException) {
            // Not a cancellation
            computed.TrySetError(error);
            return true;
        }

        // Cancellation
        computed.Invalidate(immediately: true, InvalidationSource.Cancellation); // Instant invalidation on cancellation
        computed.TrySetError(error);
        return !cancellationToken.IsCancellationRequested && error is not RpcRerouteException;
    }
}
