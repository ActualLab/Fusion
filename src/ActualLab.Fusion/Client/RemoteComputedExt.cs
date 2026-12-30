using ActualLab.Fusion.Client.Internal;

namespace ActualLab.Fusion.Client;

/// <summary>
/// Extension methods for <see cref="IRemoteComputed"/>.
/// </summary>
public static class RemoteComputedExt
{
    // We don't want the methods below to be declared in generic RemoteComputed<T> class (AOT perf issue),
    // that's why they are extension methods.

    public static bool BindToCall(this IRemoteComputed computed, RpcOutboundComputeCall call)
    {
        if (computed.CallSource.TrySetResult(call)) {
            computed.BindWhenInvalidatedToCall(call);
            return true;
        }

        const string reason =
            $"<FusionRpc>.{nameof(BindToCall)}: {nameof(RpcOutboundComputeCall)} is already bound";
        call.SetInvalidated(true, reason);
        return false;
    }

    public static bool BindToCallFromOnInvalidated(this IRemoteComputed computed)
    {
        if (computed.CallSource.TrySetResult(null))
            return true;

        var boundCall = computed.WhenCallBound.GetAwaiter().GetResult();
        if (boundCall is not null && boundCall.TryConsumeHandOff())
            // The call was handed off to a successor computed, and the first invalidation
            // after the hand-off is the displaced predecessor's - it must not invalidate the
            // shared call, otherwise the successor would be born invalidated. Consuming the
            // marker keeps later invalidations (the successor's own) cleaning up the call
            // (audit item 16).
            return false;

        const string reason =
            $"<FusionRpc>.{nameof(BindToCall)}: associated {nameof(IRemoteComputed)} is already invalidated";
        boundCall?.SetInvalidated(true, reason);
        return false;
    }

    public static void ChainSynchronizedSourceTo(this IRemoteComputed predecessor, IRemoteComputed successor)
    {
        // Completes predecessor's SynchronizedSource once successor synchronizes, so a computed
        // superseded via a serve-stale branch still ends up "synchronized" once any of its
        // successors confirms against the server (audit item 17).
        if (predecessor.WhenSynchronized.IsCompleted)
            return;

        var source = predecessor.SynchronizedSource;
        using var _1 = ExecutionContextExt.TrySuppressFlow(); // The continuation doesn't need the caller's context
        _ = successor.WhenSynchronized.ContinueWith(
            _ => source.TrySetResult(),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public static void BindWhenInvalidatedToCall(this IRemoteComputed computed, RpcOutboundComputeCall call)
    {
        var whenInvalidated = call.WhenInvalidated;
        if (whenInvalidated.IsCompleted) {
            // No call (call prepare error - e.g. if there is no such RPC service),
            // or the call result is already invalidated
            var invalidationSource = new InvalidationSource(whenInvalidated.GetAwaiter().GetResult());
            computed.Invalidate(immediately: true, invalidationSource);
            return;
        }

        // The peer holds the call until it's invalidated, so the call must reference the computed weakly,
        // and the flow is suppressed, since the caller's context may reference the computed too
        using var _1 = ExecutionContextExt.TrySuppressFlow();
        _ = whenInvalidated.ContinueWith(
            static (task, state) => {
                var invalidationSource = new InvalidationSource(task.GetAwaiter().GetResult());
                if (((WeakReference<Computed>)state!).TryGetTarget(out var target))
                    target.Invalidate(immediately: true, invalidationSource);
            },
            computed.WeakRef,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // Internal methods

    internal static void ReleaseCallFromFinalizer(this IRemoteComputed computed)
    {
        var whenCallBound = computed.WhenCallBound;
        if (!whenCallBound.IsCompletedSuccessfully || whenCallBound.GetAwaiter().GetResult() is not { } call)
            return;

        // SetInvalidated takes the call's lock and sends $sys.Cancel, which must not block the finalizer thread
        ThreadPool.UnsafeQueueUserWorkItem(
            static state => {
                const string reason =
                    $"<FusionRpc>.{nameof(ReleaseCallFromFinalizer)}: {nameof(IRemoteComputed)} is garbage collected";
                var call = (RpcOutboundComputeCall)state!;
                try {
                    call.SetInvalidated(true, reason);
                }
                catch (Exception e) {
                    // An unhandled exception would terminate the process here
                    StaticLog.For(typeof(RemoteComputedExt)).LogError(e, "Failed to release call {Call}", call);
                }
            }, call);
    }
}
