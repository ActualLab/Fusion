using ActualLab.CommandR.Internal;
using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;
using CommanderErrors = ActualLab.CommandR.Internal.Errors;
using Errors = ActualLab.Rpc.Internal.Errors;

namespace ActualLab.CommandR.Rpc;

/// <summary>
/// A command filter that routes commands to remote RPC peers or executes them
/// locally, with automatic rerouting on topology changes.
/// </summary>
public sealed class RpcCommandHandler(IServiceProvider services) : ICommandHandler<ICommand>
{
    private IServiceProvider Services { get; } = services;
    // AddCommander() doesn't add RPC, so RpcHub is null in a container without it
    private RpcHub? RpcHub { get; } = services.GetService<RpcHub>();
    private ILogger Log => field ??= Services.LogFor(GetType());

    [CommandFilter(Priority = CommanderCommandHandlerPriority.RpcRoutingCommandHandler)]
    public Task OnCommand(ICommand command, CommandContext context, CancellationToken cancellationToken)
    {
        if (RpcHub is not { } rpcHub)
            return context.InvokeRemainingHandlers(cancellationToken); // No RPC -> nothing to route

        var finalHandler = context.ExecutionState.Handlers.FinalHandler;
        if (finalHandler is not IMethodCommandHandler methodHandler)
            return context.InvokeRemainingHandlers(cancellationToken); // Final handler isn't a method handler

        var serviceType = methodHandler.ServiceType;
        var method = methodHandler.Method;
        if (GetRpcMethodDef(rpcHub, serviceType, method) is not { } rpcMethodDef)
            return context.InvokeRemainingHandlers(cancellationToken); // Not an RPC method

        var isDistributedOrClient =
            rpcMethodDef.Service.Mode is RpcServiceMode.Distributed or RpcServiceMode.Client
            || serviceType.NonProxyType().IsInterface; // The final handler's service is an interface
        if (!isDistributedOrClient)
            return context.InvokeRemainingHandlers(cancellationToken);

        // If we're here, the final handler's service is a distributed RPC service or a pure RPC client

        var isInboundRpc = context.IsOutermost && context.Items.KeylessGet<RpcInboundCall>() is not null;
        var routingMode = isInboundRpc ? RpcRoutingMode.Inbound : RpcRoutingMode.Outbound;
        return HandleWithRerouting();

        async Task HandleWithRerouting() {
            var baseExecutionState = context.ExecutionState;
            var preFinalExecutionState = baseExecutionState.PreFinalState;
            var itemsBackup = context.Items.Snapshot;
            var rerouteCount = 0;
            while (true) {
                var args = ArgumentList.New(command, cancellationToken);
                var peer = rpcMethodDef.RouteCall(args, routingMode);
                var route = peer.Route;
                try {
                    if (peer.ConnectionKind is not RpcPeerConnectionKind.Local) {
                        if (!context.IsOutermost)
                            throw CommanderErrors.NestedCommandCannotRunRemotely(command.GetType());
                        if (!rpcMethodDef.RemoteExecutionMode.HasFlag(RpcRemoteExecutionMode.AwaitForConnection)
                            && !peer.ConnectionState.Value.IsConnected())
                            throw Errors.OutboundCallFailedNoConnection();

                        // Remote call -> send the RPC call by invoking the final handler
                        context.ExecutionState = preFinalExecutionState;
                        context.Items.KeylessSet(new RpcOutboundCallSetup(peer));
                        await context.InvokeRemainingHandlers(cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    // Local call -> continue the pipeline
                    var linkedCts = await route
                        // ReSharper disable once PossiblyMistakenUseOfCancellationToken
                        .PrepareLocalExecution(rpcMethodDef, addDependency: false, cancellationToken)
                        .ConfigureAwait(false);
                    try {
                        context.ExecutionState = baseExecutionState;
                        context.Items.KeylessSet(new RpcOutboundCallSetup(peer));
                        await context
                            .InvokeRemainingHandlers(linkedCts?.Token ?? cancellationToken)
                            .ConfigureAwait(false);
                        return;
                    }
                    // ReSharper disable once PossiblyMistakenUseOfCancellationToken
                    catch (OperationCanceledException e) when (route.MustConvertToRpcRerouteException(e, linkedCts, cancellationToken)) {
                        throw RpcRerouteException.MustReroute();
                    }
                    finally {
                        linkedCts.CancelAndDisposeSilently();
                    }
                }
                catch (RpcRerouteException e) {
                    Services.ThrowIfDisposedOrDisposing();
                    // A nested command runs in its outer command's operation, which can't follow it elsewhere
                    if (!context.IsOutermost)
                        throw CommanderErrors.NestedCommandCannotRunRemotely(command.GetType(), e);
                    // Re-executing a committed operation would apply its effects twice
                    if (context.TryGetOperation()?.Scope is { IsCommitted: true })
                        throw;

                    ++rerouteCount;
                    RpcInstruments.RegisterReroute(rpcMethodDef, routingMode);
                    context.ResetResult();
                    // The next attempt must start a new operation: the failed one's scope is closed,
                    // and the scope providers would dispose it once again
                    context.ChangeOperation(null);
                    context.Items.Snapshot = itemsBackup;
                    Log.LogWarning(e, "Rerouting command #{RerouteCount}: {Command}",
                        rerouteCount, context.UntypedCommand);
                    await rpcHub.InternalServices.OutboundCallOptions.ReroutingDelayer
                        .Invoke(rpcMethodDef, rerouteCount, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    // Private methods

    private RpcMethodDef? GetRpcMethodDef(RpcHub rpcHub, Type serviceType, MethodInfo method)
    {
        var serviceDef = rpcHub.ServiceRegistry.Get(serviceType);
        if (serviceDef is null || !serviceDef.Mode.IsAnyClient())
            return null; // Not a client or distributed RPC service

        var methodDef = serviceDef.FindMethod(method);
        if (methodDef is null)
            return null; // The handling method isn't exposed via RPC

        if (methodDef.ParameterTypes is not { Length: 2 }) {
            // A bug in user code: the method must have just 2 parameters
            Log.LogError(
                "RpcMethodDef matching '{ServiceType}.{Method}' must have 2 parameters instead of {ParameterCount}",
                serviceType.GetName(), method.Name, methodDef.ParameterTypes.Length);
            return null;
        }
        return methodDef;
    }
}
