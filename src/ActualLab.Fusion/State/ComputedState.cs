using ActualLab.Conversion;
using ActualLab.Fusion.Internal;
using ActualLab.Trimming;

namespace ActualLab.Fusion;

// Interfaces

/// <summary>
/// Configuration options for <see cref="IComputedState"/>.
/// </summary>
public interface IComputedStateOptions : IStateOptions
{
    public IUpdateDelayer? UpdateDelayer { get; init; }
    public bool TryComputeSynchronously { get; init; }
    public bool FlowExecutionContext { get; init; }
    public TimeSpan GracefulDisposeDelay { get; init; }
}

/// <summary>
/// A <see cref="IState"/> that automatically recomputes its value on invalidation
/// using a configurable update delay.
/// </summary>
public interface IComputedState : IState, IDisposable, IHasWhenDisposed
{
    public IUpdateDelayer UpdateDelayer { get; set; }
    public Task UpdateCycleTask { get; }
    public CancellationToken DisposeToken { get; }
    public CancellationToken GracefulDisposeToken { get; }
}

/// <summary>
/// A strongly-typed <see cref="IComputedState"/> producing values of type <typeparamref name="T"/>.
/// </summary>
public interface IComputedState<T> : IState<T>, IComputedState;

// Classes

/// <summary>
/// Base class for states that automatically recompute on invalidation,
/// running a continuous update cycle with configurable delays and retry logic.
/// </summary>
public abstract class ComputedState : State, IComputedState, IGenericTimeoutHandler
{
    /// <summary>
    /// Global default values for <see cref="IComputedStateOptions"/>.
    /// </summary>
    public static class DefaultOptions
    {
        public static bool TryComputeSynchronously { get; set; } = true;
        public static bool FlowExecutionContext { get; set; } = false;
    }

    private const string GenericTimeoutReason = nameof(ComputedState) + "." + nameof(Dispose);
    private Task? _whenDisposed;
    private IUpdateDelayer _updateDelayer = null!;

    // Every access to this field must happen inside lock (Lock)
    protected Computed? ComputingComputed;
    protected readonly CancellationTokenSource DisposeTokenSource;
    protected readonly CancellationTokenSource? GracefulDisposeTokenSource;
    protected readonly TimeSpan GracefulDisposeDelay;

    public IUpdateDelayer UpdateDelayer {
        get => _updateDelayer;
        // Release: UpdateCycle reads this property lock-free
        set => Volatile.Write(ref _updateDelayer, value);
    }

    public CancellationToken DisposeToken { get; }
    public CancellationToken GracefulDisposeToken { get; }
    public Task UpdateCycleTask { get; private set; } = null!;
    public Task? WhenDisposed => Volatile.Read(ref _whenDisposed);
    public override bool IsDisposed => Volatile.Read(ref _whenDisposed) is not null;
    protected override CancellationToken OwnDisposeToken => DisposeToken;

    protected ComputedState(IComputedStateOptions options, IServiceProvider services, bool initialize = true)
        : base(options, services, initialize: false)
    {
        DisposeTokenSource = new CancellationTokenSource();
        DisposeToken = DisposeTokenSource.Token;

        GracefulDisposeDelay = options.GracefulDisposeDelay;
        GracefulDisposeTokenSource = GracefulDisposeDelay > TimeSpan.Zero
            ? new CancellationTokenSource()
            : DisposeTokenSource;
        GracefulDisposeToken = GracefulDisposeTokenSource.Token;

        // ReSharper disable once VirtualMemberCallInConstructor
        if (initialize)
            Initialize(options);
    }

    protected override void Initialize(IStateOptions settings)
    {
        base.Initialize(settings);
        var computedStateOptions = (IComputedStateOptions)settings;
        _updateDelayer = computedStateOptions.UpdateDelayer ?? Services.GetRequiredService<IUpdateDelayer>();

        // Ideally, we want to suppress execution context flow here,
        // because the Update is ~ a worker-style task.
        if (computedStateOptions.TryComputeSynchronously)
            UpdateCycleTask = computedStateOptions.FlowExecutionContext
                ? UpdateCycle()
                : ExecutionContextExt.Start(ExecutionContextExt.Default, UpdateCycle);
        else if (computedStateOptions.FlowExecutionContext || ExecutionContext.IsFlowSuppressed())
            UpdateCycleTask = Task.Run(UpdateCycle, DisposeToken);
        else {
            using var _ = ExecutionContext.SuppressFlow();
            UpdateCycleTask = Task.Run(UpdateCycle, DisposeToken);
        }
    }

    // ~ComputedState() => Dispose();

