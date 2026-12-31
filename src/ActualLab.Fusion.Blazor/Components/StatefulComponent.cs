using ActualLab.Internal;
using Microsoft.AspNetCore.Components;

namespace ActualLab.Fusion.Blazor;

/// <summary>
/// Defines a Blazor component that owns a <see cref="State"/> instance.
/// </summary>
public interface IStatefulComponent : IHasCircuitHub, IAsyncDisposable
{
    public State State { get; }
}

/// <summary>
/// Defines a Blazor component that owns a typed <see cref="IState{T}"/> instance.
/// </summary>
public interface IStatefulComponent<T> : IStatefulComponent
{
    public new IState<T> State { get; }
}

/// <summary>
/// Abstract base class for Blazor components that manage a Fusion <see cref="State"/>
/// and re-render when the state changes.
/// </summary>
public abstract class StatefulComponentBase : CircuitHubComponentBase, IStatefulComponent
{
    // The arguments of the AddEventHandler call made by SetState; StateChanged may be replaced after it
    private StateEventKind _addedEventKind;
    private Action<State, StateEventKind>? _addedEventHandler;

    protected State State { get; private set; } = null!;
    protected Action<State, StateEventKind> StateChanged { get; set; }
    // Set it to false if the State is shared, i.e., it must not be disposed together with the component
    protected bool OwnsState { get; set; } = true;

    // Explicit IState implementation
    State IStatefulComponent.State => State;

    protected StatefulComponentBase()
    {
        StateChanged = (_, _) => {
            if (State is IHasDisposeStatus { IsDisposed: true })
                return;

            // It is generally unsafe to trigger NotifyStateHasChanged w/o isolation here,
            // coz even StateEventKind.Updated can be triggered from an arbitrary ExecutionContext
            // (it can be triggered manually outside the UpdateCycle - e.g., via Recompute()),
            // not speaking about Invalidated (can be a context w/ Invalidation.Begin() scope).
            NotifyStateHasChanged(isolate: true);
        };
    }

    public virtual ValueTask DisposeAsync()
    {
        if (_addedEventHandler is { } eventHandler) {
            _addedEventHandler = null;
            State.RemoveEventHandler(_addedEventKind, eventHandler);
        }
        if (OwnsState && State is IDisposable d)
            d.Dispose();
        return default;
    }

    public override Task SetParametersAsync(ParameterView parameters)
    {
        var task = base.SetParametersAsync(parameters);
        // If we're here:
        // - Sync part of OnInitialized(Async) is completed
        // - Sync part of OnParametersSet(Async) is completed
        // - No error is thrown from the sync part of that code
        EnsureStateIsCreated();
        return task;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void EnsureStateIsCreated()
    {
        if (!ReferenceEquals(State, null))
            return;

        var (state, stateOptions) = CreateState();
        SetState(state, stateOptions);
    }

    protected void SetState(
        IState state,
        StateEventKind stateChangedEventKind = StateEventKind.Updated)
        => SetState((State)state, null, stateChangedEventKind);

    protected void SetState(
        IState state,
        object? stateInitializeOptions,
        StateEventKind stateChangedEventKind = StateEventKind.Updated)
        => SetState((State)state, stateInitializeOptions, stateChangedEventKind);

    protected void SetState(
        State state,
        StateEventKind stateChangedEventKind = StateEventKind.Updated)
        => SetState(state, null, stateChangedEventKind);

    protected virtual void SetState(
        State state,
        object? stateInitializeOptions,
        StateEventKind stateChangedEventKind = StateEventKind.Updated)
    {
        if (!ReferenceEquals(State, null))
            throw Errors.AlreadyInitialized(nameof(State));

        State = state ?? throw new ArgumentNullException(nameof(state));
        _addedEventKind = stateChangedEventKind;
        _addedEventHandler = StateChanged;
        state.AddEventHandler(_addedEventKind, _addedEventHandler);
        if (stateInitializeOptions is not null && state is IHasInitialize hasInitialize)
            hasInitialize.Initialize(stateInitializeOptions);
    }

    protected virtual (State State, object? StateInitializeOptions) CreateState()
        => throw Internal.Errors.CreateStateIsNotOverridden();
}

/// <summary>
/// Generic stateful component base class that exposes a typed <see cref="IState{T}"/>.
/// </summary>
public abstract class StatefulComponentBase<T> : StatefulComponentBase, IStatefulComponent<T>
{
    protected State UntypedState => base.State;
    protected new IState<T> State => Unsafe.As<IState<T>>(base.State);
    IState<T> IStatefulComponent<T>.State => Unsafe.As<IState<T>>(base.State);
}
