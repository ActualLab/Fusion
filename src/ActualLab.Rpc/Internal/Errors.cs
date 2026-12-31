using System.Net.WebSockets;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Rpc.Internal;

/// <summary>
/// Factory methods for RPC-related exceptions used internally throughout the library.
/// </summary>
public static class Errors
{
    public static Exception InvalidResultType(Type expectedType, Type? actualType)
        => new SerializationException(
            $"Invalid call result type: expected '{expectedType.GetName()}', " +
            $"but got '{actualType?.GetName() ?? "null"}'.");

    public static Exception UnknownCallType(byte callTypeId)
        => new KeyNotFoundException($"Unknown CallTypeId: {callTypeId}.");

    public static Exception UnspecifiedServiceMode(Type serviceType, RpcServiceMode mode)
        => new InvalidOperationException(
            $"Service '{serviceType.GetName()}' got {nameof(RpcServiceMode)}.{mode:G}, "
            + "although it must be configured for a specific service mode at this point.");

    public static Exception DistributedServicesMustNotHaveImplementationResolver()
        => new InvalidOperationException("Distributed services must not have an ImplementationResolver.");

    public static Exception ServiceTypeConflict(Type serviceType)
        => new InvalidOperationException($"Service '{serviceType.GetName()}' is already registered.");
    public static Exception ServiceNameConflict(Type serviceType1, Type serviceType2, string serviceName)
        => new InvalidOperationException($"Services '{serviceType1.GetName()}' and '{serviceType2.GetName()}' have the same name '{serviceName}'.");
    public static Exception MethodNameConflict(RpcMethodDef methodDef)
        => new InvalidOperationException($"Service '{methodDef.Service.Type.GetName()}' has 2 or more methods named '{methodDef.Name}'.");

    public static Exception NoService(Type serviceType)
        => new KeyNotFoundException($"Can't resolve service by type: '{serviceType.GetName()}'.");
    public static Exception NoService(string serviceName)
        => new KeyNotFoundException($"Can't resolve service by name: '{serviceName}'.");
    public static Exception NoClient(RpcServiceDef service)
        => new KeyNotFoundException($"RPC service has no client: {service}.");
    public static Exception NoServer(RpcServiceDef service)
        => new KeyNotFoundException($"RPC service has no server: {service}.");
    public static Exception PureClientCannotProcessInboundCalls(string serviceName)
        => new InvalidOperationException($"'{serviceName}' is a pure RPC client, it cannot process inbound RPC calls.");

    public static Exception NoMethod(Type serviceType, MethodInfo method)
        => new KeyNotFoundException($"Can't resolve method '{method.Name}' (by MethodInfo) of '{serviceType.GetName()}'.");
    public static Exception NoMethod(Type serviceType, string methodName)
        => new KeyNotFoundException($"Can't resolve method '{methodName}' (by name) of '{serviceType.GetName()}'.");

    public static Exception Http2ConnectionRequired(Version actualVersion)
        => new RpcException($"RpcHttpClient requires an HTTP/2 (or higher) connection, but the server responded with HTTP/{actualVersion}.");
    public static Exception UnsupportedWireFormat(string? message = null)
        => new RpcWireFormatException(message);
    public static Exception HandshakeFailed()
        => new RpcException("Handshake failed.");
    public static Exception HandshakeFailed(string reason)
        => new RpcException($"Handshake failed: {reason}");
    public static Exception UnsupportedProtocolVersion(int actual, int minimum, int current)
        => new RpcException($"Unsupported RPC protocol version: got {actual}, expected {minimum}..{current}.");
    public static Exception ApiVersionSetTooLarge(string what, int actual, int limit)
        => new RpcException($"Handshake failed: RemoteApiVersionSet {what} is {actual}, but the limit is {limit}.");
    public static Exception PeerChanged()
        => new RpcException("Remote peer has been changed.");
    public static Exception EndpointNotFound(string serviceName, string methodName)
        => new RpcException($"Endpoint not found: '{serviceName}.{methodName}'.");
    public static Exception InvalidCallTypeId(string serviceName, string methodName, string expected, string actual)
        => new RpcException($"Invalid CallTypeId: '{serviceName}.{methodName}' expected '{expected}', but got '{actual}'.");
    public static Exception InboundCallIdConflict(
        long callId,
        (string MethodName, string CallTypeDescription) expected,
        (string MethodName, string CallTypeDescription) actual)
        => new RpcException(
            $"Inbound call #{callId} is already bound to '{expected.MethodName}' ({expected.CallTypeDescription}), " +
            $"but the incoming call is '{actual.MethodName}' ({actual.CallTypeDescription}).");
    public static Exception MatchButNoCachedEntry()
        => new RpcException("The remote server responded with 'Match', but the outbound call has no cached entry.");
    public static Exception EmptyErrorResponse()
        => new RpcException("The remote peer responded with an empty error.");
    public static Exception TooLateToReconnect(string reason)
        => new RpcException($"Too late for this reconnect round: {reason}.");

