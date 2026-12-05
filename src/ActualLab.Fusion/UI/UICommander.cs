using ActualLab.Caching;

namespace ActualLab.Fusion.UI;

/// <summary>
/// A command executor for UI layers that wraps each command in a tracked <see cref="UIAction"/>
/// and registers it with the <see cref="UIActionTracker"/>.
/// </summary>
public class UICommander(IServiceProvider services) : IHasServices
{
    public IServiceProvider Services { get; } = services;
    public ICommander Commander => field ??= Services.Commander();
    public UIActionTracker UIActionTracker => field ??= Services.GetRequiredService<UIActionTracker>();
    public MomentClock Clock => UIActionTracker.Clock;

    public async Task<TResult> Call<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default)
    {
        var result = await Run(command, cancellationToken).ConfigureAwait(false);
        return result.Value;
    }

    public async Task<object?> Call(ICommand command, CancellationToken cancellationToken = default)
    {
        var result = await Run(command, cancellationToken).ConfigureAwait(false);
        return result.Value;
    }

    public Task<UIActionResult<TResult>> Run<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default)
    {
        var action = Start(command, cancellationToken);
        return action.ResultTask;
    }

    public async Task<IUIActionResult> Run(ICommand command, CancellationToken cancellationToken = default)
    {
        var action = Start(command, cancellationToken);
        await action.WhenCompleted().ConfigureAwait(false);
        return action.UntypedResult!;
    }

    public UIAction<TResult> Start<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default)
    {
        var action = CreateUIAction<TResult>(command, cancellationToken);
        UIActionTracker.Register(action);
        return action;
    }

    public UIAction Start(ICommand command, CancellationToken cancellationToken = default)
    {
        var action = CreateUIAction(this, command, cancellationToken);
        UIActionTracker.Register(action);
        return action;
    }

    // Protected methods

    protected virtual UIAction<TResult> CreateUIAction<TResult>(
        ICommand command,
        CancellationToken cancellationToken)
    {
        var typedCommand = (ICommand<TResult>)command;
        var resultTask = Commander.Call(typedCommand, isOutermost: true, cancellationToken);
        var action = new UIAction<TResult>(typedCommand, Clock, resultTask, cancellationToken);
        return action;
    }

    // Private methods

    private static UIAction CreateUIAction(UICommander uiCommander, ICommand command, CancellationToken cancellationToken)
        => GenericInstanceCache
            .GetUnsafe<Func<UICommander, ICommand, CancellationToken, UIAction>>(
                typeof(CreateUIActionFactory<>), command.GetResultType())
            .Invoke(uiCommander, command, cancellationToken);

    // Nested types

    internal sealed class CreateUIActionFactory<TResult> : GenericInstanceFactory, IGenericInstanceFactory<TResult>
    {
        public override object Generate()
            => static (UICommander uiCommander, ICommand command, CancellationToken cancellationToken)
                => (UIAction)uiCommander.CreateUIAction<TResult>(command, cancellationToken);
    }
}
