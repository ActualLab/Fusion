// .NET counterpart:
//   RpcSystemCalls (239 lines) — implements IRpcSystemCalls interface; handles
//     all inbound system messages as regular RPC method calls dispatched through
//     the same inbound-call pipeline as user calls.
//
// Omitted from .NET:
//   - Reconnect() handler — receives compressed call-ID sets grouped by stage,
//     looks up each inbound call, calls TryReprocess(), and returns the IDs of
//     unknown calls.  TS doesn't implement the Reliable reconnection protocol.
//   - Cancel() handler — .NET finds the inbound call and cancels its
//     CancellationTokenSource, aborting the running handler.  TS removes the
//     inbound call from the tracker but does not yet propagate cancellation
//     to the service handler (no AbortSignal threading through dispatch).
//   - M() (Match) handler — tells an outbound call to use its cached result
//     instead of the response payload.  TS has no response caching.
//   - NotFound() — throws an EndpointNotFound error.  TS sends this as a regular
//     $sys.Error; no separate system call type.
//   - KeepAlive() / Disconnect() — manage RpcSharedObject lifetimes.  TS has no
//     shared-object tracker.
//   - IRpcPolymorphicArgumentHandler.IsValidCall — resolves the concrete
//     deserialization type for polymorphic Ok/Item/Batch arguments by looking up
//     the related outbound call's return type.  TS deserializes all args as
//     unknown via JSON.parse (inherently polymorphic).
//   - DI / IServiceProvider / RpcServiceBase — .NET system calls are resolved via
//     DI.  TS uses a class with a handle() method.

import { getLogs } from './logging.js';
import { RpcError, isCancellationTypeName } from './rpc-error.js';
import { RpcSystemCalls, type RpcMessage } from './rpc-message.js';
import type { RpcPeer } from './rpc-peer.js';
import type { RpcStream } from './rpc-stream.js';
import type { RpcStreamSender } from './rpc-stream-sender.js';
import { RpcCallStage } from './rpc-call-stage.js';
import { IncreasingSeqCompressor } from './increasing-seq-compressor.js';
import { base64Decode, base64Encode } from './base64.js';

const { debugLog, warnLog } = getLogs('RpcSystemCallHandler');

