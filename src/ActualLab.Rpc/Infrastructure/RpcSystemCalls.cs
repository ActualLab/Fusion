using ActualLab.Interception;
using ActualLab.Interception.Serialization;
using ActualLab.Rpc.Internal;
using ActualLab.Rpc.Serialization;
using Errors = ActualLab.Rpc.Internal.Errors;

namespace ActualLab.Rpc.Infrastructure;

/// <summary>
/// Defines the contract for system-level RPC calls (handshake, result delivery, streaming, etc.).
/// </summary>
public interface IRpcSystemCalls : IRpcSystemService
{
    // Handshake & Reconnected
    public Task<RpcNoWait> Handshake(RpcHandshake handshake);
    public Task<byte[]> Reconnect(
        int handshakeIndex, Dictionary<int, byte[]> completedStagesData, CancellationToken cancellationToken);

    // Regular calls
    public Task<RpcNoWait> Ok(object? result);
    public Task<RpcNoWait> Error(ExceptionInfo error);
    public Task<RpcNoWait> Cancel();
    // Match. If the client sent just a part of the hash, the hash header stores the rest of the server's one.
    public Task<RpcNoWait> M();
    public Task<Unit> NotFound(string serviceName, string methodName);

    // Objects
    public Task<RpcNoWait> KeepAlive(long[] localIds);
    public Task<RpcNoWait> Disconnect(long[] localIds);

    // Streams
    public Task<RpcNoWait> Ack(long nextIndex, Guid hostId = default);
    public Task<RpcNoWait> AckEnd(Guid hostId = default);
    public Task<RpcNoWait> I(long index, object? item);
    public Task<RpcNoWait> B(long index, object? items);
    public Task<RpcNoWait> End(long index, ExceptionInfo error);
}