    public static Exception NoCurrentRpcInboundContext()
        => new InvalidOperationException($"{nameof(RpcInboundContext)}.{nameof(RpcInboundContext.Current)} is unavailable.");
    public static Exception NoCurrentRpcOutboundContext()
        => new InvalidOperationException($"{nameof(RpcOutboundContext)}.{nameof(RpcOutboundContext.Current)} is unavailable.");
    public static Exception RpcOutboundContextChanged()
        => new InvalidOperationException(
            $"The scope returned from {nameof(RpcOutboundContext)}.{nameof(RpcOutboundContext.Activate)} " +
            $"detected context change on its disposal. " +
            $"Most likely the scope was disposed in async continuation / another thread, which should never happen - " +
            $"this scope should be used only in synchronous part of your code that happens " +
            $"right before the async method triggering the outgoing RPC call is invoked.");
    public static Exception RpcOutboundCallSetupChanged()
        => new InvalidOperationException(
            $"The scope returned from {nameof(RpcOutboundCallSetup)}.{nameof(RpcOutboundCallSetup.Activate)} " +
            $"detected Peer change on its disposal. " +
            $"Most likely the scope was disposed in async continuation / another thread, which should never happen - " +
            $"this scope should be used only in synchronous part of your code that happens " +
            $"right before the async method triggering the outgoing RPC call is invoked.");

    public static Exception InvalidItemSize()
        => new SerializationException("Invalid item size. The remainder of the message will be dropped.");
    public static Exception InvalidHeaderFormat(RpcHeader header, DataFormat expectedFormat)
        => new InvalidOperationException($"Header {header} is expected to be a {expectedFormat:G} header.");
    public static Exception UnknownHeaderCode(int code)
        => new SerializationException($"Unknown well-known header code: {code}.");
    public static Exception CannotDeserializeInboundCallArguments(Exception innerException)
        => new SerializationException("Cannot deserialize inbound call arguments.", innerException);

    public static Exception ConnectTimeout(RpcRef rpcRef, TimeSpan? timeout = null)
        => ConnectTimeout(rpcRef.GetRemotePartyName(), timeout);
    public static Exception ConnectTimeout(string remoteParty = "remote host", TimeSpan? timeout = null)
        => new RpcTimeoutException(RpcTimeoutKind.Connect,
            timeout is { } t
                ? $"Timeout while connecting to {remoteParty} ({t.ToShortString()})."
                : $"Timeout while connecting to {remoteParty}.");

    public static Exception PrematureDisconnect()
        => new ChannelClosedException("Connection is closed prematurely.");

    public static Exception CallTimeout(RpcRef rpcRef, TimeSpan? timeout = null)
        => CallTimeout(rpcRef.GetRemotePartyName(), timeout);

    public static Exception CallTimeout(string remoteParty = "remote host", TimeSpan? timeout = null)
        => new RpcTimeoutException(RpcTimeoutKind.Run,
            timeout is { } t
                ? $"The {remoteParty} didn't respond in time ({t.ToShortString()})."
                : $"The {remoteParty} didn't respond in time.");
    public static Exception DelayTimeout(RpcRef rpcRef, TimeSpan timeout)
        => new RpcTimeoutException(RpcTimeoutKind.Delay,
            $"The {rpcRef.GetRemotePartyName()} didn't respond in time ({timeout.ToShortString()}), "
            + "the delayed call is aborted.");

    public static Exception HandshakeTimeout()
        => new RpcTimeoutException(RpcTimeoutKind.Handshake, "Timeout while waiting for RPC handshake.");
    public static Exception KeepAliveTimeout()
        => new RpcTimeoutException(RpcTimeoutKind.KeepAlive, "Timeout while waiting for RPC keep-alive.");

    public static Exception Timeout(RpcTimeoutKind timeoutKind, RpcRef rpcRef, TimeSpan timeout)
        => timeoutKind switch {
            RpcTimeoutKind.Connect => ConnectTimeout(rpcRef, timeout),
            RpcTimeoutKind.Run => CallTimeout(rpcRef, timeout),
            RpcTimeoutKind.Delay => DelayTimeout(rpcRef, timeout),
            _ => new RpcTimeoutException(timeoutKind),
        };