/** Handles incoming system call messages — class-based equivalent of the former standalone function. */
export class RpcSystemCallHandler {
    handle(message: RpcMessage, args: unknown[], peer: RpcPeer): void {
        const method = message.Method;
        const relatedId = message.RelatedId ?? 0;
        debugLog?.log(`'${peer.ref}': handle ${method}#${relatedId}`);

        switch (method) {
        case RpcSystemCalls.ok: {
            const call = peer.outboundCalls.get(relatedId);
            if (call !== undefined) {
                if (args.length > 1) {
                    peer.outboundCalls.remove(relatedId);
                    call.result.reject(polymorphicPayloadError(method, args.length, 1));
                    break;
                }
                call.completedStage |= RpcCallStage.ResultReady;
                if (call.removeOnOk) {
                    peer.outboundCalls.remove(relatedId);
                }
                call.result.resolve(args[0]);
            }
            break;
        }
        case RpcSystemCalls.reconnect: {
            // Server-side `$sys.Reconnect` handler. Computes the set of call
            // IDs the inbound tracker doesn't know about, replies with a
            // byte[] result via $sys.Ok. Mirrors .NET `RpcSystemCalls.Reconnect`
            // at src/ActualLab.Rpc/Infrastructure/RpcSystemCalls.cs:51-85.
            //
            // Validates `handshakeIndex` against this peer's own handshake
            // (stale generation → TooLateToReconnect error). A known call at
            // stage 0 gets its result re-sent if already computed; a known
            // compute call at stage 1 needs nothing, since its invalidation is
            // sent over whatever connection is current when it's due.
            this._handleReconnect(relatedId, args, peer);
            break;
        }
        case RpcSystemCalls.error: {
            const call = peer.outboundCalls.get(relatedId);
            if (call !== undefined) {
                // Honor removeOnOk like the Ok case: an errored compute call
                // stays tracked so its error computed still observes
                // $sys-c.Invalidate — C# RpcOutboundComputeCall.SetError
                // (CompleteKeepRegistered). Local invalidation or reconnect
                // cleans it up. A cancellation is the exception: it is invalidated at once.
                call.completedStage |= RpcCallStage.ResultReady;
                const errorInfo = args[0] as
                        | Record<string, unknown>
                        | undefined;
                const typeName = extractTypeName(errorInfo?.TypeRef ?? errorInfo?.typeRef);
                const isCancelled = !call.removeOnOk && isCancellationTypeName(typeName); // Compute calls only
                if (call.removeOnOk || isCancelled) {
                    peer.outboundCalls.remove(relatedId);
                }
                const msg = (errorInfo?.Message ??
                        errorInfo?.message ??
                        'RPC error') as string;
                // Mirrors RpcSystemCalls.cs:102 — surface RpcRerouteException.
                if (typeName === 'ActualLab.Rpc.RpcRerouteException')
                    warnLog?.log('Got RpcRerouteException from remote peer:', msg);
                const error = new RpcError(msg, typeName);
                if (isCancelled)
                    error.name = 'AbortError'; // Recognized by isCancellation: retried, never cached
                call.result.reject(error);

                // A cancellation always invalidates the computed, so the peer sends no
                // $sys-c.Invalidate for it and there is nothing to wait for
                if (isCancelled)
                    call.onDisconnect();
            }
            break;
        }
        case RpcSystemCalls.cancel: {
            // Remote peer is cancelling a call it asked us to process. Abort the
            // call's signal (so the running handler can bail) and unregister it;
            // the dispatch's result send is gated on `isCancelled`, so no
            // response goes out. Mirrors RpcInboundCall.Cancel + the
            // "!CallCancelToken.IsCancellationRequested" guard on SendResult
            // (RpcInboundCall.cs:209-210, 246-247).
            const call = peer.inboundCalls.remove(relatedId);
            call?.cancel();
            break;
        }
        case RpcSystemCalls.keepAlive: {
            // Remote keep-alive — mark the peer as "alive" so the peer's
            // watchdog doesn't force-close the connection. Mirrors .NET
            // `RpcObjectTrackers.KeepAlive` which sets `LastKeepAliveAt`.
            peer.notifyKeepAliveReceived();
            // The id list advertises the remote peer's remote objects, which
            // map to our shared objects. Any id we no longer track is stale on
            // its side — reply with $sys.Disconnect so it stops advertising it.
            // Mirrors RpcObjectTrackers.KeepAlive (RpcObjectTrackers.cs:300-317).
            const keepAliveIds = args[0] as number[] | undefined;
            if (Array.isArray(keepAliveIds) && keepAliveIds.length > 0 && peer.wireConnection !== undefined) {
                const unknownIds: number[] = [];
                for (const id of keepAliveIds)
                    if (peer.sharedObjects.get(id) === undefined)
                        unknownIds.push(id);

                if (unknownIds.length > 0)
                    peer.hub.systemCallSender.disconnect(
                        peer.wireConnection, peer.wireFormat, unknownIds);
            }
            break;
        }
        case RpcSystemCalls.item: {
            const stream = peer.remoteObjects.get(relatedId) as
                    | RpcStream<unknown>
                    | undefined;
            // Silent no-op when no stream — mirrors RpcSystemCalls.cs:164-170.
            // This is normal during reconnect: the server may send items for
            // streams the client has already disposed.
            if (!stream)
                debugLog?.log(`$sys.I: no stream for relatedId=${relatedId}`);
            else if (args.length > 2)
                stream.onEnd(args[0] as number, polymorphicPayloadError(method, args.length, 2));
            else
                stream.onItem(args[0] as number, args[1]);
            break;
        }
        case RpcSystemCalls.batch: {
            const stream = peer.remoteObjects.get(relatedId) as
                    | RpcStream<unknown>
                    | undefined;
            if (!stream)
                debugLog?.log(`$sys.B: no stream for relatedId=${relatedId}`);
            else if (args.length > 2)
                stream.onEnd(args[0] as number, polymorphicPayloadError(method, args.length, 2));
            else if (Array.isArray(args[1]))
                stream.onBatch(args[0] as number, args[1] as unknown[]);
            break;
        }
        case RpcSystemCalls.end: {
            const stream = peer.remoteObjects.get(relatedId) as
                    | RpcStream<unknown>
                    | undefined;
            if (!stream) {
                debugLog?.log(`$sys.End: no stream for relatedId=${relatedId}`);
            } else {
                // .NET ExceptionInfo is a struct — even for normal completion it serializes
                // as a non-null object with empty fields. C# keys "is this an error?" on
                // TypeRef presence (ExceptionInfo.IsNone); we mirror that and fall back to a
                // non-empty Message. The TypeRef's type name becomes the Error's name.
                const errorInfo = args[1] as Record<string, unknown> | null;
                const typeName = extractTypeName(errorInfo?.TypeRef ?? errorInfo?.typeRef);
                const msg = (errorInfo?.Message ?? errorInfo?.message) as
                        | string
                        | undefined;
                let error: Error | null = null;
                if (typeName || msg) {
                    error = new Error(msg ?? typeName ?? 'RPC stream error');
                    if (typeName)
                        error.name = typeName;
                }
                stream.onEnd(args[0] as number, error);
            }
            break;
        }
        case RpcSystemCalls.ack: {
            const sender = peer.sharedObjects.get(relatedId) as
                    | RpcStreamSender<unknown>
                    | undefined;
            // Unknown shared object — reply with $sys.Disconnect so the remote
            // stream fails fast (RpcStreamNotFoundException analog) instead of
            // hanging. Mirrors RpcSystemCalls.Ack (RpcSystemCalls.cs:149-159).
            if (sender)
                sender.onAck(args[0] as number, args[1] as string);
            else if (peer.wireConnection !== undefined)
                peer.hub.systemCallSender.disconnect(
                    peer.wireConnection, peer.wireFormat, [relatedId]);
            break;
        }
        case RpcSystemCalls.ackEnd: {
            const sender = peer.sharedObjects.get(relatedId) as
                    | RpcStreamSender<unknown>
                    | undefined;
            if (sender)
                sender.onAckEnd(args[0] as string);
            else if (peer.wireConnection !== undefined)
                peer.hub.systemCallSender.disconnect(
                    peer.wireConnection, peer.wireFormat, [relatedId]);
            break;
        }
        case RpcSystemCalls.disconnect: {
            // Server is telling us the listed remote object IDs have been torn down
            // on its side (e.g. shared stream closed).  Propagate disconnect() to the
            // matching remote objects so any pending consumers (for-await loops) exit
            // cleanly instead of hanging.
            //
            // The ids come from the sender's shared-object namespace, which is our
            // *remote* one — they must never be resolved against `peer.sharedObjects`.
            // Both id counters start at 1, so such a lookup would routinely abort an
            // unrelated outgoing sender. Mirrors RpcSystemCalls.cs:139, which
            // likewise touches RemoteObjects only.
            const ids = args[0] as number[] | undefined;
            if (Array.isArray(ids)) {
                for (const id of ids) {
                    const remoteObj = peer.remoteObjects.get(id);
                    if (
                        remoteObj &&
                            typeof remoteObj.disconnect === 'function'
                    ) {
                        remoteObj.disconnect();
                    }
                }
            }
            break;
        }
        }
    }

