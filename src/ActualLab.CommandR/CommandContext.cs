using System.Runtime.ExceptionServices;
using ActualLab.Caching;
using ActualLab.CommandR.Internal;
using ActualLab.CommandR.Operations;

namespace ActualLab.CommandR;

/// <summary>
/// Provides the execution context for a command, including the service scope,
/// handler pipeline state, operation tracking, and result management.
/// </summary>
public abstract class CommandContext(ICommander commander) : IHasServices, IAsyncDisposable
{
    protected static readonly AsyncLocal<CommandContext?> CurrentLocal = new();

    private Operation? _operation;

#pragma warning disable CA1721 // Property names should not match get methods
    public static CommandContext? Current => CurrentLocal.Value;
#pragma warning restore CA1721

    protected internal IServiceScope ServiceScope { get; protected init; } = null!;
    public ICommander Commander { get; } = commander;
    public abstract Type ResultType { get; }
    public abstract ICommand UntypedCommand { get; }
    public abstract Task UntypedResultTask { get; }
    public abstract Result UntypedResult { get; }
    public abstract bool IsCompleted { get; }

    public CommandContext? OuterContext { get; protected init; }
    public CommandContext OutermostContext { get; protected init; } = null!;
    public bool IsOutermost => ReferenceEquals(OutermostContext, this);
    public CommandExecutionState ExecutionState { get; set; }
    public IServiceProvider Services => ServiceScope.ServiceProvider;

    public Operation Operation => OutermostContext._operation ?? throw Errors.CommandContextHasNoOperation();
    public MutablePropertyBag Items { get; protected init; } = new();

    // Static methods

    public static CommandContext New(
        ICommander commander, ICommand command, bool isOutermost)
    {
        if (!isOutermost && (command is IOutermostCommand || Current?.UntypedCommand is IDelegatingCommand))
            isOutermost = true;

        return GenericInstanceCache
            .GetUnsafe<Func<ICommander, ICommand, bool, CommandContext>>(typeof(NewFactory<>), command.GetResultType())
            .Invoke(commander, command, isOutermost);
    }

    public static CommandContext<TResult> New<TResult>(
        ICommander commander, ICommand<TResult> command, bool isOutermost)
    {
        if (!isOutermost && (command is IOutermostCommand || Current?.UntypedCommand is IDelegatingCommand))
            isOutermost = true;

        return new CommandContext<TResult>(commander, command, isOutermost);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CommandContext GetCurrent()
        => Current ?? throw Errors.NoCurrentCommandContext();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CommandContext<TResult> GetCurrent<TResult>()
        => GetCurrent().Cast<TResult>();

    public static ClosedDisposable<CommandContext> Suppress()
    {
        var oldCurrent = Current;
        CurrentLocal.Value = null;
        return Disposable.NewClosed(oldCurrent!, oldCurrent1 => CurrentLocal.Value = oldCurrent1);
    }

    public ClosedDisposable<CommandContext> Activate()
    {
        var oldCurrent = Current;
        CurrentLocal.Value = this;
        return Disposable.NewClosed(oldCurrent!, oldCurrent1 => CurrentLocal.Value = oldCurrent1);
    }

    // Constructors

    // IAsyncDisposable

    public async ValueTask DisposeAsync()
    {
        if (!IsOutermost)
            return;

        if (ServiceScope is IAsyncDisposable ad)
            await ad.DisposeAsync().ConfigureAwait(false);
        else
            ServiceScope.Dispose();
    }

    // Instance methods

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CommandContext<TResult> Cast<TResult>()
        => (CommandContext<TResult>)this;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Operation? TryGetOperation()
        => OutermostContext._operation;

    public void ChangeOperation(Operation? operation)
    {
        var outermostContext = OutermostContext;
        if (!ReferenceEquals(outermostContext._operation, operation))
            outermostContext._operation = operation;
    }

    public abstract Task InvokeRemainingHandlers(CancellationToken cancellationToken = default);

    public abstract void ResetResult();
    public abstract void SetResult(object value);
    public abstract void SetResult(Exception exception);

    public abstract bool TryComplete(CancellationToken cancellationToken);

    // Nested types

    /// <summary>
    /// Factory that creates <see cref="CommandContext{TResult}"/> constructor delegates.
    /// </summary>
    public sealed class NewFactory<T> : GenericInstanceFactory, IGenericInstanceFactory<T>
    {
        public override object Generate()
            => (Func<ICommander, ICommand, bool, CommandContext>)(
                static (commander, command, isOutermost) => new CommandContext<T>(commander, command, isOutermost));
    }
}

/// <summary>
/// A strongly-typed <see cref="CommandContext"/> for commands producing
/// <typeparamref name="TResult"/>.
/// </summary>
public sealed class CommandContext<TResult> : CommandContext
{
    public override Type ResultType => typeof(TResult);
    public override ICommand UntypedCommand => Command;
    public override Task UntypedResultTask => ResultTask;
    public override Result UntypedResult => Result.ToUntypedResult();

    public ICommand<TResult> Command { get; }

    public Task<TResult> ResultTask {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ResultSource.Task;
    }

    public readonly TaskCompletionSource<TResult> ResultSource; // Set at the very end of the pipeline (via Complete)

    // Result may change while the pipeline runs
    public Result<TResult> Result {
        get;
        set {
            if (IsCompleted)
                return;

            field = value;
        }
    }

    public override bool IsCompleted => ResultTask.IsCompleted;

    public CommandContext(ICommander commander, ICommand command, bool isOutermost)
        : base(commander)
    {
        var tResult = typeof(TResult);
        var tCommandResult = command.GetResultType();
        if (tCommandResult != tResult)
            throw Errors.CommandResultTypeMismatch(tResult, tCommandResult);

        Command = (ICommand<TResult>) command;
        ResultSource = new TaskCompletionSource<TResult>();

        var outerContext = isOutermost ? null : Current;
        if (outerContext is not null && outerContext.Commander != commander)
            outerContext = null;

        if (outerContext is null) {
            OuterContext = null;
            OutermostContext = this;
            ServiceScope = Commander.Services.CreateScope();
        }
        else {
            OuterContext = outerContext;
            OutermostContext = outerContext.OutermostContext;
            ServiceScope = OutermostContext.ServiceScope;
        }
    }

    public override async Task InvokeRemainingHandlers(CancellationToken cancellationToken = default)
    {
        try {
            if (ExecutionState.IsFinal)
                throw Errors.NoFinalHandlerFound(UntypedCommand.GetType());

            var handler = ExecutionState.NextHandler;
            ExecutionState = ExecutionState.NextState;
            var handlerTask = handler.Invoke(UntypedCommand, this, cancellationToken);
            if (handlerTask is Task<TResult> typedHandlerTask)
                Result = await typedHandlerTask.ConfigureAwait(false);
            else
                await handlerTask.ConfigureAwait(false);
        }
        catch (Exception ex) {
            SetResult(ex);
            throw;
        }
        // We want to ensure we re-throw any exception even if
        // it wasn't explicitly thrown (i.e. set via SetResult)
        if (Result.Error is { } error)
            ExceptionDispatchInfo.Capture(error).Throw();
    }

    public override void ResetResult()
        => Result = default;

    public override void SetResult(Exception exception)
        => Result = new Result<TResult>(default!, exception);
    public override void SetResult(object value)
        => Result = new Result<TResult>((TResult) value, null);
    public void SetResult(TResult result)
        => Result = new Result<TResult>(result, null);

    public override bool TryComplete(CancellationToken cancellationToken)
        => ResultSource.TrySetFromResult(Result, cancellationToken);
}
