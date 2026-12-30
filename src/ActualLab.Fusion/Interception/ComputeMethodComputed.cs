using ActualLab.Fusion.Internal;

namespace ActualLab.Fusion.Interception;

// Just a tagging interface

/// <summary>
/// A tagging interface for <see cref="Computed"/> instances produced by compute methods.
/// </summary>
public interface IComputedMethodComputed : IRegisteredComputed;

/// <summary>
/// A <see cref="Computed{T}"/> produced by a compute method interception,
/// which auto-registers and unregisters itself in <see cref="ComputedRegistry"/>.
/// </summary>
public class ComputeMethodComputed<T> : Computed<T>, IComputedMethodComputed
{
    public WeakReference<Computed> WeakRef { get; }

    public ComputeMethodComputed(ComputedOptions options, ComputeMethodInput input)
        : base(options, input)
    {
        WeakRef = new(this);
        ComputedRegistry.Register(this, WeakRef);
    }

    protected ComputeMethodComputed(ComputedOptions options, ComputeMethodInput input, Result output, bool isConsistent = true)
        : base(options, input, output, isConsistent)
    {
        WeakRef = new(this);
        if (!isConsistent)
            return;

        ComputedRegistry.Register(this, WeakRef);
    }

    protected ComputeMethodComputed(
        ComputedOptions options,
        ComputeMethodInput input,
        Result output,
        bool isConsistent,
        SkipComputedRegistration _
        ) : base(options, input, output, isConsistent)
        => WeakRef = new(this);

    protected override void OnInvalidated()
    {
        ComputedRegistry.Unregister(this, WeakRef);
        CancelTimeouts();
    }
}