    /**
     * Server-side handler for the `$sys.Reconnect` call. Parses the peer's
     * report of in-flight call IDs (grouped by stage, IncreasingSeqCompressor-
     * encoded, base64-wrapped for JSON transport), computes the subset this
     * peer does not recognize, and replies with a compressed byte[] of the
     * unknown IDs wrapped in `$sys.Ok`.
     *
     * @param relatedId The outbound call ID the client used for this
     *                  `$sys.Reconnect` invocation — we send `$sys.Ok` back
     *                  with the same `RelatedId`.
     */
    private _handleReconnect(relatedId: number, args: unknown[], peer: RpcPeer): void {
        const conn = peer.wireConnection;
        if (conn === undefined) {
            // A .NET server may send this call in one frame with its handshake,
            // and a client peer becomes connected a bit later than it gets the handshake
            const pendingConn = peer.connection;
            if (pendingConn !== undefined && peer.isHandshakeReceived)
                void peer.whenConnected().then(() => {
                    if (peer.wireConnection === pendingConn)
                        this._handleReconnect(relatedId, args, peer);
                }).catch((e: unknown) => {
                    // RpcPeer._handleMessage contains errors of the calls that aren't deferred
                    warnLog?.log(`'${peer.ref}': Failed to process deferred $sys.Reconnect:`, e);
                });
            return;
        }

        // args[0]: handshakeIndex — the server's OWN handshake index as the
        // client last saw it. If it no longer matches, this $sys.Reconnect
        // targets a stale connection generation; reject it so the caller falls
        // back to blind resend (absorbed by the inbound-call dedup). Mirrors
        // C# RpcSystemCalls.Reconnect's ownHandshake check (RpcSystemCalls.cs:59-62).
        // A non-numeric or absent index is rejected rather than waved through:
        // C#'s parameter is a typed `int`, so there is no shape that skips the
        // comparison there either.
        const handshakeIndex = args[0];
        if (typeof handshakeIndex !== 'number' || handshakeIndex !== peer.ownHandshakeIndex) {
            const got = typeof handshakeIndex === 'number' ? handshakeIndex : `<${typeof handshakeIndex}>`;
            peer.hub.systemCallSender.error(
                conn, peer.wireFormat, relatedId,
                new Error(
                    `TooLateToReconnect: own handshake index ${peer.ownHandshakeIndex} != ${got}`));
            return;
        }

        // A conforming peer sends this once per connection, so a repeat is a replay -
        // reject it rather than paying for the reconciliation again. Mirrors C#
        // RpcSystemCalls.Reconnect's TryClaimReconnect gate.
        if (!peer.tryClaimReconnect()) {
            peer.hub.systemCallSender.error(
                conn, peer.wireFormat, relatedId,
                new Error('TooLateToReconnect: this connection was already reconnected'));
            return;
        }

        // args[1]: completedStagesData — shape depends on wire format.
        //    JSON:    { [stage: string]: base64-string }
        //    msgpack: { [stage]: Uint8Array } (or a Map with the same content)
        // Anything this can't read fails the call rather than reporting the calls as known:
        // the client then treats every call as unknown, while "known" would leave it
        // with results the server may have invalidated already.
        let unknownIds: number[];
        try {
            const stagesRaw = args[1];
            const entries = stagesRaw instanceof Map
                ? [...(stagesRaw as Map<unknown, unknown>).entries()]
                : isPlainObject(stagesRaw)
                    ? Object.entries(stagesRaw)
                    : undefined;
            if (entries === undefined)
                throw new Error(`invalid completed stages: ${describeValue(stagesRaw)}`);

            const reportedSet = new Set<number>();
            const unknownSet = new Set<number>();
            for (const [stageKey, rawValue] of entries) {
                const bytes = _toBytes(rawValue);
                if (bytes === null)
                    throw new Error(`invalid call ids of stage ${String(stageKey)}`);

                const completedStage = parseStage(stageKey);
                const callIds = IncreasingSeqCompressor.deserialize(bytes);
                for (const callId of callIds) {
                    reportedSet.add(callId);
                    const call = peer.inboundCalls.get(callId);
                    if (call === undefined)
                        unknownSet.add(callId);
                    else if (completedStage < 1)
                        // Known call the client has no result for — re-send it
                        // if already computed (an in-flight call sends on
                        // completion). At stage >= 1 the client already has
                        // the result, so nothing is re-sent. Mirrors C#
                        // RpcInboundCall.TryReprocess.
                        call.resendResult();
                }
            }
            peer.inboundCalls.abortAbandoned(reportedSet, handshakeIndex);
            unknownIds = [...unknownSet].sort((a, b) => a - b);
        } catch (e) {
            peer.hub.systemCallSender.error(
                conn, peer.wireFormat, relatedId,
                new Error(`Malformed $sys.Reconnect: ${e instanceof Error ? e.message : String(e)}`));
            return;
        }

        const responseBytes = IncreasingSeqCompressor.serialize(unknownIds);
        const responseValue = peer.wireFormat.isBinary ? responseBytes : base64Encode(responseBytes);
        peer.hub.systemCallSender.ok(conn, peer.wireFormat, relatedId, responseValue);
    }
}

