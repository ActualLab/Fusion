using ActualLab.Collections.Slim;
using ActualLab.Fusion.Internal;
using ActualLab.Fusion.Operations.Internal;
using ActualLab.Internal;
using ActualLab.Resilience;
using ActualLab.Versioning;
using Errors = ActualLab.Fusion.Internal.Errors;

namespace ActualLab.Fusion;

/// <summary>
/// Defines the contract for a computed value with consistency state tracking,
/// invalidation support, and dependency management.
/// </summary>
public interface IComputed : IResult, IHasVersion<ulong>
{
    public ComputedOptions Options { get; }
    public ComputedInput Input { get; }
    public Type OutputType { get; }
    public ConsistencyState ConsistencyState { get; }
    public Result Output { get; }
    public InvalidationSource InvalidationSource { get; }
    public event Action<Computed> Invalidated;

    public string ToString(InvalidationSourceFormat invalidationSourceFormat);

    public Task GetValuePromise();
    public ValueTask<Computed> UpdateUntyped(CancellationToken cancellationToken = default);
    public Task UseUntyped(CancellationToken cancellationToken = default);
    public Task UseUntyped(bool allowInconsistent, CancellationToken cancellationToken = default);

    public void Invalidate(bool immediately = false,
        [CallerFilePath] string? file = null,
        [CallerMemberName] string? member = null,
        [CallerLineNumber] int line = 0);
    public void Invalidate(bool immediately, InvalidationSource source);
}

/// <summary>
/// An <see cref="IComputed"/> that <see cref="ComputedRegistry"/> stores by its <see cref="WeakRef"/>.
/// </summary>
public interface IRegisteredComputed : IComputed
{
    public WeakReference<Computed> WeakRef { get; }
}

/// <summary>
/// The core abstraction of Fusion: a cached computation result with consistency state,
/// dependency tracking, and automatic invalidation propagation.
/// </summary>
public abstract partial class Computed : IComputed, IGenericTimeoutHandler
{
    protected const int ConsistencyStateMask = 0xFF;

    // ReSharper disable once InconsistentNaming
    private int _state;
    private int _lastKeepAliveSlot;
    private Result _output;
    private RefHashSetSlim3<Computed> _dependencies;
    private HashSetSlim3<(ComputedInput Input, ulong Version)> _dependants;
    // ReSharper disable once InconsistentNaming
    private InvalidatedHandlerSet _invalidated;
    private object? _invalidationSource; // Read plainly, but only after ConsistencyState reports Invalidated

    protected object Lock {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => this;
    }

