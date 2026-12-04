namespace ActualLab.Fusion.Mesh;

/// <summary>
/// A <see cref="MeshMembership"/> whose view is set explicitly - by a test or by app code
/// that learns about the mesh by its own means.
/// </summary>
public sealed class MutableMeshMembership : MeshMembership
{
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private readonly MutableState<MeshState> _state;

    public override IState<MeshState> State => _state;

    public MutableMeshMembership(MeshNode thisNode, StateFactory stateFactory, MeshState? initialState = null)
        : base(thisNode)
        => _state = stateFactory.NewMutable(initialState ?? MeshState.Empty);

    public void Set(MeshState state)
    {
        lock (_lock) {
            var current = _state.Value;
            if (state.Version <= current.Version)
                throw new ArgumentOutOfRangeException(nameof(state),
                    $"State version must grow: {state.Version} <= {current.Version}.");

            _state.Value = state;
        }
    }

    public MeshState Update(Func<MeshState, MeshState> updater)
    {
        lock (_lock) {
            var state = updater.Invoke(_state.Value);
            Set(state);
            return state;
        }
    }
}
