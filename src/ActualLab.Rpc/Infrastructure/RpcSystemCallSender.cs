using ActualLab.Interception;
using ActualLab.Interception.Serialization;
using ActualLab.Resilience;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Serialization;

namespace ActualLab.Rpc.Infrastructure;

/// <summary>
/// Sends system-level RPC calls (handshake, ok, error, stream control) to a peer's transport.
/// </summary>
public sealed class RpcSystemCallSender : RpcServiceBase
{
    public readonly RpcServiceDef ServiceDef;
    public readonly IRpcSystemCalls Client;

    public RpcMethodDef HandshakeMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.Handshake)));
    public RpcMethodDef OkMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.Ok)));
    public RpcMethodDef ErrorMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.Error)));
    public RpcMethodDef CancelMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.Cancel)));

    public RpcMethodDef MatchMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.M)));
    public RpcMethodDef NotFoundMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.NotFound)));
    public RpcMethodDef KeepAliveMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.KeepAlive)));
    public RpcMethodDef DisconnectMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.Disconnect)));
    public RpcMethodDef AckMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.Ack)));
    public RpcMethodDef AckEndMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.AckEnd)));
    public RpcMethodDef ItemMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.I)));
    public RpcMethodDef BatchMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.B)));
    public RpcMethodDef EndMethodDef
        => field ??= ServiceDef.Methods.Single(m => Equals(m.MethodInfo.Name, nameof(IRpcSystemCalls.End)));

    public RpcSystemCallSender(IServiceProvider services)
        : base(services)
    {
        ServiceDef = Hub!.ServiceRegistry.Get<IRpcSystemCalls>()!;
        Client = Hub!.GetClient<IRpcSystemCalls>();
    }

    // Handshake

    public void Handshake(
        RpcPeer peer,
        RpcTransport transport, // Handshake is sent before exposing the Transport, so we pass it directly
        RpcHandshake handshake)
    {
        var context = new RpcOutboundContext(peer);
        var call = context.PrepareCallForSendNoWait(HandshakeMethodDef, ArgumentList.New(handshake))!;
        var message = call.CreateOutboundMessage(
            call.Context.RelatedId, needsPolymorphism: false, sendHandler: null);
        if (call.Peer.CallLogger.IsLogged(call))
            call.Peer.CallLogger.LogOutbound(call, message);
        transport.Send(message, peer.StopToken);
    }

    // Regular calls

    public void Complete<TResult>(
        RpcPeer peer, RpcInboundCall inboundCall, Result<TResult> result,
        bool needsArgumentPolymorphism,
        RpcHeader[]? headers = null)
    {
        var (value, error) = result;
        if (error is null)
            Ok(peer, inboundCall, value, needsArgumentPolymorphism, headers);
        else
            Error(peer, inboundCall, result.Error!, headers);
    }

    public void Ok<TResult>(
        RpcPeer peer, RpcInboundCall inboundCall, TResult result,
        bool needsArgumentPolymorphism,
        RpcHeader[]? headers = null)
    {
        try {
#pragma warning disable MA0100
            var context = new RpcOutboundContext(peer, inboundCall.Id, headers) {
                InboundCall = inboundCall.TryPrepareTraceCompletion(null) ? inboundCall : null,
            };
            var call = context.PrepareCallForSendNoWait(OkMethodDef, ArgumentList.New(result))!;
            if (!inboundCall.Context.Message.Headers.TryGet(WellKnownRpcHeaders.Hash, out var inboundHashHeader)) {
                call.SendNoWait(needsArgumentPolymorphism, RpcSendHandlers.PropagateToInboundCall);
                return;
            }

            var (message, hash) = call.CreateOutboundMessageWithHashHeader(
                call.Context.RelatedId, needsArgumentPolymorphism, RpcSendHandlers.PropagateToInboundCall);
            var inboundHash = inboundHashHeader.AsBytes();
            if (inboundHash.Length == 0 || !hash.AsSpan().StartsWith(inboundHash))
                call.SendNoWait(message);
            else if (inboundHash.Length == hash.Length)
                Match(peer, inboundCall, headers);
            else if (peer.MessageSerializer.SupportsBinaryHeaders) {
                var hashSuffixHeader = new RpcHeader(WellKnownRpcHeaders.Hash, hash).Slice(inboundHash.Length);
                Match(peer, inboundCall, headers.With(hashSuffixHeader));
            }
            else // Only the clients using formats with binary headers are known to support the suffix in $sys.M
                call.SendNoWait(message);
#pragma warning restore MA0100
        }
        catch (Exception error) when (!RpcSendHandlers.IsAutoHandledError(error)) {
            Log.LogError(error, "Failed to send Ok response for call #{CallId}", inboundCall.Id);
            Error(peer, inboundCall, error, headers, traceError: error);
        }
    }

    public void Error(
        RpcPeer peer, RpcInboundCall inboundCall, Exception error,
        RpcHeader[]? headers = null)
        => Error(peer, inboundCall, error, headers, traceError: null);

    public void Error(
        RpcPeer peer, long callId, Exception error,
        RpcHeader[]? headers = null)
    {
        if (MustOmitError(peer, error))
            return;

        var context = new RpcOutboundContext(peer, callId, headers);
        var call = context.PrepareCallForSendNoWait(ErrorMethodDef, ArgumentList.New(error.ToExceptionInfo()))!;
        call.SendNoWait(needsPolymorphism: false);
    }

    private void Error(
        RpcPeer peer,
        RpcInboundCall inboundCall,
        Exception error,
        RpcHeader[]? headers,
        Exception? traceError)
    {
        if (MustOmitError(peer, error)) {
            inboundCall.CompleteTrace(traceError);
            return;
        }

        var context = new RpcOutboundContext(peer, inboundCall.Id, headers) {
            InboundCall = inboundCall.TryPrepareTraceCompletion(traceError) ? inboundCall : null,
        };
        var call = context.PrepareCallForSendNoWait(ErrorMethodDef, ArgumentList.New(error.ToExceptionInfo()))!;
        call.SendNoWait(needsPolymorphism: false, RpcSendHandlers.CompleteInboundCall);
    }

    public void Cancel(RpcPeer peer, long callId, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, callId, headers);
        var call = context.PrepareCallForSendNoWait(CancelMethodDef, ArgumentList.Empty)!;
        call.SendNoWait(needsPolymorphism: false);
    }

    public void Match(RpcPeer peer, long callId, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, callId, headers);
        var call = context.PrepareCallForSendNoWait(MatchMethodDef, ArgumentList.Empty)!;
        call.SendNoWait(needsPolymorphism: false);
    }

    private void Match(RpcPeer peer, RpcInboundCall inboundCall, RpcHeader[]? headers)
    {
        var context = new RpcOutboundContext(peer, inboundCall.Id, headers) {
            InboundCall = inboundCall.TryPrepareTraceCompletion(null) ? inboundCall : null,
        };
        var call = context.PrepareCallForSendNoWait(MatchMethodDef, ArgumentList.Empty)!;
        call.SendNoWait(needsPolymorphism: false, RpcSendHandlers.CompleteInboundCall);
    }

    // Objects

    public void KeepAlive(RpcPeer peer, long[] localIds, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, headers);
        var call = context.PrepareCallForSendNoWait(KeepAliveMethodDef, ArgumentList.New(localIds))!;
        call.SendNoWait(needsPolymorphism: false);
    }

    public void Disconnect(RpcPeer peer, long[] localIds, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, headers);
        var call = context.PrepareCallForSendNoWait(DisconnectMethodDef, ArgumentList.New(localIds))!;
        call.SendNoWait(needsPolymorphism: false);
    }

    // Streams

    public void Ack(RpcPeer peer, long localId, long nextIndex, Guid hostId, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, localId, headers);
        var call = context.PrepareCallForSendNoWait(AckMethodDef, ArgumentList.New(nextIndex, hostId))!;
        call.SendNoWait(needsPolymorphism: false);
    }

    public void AckEnd(RpcPeer peer, long localId, Guid hostId, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, localId, headers);
        var call = context.PrepareCallForSendNoWait(AckEndMethodDef, ArgumentList.New(hostId))!;
        call.SendNoWait(needsPolymorphism: false);
    }

    public void Item<TItem>(RpcPeer peer, long localId, long index, TItem item, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, localId, headers);