    protected internal Result UntypedOutput {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            this.AssertConsistencyStateIsNot(ConsistencyState.Computing);
            return _output;
        }
    }

    public readonly ComputedOptions Options;
    public readonly ComputedInput Input;
    public readonly ulong Version = ComputedVersion.Next();
    private Task? _untypedValuePromise;

    // IComputed properties

    public Type OutputType => Input.Function.OutputType;

    public ConsistencyState ConsistencyState {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Acquire: the Consistent/Invalidated transitions publish _output and _invalidationSource,
        // which are read plainly - and it pins the spin loop in ComputedRegistry.PseudoUnregister
        get => (ConsistencyState)(Volatile.Read(ref _state) & ConsistencyStateMask);
    }

    public Result Output {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            this.AssertConsistencyStateIsNot(ConsistencyState.Computing);
            return _output;
        }
    }

    public InvalidationSource InvalidationSource {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ConsistencyState is ConsistencyState.Invalidated
            ? new InvalidationSource(_invalidationSource)
            : default;
    }

    // IComputed implementation

    ComputedOptions IComputed.Options => Options;
    ComputedInput IComputed.Input => Input;
    ulong IHasVersion<ulong>.Version => Version;

    public event Action<Computed> Invalidated {
        add {
            if (ConsistencyState == ConsistencyState.Invalidated) {
                value.Invoke(this);
                return;
            }
            lock (Lock) {
                if (ConsistencyState == ConsistencyState.Invalidated) {
                    value.Invoke(this);
                    return;
                }
                _invalidated.Add(value);
            }
        }
        remove {
            if (ConsistencyState == ConsistencyState.Invalidated) return;
            lock (Lock) {
                if (ConsistencyState == ConsistencyState.Invalidated) return;
                _invalidated.Remove(value);
            }
        }
    }

    // IResult implementation

    public object? Value {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => UntypedOutput.Value;
    }

    object? IResult.ValueOrNull => UntypedOutput.ValueOrNull;

    public Exception? Error {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => UntypedOutput.Error;
    }

    public bool HasValue {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => UntypedOutput.HasValue;
    }

    public bool HasError {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => UntypedOutput.HasError;
    }

    // Constructors

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected Computed(ComputedOptions options, ComputedInput input, Result output)
    {
        _output = output;
        Options = options;
        Input = input;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected Computed(ComputedOptions options, ComputedInput input, Result output, bool isConsistent)
    {
        _output = output;
        Options = options;
        Input = input;
        _state = isConsistent ? (int)ConsistencyState.Consistent : (int)ConsistencyState.Invalidated;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void IResult.Deconstruct(out object? untypedValue, out Exception? error)
        => UntypedOutput.Deconstruct(out untypedValue, out error);

    public object? GetUntypedValueOrErrorBox()
        => Error is not null ? new ErrorBox(Error) : Value;

    // ToString & GetHashCode

    public override string ToString()
        => $"{GetType().GetName()}({Input} v.{Version.FormatVersion()}, State: {ConsistencyState})";

    public string ToString(InvalidationSourceFormat invalidationSourceFormat)
    {
        var baseFormat = ToString();
        var invalidationSource = InvalidationSource;
        return invalidationSource.IsNone
            ? baseFormat
            : $"{baseFormat}, invalidated by: {invalidationSource.ToString(invalidationSourceFormat)}";
    }

    public override int GetHashCode()
        => unchecked((int)Version);

    // GetValuePromise, UpdateUntyped & UseUntyped

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GetValuePromise()
        => _untypedValuePromise ?? GetOrCreateValuePromise();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Task GetOrCreateValuePromise()
    {
        lock (Lock) {
            if (_untypedValuePromise is { } valuePromise)
                return valuePromise;

            // Release: GetValuePromise hands out this task after a plain read
            valuePromise = CreateValuePromise();
            Volatile.Write(ref _untypedValuePromise, valuePromise);
            return valuePromise;
        }
    }

    public async ValueTask<Computed> UpdateUntyped(CancellationToken cancellationToken = default)
    {
        if (this.IsConsistent())
            return this;

        using var scope = BeginIsolation();
        var computed = await Input.GetOrProduceComputed(scope.Context, cancellationToken).ConfigureAwait(false);
        return computed!;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task UseUntyped(CancellationToken cancellationToken = default)
        => UseUntyped(allowInconsistent: false, cancellationToken);

    public Task UseUntyped(bool allowInconsistent, CancellationToken cancellationToken = default)
    {
        var context = ComputeContext.Current;
        if (context.CallOptions.HasFlag(CallOptions.GetExisting)) // Neither GetExisting nor Invalidate can be used here
            throw Errors.InvalidContextCallOptions(context.CallOptions);

        // Slightly faster version of this.TryUseExistingFromLock(context)
        if (allowInconsistent || this.IsConsistent()) {
            // It can become inconsistent here, but we don't care, since...
            ComputedImpl.UseNew(this, context);
            // it can also become inconsistent here & later, and UseNew handles this.
            // So overall, Use(...) guarantees the dependency chain will be there even
            // if computed is invalidated right after the above "if".
            return GetValuePromise();
        }

        return Input.GetOrProduceValuePromise(context, cancellationToken);
    }

    // Invalidate

    void IGenericTimeoutHandler.OnTimeout(object? invalidationSource)
    {
        var source = new InvalidationSource(
            invalidationSource ?? InvalidationSource.ComputedOnTimeoutNoInvalidationSource.Value);
        Invalidate(immediately: true, source);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Invalidate(bool immediately = false,
        [CallerFilePath] string? file = null,
        [CallerMemberName] string? member = null,
        [CallerLineNumber] int line = 0)
        => Invalidate(immediately, new InvalidationSource(file, member, line));

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Invalidate(bool immediately, InvalidationSource source)
    {
        if (ConsistencyState == ConsistencyState.Invalidated)
            return;

        lock (Lock) {
            // The original _invalidationReason always takes precedence over the current one
            if (_invalidationSource is null)
                _invalidationSource = source.Value;
            else
                source = new InvalidationSource(_invalidationSource);

            switch (_state & ConsistencyStateMask) {
            case (int)ConsistencyState.Invalidated:
                return;
            case (int)ConsistencyState.Computing:
                _state |= (int)InvalidationFlags.InvalidateOnSetOutput;
                if (immediately)
                    _state |= (int)InvalidationFlags.InvalidateOnSetOutputImmediately;
                return;
            default: // == ConsistencyState.Computed
                immediately |= Options.InvalidationDelay <= TimeSpan.Zero;
                if (immediately) {
                    // Release: publishes _invalidationSource, which InvalidationSource reads plainly
                    Volatile.Write(ref _state, (int)ConsistencyState.Invalidated);
                    break;
                }

                if ((_state & (int)InvalidationFlags.DelayedInvalidationStarted) != 0)
                    return; // Already started

                _state |= (int)InvalidationFlags.DelayedInvalidationStarted;
                break;
            }
        }

        if (!immediately) {
            // Delayed invalidation
            this.Invalidate(Options.InvalidationDelay, source);
            return;
        }

        CompleteInvalidation(source);
    }

    // Runs once, right after the state becomes Invalidated, so it needs no lock
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CompleteInvalidation(InvalidationSource source)
    {
        try {
            if (_invalidated.IsEmpty && _dependants.Count == 0) {
                if (_dependencies.Count == 0) {
                    OnInvalidated();
                    return;
                }

                try {
                    OnInvalidated();
                }
                finally {
                    _dependencies.Apply(this, (self, c) => c.RemoveDependant(self));
                    _dependencies.Clear();
                }
                return;
            }

            try {
                try {
                    // StaticLog.For<IComputed>().LogWarning("Invalidating: {Computed}", this);
                    OnInvalidated();
                    _invalidated.Invoke(this);
                }
                finally {
                    _invalidated.Clear();
                }
            }
            finally {
                // Any code called here may not throw
                _dependencies.Apply(this, (self, c) => c.RemoveDependant(self));
                _dependencies.Clear();
                var nextSource = new InvalidationSource(this);
                _dependants.Apply(nextSource, static (source, usedByEntry) => {
                    var c = usedByEntry.Input.GetExistingComputed();
                    if (c is not null && c.Version == usedByEntry.Version)
                        c.Invalidate(immediately: false, source); // Invalidate doesn't throw - ever
                });
                _dependants.Clear();
            }
        }
        catch (Exception e) {
            // We should never throw errors during the invalidation
            try {
                var log = Input.Function.Services.LogFor(GetType());
                log.LogError(e, "Error while invalidating {Category} by {Source}", Input.Category, source);
            }
            catch {
                // Intended: Invalidate doesn't throw!
            }
        }
    }

    // Protected methods

    protected virtual void OnInvalidated()
        => CancelTimeouts();

    protected abstract Task CreateValuePromise();

    // Protected internal methods - you can call them via ComputedImpl

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected internal bool TrySetValue(object? output)
        => TrySetOutput(Result.NewUntyped(output));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected internal bool TrySetError(Exception exception)
        => TrySetOutput(Result.NewUntypedError(exception));

    [MethodImpl(MethodImplOptions.NoInlining)]
    protected internal bool TrySetOutput(Result output)
    {
        int state;
        bool isInvalidated;
        lock (Lock) {
            state = _state;
            if ((state & ConsistencyStateMask) != 0) // != ComputedState.Computing
                return false;

            // _output must be stored first: the state store is what publishes it to the lock-free
            // readers of Output/UntypedOutput, which gate on ConsistencyState and then read it plainly
            _output = output;
            // An invalidation that arrived while computing and isn't delayed skips the Consistent state,
            // otherwise a lock-free reader could use the output it has already invalidated
            isInvalidated = (state & (int)InvalidationFlags.InvalidateOnSetOutput) != 0
                && ((state & (int)InvalidationFlags.InvalidateOnSetOutputImmediately) != 0
                    || Options.InvalidationDelay <= TimeSpan.Zero);
            state = isInvalidated
                ? (int)ConsistencyState.Invalidated
                : state | (int)ConsistencyState.Consistent; // Fine to do that, this part of the state was 0
            Volatile.Write(ref _state, state);
        }

        if (isInvalidated) {
            CompleteInvalidation(new InvalidationSource(
                _invalidationSource ?? InvalidationSource.ComputedTrySetOutputNoInvalidationSource.Value));
            return true;
        }

        if ((state & (int)InvalidationFlags.InvalidateOnSetOutput) != 0) {
            // A delayed invalidation: the output stays consistent until it happens,
            // or until StartAutoInvalidation invalidates it earlier
            Invalidate(
                immediately: false,
                source: new InvalidationSource(
                    _invalidationSource ?? InvalidationSource.ComputedTrySetOutputNoInvalidationSource.Value));
        }

        StartAutoInvalidation();
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    protected internal void StartAutoInvalidation()
    {
        if (!this.IsConsistent())
            return;

        TimeSpan timeout;
        var error = Error;
        if (error is null) {
            timeout = Options.AutoInvalidationDelay;
            if (timeout != TimeSpanExt.Infinite)
                this.Invalidate(timeout);
            return;
        }

        if (error is OperationCanceledException) { // Also handles RpcRerouteException
            // This error requires instant invalidation
            Invalidate(immediately: true, InvalidationSource.ComputedStartAutoInvalidationCancellationError);
            return;
        }

        // Terminal errors will never succeed on retry, so they're treated exactly like success values
        // (AutoInvalidationDelay). Non-transient/unknown errors also honor AutoInvalidationDelay, but the
        // NonTransientErrorInvalidationDelay safety net still caps how long a (possibly non-deterministic)
        // error can stay cached.
        timeout = GetErrorTransiency(error) switch {
            Transiency.Transient or Transiency.SuperTransient => Options.TransientErrorInvalidationDelay,
            Transiency.Terminal => Options.AutoInvalidationDelay,
            _ => TimeSpanExt.Min(Options.AutoInvalidationDelay, Options.NonTransientErrorInvalidationDelay),
        };
        // An IHasRetryDelay error asks not to be retried earlier than its own delay: invalidating
        // sooner triggers a retry, and for errors caused by request volume the retry makes it worse.
        if (error is IHasRetryDelay { RetryDelay.Ticks: > 0 } hasRetryDelay)
            timeout = TimeSpanExt.Max(timeout, hasRetryDelay.RetryDelay);
        if (timeout != TimeSpanExt.Infinite)
            this.Invalidate(timeout);
    }

    protected internal Computed[] GetDependencies()
    {
        lock (Lock) {
            if (ConsistencyState == ConsistencyState.Invalidated)
                return []; // CompleteInvalidation clears _dependencies w/o a lock

            var result = new Computed[_dependencies.Count];
            _dependencies.CopyTo(result);
            return result;
        }
    }

    protected internal (ComputedInput Input, ulong Version)[] GetDependants()
    {
        lock (Lock) {
            if (ConsistencyState == ConsistencyState.Invalidated)
                return []; // CompleteInvalidation clears _dependants w/o a lock

            var result = new (ComputedInput Input, ulong Version)[_dependants.Count];
            _dependants.CopyTo(result);
            return result;
        }
    }

    protected internal void RenewTimeouts(bool isNew)
    {
        if (ConsistencyState == ConsistencyState.Invalidated)
            return; // We shouldn't register miss here, since it's going to be counted later anyway

        var minCacheDuration = Options.MinCacheDuration;
        if (minCacheDuration != default) {
            var keepAliveSlot = Timeouts.GetKeepAliveSlot(Timeouts.Clock.Now + minCacheDuration);
            if (Volatile.Read(ref _lastKeepAliveSlot) != keepAliveSlot) { // Fast check
                if (Interlocked.Exchange(ref _lastKeepAliveSlot, keepAliveSlot) != keepAliveSlot) // Slow check
                    Timeouts.KeepAlive.AddOrUpdateToLater(this, keepAliveSlot);
            }
        }
        ComputedRegistry.ReportAccess(this, isNew);
    }

    protected internal void CancelTimeouts()
    {
        var options = Options;
        if (options.MinCacheDuration != default) {
            Volatile.Write(ref _lastKeepAliveSlot, 0);
            Timeouts.KeepAlive.Remove(this);
        }
    }

    protected internal void AddDependency(Computed dependency)
    {
        // Debug.WriteLine($"{nameof(AddUsed)}: {this} <- {used}");
        lock (Lock) {
            if (ConsistencyState != ConsistencyState.Computing) {
                // The current computed is either:
                // - Invalidated: nothing to do in this case.
                //   Deps are meaningless for whatever is already invalidated.
                // - Consistent: this means the dependency computation hasn't been completed
                //   while the dependant was computing, which literally means it is actually unused.
                //   This happens e.g. when N tasks to compute dependencies start during the computation,
                //   but only some of them are awaited. Other results might be ignored e.g. because
                //   an exception was thrown in one of early "awaits". And if you "linearize" such a
                //   method, it becomes clear that dependencies that didn't finish by the end of computation
                //   actually aren't used, coz in the "linear" flow they would be requested at some
                //   later point.
                return;
            }
            if (dependency.AddDependant(this))
                _dependencies.Add(dependency);
        }
    }

    // Should be called only from AddUsed
    private bool AddDependant(Computed dependant)
    {
        lock (Lock) {
            switch (ConsistencyState) {
            case ConsistencyState.Computing:
                throw Errors.WrongComputedState(ConsistencyState);
            case ConsistencyState.Invalidated:
                dependant.Invalidate(immediately: false, new InvalidationSource(this));
                return false;
            }

            var usedByRef = (dependant.Input, dependant.Version);
            _dependants.Add(usedByRef);
            return true;
        }
    }

    protected internal void RemoveDependant(Computed usedBy)
    {
        if (ConsistencyState == ConsistencyState.Invalidated)
            return;

        lock (Lock) {
            if (ConsistencyState == ConsistencyState.Invalidated)
                // _usedBy is already empty or going to be empty soon;
                // moreover, only Invalidated code can modify
                // _used/_usedBy once invalidation flag is set
                return;

            _dependants.Remove((usedBy.Input, usedBy.Version));
        }
    }

    protected internal (int OldCount, int NewCount) PruneDependants()
    {
        lock (Lock) {
            if (ConsistencyState != ConsistencyState.Consistent)
                // _usedBy is already empty or going to be empty soon;
                // moreover, only Invalidated code can modify
                // _used/_usedBy once invalidation flag is set
                return (0, 0);

            var replacement = new HashSetSlim3<(ComputedInput Input, ulong Version)>();
            var oldCount = _dependants.Count;
            foreach (var entry in _dependants.Items) {
                var c = entry.Input.GetExistingComputed();
                if (c is not null && c.Version == entry.Version)
                    replacement.Add(entry);
            }
            _dependants = replacement;
            return (oldCount, _dependants.Count);
        }
    }

    protected internal void CopyDependenciesTo(ref ArrayBuffer<Computed> buffer)
    {
        lock (Lock) {
            if (ConsistencyState == ConsistencyState.Invalidated)
                return; // CompleteInvalidation clears _dependencies w/o a lock

            var dependencyCount = _dependencies.Count;
            if (dependencyCount == 0)
                return;

            var count = buffer.Count;
            var newCount = count + dependencyCount;
            if (newCount > buffer.Capacity)
                buffer.EnsureCapacity(newCount);
            _dependencies.CopyTo(buffer.Buffer.AsSpan(count, dependencyCount));
            buffer.Count = newCount;
        }
    }

    protected internal bool IsTransientError(Exception error)
        => GetErrorTransiency(error).IsAnyTransient();

    protected internal Transiency GetErrorTransiency(Exception error)
    {
        if (error is OperationCanceledException) // Also handles RpcRerouteException
            return Transiency.Transient; // Must be transient under any circumstances in IComputed

        try {
            var services = Input.Function.Services;
            var transiencyResolver = services.GetService<TransiencyResolver<Computed>>();
            return transiencyResolver?.Invoke(error)
                ?? TransiencyResolvers.PreferTransient.Invoke(error);
        }
        catch (ObjectDisposedException) {
            // We want to handle IServiceProvider disposal gracefully
            return TransiencyResolvers.PreferTransient.Invoke(error);
        }
        catch (Exception e) {
            // A broken user TransiencyResolver must not suppress auto-invalidation scheduling
            // and permanently cache the error, so we classify its failure as transient.
            try {
                Input.Function.Services.LogFor(GetType()).LogError(e,
                    "TransiencyResolver failed for {Category}, treating the error as transient", Input.Category);
            }
            catch {
                // Intended: GetErrorTransiency must not throw
            }
            return Transiency.Transient;
        }
    }
}
