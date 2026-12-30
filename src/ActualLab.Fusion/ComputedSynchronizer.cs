using ActualLab.Collections.Slim;
using ActualLab.Fusion.Client;
using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.Client.Interception;
using ActualLab.Fusion.Interception;
using ActualLab.Fusion.Internal;
using ActualLab.Rpc;

namespace ActualLab.Fusion;

/// <summary>
/// Provides synchronization logic for <see cref="Computed"/> instances,
/// ensuring remote computed values are synchronized before use.
/// </summary>
public abstract class ComputedSynchronizer
{
    internal static readonly AsyncLocal<ComputedSynchronizer?> CurrentLocal = new();

    public static ComputedSynchronizer Default { get; set; } = Safe.Instance;
    public static ComputedSynchronizer DefaultCurrent { get; set; } = None.Instance;

    public static ComputedSynchronizer Current {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => CurrentLocal.Value ?? DefaultCurrent;
        internal set => CurrentLocal.Value = value;
    }

    public int MaxUpdateCountOnSynchronize { get; init; }

    public ComputedSynchronizerScope Activate()
        => new(this);

    public virtual bool IsSynchronized(Computed computed)
    {
        switch (computed) {
            case IHasSynchronizationTarget { SynchronizationTarget: { } target }:
                return IsSynchronized(target);
            case IStateBoundComputed stateBoundComputed:
                return stateBoundComputed.State.IsSynchronized(this);
            case IRemoteComputed remoteComputed:
                return IsSynchronized(remoteComputed);
        }

        // Computed is a regular computed instance
        return AreDependenciesSynchronized(computed);
    }

    public virtual Task WhenSynchronized(Computed computed, CancellationToken cancellationToken)
    {
        switch (computed) {
            case IHasSynchronizationTarget { SynchronizationTarget: { } target }:
                return WhenSynchronized(target, cancellationToken);
            case IStateBoundComputed stateBoundComputed:
                return stateBoundComputed.State.WhenSynchronized(this, cancellationToken);
            case IRemoteComputed remoteComputed:
                return WhenSynchronized(remoteComputed, cancellationToken);
        }

        // Computed is a regular computed instance
        return WhenDependenciesSynchronized(computed, cancellationToken);
    }

