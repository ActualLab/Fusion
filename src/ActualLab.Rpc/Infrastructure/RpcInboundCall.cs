using System.Globalization;
using ActualLab.Caching;
using ActualLab.Interception;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Internal;

namespace ActualLab.Rpc.Infrastructure;

#pragma warning disable RCS1210, MA0022, VSTHRD103

/// <summary>
/// Represents an inbound RPC call being processed on the server side.
/// </summary>
public abstract class RpcInboundCall : RpcCall
{
    private static readonly ConcurrentDictionary<
        (byte CallTypeId, Type ReturnType),
        Func<RpcInboundContext, RpcInboundCall>> FactoryCache = new();

    protected readonly CancellationTokenSource? CallCancelSource;
    protected ILogger Log => Context.Peer.Log;

    public override string DebugTypeName => "<-";
    public readonly RpcInboundContext Context;
    public readonly CancellationToken CallCancelToken;
    public ArgumentList? Arguments;
    public Task? ResultTask;
    public RpcHeader[]? ResultHeaders;
    public virtual int CompletedStage => ResultTask is { IsCompleted: true } ? 1 : 0;
    public virtual string CompletedStageName => CompletedStage == 0 ? "" : "ResultReady";
    public Task? WhenProcessed;
    public RpcInboundCallTrace? Trace;

    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume RPC-related code is fully preserved")]
    public static Func<RpcInboundContext, RpcInboundCall> GetFactory(RpcMethodDef methodDef)
        => GetFactory(methodDef, methodDef.CallType.Id);

    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume RPC-related code is fully preserved")]
    public static Func<RpcInboundContext, RpcInboundCall> GetFactory(RpcMethodDef methodDef, byte callTypeId)
        => FactoryCache.GetOrAdd(
            (callTypeId, methodDef.UnwrappedReturnType),
            static key => {
                var callType = RpcCallTypes.Resolve(key.CallTypeId);
                if (callType.InboundCallFactoryType is { } factoryType)
                    return GenericInstanceCache.Get<Func<RpcInboundContext, RpcInboundCall>>(
                        factoryType, key.ReturnType);

                var type = callType.InboundCallType.MakeGenericType(key.ReturnType);
                return (Func<RpcInboundContext, RpcInboundCall>)type
                    .GetConstructorDelegate(typeof(RpcInboundContext))!;
            });

    protected RpcInboundCall(RpcInboundContext context)
        : base(context.MethodDef)
    {
        Context = context;
        Id = NoWait ? 0 : context.Message.RelatedId;
        if (NoWait)
            CallCancelToken = Context.PeerChangedToken;
        else {
            // Not linked to PeerChangedToken: a link costs a registration on a token shared by every call
            // of the peer. RpcPeer.RegisterInboundCallAbortion cancels registered calls instead.
            CallCancelSource = new CancellationTokenSource();
            CallCancelToken = CallCancelSource.Token;
        }
    }

    public override string ToString()
    {
        var message = Context.Message;
        var headers = message.Headers.OrEmpty();
        var arguments = Arguments is not null
            ? Arguments.ToString()
            : $"(ArgumentData: {message.ArgumentData})";
        var relatedId = message.RelatedId;
        var relatedObject = relatedId == 0 ? (object?)null
            : MethodDef.SystemMethodKind.IsAnyStreaming()
                ? Context.Peer.RemoteObjects.Get(relatedId)
                : Context.Peer.OutboundCalls.Get(relatedId);
        var completedStageName = CompletedStageName;

        var result = string.Concat(
            DebugTypeName,
            MethodDef.SystemMethodKind.IsAnyStreaming() ? " ~" : " #",
            relatedId.ToString(CultureInfo.InvariantCulture),
            " ",
            MethodDef.FullName,
            arguments,
            headers.Length > 0 ? $", Headers: {headers.ToDelimitedString()}" : "",
            relatedObject is not null ? $" for [{relatedObject}]" : "",
            completedStageName.IsNullOrEmpty() ? "" : $" @{completedStageName}");
        return result;
    }

    public virtual Task Process(CancellationToken cancellationToken)
    {
        if (NoWait && MethodDef.IsSystem)
            return ProcessSystemNoWait();

        RpcInboundContext.Current = Context;
        try {
            return NoWait
                ? ProcessNoWait()
                : ProcessWithResult(cancellationToken);
        }
        finally {
            // Otherwise the peer's pending read captures it and holds this call and its Computed,
            // even if the call is completed or cancelled
            RpcInboundContext.Current = null;
        }
    }

