using System.Diagnostics;
using System.Globalization;
using ActualLab.Caching;
using ActualLab.Interception.Serialization;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Serialization;
using Errors = ActualLab.Internal.Errors;

namespace ActualLab.Rpc.Infrastructure;

/// <summary>
/// Represents an outbound RPC call sent to a remote peer, tracking its result and completion.
/// </summary>
public abstract class RpcOutboundCall(RpcOutboundContext context)
    : RpcCall(context.MethodDef!)
{
    private static readonly ConcurrentDictionary<
        (byte CallTypeId, Type ReturnType),
        Func<RpcOutboundContext, RpcOutboundCall>> FactoryCache = new();

    private int _isSent;
    private long _startedAt;

    protected AsyncTaskMethodBuilder<object?> ResultSource;

    public override string DebugTypeName => "->";

    public readonly RpcOutboundContext Context = context;
    public readonly RpcPeer Peer = context.Peer!;
    public readonly RpcCacheInfoCaptureMode CacheInfoCaptureMode = context.CacheInfoCapture?.CaptureMode ?? default;
    public bool IsLongLiving { get; init; }
    // Set by OnCacheFallbackDelay once the caller was handed something to show. Such a call must
    // stay pending across the disconnect - it is what validates the served value on reconnect.
    public bool IsCacheFallbackServed { get; protected set; }

    // False only while the call is still waiting for a connection - reconnect processing applies to sent calls alone.
    // A call registered while the peer is connecting can be sent both by Invoke and by
    // RpcOutboundCallTracker.SendUnsent; TrySendRegistered's CAS on this flag is what picks one.
    public bool IsSent {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Volatile.Read(ref _isSent) != 0;
    }

    public Task<object?> ResultTask {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ResultSource.Task;
    }

    public virtual int CompletedStage
        => ResultSource.Task.IsCompleted
            ? RpcCallStage.ResultReady | RpcCallStage.Unregistered
            : 0;

    public string CompletedStageName => RpcCallStage.GetName(CompletedStage);

    // Relative to Moment.CpuNow. Volatile, because other threads read it, and 32-bit reads could be torn.
    public Moment StartedAt {
        get => new(Volatile.Read(ref _startedAt));
        set => Volatile.Write(ref _startedAt, value.EpochOffsetTicks);
    }

    public CancellationTokenRegistration CancellationHandler;

    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume RPC-related code is fully preserved")]
    public static Func<RpcOutboundContext, RpcOutboundCall> GetFactory(RpcMethodDef methodDef)
        => GetFactory(methodDef, methodDef.CallType.Id);

    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume RPC-related code is fully preserved")]
    public static Func<RpcOutboundContext, RpcOutboundCall> GetFactory(RpcMethodDef methodDef, byte callTypeId)
        => FactoryCache.GetOrAdd(
            (callTypeId, methodDef.UnwrappedReturnType),
            static key => {
                var callType = RpcCallTypes.Resolve(key.CallTypeId);
                if (callType.OutboundCallFactoryType is { } factoryType)
                    return GenericInstanceCache.Get<Func<RpcOutboundContext, RpcOutboundCall>>(
                        factoryType, key.ReturnType);

                var type = callType.OutboundCallType.MakeGenericType(key.ReturnType);
                return (Func<RpcOutboundContext, RpcOutboundCall>)type
                    .GetConstructorDelegate(typeof(RpcOutboundContext))!;
            });

    public override string ToString()
    {
        var context = Context;
        var headers = context.Headers.OrEmpty();
        var arguments = context.Arguments;
        var methodDef = context.MethodDef;

        var isAnyStreaming = methodDef != null && methodDef.SystemMethodKind.IsAnyStreaming();
        var relatedId = context.RelatedId;
        var completedStageName = CompletedStageName;
        var result = string.Concat(
            DebugTypeName,
            isAnyStreaming ? " ~" : " #",
            (relatedId != 0 ? relatedId : Id).ToString(CultureInfo.InvariantCulture),
            " ",
            methodDef?.FullName ?? "n/a",
            arguments?.ToString() ?? "(n/a)",
            headers.Length > 0 ? $", Headers: {headers.ToDelimitedString()}" : "",
            completedStageName.IsNullOrEmpty() ? "" : $" @{completedStageName}");
        return result;
    }

    public Task<object?> Invoke()
    {
        if (CacheInfoCaptureMode == RpcCacheInfoCaptureMode.KeyOnly) {
            RegisterCacheKeyOnly();
            return ResultTask;
        }

        if (NoWait) {
            // NoWait always means "send immediately, even if disconnected"
            SendNoWait(MethodDef.HasPolymorphicArguments, RpcSendHandlers.PropagateToCall);
            return ResultTask;
        }

        // Register first, then send: a peer that connects in between leaves the call to
        // SendUnsent, and one that was already connected leaves it to us. Both may fire -
        // TrySendRegistered is what makes only one of them send.
        var transport = Peer.Transport;
        if (Register())
            TrySendRegistered(transport);

        // Nothing waits for the connection here. A call that cannot be sent yet simply stays
        // registered, and every way it can fail - ConnectTimeout, reroute, cancellation - reaches
        // it as SetError: from RpcOutboundCallTracker.HandleDisconnect, from TryReroute via
        // RpcPeer.OnRouteChanged, and from the handler Register installed.
        return ResultTask;
    }

    // Overridden by RpcOutboundComputeCall, which owns the error; a plain call has no such rule
    public virtual Exception? GetOwnHubCallError()
        => null;

    // Disconnect handlers - see RpcOutboundCallTracker.HandleDisconnect

    public virtual bool OnCacheFallbackDelay()
        => false; // Plain calls have nothing to fall back to

    public virtual void OnConnectTimeout(TimeSpan timeout)
        => SetError(Internal.Errors.ConnectTimeout(Peer.Ref, timeout), context: null, assumeCancelled: false);

    public bool Register()
    {
        if (!Peer.OutboundCalls.Register(this))
            return false;

        var cancellationToken = Context.CancellationToken;
        if (!cancellationToken.CanBeCanceled)
            return true;

        if (cancellationToken.IsCancellationRequested) {
            Cancel(cancellationToken);
            return false;
        }

        // The call may be completed by another thread already, and its completion disposes the handler
        // under this Lock: it must see either the complete handler, or no handler will be registered
        lock (Lock) {
            if (ResultTask.IsCompleted)
                return false;

            if (CancellationHandler == default)
                CancellationHandler = cancellationToken.Register(static state => {
                    var call = (RpcOutboundCall)state!;
#if NETSTANDARD
                    // Unregister() waits for this callback there, and it's called under the Lock Cancel() needs
                    _ = Task.Run(() => call.Cancel(call.Context.CancellationToken), CancellationToken.None);
#else
                    call.Cancel(call.Context.CancellationToken);
#endif
                }, this, useSynchronizationContext: false);
        }
        return true;
    }

    public void RegisterCacheKeyOnly()
    {
        // For cache key computation, we need pre-serialized argument data
        var message = CreateOutboundMessageWithArgumentData(Id, MethodDef.HasPolymorphicArguments);
        Context.CacheInfoCapture?.CaptureKey(Context, message);
    }

    // SendXxx

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SendNoWait(bool needsPolymorphism)
    {
        // NoWait calls don't require RpcOutboundContext.Current to serialize their arguments,
        // so no Context.Activate() call here.
        // Use lazy CreateOutboundMessage - serialization happens in transport.
        var message = CreateOutboundMessage(Context.RelatedId, needsPolymorphism, sendHandler: null);
        if (Peer.CallLogger.IsLogged(this))
            Peer.CallLogger.LogOutbound(this, message);
        Peer.Transport?.Send(message, Peer.StopToken);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SendNoWait(bool needsPolymorphism, RpcTransportSendHandler? sendHandler)
    {
        // NoWait calls don't require RpcOutboundContext.Current to serialize their arguments,
        // so no Context.Activate() call here.
        // Use lazy CreateOutboundMessage - serialization happens in transport.
        var message = CreateOutboundMessage(Context.RelatedId, needsPolymorphism, sendHandler);
        SendNoWait(message);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SendNoWait(RpcOutboundMessage message)
    {
        if (Peer.CallLogger.IsLogged(this))
            Peer.CallLogger.LogOutbound(this, message);
        if (Peer.Transport is { } transport)
            transport.Send(message, Peer.StopToken);
        else
            RpcSendHandlers.CompleteInboundCallTrace(message, error: null); // SendHandler won't be called
    }

    // The first send only: two senders race for a queued call (see Invoke), and a resend on
    // reconnect is not one of them - SendRegistered stays unconditional for that.
    // Any transport but the one the call was registered with means it waited out an outage,
    // which RunTimeout must not count.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TrySendRegistered(RpcTransport? transportOnRegister)
    {
        if (Peer.Transport is not { } transport)
            return false; // Still unsent, and RpcOutboundCallTracker.SendUnsent will say so
        if (TrySetOwnHubError(transport))
            return false; // Just failed: Transport.IsOwnHub & the call expects otherwise
        if (IsSent)
            return false; // Already sent
        if (Context.CancellationToken.IsCancellationRequested)
            return false; // Register or CancellationHandler completes it

        // Must precede the send: Maintain may time the call out as soon as SendUnsent sees it as sent
        if (!ReferenceEquals(transport, transportOnRegister))
            StartedAt = Moment.CpuNow;
        if (Interlocked.Exchange(ref _isSent, 1) != 0)
            return false; // Already sent

        // A completion sends $sys.Cancel only if it sees IsSent, so one that didn't see it must be seen here
        if (ResultTask.IsCompleted)
            return false;

        SendRegistered(transport, isFirstAttempt: true);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ResendRegistered()
    {
        if (Peer.Transport is not { } transport)
            return; // Still unsent, and RpcOutboundCallTracker.SendUnsent will say so
        if (TrySetOwnHubError(transport))
            return; // Just failed: Transport.IsOwnHub & the call expects otherwise

        // Set here and nowhere else, and optimistically: a non-null transport was a chance to send,
        // and taking it is what makes this an in-flight call - one the next disconnect reconciles
        // via AllowReconnect and $sys.Reconnect. It deliberately does not mean "the peer got it":
        // erring that way is what keeps a call that may have executed from being silently resent.
        Volatile.Write(ref _isSent, 1);
        SendRegistered(transport, isFirstAttempt: false);
    }

    public RpcOutboundMessage CreateOutboundMessage(
        long relatedId, bool needsPolymorphism, RpcTransportSendHandler? sendHandler, byte[]? hash = null)
    {
        var headers = Context.Headers;
        if (hash is not null)
            headers = headers.With(NewHashHeader(hash));
        var activityContext = Context.Trace?.ActivityContext ?? Context.ParentActivityContext;
        if (activityContext != default)
            headers = InjectActivityContext(headers, activityContext);

        return new RpcOutboundMessage(Context, MethodDef, relatedId, needsPolymorphism, headers, sendHandler);
    }

    public RpcOutboundMessage CreateOutboundMessageWithArgumentData(
        long relatedId, bool needsPolymorphism, byte[]? hash = null)
        => CreateOutboundMessageWithArgumentData(relatedId, needsPolymorphism, sendHandler: null, hash);

    public (RpcOutboundMessage Message, byte[] Hash) CreateOutboundMessageWithHashHeader(
        long relatedId, bool needsPolymorphism, RpcTransportSendHandler? sendHandler)
    {
        var oldOutboundContext = RpcOutboundContext.Current;
        RpcOutboundContext.Current = Context;
        try {
            var arguments = Context.Arguments!;
            var buffer = ArgumentListSerializer.GetWriteBuffer();
            Peer.ArgumentListSerializer.Serialize(arguments, needsPolymorphism, buffer);
            var argumentData = ArgumentListSerializer.GetWriteBufferMemory(buffer);
            var hash = Peer.Hasher.Invoke(argumentData);
            var headers = Context.Headers.With(new RpcHeader(WellKnownRpcHeaders.Hash, hash));
            var message = new RpcOutboundMessage(
                Context, MethodDef, relatedId, needsPolymorphism, headers, argumentData, sendHandler);
            return (message, hash);
        }
        finally {
            RpcOutboundContext.Current = oldOutboundContext;
        }
    }

    public virtual void SetResult(object? result, RpcInboundContext? context)
    {
        // We always use Lock to update ResultSource and call CacheInfoCapture.CaptureXxx
        lock (Lock) {
#if DEBUG
            var rpcMethodDef = MethodDef;
            if (!rpcMethodDef.IsInstanceOfUnwrappedReturnType(result)) {
                var error = Internal.Errors.InvalidResultType(rpcMethodDef.UnwrappedReturnType, result?.GetType());
                SetError(error, context);
                Peer.Log.LogError(error, "Got incorrect call result type: {Call}", this);
                return;
            }
#endif
            if (ResultSource.TrySetResult(result)) {
                CompleteAndUnregister(notifyCancelled: false);
                if (context is not null)
                    Context.CacheInfoCapture?.CaptureValueFromLock(context.Message);
            }
        }
    }

    public virtual void SetMatch(RpcInboundContext? context)
    {
        // We always use Lock to update ResultSource and call CacheInfoCapture.CaptureXxx
        lock (Lock) {
            var cacheInfoCapture = Context.CacheInfoCapture;
            var cacheEntry = cacheInfoCapture?.CacheEntry;
            if (cacheEntry is null || ReferenceEquals(cacheEntry, RpcCacheEntry.RequestHash)) {
                SetError(Internal.Errors.MatchButNoCachedEntry(), null);
                return;
            }

            var result = cacheEntry.DeserializedValue;
#if DEBUG
            if (!MethodDef.IsInstanceOfUnwrappedReturnType(result)) {
                var error = Internal.Errors.InvalidResultType(MethodDef.UnwrappedReturnType, result?.GetType());
                SetError(error, context);
                Peer.Log.LogError(error,
                    "Got 'Match', but cache entry's serialized value has incorrect type type: {Call}", this);
                return;
            }
#endif
            if (ResultSource.TrySetResult(result)) {
                CompleteAndUnregister(notifyCancelled: false);
                if (context is not null)
                    cacheInfoCapture?.CaptureValueFromLock(cacheEntry.Value);
            }
        }
    }

    // hashSuffix is the server's hash without the bytes this call sent, so it's empty if it sent the whole hash
    public void SetMatchOrMismatch(ReadOnlySpan<byte> hashSuffix, RpcInboundContext? context)
    {
        var hash = Context.CacheInfoCapture?.CacheEntry?.Value.Hash ?? [];
        if (hash.AsSpan(GetHashPrefixSize(hash)).SequenceEqual(hashSuffix))
            SetMatch(context);
        else // Context is null to unregister the call & notify the server that it's cancelled
            SetError(new RpcHashMismatchException(), context: null);
    }

    public virtual void SetError(Exception error, RpcInboundContext? context, bool assumeCancelled = false)
    {
        // WriteLine($"Error: {error.GetType().GetName()}, {error.Message}");
        var oce = error as OperationCanceledException;
        if (error is RpcRerouteException)
            oce = null; // RpcRerouteException is OperationCanceledException, but must be exposed as-is here
        var cancellationToken = oce?.CancellationToken ?? default;

        lock (Lock) {
            var isResultSet = oce is not null
                ? ResultSource.TrySetCanceled(cancellationToken)
                : ResultSource.TrySetException(error);
            if (isResultSet) {
                CompleteAndUnregister(notifyCancelled: context is null && !assumeCancelled);
                Context.CacheInfoCapture?.CaptureErrorFromLock(oce is not null, error, cancellationToken);
            }
        }
    }

    public virtual bool Cancel(CancellationToken cancellationToken)
    {
        // WriteLine("Cancel!");
        // We always use Lock to update ResultSource and call CacheInfoCapture.CaptureXxx
        lock (Lock) {
            var isResultSet = ResultSource.TrySetCanceled(cancellationToken);
            if (isResultSet) {
                CompleteAndUnregister(notifyCancelled: true);
                Context.CacheInfoCapture?.CaptureCancellationFromLock(cancellationToken);
            }
            return isResultSet;
        }
    }

    public virtual int? GetReconnectStage(bool isPeerChanged)
    {
        lock (Lock) {
            var completedStage = CompletedStage;
            if ((completedStage & RpcCallStage.Unregistered) != 0 || ServiceDef.Type == typeof(IRpcSystemCalls))
                return null;

            var mode = MethodDef.RemoteExecutionMode;
            if (!mode.HasFlag(RpcRemoteExecutionMode.AllowReconnect))
                return null;
            if (isPeerChanged && !mode.HasFlag(RpcRemoteExecutionMode.AllowResend))
                return null;

            StartedAt = Moment.CpuNow;
            return completedStage;
        }
    }

    public void CompleteAndUnregister(bool notifyCancelled)
    {
        if (NoWait)
            throw Errors.InternalError("This method should never be called for NoWait calls.");
        if (!Peer.OutboundCalls.Unregister(this))
            return;

        if (!IsLongLiving || Peer.OutboundCalls.UnregisterLongLiving(this)) {
            UnregisterCancellationHandler();
            var trace = Context.Trace;
            trace?.Complete(this);
            trace?.CompleteMetrics(this);
        }

        if (notifyCancelled && IsSent)
            NotifyCancelled();
    }

    public void CompleteKeepRegistered()
    {
        if (!IsLongLiving)
            throw Errors.InternalError("This method should never be called for non-long-lived calls.");
        if (!Peer.OutboundCalls.UnregisterLongLiving(this))
            return;

        UnregisterCancellationHandler();
        var trace = Context.Trace;
        trace?.Complete(this);
        trace?.CompleteMetrics(this);
    }

    private void UnregisterCancellationHandler()
    {
        // Unregister() rather than Dispose(): this runs under Lock, and Dispose() waits for a
        // concurrently running cancellation callback - which is Cancel(), i.e. it wants Lock.
        CancellationHandler.Unregister();
        // CancellationTokenSource reuses the node this struct references for its later registrations,
        // so a call that stays registered would keep the target of such a registration alive.
        CancellationHandler = default;
    }

    // Helpers

    public bool IsPeerChanged()
    {
        var peer = Peer;
        if (!peer.Route.IsChanged) {
            // IsPeerChanged() is called from TryReroute(), which checks this condition,
            // but since this is a public method, we need to check it here as well.
            return false;
        }
        if (MethodDef.IsSystem)
            return false; // System calls belong to their peer and can't be routed

        try {
            // Not RouteOutboundCall: it retries until the router succeeds, and this runs on the thread
            // that changes the route
            return peer != peer.Hub.GetPeer(MethodDef.GetOutboundCallRoute(Context.Arguments!));
        }
        catch (RpcRerouteException) {
            return true;
        }
    }

    public void SetMustRerouteError()
    {
        var error = RpcRerouteException.MustReroute();
        // This SetError call not only sets the error but also invalidates
        // computed method calls awaiting the invalidation.
        // See RpcOutboundComputeCall.SetError / when it calls SetInvalidatedUnsafe.
        //
        // assumeCancelled: false is what makes $sys.Cancel go out. The call is about to run
        // again on the new route target, so the old one must be told to stop - otherwise a
        // non-idempotent method is applied once per route change. It's best-effort: the send
        // is a no-op once the old peer's transport is gone.
        SetError(error, context: null, assumeCancelled: false);
    }

    // Protected/internal methods

    // Only the preparation of the message can throw: RpcTransport.Send reports its errors to SendHandler
    protected void SendRegistered(RpcTransport transport, bool isFirstAttempt)
    {
        try {
            SendRegisteredImpl(transport);
        }
        catch (Exception e) {
            Peer.Log.LogError(e, "Failed to send call {Call}", this);
            SetError(e, context: null, assumeCancelled: isFirstAttempt);
        }
    }

    protected void SendRegisteredImpl(RpcTransport transport)
    {
        // Use lazy CreateOutboundMessage - serialization happens in transport.
        // Serialization errors propagate via message.SendHandler.
        var context = Context;
        var cacheInfoCapture = context.CacheInfoCapture;
        var hash = cacheInfoCapture is { MustRequestValue: true }
            ? []
            : cacheInfoCapture?.CacheEntry?.Value.Hash;
        RpcOutboundMessage message;
        if (cacheInfoCapture is null)
            message = CreateOutboundMessage(
                Id, MethodDef.HasPolymorphicArguments, RpcSendHandlers.PropagateToCall, hash);
        else {
            // For cache key capture, we need serialized data
            message = CreateOutboundMessageWithArgumentData(
                Id, MethodDef.HasPolymorphicArguments, RpcSendHandlers.PropagateToCall, hash);
            cacheInfoCapture.CaptureKey(context, message);
        }

        if (Peer.CallLogger.IsLogged(this))
            Peer.CallLogger.LogOutbound(this, message);
        transport.Send(message, Peer.StopToken);
    }

    // Not public: a call passing null as the 3rd argument would be ambiguous
    internal RpcOutboundMessage CreateOutboundMessageWithArgumentData(
        long relatedId, bool needsPolymorphism, RpcTransportSendHandler? sendHandler, byte[]? hash = null)
    {
        var oldOutboundContext = RpcOutboundContext.Current;
        RpcOutboundContext.Current = Context;
        try {
            var arguments = Context.Arguments!;
            var buffer = ArgumentListSerializer.GetWriteBuffer();
            Peer.ArgumentListSerializer.Serialize(arguments, needsPolymorphism, buffer);
            var argumentData = ArgumentListSerializer.GetWriteBufferMemory(buffer);
            var headers = Context.Headers;
            if (hash is not null)
                headers = headers.With(NewHashHeader(hash));
            var activityContext = Context.Trace?.ActivityContext ?? Context.ParentActivityContext;
            if (activityContext != default)
                headers = InjectActivityContext(headers, activityContext);

            return new RpcOutboundMessage(
                Context, MethodDef, relatedId, needsPolymorphism,
                headers, argumentData, sendHandler);
        }
        finally {
            RpcOutboundContext.Current = oldOutboundContext;
        }
    }

    protected void NotifyCancelled()
    {
        if (Context.CacheInfoCapture is { CaptureMode: RpcCacheInfoCaptureMode.KeyOnly })
            return; // The call was never sent, so no need for cancellation notification

        try {
            var systemCallSender = Peer.Hub.InternalServices.SystemCallSender;
            systemCallSender.Cancel(Peer, Id);
        }
        catch {
            // It's totally fine to ignore any error here:
            // peer.Hub might be already disposed at this point,
            // so SystemCallSender might not be available.
            // In any case, the peer on the other side is going to
            // be gone as well after that, so every call there
            // will be cancelled anyway.
        }
    }

    protected AsyncTaskMethodBuilder<object?> CreateResultSource<TResult>()
        => NoWait || CacheInfoCaptureMode == RpcCacheInfoCaptureMode.KeyOnly
            ? Cache<TResult>.NoWaitResultSource
            : AsyncTaskMethodBuilderExt.New<object?>(); // MUST run continuations asynchronously!

    protected bool TrySetOwnHubError(RpcTransport transport)
    {
        if (!Context.MustNotCallOwnHub || !transport.IsOwnHub || GetOwnHubCallError() is not { } error)
            return false;

        SetError(error, context: null, assumeCancelled: false);
        return true;
    }

    // Private methods

    private RpcHeader NewHashHeader(byte[] hash)
        => new RpcHeader(WellKnownRpcHeaders.Hash, hash).Slice(0, GetHashPrefixSize(hash));

    private int GetHashPrefixSize(byte[] hash)
        => Peer.MessageSerializer.SupportsBinaryHeaders
            ? Math.Min(hash.Length, Peer.WireFormat.HashPrefixSize ?? hash.Length)
            : hash.Length;

    // Text formats must stay readable, so they get the standard W3C text even if they support binary headers
    private RpcHeader[] InjectActivityContext(RpcHeader[]? headers, ActivityContext activityContext)
    {
        var mustUseBytes = Peer.MessageSerializer is RpcByteMessageSerializer { SupportsBinaryHeaders: true };
        return RpcActivityInjector.Inject(
            headers, activityContext, mustUseBytes ? DataFormat.Bytes : DataFormat.Text);
    }

    // Nested types

    /// <summary>
    /// Caches shared <see cref="AsyncTaskMethodBuilder{T}"/> instances for NoWait call results.
    /// </summary>
    protected static class Cache<TResult>
    {
        public static readonly AsyncTaskMethodBuilder<object?> NoWaitResultSource
            = AsyncTaskMethodBuilderExt.New<object?>().WithResult(default(TResult));
    }
}

/// <summary>
/// Typed <see cref="RpcOutboundCall"/> that creates a result source for <typeparamref name="TResult"/>.
/// </summary>
public class RpcOutboundCall<TResult> : RpcOutboundCall
{
    public RpcOutboundCall(RpcOutboundContext context) : base(context)
        => ResultSource = CreateResultSource<TResult>();
}