    public virtual void Dispose()
    {
        // Double-check locking
        if (Volatile.Read(ref _whenDisposed) is not null)
            return;

        lock (Lock) {
            if (_whenDisposed is not null)
                return;

            // UpdateCycleTask is null if Initialize wasn't called somehow
            Volatile.Write(ref _whenDisposed, UpdateCycleTask ?? Task.CompletedTask);
        }
        GC.SuppressFinalize(this);
        _ = Log; // The disposal of Services (e.g. a DI scope) may follow, which makes Log a NullLogger otherwise
        DisposeTokenSource.CancelAndDisposeSilently();
        if (!ReferenceEquals(GracefulDisposeTokenSource, DisposeTokenSource))
            Timeouts.Generic.AddOrUpdateToEarlier(
                new GenericTimeoutSlot(this, GenericTimeoutReason),
                Timeouts.Clock.Now + GracefulDisposeDelay);
        else
            Terminate();
    }

    public override Computed? GetExistingComputed()
    {
        lock (Lock)
            return ComputingComputed ?? base.GetExistingComputed();
    }

    public override bool IsSynchronized(ComputedSynchronizer synchronizer)
    {
        var snapshot = Snapshot;
        return !snapshot.IsInitial && synchronizer.AreDependenciesSynchronized(snapshot.Computed);
    }

    public override Task WhenSynchronized(ComputedSynchronizer synchronizer, CancellationToken cancellationToken = default)
    {
        var snapshot = Snapshot;
        if (!snapshot.IsInitial && synchronizer.AreDependenciesSynchronized(snapshot.Computed))
            return Task.CompletedTask;

        return WhenUpdatedAndSynchronized(synchronizer, snapshot, cancellationToken);
    }

    // Handles the rest of Dispose
    void IGenericTimeoutHandler.OnTimeout(object? reason)
        => Terminate();

    // Protected methods