    public virtual Task? TryReprocess(int completedStage, CancellationToken cancellationToken)
    {
        lock (Lock) {
            var existingCall = Context.Peer.InboundCalls.Get(Id);
            if (existingCall != this || ResultTask is null)
                return null;

            // The pending completion sends the result to whatever connection is current by that moment,
            // so another one would only send it twice
            return completedStage >= 1
                ? Task.CompletedTask
                : WhenProcessed ??= ProcessStage1Plus(cancellationToken);
        }
    }

    // Protected methods

    protected abstract void SendResult();

    protected Exception ProcessArgumentDeserializationError(Exception error)
    {
        error = Errors.CannotDeserializeInboundCallArguments(error);
        var systemMethodKind = MethodDef.SystemMethodKind;
        if (systemMethodKind is RpcSystemMethodKind.Item or RpcSystemMethodKind.Batch) {
            if (Context.RelatedObject is RpcStream stream) // IsValidCall sets it
                stream.OnItemDeserializationError(error);
            return error;
        }
        if (!systemMethodKind.IsCallResultMethod())
            return error;

        var oldMethodDef = MethodDef;
        var oldArguments = Arguments;
        try {
            MethodDef = Hub.SystemCallSender.ErrorMethodDef;
            Arguments = ArgumentList.New(error.ToExceptionInfo());
            var peer = Context.Peer;
            if (peer.CallLogger.IsLogged(this))
                peer.CallLogger.LogInbound(this);
            _ = MethodDef.InboundCallInvoker.Invoke(this);
            return error;
        }
        finally {
            // Restore the original methodDef and arguments
            MethodDef = oldMethodDef;
            Arguments = oldArguments;
        }
    }

    protected virtual Task ProcessStage1Plus(CancellationToken cancellationToken)
    {
        if (ResultTask!.IsCompleted) {
            Complete();
            return Task.CompletedTask;
        }
        return CompleteAsync();

        async Task CompleteAsync() {
            await ResultTask.SilentAwait(false);
            Complete();
        }

        void Complete() {
            bool isUnregistered;
            lock (Lock)
                isUnregistered = UnregisterFromLock();
            if (!isUnregistered || CallCancelToken.IsCancellationRequested) { // Aborted or cancelled
                CompleteTrace(null);
                return;
            }

            try {
                SendResult();
            }
            catch (Exception error) {
                CompleteTrace(error);
                throw;
            }
        }
    }

    protected ArgumentList? DeserializeArguments()
    {
        var peer = Context.Peer;
        var message = Context.Message;
        var argumentSerializer = peer.ArgumentListSerializer;
        var arguments = message.Arguments;
        var methodDef = MethodDef;
        if (arguments is null) {
            arguments = methodDef.ArgumentListType.Factory.Invoke();
            var needsArgumentPolymorphism = methodDef.HasPolymorphicArguments;
            if (!needsArgumentPolymorphism)
                argumentSerializer.Deserialize(ref arguments, false, message.ArgumentData);
            else {
                var expectedArguments = arguments;
                if (ServiceDef.PolymorphicArgumentHandlerIsValidCallFunc is { } handler
                    && !handler.Invoke(Context, ref expectedArguments, ref needsArgumentPolymorphism))
                    return null; // Means "related call is gone, so just ignore the incoming one"

                argumentSerializer.Deserialize(ref expectedArguments, needsArgumentPolymorphism, message.ArgumentData);
                if (!ReferenceEquals(arguments, expectedArguments))
                    arguments.SetFrom(expectedArguments);
            }
        }

        if (methodDef.HasAbstractParameters && !methodDef.IsSystem && !peer.Ref.IsBackend)
            RequireNoBackendCommands(arguments);

        // Set CancellationToken
        var ctIndex = methodDef.CancellationTokenIndex;
        if (ctIndex >= 0)
            arguments.SetCancellationToken(ctIndex, CallCancelToken);

        return message.Arguments = arguments;
    }

    public void Cancel()
        => CallCancelSource.CancelAndDisposeSilently();

