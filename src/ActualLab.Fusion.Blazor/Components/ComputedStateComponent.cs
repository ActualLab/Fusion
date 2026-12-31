using Microsoft.AspNetCore.Components;

namespace ActualLab.Fusion.Blazor;

/// <summary>
/// Base class for Blazor components whose state is automatically computed
/// via Fusion, with optimized parameter-change and render-point handling.
/// </summary>
public abstract partial class ComputedStateComponent : StatefulComponentBase
{
    protected ComputedStateComponentOptions Options { get; set; } = DefaultOptions;

    public override Task SetParametersAsync(ParameterView parameters)
    {
        // We completely re-implement SetParametersAsync flow here, coz
        // it's the only way to suppress some StateHasChanged() calls in base class.
        // It makes sense to do this in ComputedStateComponent, because its descendants
        // typically have to re-render only after their State gets (re)computed.

        var parameterSetIndex = ParameterSetIndex;
        var isInitializing = parameterSetIndex == 0;
        if (!(isInitializing || ComponentInfo.ShouldSetParameters(this, parameters)))
            return Task.CompletedTask; // State is already initialized in this case

        ParameterSetIndex = ++parameterSetIndex;
        parameters.SetParameterProperties(this);
        if (!isInitializing)
            return OnSetParametersFlow(false);

        ComponentExt.MarkInitialized(this);
        var whenInitialized =  OnInitializedFlow();
        EnsureStateIsCreated();
        return whenInitialized;
    }

    protected override bool ShouldRender()
    {
        var computed = State.Computed;
        if (computed.IsConsistent() || computed.HasError)
            return true;

        // Inconsistent state is rare, so we make this check at last
        return Options.HasFlag(ComputedStateComponentOptions.RenderInconsistentState);
    }

    // A recompute of the disposed state fails after a delay, so it must be cancelled the same way UpdateCycle is
    protected ValueTask RecomputeState()
        => State.Recompute(State is IComputedState computedState ? computedState.GracefulDisposeToken : default);

    // Private methods

    private Task OnInitializedFlow()
    {
        OnInitialized();
        var whenInitialized = OnInitializedAsync();

        // Sync-async branching to speed up the "happy" sync path
        return whenInitialized.IsCompletedSuccessfully
            ? OnSetParametersFlow(true)
            : CompleteOnInitializedFlowAsync(whenInitialized);
    }

    private async Task CompleteOnInitializedFlowAsync(Task whenInitialized)
    {
        await whenInitialized.SuppressCancellationAwait(); // Blazor views lifecycle method cancellations as ~normal completions
        await OnSetParametersFlow(true).ConfigureAwait(false); // .ConfigureAwait(false) is ok here (very last call)
    }

    private Task OnSetParametersFlow(bool isInitializing)
    {
        OnParametersSet();
        var whenParametersSet = OnParametersSetAsync();

        // Maybe render on sync part completion
        if (isInitializing || Options.HasFlag(ComputedStateComponentOptions.UseParametersSetRenderPoint))
            StateHasChanged();

        // Sync-async branching to speed up the "happy" sync path
        if (!whenParametersSet.IsCompletedSuccessfully)
            return CompleteOnSetParametersFlowAsync(whenParametersSet, isInitializing);

        // Maybe render on async part completion (there is no actual async part, but we act like it's there)
        if (Options.HasFlag(ComputedStateComponentOptions.UseParametersSetAsyncRenderPoint))
            StateHasChanged();

        // The code below handles RecomputeStateOnParameterChange, and:
        // - If we're initializing, the State (re)computes anyway -> no recompute
        // - No RecomputeStateOnParameterChange -> no recompute
        if (isInitializing || !Options.HasFlag(ComputedStateComponentOptions.RecomputeStateOnParameterChange))
            return Task.CompletedTask;

        var whenComputed = RecomputeState();
        return whenComputed.IsCompleted
            ? Task.CompletedTask
            : whenComputed.AsTask().SuppressExceptions(); // Recompute errors are exposed via State.Value/Error
    }

    private async Task CompleteOnSetParametersFlowAsync(Task whenParametersSet, bool isInitializing)
    {
        await whenParametersSet.SuppressCancellationAwait(); // Blazor views lifecycle method cancellations as ~normal completions

        // Maybe render on async part completion (there is no actual async part, but we act like it's there)
        if (Options.HasFlag(ComputedStateComponentOptions.UseParametersSetAsyncRenderPoint))
            StateHasChanged();

        // The code below handles RecomputeStateOnParameterChange, and:
        // - If we're initializing, the State (re)computes anyway -> no recompute
        // - No RecomputeStateOnParameterChange -> no recompute
        if (isInitializing || !Options.HasFlag(ComputedStateComponentOptions.RecomputeStateOnParameterChange))
            return;

        var whenComputed = RecomputeState();
        if (!whenComputed.IsCompleted)
            await whenComputed.SilentAwait(false); // Recompute errors are exposed via State.Value/Error
    }
}
