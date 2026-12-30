namespace ActualLab.CommandR;

/// <summary>
/// Tracks the current position within a <see cref="CommandHandlerChain"/> during
/// command execution.
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CommandExecutionState(
    CommandHandlerChain Handlers,
    int NextHandlerIndex = 0)
{
    public bool IsFinal => NextHandlerIndex >= Handlers.Length;
    public CommandHandler NextHandler => Handlers[NextHandlerIndex];
    public CommandExecutionState NextState => this with { NextHandlerIndex = NextHandlerIndex + 1 };

    public CommandExecutionState PreFinalState => this with {
        NextHandlerIndex = Handlers.FinalHandlerIndex is >= 0 and var index ? index : Handlers.Length,
    };

    public override string ToString()
        => $"{GetType().GetName()}({NextHandlerIndex}/{Handlers.Length})";
}
