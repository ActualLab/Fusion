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
    // Trace ID, span ID, trace flags
    public const int BinaryTraceParentSize = 16 + 8 + 1;

    public static RpcHeader[] Inject(
        RpcHeader[]? headers, ActivityContext activityContext, DataFormat traceParentFormat = DataFormat.Text)
    {
        RpcHeader traceParentHeader;
        string traceState;
        if (traceParentFormat == DataFormat.Bytes) {
            traceParentHeader = new RpcHeader(WellKnownRpcHeaders.W3CTraceParent, ToBinaryTraceParent(activityContext));
            traceState = activityContext.TraceState ?? "";
        }
        else {
            (var traceParent, traceState) = activityContext.Format();
            traceParentHeader = new RpcHeader(WellKnownRpcHeaders.W3CTraceParent, traceParent);
        }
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
        activityContext = default;
        if (!headers.TryGet(WellKnownRpcHeaders.W3CTraceParent, out RpcHeader traceParentHeader))
            return false;

        var traceState = headers.TryGet(WellKnownRpcHeaders.W3CTraceState);
        if (traceState is { Length: > MaxTraceStateLength })
            traceState = null; // An over-limit tracestate is dropped, but its traceparent is still adopted

        if (traceParentHeader.Format == DataFormat.Bytes)
            return TryParseBinaryTraceParent(traceParentHeader.Bytes, traceState, out activityContext);
        if (traceParentHeader.Length > MaxTraceParentLength)
            return false;

        var traceParent = traceParentHeader.AsText();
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

    // Private methods

    private static byte[] ToBinaryTraceParent(ActivityContext activityContext)
    {
        var result = new byte[BinaryTraceParentSize];
#if NET9_0_OR_GREATER
        // Both IDs store hex strings, and CopyTo parses them much slower
        Convert.FromHexString(activityContext.TraceId.ToHexString(), result.AsSpan(0, 16), out _, out _);
        Convert.FromHexString(activityContext.SpanId.ToHexString(), result.AsSpan(16, 8), out _, out _);
#else
        activityContext.TraceId.CopyTo(result.AsSpan(0, 16)); // CopyTo requires a span of the exact size
        activityContext.SpanId.CopyTo(result.AsSpan(16, 8));
#endif
        result[24] = (byte)activityContext.TraceFlags;
        return result;
    }

    private static bool TryParseBinaryTraceParent(
        ReadOnlySpan<byte> traceParent, string? traceState, out ActivityContext activityContext)
    {
        activityContext = default;
        if (traceParent.Length != BinaryTraceParentSize)
            return false;

        activityContext = new ActivityContext(
            ActivityTraceId.CreateFromBytes(traceParent[..16]),
            ActivitySpanId.CreateFromBytes(traceParent.Slice(16, 8)),
            (ActivityTraceFlags)traceParent[24],
            traceState,
            isRemote: true);
        return true;
    }
}