#pragma warning disable MA0100
        var call = context.PrepareCallForSendNoWait(ItemMethodDef, ArgumentList.New(index, item))!;
        call.SendNoWait(needsPolymorphism: true, RpcSendHandlers.EndStream);
#pragma warning restore MA0100
    }

    public void Batch<TItem>(RpcPeer peer, long localId, long index, TItem[] items, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, localId, headers);
#pragma warning disable MA0100
        // object, not object?[]: TItem is unconstrained, so an RpcStream<int> batch is an int[].
        // It also keeps the writer emitting an explicit item type name for every batch, which
        // receivers predating IsPolymorphic's array support require.
        var arguments = ArgumentListSerializer.IsPolymorphic(typeof(TItem))
            ? ArgumentList.New(index, (object)items)
            : ArgumentList.New(index, items);
        var call = context.PrepareCallForSendNoWait(BatchMethodDef, arguments)!;
        call.SendNoWait(needsPolymorphism: true, RpcSendHandlers.EndStream);
#pragma warning restore MA0100
    }

    public void End(RpcPeer peer, long localId, long index, Exception? error, RpcHeader[]? headers = null)
    {
        var context = new RpcOutboundContext(peer, localId, headers);
        var call = context.PrepareCallForSendNoWait(EndMethodDef, ArgumentList.New(index, error.ToExceptionInfo()))!;
        call.SendNoWait(needsPolymorphism: false);
    }

    // Private methods

    // A stopping peer in KeepInboundCallsIncomplete mode doesn't report the errors its stop causes: the client
    // resends these calls on reconnect. RpcRerouteException is an actual response telling it to reroute.
    private static bool MustOmitError(RpcPeer peer, Exception error)
        => peer.StopToken.IsCancellationRequested
            && error is not RpcRerouteException
            && (error is OperationCanceledException || error.IsServiceProviderDisposedException())
            && RpcPeerStopModeExt.ComputeFor(peer) == RpcPeerStopMode.KeepInboundCallsIncomplete;
}
