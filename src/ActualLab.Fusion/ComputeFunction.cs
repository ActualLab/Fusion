using ActualLab.Fusion.Internal;
using ActualLab.Locking;

namespace ActualLab.Fusion;

/// <summary>
/// Defines the contract for a function that produces <see cref="Computed"/> instances.
/// </summary>
public interface IComputeFunction : IHasServices
{
    public FusionHub Hub { get; }
    public Type OutputType { get; }

    public Task<Computed> ProduceComputed(
        ComputedInput input,
        ComputeContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Base class for functions that produce <see cref="Computed"/> instances with lock-based concurrency control.
/// </summary>
public abstract class ComputeFunction(FusionHub hub, Type outputType) : IComputeFunction
{
    protected static AsyncLockSet<ComputedInput> InputLocks {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ComputedRegistry.InputLocks;
    }

    private LazySlim<ILogger?>? _debugLog;

    protected ILogger Log => field ??= Services.LogFor(GetType());
    protected ILogger? DebugLog => (_debugLog ??= LazySlim.New(Log.IfEnabled(LogLevel.Debug))).Value;

    public readonly FusionHub Hub = hub;
    public readonly IServiceProvider Services = hub.Services;
    public readonly Type OutputType = outputType;

    // IComputeFunction implementation
    IServiceProvider IHasServices.Services => Services;
    FusionHub IComputeFunction.Hub => Hub;
    Type IComputeFunction.OutputType => OutputType;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public virtual async Task<Computed> ProduceComputed(
        ComputedInput input,
        ComputeContext context,
        CancellationToken cancellationToken = default)
    {
        if (input.IsDisposed) // Mustn't wait for the lock, which might be held by a computation ignoring cancellation
            throw await ComputedImpl.WhenSourceDisposedError(input, Log, cancellationToken).ConfigureAwait(false);

        var releaser = await InputLocks.Lock(input, cancellationToken).ConfigureAwait(false);
        try {
            var computed = ComputedRegistry.Get(input); // = input.GetExistingComputed()
            if (ComputedImpl.TryUseExistingFromLock(computed, context))
                return computed!;

            if (input.IsDisposed) {
                // Nothing is produced here, so there is no reason to keep other callers waiting
                releaser.Dispose();
                releaser = default;
                throw await ComputedImpl.WhenSourceDisposedError(input, Log, cancellationToken).ConfigureAwait(false);
            }

            releaser.MarkLockedLocally(unmarkOnRelease: false);
            computed = await ProduceComputedImpl(input, computed, cancellationToken).ConfigureAwait(false);
            if (computed.IsInvalidated() && input.IsDisposed) {
                // Disposed while computing: whatever was produced, the caller gets the same disposal error
                releaser.Dispose();
                releaser = default;
                throw await ComputedImpl.WhenSourceDisposedError(input, Log, cancellationToken).ConfigureAwait(false);
            }

            ComputedImpl.UseNew(computed, context);
            return computed;
        }
        finally {
            releaser.Dispose();
        }
    }

    // Protected & private

    protected internal abstract ValueTask<Computed> ProduceComputedImpl(
        ComputedInput input, Computed? existing, CancellationToken cancellationToken);
}
