using ActualLab.Fusion.Client.Internal;
using ActualLab.Fusion.Interception;
using ActualLab.Fusion.Internal;
using ActualLab.Rpc.Caching;

namespace ActualLab.Fusion.Client;

#pragma warning disable VSTHRD104, MA0055

/// <summary>
/// Defines the contract for a computed value that is produced via a remote (RPC) call.
/// </summary>
public interface IRemoteComputed : IRegisteredComputed, IHasInvalidationTarget, IDisposable
{
    public AsyncTaskMethodBuilder<RpcOutboundComputeCall?> CallSource { get; }
    public AsyncTaskMethodBuilder SynchronizedSource { get; }
    public Task<RpcOutboundComputeCall?> WhenCallBound { get; }
    public Task WhenSynchronized { get; }
    public RpcCacheEntry? CacheEntry { get; set; }
}

/// <summary>
/// A <see cref="Computed{T}"/> that is populated from a remote RPC compute call
/// and tracks synchronization state with the server.
/// </summary>
public class RemoteComputed<T> : ComputeMethodComputed<T>, IRemoteComputed
{
    public AsyncTaskMethodBuilder<RpcOutboundComputeCall?> CallSource { get; }
    public AsyncTaskMethodBuilder SynchronizedSource { get; }

    public Task<RpcOutboundComputeCall?> WhenCallBound => CallSource.Task;
    public RpcCacheEntry? CacheEntry { get; set; }
    public Task WhenSynchronized => SynchronizedSource.Task;

    // IHasInvalidationTarget
    Computed? IHasInvalidationTarget.InvalidationTarget => null;

    // Called when computed is populated after RPC call
    public RemoteComputed(
        ComputedOptions options,
        ComputeMethodInput input,
        Result output,
        RpcCacheEntry? cacheEntry,
        RpcOutboundComputeCall? call = null)
        : base(options, input, output, true, SkipComputedRegistration.Option)
    {
        CallSource = AsyncTaskMethodBuilderExt.New<RpcOutboundComputeCall?>();
        if (call is not null) {
            CallSource.SetResult(call);
            SynchronizedSource = AlwaysSynchronized.Source;
        }
        else
            SynchronizedSource = AsyncTaskMethodBuilderExt.New();
        CacheEntry = cacheEntry;
        ComputedRegistry.Register(this, WeakRef);

        // This should go after .Register(this)
        if (call is not null)
            this.BindWhenInvalidatedToCall(call);
        StartAutoInvalidation();
    }

    // Runs once nothing references this computed, so nothing needs its call anymore
    ~RemoteComputed()
        => this.ReleaseCallFromFinalizer();

    // Invalidates, since without the call nothing else would ever do that
    public void Dispose()
        => Invalidate(immediately: true, InvalidationSource.ForCurrentLocation());

    // Protected methods

    protected override void OnInvalidated()
    {
        GC.SuppressFinalize(this); // The finalizer releases the call, and the next line does the same
        this.BindToCallFromOnInvalidated();

        // PseudoUnregister triggers the Unregistered event in ComputedRegistry w/o actual unregistration.
        // We have to keep this computed in the registry even after the invalidation,
        // coz otherwise:
        // - Its SynchronizedSource could be "lost" w/o ever transitioning to Completed state.
        //   So we _at least_ must keep it in the registry while its SynchronizedSource isn't completed.
        // - The logic in RemoteComputeMethodFunction.Compute will resort to cache lookup
        //   & produce another unsynchronized computed shortly after.
        //   And we want to avoid an extra cache lookup - even if it's at cost of some extra
        //   RAM consumption.
        if (Options.RemoteComputedCacheMode.IsCacheOrReturnDefault()) { // && !SynchronizedSource.Task.IsCompleted)
            ComputedRegistry.PseudoUnregister(this);
            // The registry holds it weakly, and invalidation drops every other strong reference to it -
            // so the keep-alive timer is what lets the recompute of its dependants find it.
            var keepAliveDuration = ComputedRegistry.Settings.PostInvalidateKeepAliveDurationForRemoteComputedWithCacheOrReturnDefaultCacheMode;
            if (keepAliveDuration > TimeSpan.Zero) {
                var keepAliveSlot = Timeouts.GetKeepAliveSlot(Timeouts.Clock.Now + keepAliveDuration);
                Timeouts.KeepAlive.AddOrUpdate(this, keepAliveSlot);
                return;
            }
        }
        else
            ComputedRegistry.Unregister(this, WeakRef);
        CancelTimeouts();
    }
}