// A dictionary decoded from JSON or msgpack - not a Uint8Array, an array or a class instance
function isPlainObject(value: unknown): value is Record<string, unknown> {
    if (value === null || typeof value !== 'object')
        return false;

    const proto: unknown = Object.getPrototypeOf(value);
    return proto === Object.prototype || proto === null;
}

function parseStage(key: unknown): number {
    if (typeof key === 'number' && Number.isSafeInteger(key) && key >= 0)
        return key;
    if (typeof key === 'string' && /^\d{1,9}$/.test(key))
        return Number(key);

    throw new Error(`invalid stage: ${describeValue(key)}`);
}

function describeValue(value: unknown): string {
    if (value === null)
        return 'null';
    if (typeof value === 'object')
        return Object.prototype.toString.call(value); // E.g. "[object Uint8Array]"

    return typeof value === 'string' ? JSON.stringify(value) : typeof value;
}

// A polymorphic .NET payload ($sys.Ok/I/B with needsPolymorphism) prefixes the
// value with a type marker whose bytes decode as extra msgpack values — see
// readPolymorphismMarker. Detected by arity: these calls carry a fixed value count.
function polymorphicPayloadError(method: string, got: number, expected: number): Error {
    return new Error(
        `${method}: expected ${expected} value(s), got ${got} — ` +
        'polymorphic payloads are not supported by the TS client');
}