    // Called on $sys.Reconnect for the calls it doesn't list, i.e. the caller doesn't need them anymore.
    // A call received via the current connection isn't listed too, readerToken allows to identify it.
    public virtual void AbortIfAbandoned(CancellationToken readerToken)
    { } // A regular call unregisters itself on completion

    // Unregisters before cancelling: a reconnect arriving in between must report the call as unknown
    // (the client re-sends it), not find a cancelled call that never sends a result.
    public bool TryAbortIfDisconnected()
    {
        if (NoWait)
            return false;

        lock (Lock) {
            // TryReprocess takes this Lock too, and runs only after Connected is published: either it
            // ran first, and we see Connected (or a later disconnect, after which the client reconnects
            // and gets the call reported as unknown), or it finds the call unregistered and reports it unknown
            var inboundCalls = Context.Peer.InboundCalls;
            if (inboundCalls.Get(Id) == this) {
                if (Context.Peer.ConnectionState.Value.IsConnected())
                    return false;

                inboundCalls.Unregister(this);
            }
            // Otherwise the call is gone already (completed, cancelled or the peer was reset): nobody waits for it
        }

        // Goes first: the call is unregistered, so nothing else can cancel it anymore
        CallCancelSource.CancelAndDisposeSilently();
        Log.LogWarning("Dropping {Call}: the peer is disconnected or the call is gone", this);
        return true;
    }

    public void CompleteTrace(Exception? error)
    {
        // The lock-free null check is safe: Trace is assigned under Lock in Process
        // before ResultTask exists, and completion paths run after ResultTask completes
        if (Trace is null)
            return;

        lock (Lock) {
            if (Trace is not { } trace)
                return;

            Trace = null;
            error ??= trace.CompletionError;
            trace.Complete(this, error);
        }
    }

    internal bool TryPrepareTraceCompletion(Exception? error)
    {
        // See the lock-free null check comment in CompleteTrace
        if (Trace is null)
            return false;

        lock (Lock) {
            if (Trace is not { } trace)
                return false;

            if (error is not null)
                trace.CompletionError = error;
            return true;
        }
    }

    protected bool Unregister()
    {
        lock (Lock)
            return UnregisterFromLock();
    }

    protected bool UnregisterFromLock()
    {
        if (!Context.Peer.InboundCalls.Unregister(this))
            return false; // Already completed or NoWait

        CallCancelSource.DisposeSilently();
        return true;
    }

    // Default implementations for SendResult; InvokeServer doesn't need one, coz it's 1-liner

    protected void DefaultSendResult<TResult>(Task<TResult>? resultTask)
    {
        var peer = Context.Peer;
        Result<TResult> result;
        if (resultTask is not { IsCompleted: true })
            result = InvocationIsStillInProgressErrorResult();
        else if (resultTask.Exception is { } error)
            result = new Result<TResult>(default!, error.GetBaseException());
        else if (resultTask.IsCanceled)
            result = new Result<TResult>(default!, GetCancellationError(resultTask));
        else
            result = resultTask.GetAwaiter().GetResult();
        if (result.Error is { } e and not OperationCanceledException)
            Log.IfEnabled(LogLevel.Error)?.LogError(e, "Remote call completed with an error: {Call}", this);

        var systemCallSender = Hub.SystemCallSender;
        systemCallSender.Complete(peer, this, result, MethodDef.HasPolymorphicResult, ResultHeaders);

        static Result<TResult> InvocationIsStillInProgressErrorResult()
            => new(default!, ActualLab.Internal.Errors.InternalError(
                "Something is off: remote method isn't completed yet, but the result is requested to be sent."));

        // An async method that throws an OperationCanceledException completes as Canceled, not Faulted,
        // so its exception - e.g. RpcRerouteException the caller must act on - is available only via await
        static Exception GetCancellationError(Task task) {
            try {
                task.GetAwaiter().GetResult();
            }
            catch (Exception e) {
                return e;
            }

            return new TaskCanceledException(task);
        }
    }

    // Private methods

    private Task ProcessSystemNoWait()
    {
        var context = Context;
        var peer = context.Peer;
        RpcInboundContext.CurrentSystemCallContext = context;
        try {
            try {
                Arguments ??= DeserializeArguments();
                if (Arguments is null)
                    return Task.CompletedTask; // The related call is already gone
            }
            catch (Exception error) {
                throw ProcessArgumentDeserializationError(error);
            }

            if (peer.CallLogger.IsLogged(this))
                peer.CallLogger.LogInbound(this);

            return MethodDef.InboundCallInvoker.Invoke(this);
        }
        finally {
            context.Message.ArgumentData = default; // ArgumentData is available while we're in a synchronous part
            RpcInboundContext.CurrentSystemCallContext = null;
        }
    }

