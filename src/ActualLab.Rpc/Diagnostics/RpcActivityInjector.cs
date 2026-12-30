using System.Diagnostics;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Rpc.Diagnostics;

/// <summary>
/// Injects and extracts W3C trace context into/from RPC message headers for distributed tracing.
/// </summary>
public static class RpcActivityInjector
{
    // private static readonly ILogger Log = StaticLog.For(typeof(RpcActivityInjector));

    // W3C Trace Context limits: traceparent is a fixed-length string (55 chars for version 00),
    // tracestate must be dropped by every implementation once it exceeds 512 chars
    public const int MaxTraceParentLength = 55;
    public const int MaxTraceStateLength = 512;

    public static RpcHeader[] Inject(RpcHeader[]? headers, ActivityContext activityContext)
    {
        var (traceParent, traceState) = activityContext.Format();
        var traceParentHeader = new RpcHeader(WellKnownRpcHeaders.W3CTraceParent, traceParent);
        if (traceState.Length is > 0 and <= MaxTraceStateLength) {
            var traceStateHeader = new RpcHeader(WellKnownRpcHeaders.W3CTraceState, traceState);
            return headers.WithReplaced(traceParentHeader, traceStateHeader);
        }

        // The existing tracestate, if any, belongs to another traceparent
        if (headers.IndexOf(WellKnownRpcHeaders.W3CTraceState) >= 0)
            headers = headers!.Where(h => h.Key != WellKnownRpcHeaders.W3CTraceState).ToArray();
        return headers.WithReplaced(traceParentHeader);
    }

    public static bool TryExtract(RpcHeader[]? headers, out ActivityContext activityContext)
    {
        var traceParent = headers.TryGet(WellKnownRpcHeaders.W3CTraceParent);
        if (traceParent is null || traceParent.Length > MaxTraceParentLength) {
            activityContext = default;
            return false;
        }
        var traceState = headers.TryGet(WellKnownRpcHeaders.W3CTraceState);
        if (traceState is { Length: > MaxTraceStateLength })
            traceState = null; // An over-limit tracestate is dropped, but its traceparent is still adopted

        // Log.LogWarning("TryExtract: {TraceParent} | {TraceState}", traceParent, traceState);
#if NET7_0_OR_GREATER
        return ActivityContext.TryParse(traceParent, traceState, true, out activityContext);
#else
        if (!ActivityContext.TryParse(traceParent, traceState, out activityContext))
            return false;

        activityContext = new ActivityContext(
            activityContext.TraceId,
            activityContext.SpanId,
            activityContext.TraceFlags,
            activityContext.TraceState,
            isRemote: true); // That's the only reason we recreate it
        return true;
#endif
    }
}
