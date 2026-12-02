using ActualLab.Fusion.Internal;
using ActualLab.Interception;
using ActualLab.CommandR.Operations;

namespace ActualLab.Fusion.Interception;

/// <summary>
/// A strongly-typed <see cref="ComputeMethodFunction"/> that creates
/// <see cref="ComputeMethodComputed{T}"/> instances.
/// </summary>
public sealed class ComputeMethodFunction<T> : ComputeMethodFunction
{
    public ComputeMethodFunction(FusionHub hub, ComputeMethodDef methodDef) : base(hub, methodDef)
    {
        if (methodDef.ComputedOptions.IsConsolidating)
            throw new ArgumentOutOfRangeException(nameof(methodDef));
    }

    protected override Computed NewComputed(ComputeMethodInput input)
        => new ComputeMethodComputed<T>(ComputedOptions, input);
}

/// <summary>
/// A <see cref="ComputeFunction"/> that handles compute method interception,
/// producing <see cref="Computed"/> instances for intercepted method calls.
/// </summary>
public abstract class ComputeMethodFunction : ComputeFunction
{
    // "~" marks a consolidation source, which otherwise shares its FullName with its consolidation target
    private readonly string _toString;

    protected readonly ConsolidatingComputeMethodFunction? ThisAsConsolidatingComputeMethodFunction;

    public readonly ComputeMethodDef MethodDef;
    public readonly ComputedOptions ComputedOptions;
    public readonly int CancellationTokenIndex;

    /// <summary>
    /// A <see cref="ComputeFunction"/> that handles compute method interception,
    /// producing <see cref="Computed"/> instances for intercepted method calls.
    /// </summary>
    protected ComputeMethodFunction(FusionHub hub, ComputeMethodDef methodDef)
        : base(hub, methodDef.UnwrappedReturnType)
    {
        MethodDef = methodDef;
        ComputedOptions = methodDef.ComputedOptions;
        CancellationTokenIndex = methodDef.CancellationTokenIndex;
        ThisAsConsolidatingComputeMethodFunction = this as ConsolidatingComputeMethodFunction;
        _toString = methodDef.ConsolidationTargetMethodDef is null
            ? methodDef.FullName
            : "~" + methodDef.FullName;
    }

    public override string ToString()
        => _toString;

    public object? ComputeServiceInterceptorHandler(Invocation invocation)
    {
        var context = ComputeContext.Current;
        if (context.CallOptions.HasFlag(CallOptions.BypassConsolidation)
            && ThisAsConsolidatingComputeMethodFunction is { } ccmf)
            return ccmf.ConsolidationSourceFunction.ComputeServiceInterceptorHandler(invocation);

#if NET9_0_OR_GREATER
        var inputLookup = new ComputeMethodInput.Lookup(this, MethodDef, invocation);
#else
        var input = new ComputeMethodInput(this, MethodDef, invocation);
#endif
        var cancellationToken = invocation.Arguments.GetCancellationToken(CancellationTokenIndex); // Auto-handles -1 index
        try {
#if NET9_0_OR_GREATER
            // ComputeMethodInput is sealed, and its GetExistingComputed() performs the same registry lookup.
            var computed = ComputedRegistry.Get(inputLookup);
#else
            var computed = input.GetExistingComputed();
#endif
            if (context.CallOptions.HasFlag(CallOptions.CaptureInvalidation)) {
                // Recording must happen even when nothing is cached locally: another host may have
                // this computed while the origin host doesn't.
                context.CaptureInvalidation(NewServiceCall(invocation.Arguments));
                return MethodDef.DefaultResult;
            }
            if (context.CallOptions.HasFlag(CallOptions.Invalidate)) {
                // Invalidation acts as if there is no consolidation: it invalidates both the source and the target,
                // the source first. That's the registered source, which may be newer than the target's one.
                ThisAsConsolidatingComputeMethodFunction
                    ?.GetExistingSourceComputed(invocation)
                    ?.Invalidate(immediately: false, context.InvalidationSource);
                _ = ComputedImpl.TryUseExisting(computed, context);
                return MethodDef.DefaultResult;
            }

            var task = ComputedImpl.TryUseExisting(computed, context)
                ? ComputedImpl.GetValueOrDefaultAsTask(computed, context, OutputType)
#if NET9_0_OR_GREATER
                : this.ProduceValuePromise(inputLookup.ToInput(), context, cancellationToken);
#else
                : this.ProduceValuePromise(input, context, cancellationToken);
#endif
            return MethodDef.WrapAsyncInvokerResultOfAsyncMethodUntyped(task);
        }
        finally {
            if (cancellationToken.CanBeCanceled)
                // ComputedInput is stored in ComputeRegistry, so we remove CancellationToken there
                // to prevent memory leaks + possible unexpected cancellations on .Update calls.
                invocation.Arguments.SetCancellationToken(CancellationTokenIndex, default);
        }
    }

    protected internal override async ValueTask<Computed> ProduceComputedImpl(
        ComputedInput input, Computed? existing, CancellationToken cancellationToken)
    {
        var typedInput = (ComputeMethodInput)input;
        var tryIndex = 0;
        var startedAt = CpuTimestamp.Now;
        while (true) {
            var computed = NewComputed(typedInput);
            try {
                using var _ = Computed.BeginCompute(computed);
                var result = await typedInput.InvokeInterceptedUntyped(cancellationToken).ConfigureAwait(false);
                computed.TrySetValue(result);
                return computed;
            }
            catch (Exception e) {
                var delayTask = ComputedImpl.FinalizeAndTryReprocessInternalCancellation(
                    nameof(ProduceComputedImpl), computed, e, startedAt, ref tryIndex, Log, cancellationToken);
                if (delayTask == SpecialTasks.MustThrow)
                    throw;
                if (delayTask == SpecialTasks.MustReturn)
                    return computed;
                await delayTask.ConfigureAwait(false);
                if (typedInput.IsDisposed)
                    // Disposed during the reprocessing delay: the last (cancelled & invalidated) attempt is final
                    return computed;
            }
        }
    }

    protected abstract Computed NewComputed(ComputeMethodInput input);

    protected virtual ServiceCall NewServiceCall(ArgumentList arguments)
        => ServiceCall.New(MethodDef.ServiceType, MethodDef.MethodInfo, arguments);
}