    protected virtual async Task UpdateCycle()
    {
        var cancellationToken = DisposeToken;
        try {
            await Computed.UpdateUntyped(cancellationToken).ConfigureAwait(false);
            while (true) {
                var snapshot = Snapshot;
                var computed = snapshot.Computed;
                if (!computed.IsInvalidated())
                    await computed.WhenInvalidated(cancellationToken).ConfigureAwait(false);

                await UpdateDelayer.Delay(snapshot.RetryCount, cancellationToken).ConfigureAwait(false);

                if (!snapshot.WhenUpdated().IsCompleted) {
                    // Once disposed, the update would wait for SourceDisposedException instead
                    cancellationToken.ThrowIfCancellationRequested();
                    // GracefulDisposeToken here allows Update to take some extra after DisposeToken cancellation.
                    // This, in particular, lets RPC calls to complete, cache entries to populate, etc.
                    await computed.UpdateUntyped(GracefulDisposeToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception e) {
            if (!e.IsCancellationOf(cancellationToken))
                Log.LogError(e, "UpdateCycle() failed and stopped for {Category}", Category);
        }
        finally {
            GracefulDisposeTokenSource.CancelAndDisposeSilently();
        }
    }

    // Invalidates the last published computed, which also removes it from its dependencies' dependants.
    // The cancellation must precede the snapshot read: ProduceComputed checks it after the publication.
    protected void Terminate()
    {
        GracefulDisposeTokenSource.CancelAndDisposeSilently();
        Computed? computed;
        lock (Lock)
            computed = ((StateSnapshot?)UntypedSnapshot)?.Computed; // Null if disposed before Initialize
        computed?.Invalidate(immediately: true, InvalidationSource.ComputedStateTerminate);
    }

    protected Task? GetComputeTaskIfDisposed()
        => ComputedStateImpl.GetComputeTaskIfDisposed(this);

    protected override void OnSetSnapshot(StateSnapshot snapshot, StateSnapshot? prevSnapshot)
    {
        // This method is called inside lock (Lock)
        ComputingComputed = null;
        base.OnSetSnapshot(snapshot, prevSnapshot);
    }

    protected override async Task<Computed> ProduceComputed(
        ComputeContext context, CancellationToken cancellationToken = default)
    {
        var computed = await base.ProduceComputed(context, cancellationToken).ConfigureAwait(false);
        // A late update (e.g. the one ignoring cancellation) must not re-attach the terminated state.
        // This happens outside the state lock: ComputedGraphPruner acquires it while holding dependency locks.
        // IsDisposed is checked too, since UpdateCycle cancels GracefulDisposeToken when it fails as well.
        if (IsDisposed && GracefulDisposeToken.IsCancellationRequested)
            computed.Invalidate(immediately: true, InvalidationSource.ComputedStateTerminate);
        return computed;
    }

    // Private methods

    private async Task WhenUpdatedAndSynchronized(
        ComputedSynchronizer synchronizer,
        StateSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (snapshot.IsInitial) {
            await WhenFirstUpdated(snapshot, cancellationToken).ConfigureAwait(false);
            snapshot = Snapshot;
        }
        for (var updateCount = 0;; updateCount++) {
            var computed = snapshot.Computed;
            await synchronizer.WhenDependenciesSynchronized(computed, cancellationToken).ConfigureAwait(false);
            if (computed.IsConsistent() || updateCount >= synchronizer.MaxUpdateCountOnSynchronize || IsDisposed)
                return;

            // The computed was invalidated, so the next snapshot is computed from fresh dependencies
            var whenUpdated = snapshot.WhenUpdated();
            using (var cts = cancellationToken.LinkWith(DisposeToken)) {
                try {
                    await whenUpdated.WaitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
                    return; // Disposed
                }
            }
            snapshot = Snapshot;
        }
    }

    private async Task WhenFirstUpdated(StateSnapshot snapshot, CancellationToken cancellationToken)
    {
        var whenUpdated = snapshot.WhenUpdated();
        if (!IsDisposed) {
            using var cts = cancellationToken.LinkWith(DisposeToken);
            try {
                await whenUpdated.WaitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
                // Disposed
            }
        }
        if (!whenUpdated.IsCompleted) {
            // Disposed before the first update: it may still complete gracefully, otherwise it fails
            // the same way the recompute of a disposed state does
            using var cts = cancellationToken.CreateLinkedTokenSource();
            var whenError = ComputedImpl.WhenSourceDisposedError(this, Log, cts.Token);
            await Task.WhenAny(whenUpdated, whenError).ConfigureAwait(false);
            if (!whenUpdated.IsCompleted)
                throw await whenError.ConfigureAwait(false);

            cts.Cancel();
        }
    }
}

/// <summary>
/// A strongly-typed <see cref="ComputedState"/> producing values of type <typeparamref name="T"/>.
/// </summary>
public abstract class ComputedState<T> : ComputedState, IComputedState<T>
{
    /// <summary>
    /// Configuration options for <see cref="ComputedState{T}"/>.
    /// </summary>
    public record Options : StateOptions<T>, IComputedStateOptions
    {
        public IUpdateDelayer? UpdateDelayer { get; init; }
        public bool TryComputeSynchronously { get; init; } = DefaultOptions.TryComputeSynchronously;
        public bool FlowExecutionContext { get; init; } = DefaultOptions.FlowExecutionContext;
        public TimeSpan GracefulDisposeDelay { get; init; } = ComputedSourceDisposePolicy.InvalidationDelay;
    }

    public override Type OutputType => typeof(T);

    // IState<T> implementation
    public new Computed<T> Computed => Unsafe.As<Computed<T>>(UntypedComputed);
    public T? ValueOrDefault => Computed.ValueOrDefault;
    public new T Value => Computed.Value;
    public new T LastNonErrorValue => Unsafe.As<Computed<T>>(Snapshot.LastNonErrorComputed).Value;

    // ReSharper disable once ConvertToPrimaryConstructor
    protected ComputedState(Options options, IServiceProvider services, bool initialize = true)
        : base(options, services, initialize)
    {
        if (CodeKeeper.AlwaysFalse) {
            CodeKeeper.Keep<ComputedStateImpl.GetComputeTaskIfDisposedFactory<T>>();
            CodeKeeper.Keep<ComputeFunctionExt.CompleteProduceValuePromiseFactory<T>>();
            CodeKeeper.Keep<TaskExt.GetResultAsObjectSynchronouslyFactory<T>>();
        }
    }

    // IResult<T> implementation
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Deconstruct(out T value, out Exception? error)
        => Computed.Deconstruct(out value, out error);
    T IConvertibleTo<T>.Convert() => Value;

    // Useful helpers

    public bool IsInitial(out T value)
    {
        var snapshot = Snapshot;
        value = Unsafe.As<Computed<T>>(snapshot.Computed).Value;
        return snapshot.IsInitial;
    }

    public bool IsInitial(out T value, out Exception? error)
    {
        var snapshot = Snapshot;
        (value, error) = Unsafe.As<Computed<T>>(snapshot.Computed);
        return snapshot.IsInitial;
    }

    // Protected methods

    protected override Computed CreateComputed()
    {
        var computed = new StateBoundComputed<T>(ComputedOptions, this);
        lock (Lock)
            ComputingComputed = computed;
        return computed;
    }
}