/// <summary>
/// Implements <see cref="IRpcSystemCalls"/> to handle system-level RPC messages on the receiving side.
/// </summary>
public sealed class RpcSystemCalls(IServiceProvider services)
    : RpcServiceBase(services), IRpcSystemCalls, IRpcPolymorphicArgumentHandler
{
    public const string Name = "$sys";
    public const string OkMethodName = nameof(Ok);
    public const string ItemMethodName = nameof(I);
    public const string BatchMethodName = nameof(B);

    public Task<RpcNoWait> Handshake(RpcHandshake handshake)
        => RpcNoWait.Tasks.Completed; // Does nothing: this call is processed inside RpcPeer.OnRun

    public Task<byte[]> Reconnect(
        int handshakeIndex,
        Dictionary<int, byte[]> completedStagesData,
        CancellationToken cancellationToken)
    {
        var context = RpcInboundContext.GetCurrent();
        var peer = context.Peer;
        var connectionState = peer.ConnectionState.Value;
        if (connectionState.OwnHandshake is not { } ownHandshake)
            throw Errors.TooLateToReconnect("already disconnected");
        if (ownHandshake.Index != handshakeIndex)
            throw Errors.TooLateToReconnect($"own handshake index {ownHandshake.Index} != {handshakeIndex}");
        if (!connectionState.TryClaimReconnect())
            throw Errors.TooLateToReconnect("this connection was already reconnected");

        CancellationToken readerToken;
        try {
            readerToken = connectionState.ReaderTokenSource!.Token;
        }
        catch (ObjectDisposedException) {
            throw Errors.TooLateToReconnect("already disposed");
        }

        var reportedCallIds = new HashSet<long>();
        var unknownCallIds = new HashSet<long>();
        var inboundCalls = peer.InboundCalls;
        foreach (var (completedStage, data) in completedStagesData) {
            var callIds = IncreasingSeqCompressor.Deserialize(data);
            foreach (var callId in callIds) {
                reportedCallIds.Add(callId);
                var call = inboundCalls.Get(callId);
                var reprocessTask = call?.TryReprocess(completedStage, readerToken);
                if (reprocessTask is null)
                    unknownCallIds.Add(callId);
            }
        }
        foreach (var call in inboundCalls)
            if (!reportedCallIds.Contains(call.Id))
                call.AbortIfAbandoned(readerToken);

        var result = IncreasingSeqCompressor.Serialize(unknownCallIds.OrderBy(x => x));
        return Task.FromResult(result);
    }

    public Task<RpcNoWait> Ok(object? result)
    {
        var context = RpcInboundContext.GetCurrent();
        if (context.RelatedObject is RpcOutboundCall outboundCall) // IsValidCall sets it
            outboundCall.SetResult(result, context);
        return RpcNoWait.Tasks.Completed;
    }

    public Task<RpcNoWait> Error(ExceptionInfo error)
    {
        var context = RpcInboundContext.GetCurrent();
        var peer = context.Peer;
        var outboundCallId = context.Message.RelatedId;
        // The call is looked up before ToException(), so an unmatched RelatedId never resolves
        // the peer-supplied exception type name
        var outboundCall = peer.OutboundCalls.Get(outboundCallId);
        if (outboundCall is null)
            return RpcNoWait.Tasks.Completed;

        // ToException() returns null for ExceptionInfo.None, and SetError requires a non-null exception
        var exception = error.ToException() ?? Errors.EmptyErrorResponse();
        if (exception is RpcRerouteException)
            Log.LogWarning(exception, "Got RpcRerouteException from remote peer");
        outboundCall.SetError(exception, context);
        return RpcNoWait.Tasks.Completed;
    }

    public Task<RpcNoWait> Cancel()
    {
        var context = RpcInboundContext.GetCurrent();
        var peer = context.Peer;
        var inboundCallId = context.Message.RelatedId;
        var inboundCall = peer.InboundCalls.Get(inboundCallId);
        if (inboundCall is not null) {
            peer.Log.IfEnabled(LogLevel.Debug)
                ?.LogDebug("Remote call cancelled on the client side: {Call}", inboundCall);
            inboundCall.Cancel();
        }
        return RpcNoWait.Tasks.Completed;
    }

    public Task<RpcNoWait> M()
    {
        var context = RpcInboundContext.GetCurrent();
        var peer = context.Peer;
        var outboundCallId = context.Message.RelatedId;
        context.Message.Headers.TryGet(WellKnownRpcHeaders.Hash, out var hashSuffixHeader);
        peer.OutboundCalls.Get(outboundCallId)?.SetMatchOrMismatch(hashSuffixHeader.AsBytes(), context);
        return RpcNoWait.Tasks.Completed;
    }

    public Task<Unit> NotFound(string serviceName, string methodName)
        => throw Errors.EndpointNotFound(serviceName, methodName);

    public Task<RpcNoWait> KeepAlive(long[] localIds)
    {
        var context = RpcInboundContext.GetCurrent();
        var peer = context.Peer;
        peer.SharedObjects.KeepAlive(localIds);
        return RpcNoWait.Tasks.Completed;
    }

    public Task<RpcNoWait> Disconnect(long[] localIds)
    {
        var context = RpcInboundContext.GetCurrent();
        var peer = context.Peer;
        peer.RemoteObjects.Disconnect(localIds);
        return RpcNoWait.Tasks.Completed;
    }

    public Task<RpcNoWait> Ack(long nextIndex, Guid hostId = default)
    {
        var context = RpcInboundContext.GetCurrent();
        var peer = context.Peer;
        var localId = context.Message.RelatedId;
        if (peer.SharedObjects.Get(localId) is RpcSharedStream stream)
            stream.OnAck(nextIndex, hostId);
        else
            peer.Hub.SystemCallSender.Disconnect(peer, [localId]);
        return RpcNoWait.Tasks.Completed;
    }

    public Task<RpcNoWait> AckEnd(Guid hostId = default)
        => Ack(long.MaxValue, hostId);

    public Task<RpcNoWait> I(long index, object? item)
    {
        var context = RpcInboundContext.GetCurrent();
        if (context.RelatedObject is RpcStream stream) // IsValidCall sets it
            stream.OnItem(index, item);
        return RpcNoWait.Tasks.Completed;
    }

    public Task<RpcNoWait> B(long index, object? items)
    {
        var context = RpcInboundContext.GetCurrent();
        if (context.RelatedObject is RpcStream stream) // IsValidCall sets it
            stream.OnBatch(index, items);
        return RpcNoWait.Tasks.Completed;
    }

    public Task<RpcNoWait> End(long index, ExceptionInfo error)
    {
        var context = RpcInboundContext.GetCurrent();
        var peer = context.Peer;
        var localId = context.Message.RelatedId;
        if (peer.RemoteObjects.Get(localId) is RpcStream stream)
            stream.OnEnd(index, error.IsNone ? null : error.ToException());
        return RpcNoWait.Tasks.Completed;
    }

    // IRpcDynamicCallHandler

    public bool IsValidCall(RpcInboundContext context, ref ArgumentList arguments, ref bool needsArgumentPolymorphism)
    {
        var call = context.Call;
        RpcStream? stream;
        var systemCallKind = call.MethodDef.SystemMethodKind;
        if (!systemCallKind.HasPolymorphicResult()) // Most frequent path
            return false;

        // Only Ok, Item, and Batch calls have polymorphic results
        if (systemCallKind == RpcSystemMethodKind.Ok) { // Next frequent path
            var outboundCall = context.Peer.OutboundCalls.Get(context.Message.RelatedId);
            if (outboundCall is null)
                return false;

            context.RelatedObject = outboundCall;
            var outboundMethodDef = outboundCall.MethodDef;
            arguments = outboundMethodDef.ResultListType.Factory.Invoke();
            needsArgumentPolymorphism = outboundMethodDef.HasPolymorphicResult;
            return true;
        }

        if (systemCallKind == RpcSystemMethodKind.Item) {
            stream = context.Peer.RemoteObjects.Get(context.Message.RelatedId) as RpcStream;
            if (stream is null)
                return false;

            context.RelatedObject = stream;
            arguments = stream.CreateStreamItemArguments();
            needsArgumentPolymorphism = ArgumentListSerializer.IsPolymorphic(stream.ItemType);
            return true;
        }

        // If we're here, systemCallKind == RpcSystemCallKind.Batch
        stream = context.Peer.RemoteObjects.Get(context.Message.RelatedId) as RpcStream;
        if (stream is null)
            return false;

        context.RelatedObject = stream;
        needsArgumentPolymorphism = ArgumentListSerializer.IsPolymorphic(stream.ItemType);
        // T[] is the exact expected type, and it's also the bound the wire-supplied item type is
        // checked against - so the only types accepted here are the U[] (U : T) the sender can
        // actually produce. ArgumentListSerializer.IsPolymorphic sees through the array, so this
        // no longer has to be widened to object to reach the polymorphic path.
        arguments = stream.CreateStreamBatchArguments();
        return true;
    }
}