    public async ValueTask<Computed> Synchronize(Computed computed, CancellationToken cancellationToken)
    {
        for (var updateCount = 0;; updateCount++) {
            var whenSynchronized = WhenSynchronized(computed, cancellationToken);
            await whenSynchronized.ConfigureAwait(false);
            if (computed.IsConsistent() || updateCount >= MaxUpdateCountOnSynchronize)
                return computed;

            computed = await computed.UpdateUntyped(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<Computed> Synchronize(Task<Computed> computedTask, CancellationToken cancellationToken)
    {
        var computed = await computedTask.ConfigureAwait(false);
        for (var updateCount = 0;; updateCount++) {
            var whenSynchronized = WhenSynchronized(computed, cancellationToken);
            await whenSynchronized.ConfigureAwait(false);
            if (computed.IsConsistent() || updateCount >= MaxUpdateCountOnSynchronize)
                return computed;

            computed = await computed.UpdateUntyped(cancellationToken).ConfigureAwait(false);
        }
    }

    public abstract bool IsSynchronized(IRemoteComputed computed);
    public abstract Task WhenSynchronized(IRemoteComputed computed, CancellationToken cancellationToken);

    // Protected/internal methods

    // Checks computed's dependencies as if it were a regular computed instance, i.e. even if it's state-bound
    protected internal virtual bool AreDependenciesSynchronized(Computed computed)
    {
        var targets = ArrayBuffer<Computed>.Lease(false);
        try {
            CopySynchronizationTargetsTo(computed, ref targets);
            foreach (var target in targets)
                if (!IsSynchronized(target))
                    return false;

            return true;
        }
        finally {
            targets.Release();
        }
    }

    protected internal virtual Task WhenDependenciesSynchronized(Computed computed, CancellationToken cancellationToken)
    {
        var targets = ArrayBuffer<Computed>.Lease(false);
        var taskBuffer = ArrayBuffer<Task>.Lease(false);
        CancellationTokenSource? cts = null;
        try {
            CopySynchronizationTargetsTo(computed, ref targets);
            var isSynchronized = true;
            foreach (var target in targets)
                if (!IsSynchronized(target)) {
                    isSynchronized = false;
                    break;
                }
            if (isSynchronized)
                return Task.CompletedTask;

            // The waits get the linked token, so the ones abandoned on invalidation are unregistered
            cts = cancellationToken.CreateLinkedTokenSource();
            foreach (var target in targets) {
                var whenSynchronized = WhenSynchronized(target, cts.Token);
                if (!whenSynchronized.IsCompletedSuccessfully)
                    taskBuffer.Add(whenSynchronized);
            }
            var whenAllSynchronized = taskBuffer.Count switch {
                0 => Task.CompletedTask,
                1 => taskBuffer[0],
                _ => Task.WhenAll(taskBuffer.ToArray()),
            };
            if (whenAllSynchronized.IsCompleted)
                return whenAllSynchronized;

            var result = WhenSynchronizedOrInvalidated(whenAllSynchronized, computed, cts);
            cts = null; // Owned by WhenSynchronizedOrInvalidated now
            return result;
        }
        finally {
            cts?.CancelAndDisposeSilently();
            taskBuffer.Release();
            targets.Release();
        }
    }

    // Private methods

    // A remote dependency that gets invalidated while unsynchronized stays so until something recomputes it,
    // so waiting for it past the invalidation of computed would hang; callers like Synchronize update instead.
    private static async Task WhenSynchronizedOrInvalidated(
        Task whenSynchronized, Computed computed, CancellationTokenSource cts)
    {
        try {
            var whenInvalidated = computed.WhenInvalidated(cts.Token);
            var completedTask = await Task.WhenAny(whenSynchronized, whenInvalidated).ConfigureAwait(false);
            await completedTask.ConfigureAwait(false);
        }
        finally {
            cts.CancelAndDisposeSilently();
        }
    }

    // Collects the non-regular computed instances reachable from computed through regular ones, each once:
    // regular computed instances are synchronized iff all of them are.
    private static void CopySynchronizationTargetsTo(Computed computed, ref ArrayBuffer<Computed> buffer)
    {
        var pending = ArrayBuffer<Computed>.Lease(false);
        try {
            computed.CopyDependenciesTo(ref pending);
            // Direct dependencies are distinct, so the visited set is needed only once a regular one is expanded
            var directCount = pending.Count;
            HashSet<Computed>? visited = null;
            for (var i = 0; i < pending.Count; i++) {
                var dependency = pending[i];
                if (i >= directCount && !visited!.Add(dependency))
                    continue;

                if (IsRegular(dependency)) {
                    if (visited is null) {
                        visited = new HashSet<Computed>(ReferenceEqualityComparer<Computed>.Instance) { computed };
                        for (var j = 0; j < directCount; j++)
                            visited.Add(pending[j]);
                    }
                    dependency.CopyDependenciesTo(ref pending);
                }
                else
                    buffer.Add(dependency);
            }
        }
        finally {
            pending.Release();
        }
    }

    private static bool IsRegular(Computed computed)
        => computed is not (
            IHasSynchronizationTarget { SynchronizationTarget: not null }
            or IStateBoundComputed
            or IRemoteComputed);

    // Nested types

    /// <summary>
    /// A no-op synchronizer that considers all computed values as synchronized.
    /// </summary>
    public sealed class None : ComputedSynchronizer
    {
        public static None Instance { get; } = new();

        public override bool IsSynchronized(Computed computed)
            => true;
        public override bool IsSynchronized(IRemoteComputed computed)
            => true;

        public override Task WhenSynchronized(Computed computed, CancellationToken cancellationToken)
            => Task.CompletedTask;
        public override Task WhenSynchronized(IRemoteComputed computed, CancellationToken cancellationToken)
            => Task.CompletedTask;

        protected internal override bool AreDependenciesSynchronized(Computed computed)
            => true;
        protected internal override Task WhenDependenciesSynchronized(Computed computed, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    /// <summary>
    /// A synchronizer that waits for remote computed values to be fully synchronized.
    /// </summary>
    public sealed class Precise : ComputedSynchronizer
    {
        public static Precise Instance { get; set; } = new();

        public Precise()
            => MaxUpdateCountOnSynchronize = 1;

        public override bool IsSynchronized(IRemoteComputed computed)
            => computed.WhenSynchronized.IsCompletedSuccessfully;

        public override Task WhenSynchronized(IRemoteComputed computed, CancellationToken cancellationToken)
            => computed.WhenSynchronized.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// A synchronizer that considers remote computed values as synchronized in certain
    /// conditions (e.g., when disconnected or when cache has a hit-to-call delayer).
    /// </summary>
    public class Safe : ComputedSynchronizer
    {
        public static Safe Instance { get; set; } = new();

        private int _assumeSynchronized;

        public bool AssumeSynchronizedWhenDisconnected { get; init; } = true;
        public bool AssumeSynchronizedWhenRemoteComputedCacheHasHitToCallDelayer { get; init; } = true;
        public Func<IRemoteComputed, TimeSpan?>? MaxSynchronizeDurationProvider { get; init; } = static _ => TimeSpan.FromSeconds(5);

        public bool AssumeSynchronized {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Volatile.Read(ref _assumeSynchronized) != 0;
            set => Volatile.Write(ref _assumeSynchronized, value ? 1 : 0);
        }

        public Safe()
            => MaxUpdateCountOnSynchronize = 1;

        public override bool IsSynchronized(IRemoteComputed computed)
        {
            if (computed.WhenSynchronized.IsCompletedSuccessfully)
                return true;
            if (AssumeSynchronized)
                return true;
            if (AssumeSynchronizedWhenRemoteComputedCacheHasHitToCallDelayer && RemoteComputedCache.HitToCallDelayer is not null)
                return true;
            if (AssumeSynchronizedWhenDisconnected && !GetPeer(computed).ConnectionState.Value.IsConnected())
                return true;

            return false;
        }

        public override Task WhenSynchronized(IRemoteComputed computed, CancellationToken cancellationToken)
        {
            if (IsSynchronized(computed))
                return Task.CompletedTask;

            var whenSynchronized = computed.WhenSynchronized;
            if (whenSynchronized.IsCompleted)
                return whenSynchronized;
            return MaxSynchronizeDurationProvider?.Invoke(computed) is { } maxSynchronizeDuration
                ? WhenSynchronizedAsync(whenSynchronized, maxSynchronizeDuration, cancellationToken)
                : whenSynchronized.WaitAsync(cancellationToken);

            static async Task WhenSynchronizedAsync(Task whenSynchronized, TimeSpan maxSynchronizeDuration, CancellationToken cancellationToken)
            {
                var cts = cancellationToken.CreateLinkedTokenSource();
                try {
                    var delayTask = maxSynchronizeDuration >= TimeSpan.Zero
                        ? Task.Delay(maxSynchronizeDuration, cts.Token)
                        : Task.CompletedTask;
                    var completedTask = await Task.WhenAny(whenSynchronized, delayTask).ConfigureAwait(false);
                    await completedTask.ConfigureAwait(false);
                }
                finally {
                    cts.CancelAndDisposeSilently();
                }
            }
        }

        // Private methods

        private static RpcPeer GetPeer(IRemoteComputed computed)
        {
            var input = (ComputeMethodInput)computed.Input;
            var function = (RemoteComputeMethodFunction)input.Function;
            return function.RpcMethodDef.RouteOutboundCall(input.Invocation.Arguments);
        }
    }
}
