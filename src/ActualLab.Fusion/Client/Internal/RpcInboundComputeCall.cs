using ActualLab.Internal;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Fusion.Client.Internal;

#pragma warning disable RCS1210, MA0022

/// <summary>
/// An inbound RPC call that tracks the associated <see cref="Computed"/> and sends
/// invalidation notifications back to the caller.
/// </summary>
public abstract class RpcInboundComputeCall : RpcInboundCall
{
    // The token of the last ProcessStage1Plus call, always accessed under Lock
    private CancellationToken _processingToken;

    /// <summary>
    /// True when the caller requested a Regular call type for this compute method —
    /// we then return the result immediately and skip invalidation tracking.
    /// </summary>
    public bool IsRegularCall => Context.Message.CallTypeId != RpcCallTypeIds.Compute;

    public override string DebugTypeName => IsRegularCall ? "<-!" : "<=";
    public override int CompletedStage
        => IsRegularCall
            ? (ResultTask is { IsCompleted: true } ? 1 : 0)
            : (ResultTask is { IsCompleted: true } ? (UntypedComputed is { } c && c.IsInvalidated() ? 2 : 1) : 0);
    public override string CompletedStageName
        => CompletedStage switch { 0 => "", 1 => "ResultReady", _ => "Invalidated" };
    public abstract Computed? UntypedComputed { get; }

    protected RpcInboundComputeCall(RpcInboundContext context)
        : base(context)
    {
        if (NoWait)
            throw Errors.InternalError($"{GetType().GetName()} is incompatible with NoWait option.");
    }

    public override void AbortIfAbandoned(CancellationToken readerToken)
    {
        lock (Lock) {
            // ResultTask is null while Process, i.e. the current connection, is about to start this call
            if (IsRegularCall || ResultTask is null || _processingToken == readerToken)
                return;
            if (!Context.Peer.InboundCalls.Unregister(this))
                return;
        }

        CallCancelSource.CancelAndDisposeSilently();
    }

    // Protected methods

    public override Task? TryReprocess(int completedStage, CancellationToken cancellationToken)
    {
        if (IsRegularCall)
            return base.TryReprocess(completedStage, cancellationToken);

        lock (Lock) {
            var existingCall = Context.Peer.InboundCalls.Get(Id);
            if (existingCall != this || ResultTask is null)
                return null;

            // The result isn't sent yet, and the current connection's completion is going to send it
            if (!ResultTask.IsCompleted
                && WhenProcessed is { IsCompleted: false } whenProcessed
                && !_processingToken.IsCancellationRequested)
                return whenProcessed;

            return WhenProcessed = completedStage switch {
                >= 2 => Task.CompletedTask,
                1 => ProcessStage2(cancellationToken),
                _ => ProcessStage1Plus(cancellationToken)
            };
        }
    }

    protected override Task ProcessStage1Plus(CancellationToken cancellationToken)
    {
        if (IsRegularCall)
            return base.ProcessStage1Plus(cancellationToken);

        _processingToken = cancellationToken;
        return ProcessComputeStage1Plus(cancellationToken);
    }

    protected async Task ProcessStage2(CancellationToken cancellationToken)
    {
        var mustSendInvalidation = true;
        try {
            if (UntypedComputed is { } computed) {
                using var commonCts = cancellationToken.LinkWith(CallCancelToken);
                await computed.WhenInvalidated(commonCts.Token).ConfigureAwait(false);
            }
            else
                await TickSource.Default
                    .WhenNextTick()
                    .ConfigureAwait(false); // A bit of extra delay in case there is no computed
        }
        catch (OperationCanceledException) when (CallCancelToken.IsCancellationRequested) {
            // The call is cancelled by the remote party
            mustSendInvalidation = false;
        }
        if (Unregister() && mustSendInvalidation) {
            var computeSystemCallSender = Hub.Services.GetRequiredService<RpcComputeSystemCallSender>();
            computeSystemCallSender.Invalidate(Context.Peer, Id, ResultHeaders);
        }
    }

    // Private methods

    private async Task ProcessComputeStage1Plus(CancellationToken cancellationToken)
    {
        await ResultTask!.SilentAwait(false);
        var isCancelled = false;
        lock (Lock) {
            if (CallCancelToken.IsCancellationRequested) {
                // The call is cancelled by the remote party
                UnregisterFromLock();
                isCancelled = true;
            }
        }
        if (isCancelled) {
            CompleteTrace(null);
            return;
        }
        if (cancellationToken.IsCancellationRequested) {
            // The connection is gone, and the call stays registered: TryReprocess sends the result on reconnect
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

        // TODO(AY): Obsolete as of 2026-10-24, to be removed in ~6mo.
        // A cancellation result (a canceled ResultTask or one faulted with OperationCanceledException,
        // RpcRerouteException included) always invalidates the computed on the client at once, so
        // $sys.Invalidate is redundant for it. It's still sent, since clients that predate this rule keep
        // such a call registered until they get it. Once they are obsolete, skip ProcessStage2 for
        // cancellation results: Unregister() and return, as for a regular call. Note that the TypeScript
        // client recognizes only the known cancellation types (see rpc-error.ts), so check it before that.
        await ProcessStage2(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// A strongly-typed <see cref="RpcInboundComputeCall"/> for a specific result type.
/// </summary>
public sealed class RpcInboundComputeCall<TResult>(RpcInboundContext context)
    : RpcInboundComputeCall(context)
{
    public Computed<TResult>? Computed;
    public override Computed? UntypedComputed => Computed;

    protected override void SendResult()
        => DefaultSendResult((Task<TResult>?)ResultTask);
}