    public static Exception ClientRpcRefExpected(string argumentName)
        => new ArgumentOutOfRangeException(argumentName, "Client RpcRef is expected.");
    public static Exception ServerRpcRefExpected(string argumentName)
        => new ArgumentOutOfRangeException(argumentName, "Server RpcRef is expected.");
    public static Exception BackendCommandRequiresBackendPeer()
        => new NotSupportedException("Backend command requires a peer with Ref.IsBackend.");
    public static Exception BackendRpcRefExpected(string argumentName)
        => new ArgumentOutOfRangeException(argumentName, "Backend RpcRef is expected.");

    public static Exception InvalidRpcObjectKind(RpcObjectKind expectedKind)
        => new InvalidOperationException($"Invalid IRpcObject kind (expected: {expectedKind}).");
    public static Exception RpcObjectIsAlreadyUsed()
        => new InvalidOperationException("This IRpcObject is already used in some other call.");

    public static Exception RemoteRpcStreamCanBeEnumeratedJustOnce()
        => new InvalidOperationException("Remote RpcStream can be enumerated just once.");

    public static Exception RpcStreamNotFoundOrDisconnected()
        => new RpcStreamNotFoundException();
    public static RpcRerouteException RpcStreamPeerRerouted()
        => RpcRerouteException.MustReroute("the route of RpcStream's peer has changed, and streams can't be rerouted");
    public static Exception RpcStreamInvalidPosition()
        => new InvalidOperationException("RpcStream position is invalid.");
    public static Exception RpcStreamAckWindowExceeded(long index, long ackedIndex, int ackAdvance)
        => new RpcResourceLimitExceededException(
            $"RpcStream sender ran past its ack window: reached {index}, "
            + $"acknowledged {ackedIndex}, AckAdvance is {ackAdvance}.");
    public static Exception RpcStreamAckAdvanceTooLarge(int ackAdvance, int maxAckAdvance)
        => new RpcResourceLimitExceededException(
            $"RpcStream.AckAdvance is too large: {ackAdvance} > {maxAckAdvance} (RpcLimits.MaxAckAdvance).");
    public static Exception RpcStreamAckPeriodTooLarge(int ackPeriod, int maxAckPeriod)
        => new RpcResourceLimitExceededException(
            $"RpcStream.AckPeriod is too large: {ackPeriod} > {maxAckPeriod} (RpcLimits.MaxAckPeriod).");
    public static Exception RpcStreamAckPeriodExceedsAckAdvance(int ackPeriod, int ackAdvance)
        => new InvalidOperationException(
            $"RpcStream.AckPeriod must not exceed AckAdvance, but {ackPeriod} > {ackAdvance}.");
    public static Exception RpcStreamBatchTooLarge(int size)
        => new RpcResourceLimitExceededException(
            $"RpcStream batch is too large: {size} > {RpcStream.MaxBatchSize}.");

    public static Exception InvalidWebSocketMessageType(WebSocketMessageType type, WebSocketMessageType expectedType)
        => new InvalidOperationException($"Invalid WebSocket message type: got {type:G}, but expected {expectedType:G}.");

    public static RpcException OutboundCallFailedNoConnection(Exception? innerException = null)
        => new("Outbound call failed: not connected and AwaitForConnection is not set.", innerException);
    public static RpcException OutboundCallFailedCannotReconnect(Exception? innerException = null)
        => new("Outbound call failed: disconnected and AllowReconnect is not set.", innerException);
    public static RpcException OutboundCallFailedCannotResend(Exception? innerException = null)
        => new("Outbound call failed: reconnected to a different peer and AllowResend is not set.", innerException);

    public static RpcException OutboundCallFailedUnknownAfterReconnect(Exception? innerException = null)
        => new("Outbound call failed: the peer doesn't know the call after reconnect and AllowResend is not set.", innerException);

    public static Exception CannotExecuteInterfaceCallLocally()
        => new InvalidOperationException(
            "Cannot execute interface call locally (no local call invoker). "
            + "This error may occur due to a bug in RPC proxy or interceptor setup.");
    public static Exception SystemCallsMustBePrerouted()
        => new InvalidOperationException("System calls must be prerouted.");

    public static Exception InvalidRpcRefAddress(string id)
        => new ArgumentException($"Invalid {nameof(RpcRef)}.{nameof(RpcRef.Address)}: \"{id}\".", nameof(id));
}
