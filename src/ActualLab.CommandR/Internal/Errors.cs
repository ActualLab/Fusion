using ActualLab.CommandR.Operations;

namespace ActualLab.CommandR.Internal;

/// <summary>
/// Factory methods for commander-related exceptions.
/// </summary>
public static class Errors
{
    public static Exception CommandResultTypeMismatch(Type expectedType, Type actualType)
        => new InvalidOperationException($"Command result type mismatch: expected '{expectedType}', got '{actualType}'");

    public static Exception NoCurrentCommandContext()
        => new InvalidOperationException("CommandContext.Current is null - no command is running.");
    public static Exception DirectCommandHandlerCallsAreNotAllowed()
        => new NotSupportedException(
            "Direct command handler calls on command service proxies are not allowed. Use ICommander.Call(...) instead.");
    public static Exception BackendCommandRequiresBackendPeer()
        => new NotSupportedException(
            "Backend command requires a peer with Ref.IsBackend.");
    public static Exception LocalCommandCannotRunViaRpc(Type commandType)
        => new NotSupportedException(
            $"Local command '{commandType}' cannot run via RPC.");

    public static Exception NoHandlerFound(Type commandType)
        => new InvalidOperationException($"No handler is found for command '{commandType}'.");
    public static Exception NoFinalHandlerFound(Type commandType)
        => new InvalidOperationException($"No final handler is found for command '{commandType}'.");
    public static Exception MultipleNonFilterHandlers(Type commandType)
        => new InvalidOperationException($"Multiple non-filter handlers are found for '{commandType}'.");

    public static Exception InvalidCommandHandlerMethod(MethodInfo method)
        => new InvalidOperationException($"Invalid command handler method: {method}.");
    public static Exception CommandHandlerMethodMustBeInstanceMethod(MethodInfo method)
        => new InvalidOperationException($"Command handler method must be instance method (non-static): '{method}'.");
    public static Exception CommandHandlerMethodMustReturnTask(MethodInfo method)
        => new InvalidOperationException($"Command handler method must return Task or Task<T>: {method}.");
    public static Exception WrongCommandHandlerMethodArgumentCount(MethodInfo method)
        => new InvalidOperationException($"Command handler method must have at least 2 arguments: command and CancellationToken.");
    public static Exception WrongCommandHandlerMethodArguments(MethodInfo method)
        => new InvalidOperationException($"Wrong command handler method arguments: {method}.");
    public static Exception WrongInterceptedCommandHandlerMethodSignature(MethodInfo method)
        => new InvalidOperationException(
            "Intercepted command handler method must be " +
            "public or protected, virtual, and have exactly 2 arguments: " +
            $"command and CancellationToken: {method}.");
    public static Exception OnlyInterceptedCommandHandlersAllowed(Type type)
        => new InvalidOperationException(
            $"Type '{type}' is registered as a service with intercepted command handlers, " +
            "so it can't declare regular (e.g. interface) command handlers.");

    public static Exception CommandMustImplementICommandOfTResult(Type commandType)
        => new InvalidOperationException($"Command type '{commandType}' must implement {typeof(ICommand<>)}.");

    public static Exception NestedCommandCannotRunRemotely(Type commandType, Exception? innerException = null)
        => new InvalidOperationException(
            $"Nested command '{commandType}' is routed to another host, but a nested command runs " +
            "as a part of its outer command's operation, so it can only run locally. " +
            $"Call it with isOutermost: true, or make the outer command an {nameof(IDelegatingCommand)}.",
            innerException);

    public static Exception LocalCommandHasNoHandler()
        => new InvalidOperationException("LocalCommand.Handler is null.");

    public static Exception CommandContextHasNoOperation()
        => new InvalidOperationException("CommandContext has no handlers providing an Operation (CommandContext.Operation is null).");
    public static Exception ActiveOperationRequired()
        => new InvalidOperationException("This action cannot be performed on completed or inactive Operation.");
    public static Exception TransientScopeOperationCannotHaveEvents()
        => new NotSupportedException("An operation from transient scope cannot have events.");

    public static Exception OperationEventHasNoLoggedAt()
        => new InvalidOperationException(
            $"{nameof(OperationEvent)}.{nameof(OperationEvent.SetDelayBy)} " +
            $"requires {nameof(OperationEvent.LoggedAt)}, " +
            $"which is set by {nameof(Operation)}.{nameof(Operation.AddEvent)}. " +
            $"Call it on the event returned by {nameof(Operation.AddEvent)}.");

    // ServiceCall

    public static Exception ServiceCallCannotBeApplied(string call, string reason)
        => new InvalidOperationException(
            $"A {nameof(ServiceCall)} can't be applied ({reason}): {call}. " +
            "Its caller has no second chance to apply it, so it must not be dropped.");

    public static Exception InvalidationCallsRequireFusion(Type handlerType)
        => new NotSupportedException(
            $"'{handlerType.GetName()}' can't apply {nameof(Operation)}.{nameof(Operation.InvalidationCalls)}: " +
            "only Fusion knows what invalidating a computed value means. AddFusion() registers a " +
            "handler that does.");
}