// Extracts the .NET type name from a serialized TypeRef. TypeRef is serialized
// as its assembly-qualified name string (e.g.
// "System.InvalidOperationException, System.Private.CoreLib"); the type name is
// the substring before the first ','. Some binary shapes send it as an object.
function extractTypeName(typeRef: unknown): string | undefined {
    if (typeof typeRef === 'string') {
        if (typeRef.length === 0)
            return undefined;

        const commaIdx = typeRef.indexOf(',');
        return commaIdx >= 0 ? typeRef.slice(0, commaIdx) : typeRef;
    }
    if (typeRef !== null && typeof typeRef === 'object') {
        const t = typeRef as Record<string, unknown>;
        const aqn = (t.AssemblyQualifiedName ?? t.assemblyQualifiedName) as string | undefined;
        if (typeof aqn === 'string' && aqn.length > 0) {
            const commaIdx = aqn.indexOf(',');
            return commaIdx >= 0 ? aqn.slice(0, commaIdx) : aqn;
        }
        return (t.TypeName ?? t.typeName) as string | undefined;
    }
    return undefined;
}

/**
 * Coerce a wire value carrying a byte[] into a Uint8Array.
 *  - JSON format sends byte[] as a base64 string.
 *  - msgpack format sends byte[] as native `bin` (Uint8Array).
 * Returns `null` if the value is neither.
 */
function _toBytes(value: unknown): Uint8Array | null {
    if (value instanceof Uint8Array) return value;
    if (typeof value === 'string') {
        try { return base64Decode(value); } catch { return null; }
    }
    return null;
}