    private Task ProcessNoWait()
    {
        var context = Context;
        var peer = context.Peer;
        try {
            Arguments ??= DeserializeArguments();
            // Release the message buffer after deserialization
            if (Arguments is null)
                return Task.CompletedTask; // No way to resolve argument list type -> the related call is already gone
        }
        catch (Exception error) {
            context.Message.ArgumentData = default; // ArgumentData is available while we're in a synchronous part
            throw ProcessArgumentDeserializationError(error);
        }

        if (peer.CallLogger.IsLogged(this))
            peer.CallLogger.LogInbound(this);

        var result = MethodDef.InboundCallInvoker.Invoke(this);
        context.Message.ArgumentData = default; // ArgumentData is available while we're in a synchronous part
        return result;
    }

    private Task ProcessWithResult(CancellationToken cancellationToken)
    {
        var context = Context;
        var peer = context.Peer;
        var existingCall = context.Peer.InboundCalls.GetOrRegister(this);
        if (existingCall != this) {
            // This instance never got registered, so its token was never handed to anything
            CallCancelSource.DisposeSilently();
            var existingMessage = existingCall.Context.Message;
            var message = context.Message;
            if (existingMessage.MethodRef != message.MethodRef
                || existingMessage.CallTypeId != message.CallTypeId)
                throw Errors.InboundCallIdConflict(Id,
                    (existingMessage.MethodRef.FullName, RpcCallTypes.GetDescription(existingMessage.CallTypeId)),
                    (message.MethodRef.FullName, RpcCallTypes.GetDescription(message.CallTypeId)));

            return existingCall.TryReprocess(0, cancellationToken)
                ?? existingCall.WhenProcessed
                ?? Task.CompletedTask;
        }

        // The abort triggered by PeerChangedToken sees registered calls only, so a call registered
        // after the token's cancellation has to cancel itself. The barrier orders the registration
        // above against this read, so either that abort sees the call, or the call sees the cancellation.
        Interlocked.MemoryBarrier();
        if (context.PeerChangedToken.IsCancellationRequested)
            CallCancelSource.CancelSilently();

        lock (Lock) {
            try {
                if (MethodDef.Tracer is { } tracer)
                    Trace = tracer.StartInboundTrace(this);

                Arguments ??= DeserializeArguments();
                // Release the message buffer after deserialization
                if (Arguments is null) {
                    // No way to resolve argument list type -> the related call is already gone.
                    // This one is registered already, and Unregister is what disposes CallCancelSource.
                    UnregisterFromLock();
                    return Task.CompletedTask;
                }

                if (peer.CallLogger.IsLogged(this))
                    peer.CallLogger.LogInbound(this);

                ResultTask = MethodDef.InboundCallInvoker.Invoke(this);
            }
            catch (Exception error) {
                ResultTask = TaskExt.FromException(error, MethodDef.UnwrappedReturnType);
            }
            context.Message.ArgumentData = default; // ArgumentData is available while we're in a synchronous part
            return WhenProcessed = ProcessStage1Plus(cancellationToken);
        }
    }

    // RpcMethodDef.IsBackend is computed from the declared parameter types, so an argument
    // of an abstract type can still deliver a backend command to a method that isn't backend-only.
    private void RequireNoBackendCommands(ArgumentList arguments)
    {
        foreach (var index in MethodDef.AbstractParameterIndexes)
            if (arguments.GetUntyped(index) is { } argument
                && RpcMethodDef.IsCommandType(argument.GetType(), out var isBackendCommand)
                && isBackendCommand)
                throw Errors.BackendCommandRequiresBackendPeer();
    }
}

/// <summary>
/// Typed <see cref="RpcInboundCall"/> that sends the result as <typeparamref name="TResult"/>.
/// </summary>
public class RpcInboundCall<TResult>(RpcInboundContext context) : RpcInboundCall(context)
{
    protected override void SendResult()
        => DefaultSendResult((Task<TResult>?)ResultTask);
}
