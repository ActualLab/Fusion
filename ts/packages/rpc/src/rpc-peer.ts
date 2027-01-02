// .NET counterparts:
//   RpcPeer (529 lines) — abstract WorkerBase that runs a reconnection loop in
//     OnRun().  Manages AsyncState<RpcPeerConnectionState> (a linked list of
//     immutable connection snapshots), handshake exchange, peerChanged detection,
//     message processing loop, maintenance tasks, Reset(), and SetConnectionState()
//     with thread-safe locking.
//   RpcClientPeer (56 lines) — calls GetConnection → WebSocket transport.
//   RpcServerPeer (54 lines) — receives connection via RpcServerConnectionHandler.
//   RpcPeerConnectionKind (48 lines) — None/Remote/Loopback/Local enum.
//   RpcPeerConnectionState (42 lines) — immutable record: Connection, Transport,
//     Handshake, OwnHandshake, ReaderTokenSource, Error, TryIndex.
//   RpcPeerChangeKind (11 lines) — Unchanged/ChangedToVeryFirst/Changed enum.
//   RpcHandshake (28 lines) — PeerId, ApiVersionSet, HubId, ProtocolVersion,
//     Index, Secret.  Has GetPeerChangeKind(lastHandshake) comparison method.
//     `Secret` (index 5, optional) is the server's per-peer reconnect secret;
//     it flows server→client only, and the client echoes possession of it via
//     the `c` (counter) and `p` (HMAC proof) connect-URL parameters — see
//     `reconnect-proof.ts`.  The TS client never issues a secret, so the
//     handshake it sends stays a 5-element array / 5-property object.
//   RpcClientPeerReconnectDelayer (35 lines) — exponential backoff profiles:
//     test (50ms), server (250ms), client (1s) with 1.5x growth, max 10s.
//
// Ported from .NET:
//   - Reconnect protocol (OutboundCalls.Reconnect) — see `_reconnect`: outbound
//     calls survive a disconnect; on reconnect `$sys.Reconnect` reports them by
//     stage, and only the ones the server doesn't know are resent (or, for a
//     compute call that has its result, invalidated).
//   - Handshake exchange — run() sends $sys.Handshake on connect, waits for the
//     server's response.  RpcServerPeer._onHandshakeReceived() auto-replies.
//     Like .NET's OnRun() handshake sequence.
//   - Peer change detection — run() compares RemotePeerId from successive
//     handshakes to detect server restarts, triggering peerChanged + inbound.clear().
//     Like .NET's RpcHandshake.GetPeerChangeKind().
//   - Outbound call cancellation via AbortSignal — call(signal) registers an
//     abort listener that rejects the call, removes it from the tracker, and sends
//     $sys.Cancel to the server.  Like .NET's CancellationHandler + NotifyCancelled().
//
// Omitted from .NET:
//   - AsyncState<RpcPeerConnectionState> — immutable linked-list of connection
//     states that consumers can await via WhenConnected/WhenDisconnected.  TS uses
//     simpler EventHandlerSet events (connected/disconnected).  AsyncState enables
//     callers to block until a specific state transition, which is essential in
//     .NET's multi-threaded world but unnecessary in TS's single-threaded model.
//   - RpcPeerConnectionState record — snapshots Connection + Handshake + OwnHandshake
//     + ReaderTokenSource + Error + TryIndex.  TS tracks these as mutable fields
//     on the peer directly.
//   - Maintenance tasks (SharedObjects.Maintain, RemoteObjects.Maintain,
//     OutboundCalls.Maintain) — background loops that run while connected,
//     checking timeouts and managing object lifetimes.  TS has simpler keep-alive
//     timer; no shared/remote object tracking, no call timeout monitoring.
//   - peerChangedToken / CancellationTokenSource — .NET threads a cancellation
//     token through all inbound calls that gets cancelled when the remote peer
//     changes identity.  TS clears the inbound tracker on peer change;
//     outbound calls survive disconnect and are re-sent on reconnect.
//   - Reset() — aborts RemoteObjects, SharedObjects, OutboundCalls, and clears
//     InboundCalls.  TS clears inbound tracker on peer change; outbound calls
//     are never rejected on disconnect (only on close/stop).
//   - ServerMethodResolver / GetServerMethodResolver(handshake) — resolves method
//     defs using the remote peer's API version set + legacy names.  TS has no
//     versioning.
//   - ProcessMessage() — creates RpcInboundContext per message, dispatches via
//     MethodDef.InboundCallInvoker.  TS dispatches via _handleMessage →
//     handleSystemCall or RpcServiceHost.dispatch.
//   - RpcRef / RpcRoute / routing — .NET peers are bound to an RpcRoute (one route
//     generation of a stable RpcRef, which encodes client/server, versions,
//     wire format).  TS peers are keyed by string ref (URL for clients,
//     "server://{uuid}" for servers).
//   - StopMode / ComputeAutoStopMode — controls behavior of inbound calls when
//     peer stops (cancel vs keep-incomplete).  TS has no stop mode.
//   - ConnectionKind detector (Remote/Loopback/Local/None) — .NET detects if peer
//     is in-process.  TS is always remote.
//   - Versions / VersionSet / API version negotiation — .NET exchanges version
//     sets during handshake for backward compatibility.  TS has no versioning.
//   - Diagnostics (CallLogger, CallLogLevel, DebugLog) — per-peer logging/tracing.
//   Ported since: per-call timeout monitoring — see `_maintainOutboundCalls`, which
//   applies RpcCallTimeouts the way .NET splits them between `HandleDisconnect`
//   (ConnectTimeout, while the peer is away) and `Maintain` (RunTimeout, while connected).
//   - Inbound call cancellation propagation — when $sys.Cancel is received, .NET
//     cancels the inbound call's CancellationTokenSource, aborting the running
//     service method.  TS removes the call from the inbound tracker but does not
//     yet propagate cancellation to the service handler (would require AbortSignal
//     threading through RpcServiceHost.dispatch).

import {
    EventHandlerSet, PromiseSource, TimeoutError, cancellationError, monotonicClock, startTimer, withTimeout,
} from '@actuallab/core';
import type { RpcCallTimeouts } from './rpc-call-timeouts.js';
import { getLogs } from './logging.js';
import {
    RpcWebSocketConnection,
    type RpcConnection,
    type RpcReceivedMessage,
    type WebSocketLike,
} from './rpc-connection.js';
import {
    RpcOutboundCall,
    RpcOutboundCallTracker,
    RpcInboundCall,
    RpcInboundCallTracker,
} from './rpc-call-tracker.js';
import { RpcCallStage } from './rpc-call-stage.js';
import { RpcSystemCalls, type RpcMessage } from './rpc-message.js';
import { deserializeMessage } from './rpc-serialization.js';
import type { RpcHub } from './rpc-hub.js';
import type { IRpcObject } from './rpc-object.js';
import { RpcRemoteObjectTracker } from './rpc-remote-object-tracker.js';
import { RpcSharedObjectTracker } from './rpc-shared-object-tracker.js';
import { RpcStream } from './rpc-stream.js';
import { RpcWireFormatError } from './rpc-error.js';
import { RpcWireFormat, RpcWireFormatResolver } from './rpc-wire-format.js';
import { IncreasingSeqCompressor } from './increasing-seq-compressor.js';
import { base64Decode, base64Encode, base64UrlEncode } from './base64.js';
import {
    computeReconnectProof,
    isReconnectProofSupported,
    type RpcReconnectProofParameters,
} from './reconnect-proof.js';

// Yields to the event loop. Used by the reconnect-resend loop to chunk
// large bursts so they don't spike main-thread time post-handshake.
// setTimeout(0) is a macrotask (queueMicrotask would not yield to other
// tasks); 0 ms still gets bumped to 4 ms by the browser for nested
// setTimeouts but the slack is fine — we want a yield, not zero latency.
function yieldToEventLoop(): Promise<void> {
    return new Promise<void>(resolve => setTimeout(resolve, 0));
}

/** What a new connection inherits from the previous one. */
interface RpcReconnectState {
    sentCalls: RpcOutboundCall[];
    remoteObjects: IRpcObject[];
    sharedObjects: IRpcObject[];
}

// The `$sys.Reconnect` outcome: the calls the server reported as known. A call that
// wasn't reported, or that the server doesn't know, is handled as unknown.
// When the server fails to reconcile, isFailed is set, and every call is unknown.
interface RpcReconciliation {
    knownIds: Set<number>;
    isFailed: boolean;
}

/** WebSocket close code sent by the server when the client's wire format is unsupported. */

export const RPC_CLOSE_CODE_UNSUPPORTED_FORMAT = 4001;

// Connect / handshake / keepalive timing limits now live on `RpcLimits`,
// resolved via `hub.limits` at peer construction. See `rpc-limits.ts` for
// the override paths (process-wide / per-hub / per-peer).

const { debugLog, infoLog, warnLog, errorLog } = getLogs('RpcPeer');

/** Decides whether a failed connection attempt or a connection error stops the client peer for good;
 *  otherwise it keeps its calls and streams, and reconnects. Mirrors .NET `RpcPeerOptions.TerminalErrorDetector`. */
export type RpcTerminalErrorDetector = (peer: RpcClientPeer, error: unknown) => boolean;

export const defaultTerminalErrorDetector: RpcTerminalErrorDetector =
    (_peer, error) => error instanceof RpcWireFormatError;

/** Builds the WebSocket connection URL for an RpcClientPeer. */
export type RpcConnectionUrlResolver = (peer: RpcClientPeer) => string | Promise<string>;

/** Default connection URL provider — sets `clientId` and `f` query parameters,
 *  replacing any existing values to keep the wire format consistent with the
 *  peer's actual `wireFormat`. Adds the reconnect proof (`c` + `p`)
 *  once the peer holds a server-issued secret. */
export const defaultConnectionUrlResolver: RpcConnectionUrlResolver = async peer => {
    const wireFormatKey = peer.wireFormat.key;
    // Neither value needs percent-encoding: `c` is decimal digits and `p` is
    // base64url, and `URLSearchParams` encodes neither `-` nor `_`.
    const proof = await peer.computeReconnectProof();
    try {
        const url = new URL(peer.ref);
        url.searchParams.set('clientId', peer.clientId);
        url.searchParams.set('f', wireFormatKey);
        if (proof !== undefined) {
            url.searchParams.set('c', proof.counter);
            url.searchParams.set('p', proof.proof);
        }
        return url.toString();
    } catch {
        // Fallback for non-URL refs (tests/harnesses that pass "ws://test" etc.)
        const sep = peer.ref.includes('?') ? '&' : '?';
        let url = peer.ref + sep + `clientId=${peer.clientId}&f=${wireFormatKey}`;
        if (proof !== undefined)
            url += `&c=${proof.counter}&p=${proof.proof}`;
        return url;
    }
};

/** Query parameters replaced with `<redacted>` before a URL reaches the log.
 *  `clientId` is here because it selects the server-side peer, and `p` because
 *  it proves possession of that peer's secret. */
const RedactedParameterNames = ['session', 'clientId', 'p'];

// eslint-disable-next-line prefer-const -- intentionally `let` so consumers can swap the implementation
export let sanitizeUrl = (url: string): string => {
    try {
        const parsed = new URL(url);
        let isRedacted = false;
        for (const name of RedactedParameterNames) {
            if (!parsed.searchParams.has(name))
                continue;

            parsed.searchParams.set(name, '<redacted>');
            isRedacted = true;
        }
        return isRedacted ? parsed.toString() : url;
    } catch {
        return url.replace(/([?&](?:session|clientId|p)=)[^&]*/gi, '$1<redacted>');
    }
};

/** Extract the wire format key from an `f=` query parameter, if any. */
function parseWireFormatKeyFromUrl(url: string): string | undefined {
    try {
        const f = new URL(url).searchParams.get('f');
        return f ?? undefined;
    } catch {
        return undefined;
    }
}

/** Options for RpcPeer.call() — allows custom call types and cancellation. */
export interface RpcCallOptions {
    /** Wire CallType field (0 = regular). */
    callTypeId?: number;
    /** Factory for creating custom outbound call instances (e.g. compute calls). */
    outboundCallFactory?: (id: number, method: string) => RpcOutboundCall;
    /** AbortSignal for caller-initiated cancellation. */
    signal?: AbortSignal;
    /** Bitfield of RpcRemoteExecutionMode flags (default: 7 = Default). */
    remoteExecutionMode?: number;
    /** Per-call connect/run timeouts (R12). Default: unbounded. */
    timeouts?: RpcCallTimeouts;
}

/** Data extracted from an inbound $sys.Handshake message. */
export interface RemoteHandshake {
    RemotePeerId?: string;
    RemoteHubId?: string;
    ProtocolVersion?: number;
    Index?: number;
    /** Server-issued reconnect secret. Server→client only — a client never sends one. */
    Secret?: string;
}

/** Base class for RPC peers — handles bidirectional message dispatch. */
export abstract class RpcPeer {
    readonly hub: RpcHub;
    /** Routing/addressing key — used as key in hub.peers (URL for clients, "server://{uuid}" for servers). */
    readonly ref: string;
    /** Auto-generated GUID — used in handshakes only. */
    readonly id: string = crypto.randomUUID();
    readonly outboundCalls = new RpcOutboundCallTracker();
    readonly inboundCalls = new RpcInboundCallTracker();
    readonly remoteObjects = new RpcRemoteObjectTracker();
    readonly sharedObjects = new RpcSharedObjectTracker();

    /** Fired on every state transition with the new value. Initial state is
     *  `Disconnected`; `Connecting` is entered when the peer starts an
     *  attempt (the reconnect delay is part of this phase); `Connected` is
     *  entered only after the handshake has succeeded. */
    readonly connectionStateChanged = new EventHandlerSet<RpcConnectionState>();

    /** Index of the handshake THIS peer most recently sent. Used to reject a
     *  stale `$sys.Reconnect` that references an older connection generation
     *  (C# `RpcSystemCalls.Reconnect`'s `ownHandshake.Index` check). */
    protected _ownHandshakeIndex = 0;
    /** Whether the current connection generation has already used its single
     *  `$sys.Reconnect`. Mirrors C# `RpcPeerConnectionState.TryClaimReconnect`. */
    protected _isReconnectClaimed = false;
    protected _isHandshakeReceived = false;
    protected _connection: RpcConnection | undefined;
    /** Mirror of `_connectionState === Connected`. True only after the
     *  handshake round-trip completes; outbound `call()` checks this to
     *  decide between sending now and deferring until the next `Connected`
     *  transition. Kept as its own field so it can stay false through the
     *  Handshaking phase without exposing the run loop's `_connection`
     *  bookkeeping. */
    protected _isConnected = false;
    protected _connectionState: RpcConnectionState = RpcConnectionState.Disconnected;
    private _keepAliveTimer: ReturnType<typeof setInterval> | undefined;
    private _cancelKeepAliveWatchdog: (() => void) | undefined;
    private _maintainTimer: ReturnType<typeof setInterval> | undefined;
    /** `monotonicClock` time of the last inbound `$sys.KeepAlive` or the last connect,
     *  whichever is later; 0 if the peer has never been connected. */
    private _lastKeepAliveAt = 0;
    /** When the current outage began; 0 until the peer has been connected at least once. */
    private _disconnectedAt = 0;
    /** Outbound keep-alive send period. Initialized from `hub.limits` at
     *  construction; set directly to override on a single peer. */
    keepAlivePeriodMs: number;
    /** Inbound keep-alive silence tolerance. Initialized from `hub.limits`
     *  at construction; set directly to override on a single peer. */
    keepAliveTimeoutMs: number;

    protected constructor(hub: RpcHub, ref: string) {
        this.hub = hub;
        this.ref = ref;
        this.keepAlivePeriodMs = hub.limits.keepAlivePeriodMs;
        this.keepAliveTimeoutMs = hub.limits.keepAliveTimeoutMs;
        this.inboundCalls.completedCallsLimit = hub.limits.completedInboundCallsLimit;
        const checkPeriod = hub.limits.callTimeoutCheckPeriodMs;
        if (checkPeriod > 0 && Number.isFinite(checkPeriod)) {
            this._maintainTimer = setInterval(() => this._maintainOutboundCalls(), checkPeriod);
            // Don't keep a Node process alive just for the maintenance timer.
            (this._maintainTimer as { unref?: () => void }).unref?.();
        }
    }

    /** Fail outbound calls whose per-call {@link RpcCallTimeouts} elapsed —
     *  the connect timeout while a call still awaits the wire, the run timeout
     *  once it has been sent, and the connect timeout again for any pending call while the
     *  peer is away. Mirrors .NET `RpcOutboundCallTracker.HandleDisconnect` (ConnectTimeout,
     *  per outage) plus `Maintain` (RunTimeout, per connection). Calls without timeouts
     *  (queries) never time out here. */
    private _maintainOutboundCalls(): void {
        // Call timeouts count sleep, because the server keeps working on the call meanwhile
        const now = monotonicClock.nowMs();
        // Run timeouts apply only while the link looks alive: .NET's `Maintain` loop is
        // per-connection and skips timeout checks when keep-alive is stale — otherwise calls
        // sent before a disconnect/stall would be failed instead of being resent on reconnect.
        const canRunTimeout = this._isConnected
            && (this._lastKeepAliveAt === 0 || now - this._lastKeepAliveAt <= this.keepAliveTimeoutMs);
        for (const call of [...this.outboundCalls.values()]) {
            const timeouts = call.timeouts;
            if (timeouts === undefined || call.result.isCompleted)
                continue;

            let timedOut: string | undefined;
            if (!this._isConnected) {
                // While the peer is away, ConnectTimeout caps every pending call, sent or not:
                // a sent call is waiting for the same reconnect an unsent one is. It runs from
                // the later of the disconnect and the call, so a call issued mid-outage still
                // gets its full timeout. Mirrors .NET `RpcOutboundCallTracker.HandleDisconnect`.
                const since = Math.max(this._disconnectedAt, call.startedAt);
                if (now - since >= timeouts.connectTimeoutMs)
                    timedOut = `connect timeout (${timeouts.connectTimeoutMs}ms)`;
            } else if (call.sentAt === 0) {
                if (now - call.startedAt >= timeouts.connectTimeoutMs)
                    timedOut = `connect timeout (${timeouts.connectTimeoutMs}ms)`;
            } else if (canRunTimeout && now - call.sentAt >= timeouts.runTimeoutMs)
                timedOut = `run timeout (${timeouts.runTimeoutMs}ms)`;
            if (timedOut === undefined)
                continue;

            this.outboundCalls.remove(call.callId);
            call.result.reject(new TimeoutError(`'${this.ref}': call ${call.method}#${call.callId} timed out — ${timedOut}`));
            call.onDisconnect();
        }
    }

    get connection(): RpcConnection | undefined {
        return this._connection;
    }

    // The connection you may send a non-handshake message on, or `undefined`.
    // `_connection` is set before the socket even opens and stays set through
    // the handshake, and `RpcConnection` buffers pre-OPEN sends and flushes them
    // from `onopen` — so writing through it during Connecting or Handshaking puts
    // the frame on the wire ahead of $sys.Handshake and corrupts the remote's
    // handshake. `_isConnected` is the only flag false across both phases.
    // Port of C#'s `RpcPeer.Transport` (RpcPeer.cs:29-52), which hides the
    // transport for exactly this reason. $sys.Handshake itself must use
    // `connection` — it is the frame this gate exists to let through first.
    get wireConnection(): RpcConnection | undefined {
        return this._isConnected ? this._connection : undefined;
    }

    get connectionState(): RpcConnectionState {
        return this._connectionState;
    }

    get isConnected(): boolean {
        return this._isConnected;
    }

    get ownHandshakeIndex(): number {
        return this._ownHandshakeIndex;
    }

    // A conforming peer sends `$sys.Reconnect` at most once per connection, so anything
    // beyond that is a replay - and the reconciliation it performs is proportional to the
    // call ids it carries, with nothing else capping how often it can arrive.
    public tryClaimReconnect(): boolean {
        if (this._isReconnectClaimed)
            return false;

        this._isReconnectClaimed = true;
        return true;
    }

    /** Whether the remote handshake of the current connection has arrived. */
    get isHandshakeReceived(): boolean {
        return this._isHandshakeReceived;
    }

    protected nextOwnHandshakeIndex(): number {
        this._isReconnectClaimed = false;
        this._isHandshakeReceived = false;
        return ++this._ownHandshakeIndex;
    }

    protected _setConnectionState(value: RpcConnectionState): void {
        if (this._connectionState === value) return;
        const previousState = this._connectionState;
        this._connectionState = value;
        // `_isConnected` flips on entering `Connected`, and off on leaving it for
        // ANY other state — a server peer re-`accept()`ed mid-session goes
        // Connected → Connecting → Handshaking, and leaving it set there would
        // open `wireConnection` on a connection whose handshake hasn't happened.
        // Failed-handshake transitions (Connecting → Disconnected) leave it alone:
        // it is already false there.
        if (value === RpcConnectionState.Connected) {
            this._isConnected = true;
            this._disconnectedAt = 0;
            this._lastKeepAliveAt = monotonicClock.nowMs();
            this._armKeepAliveWatchdog();
        } else {
            if (previousState === RpcConnectionState.Connected) {
                this._isConnected = false;
                this._disconnectedAt = monotonicClock.nowMs();
            }
            // Disarmed on leaving `Connected` for any state, not just
            // `Disconnected`: a re-`accept()`ed server peer would otherwise carry
            // the previous generation's silence watchdog into the new handshake
            // window and force-close the new connection. `Connected` re-arms it.
            this._disarmKeepAliveWatchdog();
        }
        this.connectionStateChanged.trigger(value);
    }

    /** Resolves on the next transition into `Connected` — or immediately if
     *  already in that state. */
    whenConnected(): Promise<void> {
        if (this._connectionState === RpcConnectionState.Connected)
            return Promise.resolve();
        return new Promise<void>(resolve => {
            const handler = (state: RpcConnectionState): void => {
                if (state !== RpcConnectionState.Connected) return;
                this.connectionStateChanged.remove(handler);
                resolve();
            };
            this.connectionStateChanged.add(handler);
        });
    }

    protected setupConnection(conn: RpcConnection): void {
        this._connection = conn;

        conn.messageReceived.add(raw => this._handleMessage(raw));
        conn.closed.add(ev => {
            // Bail if this conn has already been replaced (e.g. another
            // setupConnection() call ran in between). Without this guard,
            // a late-firing close event from the old socket would clobber
            // the live `_connection` field and force the state machine
            // back to Disconnected mid-session.
            if (this._connection !== conn) return;
            this._connection = undefined;
            // A live conn going away always drops us out of "connected",
            // regardless of where the state machine thought we were. The
            // `_setConnectionState(Disconnected)` below only flips
            // `_isConnected` off if we were coming from `Connected`, which
            // misses the case where the conn closes mid-handshake (state
            // still `Connecting`) or was set up via `connectWith` (state
            // still `Disconnected`).
            if (this._isConnected)
                this._disconnectedAt = monotonicClock.nowMs(); // The outage starts here, not in _setConnectionState
            this._isConnected = false;
            // Mirrors RpcPeer.cs:524-526 — log disconnect with reason if present.
            if (ev.reason)
                infoLog?.log(`'${this.ref}': Disconnected: ${ev.reason} (code=${ev.code})`);
            else
                infoLog?.log(`'${this.ref}': Disconnected`);
            // Flipping state to Disconnected tears down the keep-alive watchdog.
            this._setConnectionState(RpcConnectionState.Disconnected);
        });

        void conn.whenConnected.then(() => {
            // The state transition to `Connected` happens after the handshake —
            // that's where keep-alive arming happens too.
            infoLog?.log(`'${this.ref}': WS open`);
        });
    }

    /**
     * The wire format used by this peer for outgoing messages.
     * If not set explicitly, defaults to the resolver's default (JSON /
     * json7np). Subclasses can pre-assign in their constructor.
     */
    private _wireFormat: RpcWireFormat | undefined;

    get wireFormat(): RpcWireFormat {
        return this._wireFormat ?? RpcWireFormatResolver.Default.defaultFormat;
    }

    set wireFormat(value: RpcWireFormat) {
        this._wireFormat = value;
    }

    call(
        method: string,
        args?: unknown[],
        options?: RpcCallOptions
    ): RpcOutboundCall {
        const callId = this.outboundCalls.nextId();
        const outboundCall = options?.outboundCallFactory
            ? options.outboundCallFactory(callId, method)
            : new RpcOutboundCall(callId, method, options?.remoteExecutionMode ?? 7);
        const signal = options?.signal;
        const isAborted = () => signal?.aborted === true;
        if (isAborted())
            return cancelUnregistered();

        const envelope: RpcMessage = {
            Method: method,
            RelatedId: callId,
            CallType: options?.callTypeId ?? 0,
        };
        outboundCall.serializedWireData = this.wireFormat.serializeMessage(
            envelope,
            args,
            this._connection?.encoder,
            this.hub.registry
        );
        outboundCall.timeouts = options?.timeouts;
        // Serialization runs user code (getters, toJSON), which may abort the signal
        if (isAborted())
            return cancelUnregistered();

        // Mirror .NET `RpcOutboundCall.SendAsync`: register the call up front,
        // then either send now (fast path) or wait for `Connected` and send.
        // No central "pending" queue — each call self-manages its wait.
        this.outboundCalls.register(outboundCall);

        // Wire up caller-initiated cancellation → sends $sys.Cancel to remote peer
        if (signal !== undefined) {
            const onAbort = () => {
                if (this.outboundCalls.remove(callId) !== undefined) {
                    outboundCall.result.reject(cancellationError('Call cancelled.'));
                    outboundCall.onDisconnect();
                    this._sendCancel(outboundCall);
                }
            };
            signal.addEventListener('abort', onAbort, { once: true });
            // Clean up listener when the call completes normally
            outboundCall.result
                .then(() => signal.removeEventListener('abort', onAbort))
                .catch(() => signal.removeEventListener('abort', onAbort));
        }

        if (this._isConnected) {
            outboundCall.sentAt = monotonicClock.nowMs();
            this._sendWireData(outboundCall.serializedWireData);
        } else {
            // Defer: send when the peer transitions to `Connected`. If the
            // call's result is completed before that (cancel, peer close,
            // error), the registered handler skips the send.
            const stateHandler = (state: RpcConnectionState): void => {
                if (state !== RpcConnectionState.Connected) return;
                this.connectionStateChanged.remove(stateHandler);
                if (outboundCall.result.isCompleted) return;
                outboundCall.sentAt = monotonicClock.nowMs();
                this._sendWireData(outboundCall.serializedWireData);
            };
            this.connectionStateChanged.add(stateHandler);
            // Detach the handler if the call is completed before we ever
            // reach `Connected` — prevents leaking the listener.
            outboundCall.result
                .then(() => this.connectionStateChanged.remove(stateHandler))
                .catch(() => this.connectionStateChanged.remove(stateHandler));
        }

        return outboundCall;

        // The call isn't registered, so nothing else would complete it, and the peer never learns about it
        function cancelUnregistered(): RpcOutboundCall {
            outboundCall.completedStage |= RpcCallStage.Unregistered;
            outboundCall.result.reject(cancellationError('Call cancelled.'));
            outboundCall.onDisconnect();
            return outboundCall;
        }
    }

    callNoWait(method: string, args?: unknown[]): void {
        if (!this._isConnected) return; // silently drop
        // Invariant: `_isConnected` is only true while `_connection` is set
        // (they both flip together in `_setConnectionState` / `conn.closed`).
        const conn = this._connection!;
        const envelope: RpcMessage = { Method: method, RelatedId: 0 };
        const wireData = this.wireFormat.serializeMessage(
            envelope,
            args,
            conn.encoder,
            this.hub.registry
        );
        this._sendWireData(wireData);
    }

    /** Close the current WS connection without disposing the peer. The
     *  `conn.closed` handler flips state to `Disconnected`; for
     *  `RpcClientPeer` the run loop then iterates and reopens. The peer
     *  stays in the hub and all client proxies bound to it remain valid. */
    disconnect(): void {
        this._connection?.close();
    }

    close(): void {
        // Mirrors RpcPeer.cs:397 — "Stopping".
        infoLog?.log(`'${this.ref}': Stopping`);
        // `_setConnectionState(Disconnected)` below will tear down the keep-alive
        // watchdog + send timer. Calls deferred via `whenConnected` self-detach
        // when their result rejects (see `call()`).
        if (this._maintainTimer !== undefined) {
            clearInterval(this._maintainTimer);
            this._maintainTimer = undefined;
        }
        this.remoteObjects.disconnectAll();
        this.sharedObjects.disconnectAll();
        this.outboundCalls.rejectAll(cancellationError('Peer closed.'));
        this.outboundCalls.invalidateAll();
        this.inboundCalls.clear();
        this._connection?.close();
        this.hub.peers.delete(this.ref);
        this._setConnectionState(RpcConnectionState.Disconnected);
        // Mirrors RpcPeer.cs:439 — "Stopped".
        infoLog?.log(`'${this.ref}': Stopped`);
    }

    /** Send pre-serialized wire data through the current connection. Callers are
     *  already gated on `_isConnected`; the check is repeated here so the next one
     *  cannot reintroduce a pre-handshake write. $sys.Handshake does not use this. */
    protected _sendWireData(data: string | Uint8Array): void {
        if (!this._isConnected || this._connection === undefined) return;
        if (typeof data === 'string') {
            this._connection.send(data);
        } else {
            this._connection.sendBinary(data);
        }
    }

    /** Tells the remote peer to stop the call, unless the call was never sent. */
    protected _sendCancel(call: RpcOutboundCall): void {
        const conn = this.wireConnection;
        if (conn !== undefined && call.sentAt !== 0)
            this.hub.systemCallSender.cancel(conn, this.wireFormat, call.callId);
    }

    /** Override in subclasses to handle the remote peer's handshake response. */
    protected _onHandshakeReceived(_handshake: RemoteHandshake): void {
        // Default: no-op.  RpcClientPeer resolves a pending promise;
        // RpcServerPeer sends its own handshake back.
    }

    // The try covers dispatch too, not just deserialization: a handler that throws
    // here would otherwise escape into the transport's onmessage - dropping every
    // remaining message of the frame, or killing a Node process outright.
    private _handleMessage(received: RpcReceivedMessage): void {
        try {
            this._processMessage(received);
        }
        catch (e) {
            // Mirrors RpcPeer.cs:453 — "Failed to process inbound message".
            errorLog?.log(`'${this.ref}': Failed to process inbound message:`, received, e);
        }
    }

    private _processMessage(received: RpcReceivedMessage): void {
        let message: RpcMessage;
        let args: unknown[];
        if (received.kind === 'binary') {
            message = received.message;
            args = received.args;
        } else {
            const parsed = deserializeMessage(received.raw);
            message = parsed.message;
            args = parsed.args;
        }
        const method = message.Method ?? '';
        debugLog?.log(`'${this.ref}': <- ${method}#${message.RelatedId ?? 0}`);

        // Handshake — dispatch to subclass handler
        if (method === RpcSystemCalls.handshake) {
            const raw = args[0];
            if (raw !== undefined) {
                // .NET sends a positional array over MessagePack, but a
                // System.Text.Json object (Web defaults → camelCase keys) over the
                // text transport. Accept the array, PascalCase, and camelCase.
                const obj = (raw ?? {}) as Record<string, unknown>;
                const handshake: RemoteHandshake = Array.isArray(raw)
                    ? {
                        RemotePeerId: raw[0] as string | undefined,
                        RemoteHubId: raw[2] as string | undefined,
                        ProtocolVersion: raw[3] as number | undefined,
                        Index: raw[4] as number | undefined,
                        Secret: raw[5] as string | undefined,
                    }
                    : {
                        RemotePeerId: (obj.RemotePeerId ?? obj.remotePeerId) as string | undefined,
                        RemoteHubId: (obj.RemoteHubId ?? obj.remoteHubId) as string | undefined,
                        ProtocolVersion: (obj.ProtocolVersion ?? obj.protocolVersion) as number | undefined,
                        Index: (obj.Index ?? obj.index) as number | undefined,
                        Secret: (obj.Secret ?? obj.secret) as string | undefined,
                    };
                this._onHandshakeReceived(handshake);
            }
            return;
        }

        // Other system calls — delegate to hub's system call handler
        if (method.startsWith('$sys')) {
            this.hub.systemCallHandler.handle(message, args, this);
            return;
        }

        // Regular inbound call — dispatch to service host
        this._handleInbound(message, args);
    }

    private _handleInbound(message: RpcMessage, args: unknown[]): void {
        const method = message.Method ?? '';
        const relatedId = message.RelatedId ?? 0;
        const methodDef = this.hub.serviceHost.getMethodDef(method);
        const isNoWait = methodDef?.noWait === true;
        const serviceHost = this.hub.serviceHost;

        const dispatch = async (call: RpcInboundCall | undefined): Promise<void> => {
            try {
                const context =
                    this._connection !== undefined
                        ? {
                            __rpcDispatch: true as const,
                            callId: relatedId,
                            callType: message.CallType ?? 0,
                            connection: this._connection,
                            signal: call?.signal,
                            peer: this,
                        }
                        : undefined;
                const result = await serviceHost.dispatch(method, args, context);
                if (methodDef?.stream === true) {
                    if (this._connection !== undefined) {
                        // Stream method — wrap result in RpcStream if needed, then let
                        // toRef() create the sender, register it, and start pumping.
                        const stream = result instanceof RpcStream
                            ? result as RpcStream<unknown>
                            : new RpcStream<unknown>(result as AsyncIterable<unknown>);
                        const ref = stream.toRef(this);
                        const send = (): void => {
                            // R17: a cancelled call sends no response, even though
                            // it may still be registered for R9 dedup.
                            if (call?.isCancelled === true) return;
                            // Read at completion time, so it may land mid-reconnect —
                            // `resendResult` re-sends what this drops.
                            const conn = this.wireConnection;
                            if (conn !== undefined)
                                this.hub.systemCallSender.ok(
                                    conn, this.wireFormat, relatedId, ref);
                        };
                        if (call !== undefined) {
                            call.setResult(send);
                            this.inboundCalls.markCompleted(call);
                        }
                        send();
                    }
                } else if (call !== undefined) {
                    const send = (): void => {
                        if (call.isCancelled) return;
                        const conn = this.wireConnection;
                        if (conn !== undefined)
                            this.hub.systemCallSender.ok(
                                conn, this.wireFormat, relatedId, result);
                    };
                    call.setResult(send);
                    this.inboundCalls.markCompleted(call);
                    send();
                }
            } catch (e) {
                if (call !== undefined) {
                    const send = (): void => {
                        if (call.isCancelled) return;
                        const conn = this.wireConnection;
                        if (conn !== undefined)
                            this.hub.systemCallSender.error(
                                conn, this.wireFormat, relatedId, e);
                    };
                    call.setResult(send);
                    this.inboundCalls.markCompleted(call);
                    send();
                }
                debugLog?.log(`'${this.ref}': Inbound call failed: ${method}#${relatedId}`, e);
            }
        };

        // For noWait calls: don't track, don't respond.
        if (isNoWait) {
            void dispatch(undefined);
            return;
        }

        // Dedup resent frames: a known call id attaches to the existing dispatch
        // and re-sends its result once computed, instead of re-invoking the
        // handler. Mirrors .NET GetOrRegister + RpcInboundCall.TryReprocess.
        const call = new RpcInboundCall(relatedId, method, args);
        const existing = this.inboundCalls.getOrRegister(call);
        existing.handshakeIndex = this._ownHandshakeIndex;
        if (existing !== call) {
            existing.resendResult();
            return;
        }
        void dispatch(call);
    }

    /** Start sending `$sys.KeepAlive` pings and arm the silence watchdog.
     *  Called when the peer transitions into `Connected` (after handshake).
     *  Each inbound `$sys.KeepAlive` re-arms the watchdog; if it fires, the
     *  WebSocket is force-closed so the normal disconnect path runs
     *  (`conn.closed` → `connectionState = Disconnected` → UI).
     *  Mirrors .NET `RpcObjectTrackers.Maintain`'s `KeepAliveTimeout` branch. */
    private _armKeepAliveWatchdog(): void {
        // Start the send timer once per connected session.
        this._keepAliveTimer ??= setInterval(() => {
            // A re-`accept()`ed server peer can still hold a live timer from the
            // previous connection while the new one is handshaking.
            const conn = this.wireConnection;
            if (conn !== undefined) {
                // Send remote object IDs so the server's SharedObjectTracker keeps them alive.
                // Must NOT send outbound call IDs — those are a different ID namespace and would
                // cause the server to send $sys.Disconnect for IDs it doesn't recognize, which
                // the client may misinterpret as a disconnect of its own shared objects (e.g.
                // RpcStreamSender) when the IDs collide numerically.
                try {
                    this.hub.systemCallSender.keepAlive(conn, this.wireFormat, [
                        ...this.remoteObjects.keys(),
                    ]);
                }
                catch (e) {
                    // One failed send must not break the timer: the next tick retries, and
                    // the remote side tolerates a missed keep-alive (up to its timeout).
                    warnLog?.log(`'${this.ref}': Failed to send keep-alive`, e);
                }
            }
        }, this.keepAlivePeriodMs);
        // (Re)arm the silence watchdog.
        this._cancelKeepAliveWatchdog?.();
        this._cancelKeepAliveWatchdog = startTimer(() => {
            this._cancelKeepAliveWatchdog = undefined;
            if (this._connection === undefined) return;
            warnLog?.log(
                `'${this.ref}': no keep-alive for ${this.keepAliveTimeoutMs}ms — force-closing connection`);
            this._connection.close();
        }, this.keepAliveTimeoutMs);
    }

    /** Stop sending keep-alives and clear the silence watchdog. Called when
     *  the peer transitions into `Disconnected`. */
    private _disarmKeepAliveWatchdog(): void {
        if (this._keepAliveTimer !== undefined) {
            clearInterval(this._keepAliveTimer);
            this._keepAliveTimer = undefined;
        }
        this._cancelKeepAliveWatchdog?.();
        this._cancelKeepAliveWatchdog = undefined;
    }

    /** Called by `RpcSystemCallHandler` when a `$sys.KeepAlive` message
     *  arrives — records the timestamp and re-arms the silence watchdog. */
    notifyKeepAliveReceived(): void {
        this._lastKeepAliveAt = monotonicClock.nowMs();
        if (this._cancelKeepAliveWatchdog !== undefined)
            this._armKeepAliveWatchdog();
    }
}

/** Connection state for RpcPeer. Mirrors .NET `RpcPeerConnectionState`'s
 *  observable phases: the transport is `Connecting` until the WebSocket
 *  opens, `Handshaking` from WS-open until the server's handshake reply
 *  arrives, and `Connected` once the handshake completes. Outbound calls
 *  are gated on `Connected`. */
export const enum RpcConnectionState {
    Disconnected = 0,
    Connecting = 1,
    Handshaking = 2,
    Connected = 3,
}

/** Outcome of comparing an incoming handshake with the previous one. Mirrors
 *  .NET `RpcPeerChangeKind` — `ChangedToVeryFirst` lets the first handshake skip
 *  reconnect processing, since there's no prior connection to reconcile with. */
export const enum RpcPeerChangeKind {
    Unchanged = 0,
    ChangedToVeryFirst = 1,
    Changed = 2,
}

const peerChangeKindNames = ['Unchanged', 'ChangedToVeryFirst', 'Changed'];

/** Client-side RPC peer — initiates WebSocket connection. ref = URL. */
export class RpcClientPeer extends RpcPeer {
    private _disposed = false;
    /** Aborted when the peer is stopped/disposed — threaded into the reconnect
     *  delay so a pending delay rejects promptly instead of parking. */
    private readonly _stopController = new AbortController();
    private _tryIndex = 0;
    /** Index from the MOST RECENTLY RECEIVED server handshake — sent back
     *  to the server in `$sys.Reconnect:3` so the server can verify we're
     *  talking about the current connection. Mirrors .NET's
     *  `connectionState.Handshake.Index` path in
     *  `RpcOutboundCallTracker.TryReconnect`. */
    private _remoteHandshakeIndex = 0;
    /** Mirrors .NET's `lastHandshake` local in `RpcPeer.OnRun`: first-ness is keyed
     *  off "was there a previous handshake", not off `RemotePeerId` — a legacy server
     *  sends none, so every one of its handshakes would look like the first. */
    private _lastHandshake: RemoteHandshake | undefined;
    private _pendingHandshake: PromiseSource<RemoteHandshake> | undefined;
    private _reconnectsAt = 0;
    /** Server-issued reconnect secret, from the most recent handshake that
     *  carried one. In-memory only — never localStorage/sessionStorage/cookie.
     *  A tab reload mints a new `clientId`, so a persisted secret would be
     *  useless anyway. */
    private _reconnectSecret: string | undefined;
    /** Incremented once per *connect attempt*, in `computeReconnectProof()`. A
     *  failed attempt still burns its value: the server may have advanced its
     *  own counter at the gate before the connection died, and reusing the
     *  value would then be rejected forever. */
    private _reconnectCounter = 0;

    /** Base64url-encoded peer ID — matches .NET's RpcClientPeer.ClientId (Guid.ToBase64Url). */
    readonly clientId: string;
    /** Builds the WebSocket URL for this peer. Replace to customize URL construction. */
    connectionUrlResolver: RpcConnectionUrlResolver =
        defaultConnectionUrlResolver;
    /** Optional WebSocket factory. When set, `run()` uses this instead of the
     *  global `new WebSocket(url)` constructor. Used by tests (to inject mock
     *  sockets) and by the Node load-test harness (to attach `Session` /
     *  `Cookie` headers to the WS upgrade, which the browser `WebSocket`
     *  constructor can't do). Must be set before `start()`. */
    webSocketFactory: ((url: string) => WebSocketLike) | undefined;
    /** Max time to wait for the WebSocket to reach OPEN before aborting the
     *  connection attempt. Initialized from `hub.limits` at construction;
     *  set directly to override on a single peer. */
    connectTimeoutMs: number;
    /** Max time to wait for the server's handshake response before aborting
     *  the connection attempt. Initialized from `hub.limits` at construction;
     *  set directly to override on a single peer. */
    handshakeTimeoutMs: number;
    /** Max time to wait for the `$sys.Reconnect` reply - see `RpcLimits.reconnectCallTimeoutMs`.
     *  Initialized from `hub.limits` at construction; set directly to override on a single peer. */
    reconnectCallTimeoutMs: number;
    /** A connection that lived less than this before dropping does NOT reset
     *  `_tryIndex`, so a crash-looping server sees growing reconnect delays.
     *  Initialized from `hub.limits` at construction; override per peer. */
    prematureDisconnectTimeoutMs: number;
    /** Initialized from `hub.terminalErrorDetector` at construction; set directly to override on a single peer. */
    terminalErrorDetector: RpcTerminalErrorDetector;
    readonly peerChanged = new EventHandlerSet<void>();
    /** Fired each time the server rejects the connection due to an unsupported wire format (close code 4001),
     *  even if `terminalErrorDetector` lets the peer retry. */
    readonly unsupportedFormat = new EventHandlerSet<{ reason: string }>();
    readonly reconnectsAtChanged = new EventHandlerSet<void>();

    get reconnectsAt(): number {
        return this._reconnectsAt;
    }

    private _setReconnectsAt(value: number): void {
        if (this._reconnectsAt === value) return;
        this._reconnectsAt = value;
        this.reconnectsAtChanged.trigger();
    }

    /** The promise returned by the reconnect loop. `undefined` until
     *  `start()` is invoked (which happens automatically when
     *  `mustStart = true` is passed to the ctor). */
    whenRunning: Promise<void> | undefined;

    /**
     * @param hub RpcHub instance this peer will be tracked by
     * @param url Full WebSocket URL — the wire format is taken from
     *            the `f=` query parameter (e.g. `wss://host/rpc/ws?f=msgpack6`);
     *            falls back to the resolver's default when absent. Use
     *            {@link RpcRefBuilder.forClient} to compose URLs with a format.
     * @param mustStart Kick off the reconnect loop automatically at the end of
     *            construction (default `true`). Pass `false` if you need to
     *            tweak `reconnectDelayer`, `handshakeTimeoutMs`, or similar
     *            options before the loop starts — then call `peer.start()`
     *            manually.
     */
    constructor(hub: RpcHub, url: string, mustStart = true) {
        super(hub, url);
        this.connectTimeoutMs = hub.limits.connectTimeoutMs;
        this.handshakeTimeoutMs = hub.limits.handshakeTimeoutMs;
        this.reconnectCallTimeoutMs = hub.limits.reconnectCallTimeoutMs;
        this.prematureDisconnectTimeoutMs = hub.limits.prematureDisconnectTimeoutMs;
        this.terminalErrorDetector = hub.terminalErrorDetector;
        this.clientId = guidToBase64Url(this.id);
        const resolver = RpcWireFormatResolver.Default;
        this.wireFormat = resolver.get(parseWireFormatKeyFromUrl(url) ?? resolver.defaultFormatKey);
        if (mustStart)
            this.start();
    }

    /** One-shot connection for tests — no reconnection loop, no handshake.
     *  @param conn Rpc connection
     *  @param isPeerChanged Whether to treat this as a peer-identity change
     *  (default `true` — no handshake was exchanged, so compute calls that have
     *  their result are invalidated and remote/shared objects are disposed). Pass `false`
     *  to simulate a same-peer reconnect in tests. */
    connectWith(conn: RpcConnection, isPeerChanged = true): void {
        const reconnectState = this._getReconnectState();
        this.setupConnection(conn);
        // Test-only shortcut through the run loop's sequence: it exchanges a real
        // $sys.Handshake (a server peer on the other end stays in `Handshaking`
        // until one arrives, and everything it sends is gated on `Connected` —
        // see `wireConnection`), but synthesizes this side's `Connected` instead
        // of driving the state machine, because `_setConnectionState(Connected)`
        // would arm the keep-alive watchdog against a mock transport that never
        // answers keep-alives. Calls deferred via `whenConnected` are released by
        // triggering the listener set directly.
        const whenHandshake = isPeerChanged
            ? undefined
            : (this._pendingHandshake = new PromiseSource<RemoteHandshake>());
        // The handshake goes out before `Connected` releases deferred calls —
        // the run loop's order.
        this.hub.systemCallSender.handshake(
            conn, this.wireFormat, this.id, this.hub.hubId,
            this.nextOwnHandshakeIndex());
        this._connectionState = RpcConnectionState.Connected;
        this._isConnected = true;
        this.connectionStateChanged.trigger(RpcConnectionState.Connected);
        // Like the run loop's: a reconcile in flight ends when this connection does
        const closedController = new AbortController();
        conn.closed.add(() => closedController.abort());
        if (whenHandshake === undefined) {
            // Peer change: the resend is blind, so it needs no remote index.
            void this._reconnect(reconnectState, true, closedController.signal);
            return;
        }

        // Same-peer: `_reconcileReconnect` sends `_remoteHandshakeIndex`, which is
        // only known once the remote's handshake lands, so wait for it exactly as
        // the run loop does — racing the reply against the socket closing, no
        // timer. Reconciling synchronously would send a stale index and get
        // TooLateToReconnect, silently downgrading every same-peer test to blind
        // resend.
        const whenClosed = new PromiseSource<void>();
        conn.closed.add(() => whenClosed.resolve());
        void Promise.race([whenHandshake, whenClosed]).then(() => {
            this._pendingHandshake = undefined;
            return this._reconnect(reconnectState, false, closedController.signal);
        });
    }

    /** Kick off the reconnect loop. Idempotent — subsequent calls are
     *  no-ops; await `peer.whenRunning` if you need the loop's completion
     *  promise. Customize `peer.webSocketFactory` first if you need a
     *  non-default WebSocket constructor. */
    start(): void {
        void this.run();
    }

    /** Builds the `c` / `p` connect-URL parameters proving possession of the
     *  server-issued reconnect secret, or `undefined` when there is no secret
     *  yet or WebCrypto is unavailable. Consumes one counter value per proof
     *  produced, so call it exactly once per connect attempt. */
    async computeReconnectProof(): Promise<RpcReconnectProofParameters | undefined> {
        const secret = this._reconnectSecret;
        if (secret === undefined)
            return undefined;

        // Degrading to the legacy no-proof URL keeps a client that can never prove - an insecure
        // context has no crypto.subtle - out of a permanent reconnect failure. It is not a way
        // back for a client that has already proven: the server refuses that downgrade, since it
        // is exactly how an attacker would strip the proof. crypto.subtle availability is a
        // property of the environment, not of the attempt, so a client is on one side or the other
        // for its whole life.
        if (!isReconnectProofSupported()) {
            warnReconnectProofUnavailable(this.ref, 'crypto.subtle is unavailable (insecure context?)');
            return undefined;
        }

        const counter = (this._reconnectCounter + 1).toString();
        try {
            const proof = await computeReconnectProof(secret, this.clientId, counter);
            this._reconnectCounter++; // Only a produced proof consumes counter space
            return { counter, proof };
        } catch (e) {
            // Anomalous: crypto.subtle exists but failed. The connect will be refused once this
            // peer has proven before, and the reconnect loop retries - which recovers if the
            // failure was transient.
            warnReconnectProofUnavailable(this.ref, `HMAC-SHA256 failed: ${String(e)}`);
            return undefined;
        }
    }

    /** The reconnect loop itself. Exposed as `protected` so subclasses (and
     *  `start()`) can drive it; public callers should use {@link start}. */
    protected run(): Promise<void> {
        return this.whenRunning ??= this._runImpl();
    }

    private async _runImpl(): Promise<void> {
        if (this._disposed) return;
        // Mirrors RpcPeer.cs:230 — "Started".
        infoLog?.log(`'${this.ref}': Started (Client)`);
        try {
            // eslint-disable-next-line @typescript-eslint/no-unnecessary-condition -- _disposed can change during await
            while (!this._disposed) {
                // Enter Connecting for this iteration — the reconnect delay
                // below (if any) is part of this state per the contract
                // "connecting when the peer starts to reconnect".
                this._setConnectionState(RpcConnectionState.Connecting);

                // Apply retry delay (no-op on first iteration where tryIndex === 0).
                // The ApiReconnectDelayer may park indefinitely here while
                // `Api.canConnect === false`.
                const retryDelay = this.hub.reconnectDelayer.getDelay(this._tryIndex, this._stopController.signal);
                if (retryDelay.isLimitExceeded) {
                    warnLog?.log(`'${this.ref}': Reconnect limit exceeded - shutting down`);
                    this._disposed = true;
                    break;
                }
                this._setReconnectsAt(retryDelay.endsAt);
                try {
                    await retryDelay.promise;
                } catch {
                    // Stop signal (or an externally cancelled delay) — the
                    // `_disposed` check below exits the loop cleanly.
                } finally {
                    this._setReconnectsAt(0);
                }
                // eslint-disable-next-line @typescript-eslint/no-unnecessary-condition -- _disposed can change during await
                if (this._disposed) break;

                let lastCloseCode = 0;
                let lastCloseReason = '';
                let error: unknown;
                // 0 until this iteration reaches `Connected`; used by the R13
                // premature-disconnect check below.
                let connectedAt = 0;
                try {
                    const connUrl = await this.connectionUrlResolver(this);
                    // Mirrors RpcClientPeer.cs:45 — "Connecting...".
                    infoLog?.log(`'${this.ref}': Connecting to ${sanitizeUrl(connUrl)}`);
                    const ws =
                        this.webSocketFactory?.(connUrl) ??
                        (new WebSocket(connUrl) as unknown as WebSocketLike);
                    const conn = new RpcWebSocketConnection(
                        ws,
                        this.wireFormat.isBinary,
                        this.wireFormat,
                        this.hub.registry
                    );

                    // Eager "connection closed" PromiseSource — captured right
                    // after connection creation so every subsequent await can
                    // race against it without missing an already-fired close.
                    // EventHandlerSet fires synchronously and does not replay
                    // past triggers, so a late `conn.closed.add(...)` would
                    // deadlock if the socket closed just before registration.
                    const whenClosed = new PromiseSource<{ code: number; reason: string }>();
                    const closedController = new AbortController();
                    conn.closed.add(ev => {
                        lastCloseCode = ev.code;
                        lastCloseReason = ev.reason;
                        whenClosed.resolve(ev);
                        closedController.abort();
                    });

                    // Derived rejecting promise — used to unblock awaits that
                    // expect a successful signal (whenConnected, handshake).
                    const closedRejection = whenClosed.then<never>(() => {
                        throw new Error('Connection failed');
                    });
                    closedRejection.catch(() => { /* noop — prevent unhandled rejection when conn closes normally */ });

                    // Create a fresh handshake promise before setupConnection (which registers
                    // the message handler).  The handler can only fire after the WS opens,
                    // and we send our handshake below, so timing is safe.
                    this._pendingHandshake = new PromiseSource<RemoteHandshake>();
                    this.setupConnection(conn);
                    // `_connection` stays set throughout the handshake window so
                    // `close()` can tear down the WS. Outbound calls are gated by
                    // `_isConnected`, which only flips on when we enter `Connected`
                    // below — before that, `call()` defers the send via the
                    // per-call `whenConnected` listener.

                    // Race connection open against close — if WS fails to connect,
                    // whenConnected stays pending forever, so we must also watch for close.
                    // The connect timeout caps how long we wait for the OPEN state: on a
                    // hung connect (mobile after network change, half-open after sleep)
                    // the browser may take ~2 min to emit onerror/onclose, which blocks
                    // the reconnect loop and surfaces as "can't reconnect" to the user.
                    const connectTimeoutMs = this.connectTimeoutMs;
                    try {
                        await withTimeout(
                            Promise.race([conn.whenConnected, closedRejection]),
                            connectTimeoutMs,
                            'Connect timeout');
                    } catch (e) {
                        if (e instanceof TimeoutError) {
                            warnLog?.log(`'${this.ref}': Connect timed out after ${connectTimeoutMs}ms`);
                            // Force-close the WS so the run loop iterates to retry-delay
                            // instead of leaking a half-open socket. The browser onclose
                            // may still take a moment but the loop no longer waits for it.
                            conn.close();
                        }
                        throw e;
                    }

                    // WS open, handshake exchange about to start. Mirrors
                    // .NET's `Handshaking` phase of `RpcPeerConnectionState`.
                    this._setConnectionState(RpcConnectionState.Handshaking);

                    // Send our handshake, then wait for the server's response.
                    try {
                        this.hub.systemCallSender.handshake(
                            conn,
                            this.wireFormat,
                            this.id,
                            this.hub.hubId,
                            this.nextOwnHandshakeIndex()
                        );
                    }
                    catch (e) {
                    // Mirrors RpcPeer.cs:305 — "Failed to send handshake".
                        warnLog?.log(`'${this.ref}': Failed to send handshake`, e);
                        throw e;
                    }

                    // Handshake timeout — mirrors .NET's `Hub.Limits.HandshakeTimeout`.
                    // Without this, an accepted WS that never replies to $sys.Handshake
                    // (half-open TCP, mid-restart server holding the socket briefly)
                    // would block the run loop indefinitely, preventing reconnect.
                    const handshakeTimeoutMs = this.handshakeTimeoutMs;
                    let remoteHandshake: RemoteHandshake;
                    try {
                        remoteHandshake = await withTimeout(
                            Promise.race([this._pendingHandshake, closedRejection]),
                            handshakeTimeoutMs,
                            'Handshake timeout');
                    } catch (e) {
                        if (e instanceof TimeoutError) {
                            warnLog?.log(`'${this.ref}': Handshake timed out after ${handshakeTimeoutMs}ms`);
                            // Force-close the socket so the run loop continues to
                            // the retry-delay branch instead of leaking the WS.
                            conn.close();
                        }
                        throw e;
                    } finally {
                        this._pendingHandshake = undefined;
                    }

                    // Record the server's handshake index for $sys.Reconnect.
                    this._remoteHandshakeIndex = remoteHandshake.Index ?? 0;
                    // Overwrite unconditionally when a secret is present: a client
                    // that missed one self-heals, and a client that reached a
                    // different replica adopts that replica's secret. A legacy
                    // server sends none, which leaves the stored value alone.
                    if (remoteHandshake.Secret)
                        this._reconnectSecret = remoteHandshake.Secret;

                    const reconnectState = this._getReconnectState();

                    // Peer change detection (like .NET's RpcHandshake.GetPeerChangeKind)
                    const peerChangeKind = this._detectPeerChange(remoteHandshake);
                    // Mirrors RpcPeer.cs:316 — "Handshake succeeded".
                    infoLog?.log(
                        `'${this.ref}': Handshake succeeded, peerChangeKind=${peerChangeKindNames[peerChangeKind]}`);

                    // Activate the connection and re-send outbound calls.
                    // All of this happens AFTER the handshake, so the server is ready to process calls.
                    this._setConnectionState(RpcConnectionState.Connected);
                    connectedAt = monotonicClock.nowMs();
                    // No prior connection to reconcile with on the very first
                    // handshake (RpcPeer.cs:421-424).
                    // Pass the close signal so `_reconcileReconnect`'s inner
                    // `$sys.Reconnect` call cancels cleanly if the socket dies
                    // mid-reconcile — otherwise its pending result.promise would
                    // deadlock the outer _reconnect() await.
                    if (peerChangeKind !== RpcPeerChangeKind.ChangedToVeryFirst)
                        await this._reconnect(
                            reconnectState,
                            peerChangeKind === RpcPeerChangeKind.Changed,
                            closedController.signal);

                    // Wait until disconnected — use the eager whenClosed promise
                    // so we don't miss an already-fired close event.
                    await whenClosed;
                } catch (e) {
                // connection failed or handshake failed
                    debugLog?.log(`'${this.ref}': run() iteration failed:`, e);
                    error = e;
                }

                // Normally redundant — the `conn.closed` handler in
                // `setupConnection` already fired `Disconnected`. Kept for
                // paths that throw before setupConnection runs.
                this._setConnectionState(RpcConnectionState.Disconnected);
                // eslint-disable-next-line @typescript-eslint/no-unnecessary-condition -- _disposed can change during await
                if (this._disposed) break;

                if (lastCloseCode === RPC_CLOSE_CODE_UNSUPPORTED_FORMAT) {
                    error = new RpcWireFormatError(lastCloseReason || undefined);
                    warnLog?.log(`'${this.ref}': Unsupported wire format`);
                    this.unsupportedFormat.trigger({ reason: lastCloseReason });
                }
                if (error !== undefined && this._isTerminalError(error)) {
                    warnLog?.log(`'${this.ref}': Can't (re)connect, shutting down:`, error);
                    this._disposed = true;
                    break;
                }

                // R13: reset the reconnect backoff only when the connection
                // lived at least `prematureDisconnectTimeoutMs`. A premature
                // disconnect (e.g. a crash-looping server) leaves `_tryIndex`
                // growing so `RetryDelaySeq` backs off. Mirrors .NET's
                // PrematureDisconnect handling (RpcPeer.cs:402-405).
                if (connectedAt !== 0
                    && monotonicClock.nowMs() - connectedAt >= this.prematureDisconnectTimeoutMs)
                    this._tryIndex = 0;

                this._tryIndex++;
            }
        } finally {
            this._setConnectionState(RpcConnectionState.Disconnected);
        }
    }

    private _isTerminalError(error: unknown): boolean {
        try {
            return this.terminalErrorDetector(this, error);
        } catch (e) {
            // Otherwise the run loop would end with an unhandled rejection
            errorLog?.log(`'${this.ref}': terminalErrorDetector failed, using the default one:`, e);
            return defaultTerminalErrorDetector(this, error);
        }
    }

    /**
     * Must be called before `peerChanged` and `Connected` are triggered: their handlers
     * may make new calls and streams, which belong to the new connection.
     */
    private _getReconnectState(): RpcReconnectState {
        return {
            sentCalls: this.outboundCalls.getSentCalls(),
            remoteObjects: this.remoteObjects.getAll(),
            sharedObjects: this.sharedObjects.getAll(),
        };
    }

    /**
     * Reconcile the calls that were in flight on the connection that just died
     * (`state.sentCalls`), then resend the survivors. Calls still waiting for a
     * connection are deliberately NOT passed in — `AllowReconnect`/`AllowResend`
     * don't apply to them, and entering `Connected` already sends them.
     *
     * On a same-peer reconnect, `$sys.Reconnect` first asks the server which
     * of them it no longer knows; only those are handled below, the rest are
     * left to the server: it resends a missing result, and keeps tracking the
     * invalidation of a compute call the client already has the result for.
     * On a peer change, or when that reconciliation fails, every call is
     * handled as unknown: an in-flight call is resent, and a compute call
     * that has its result is invalidated, since nothing will invalidate it
     * any more. Mirrors .NET `RpcOutboundCallTracker.Reconnect` +
     * `RpcOutboundComputeCall.GetReconnectStage`.
     */
    private async _reconnect(
        state: RpcReconnectState,
        isPeerChanged: boolean,
        closedSignal?: AbortSignal
    ): Promise<void> {
        try {
            await this._reconnectImpl(state, isPeerChanged, closedSignal);
        } finally {
            // The run loop holds `state` while the connection lasts, so it would keep released calls alive
            state.sentCalls.length = 0;
            state.remoteObjects.length = 0;
            state.sharedObjects.length = 0;
        }
    }

    private async _reconnectImpl(
        state: RpcReconnectState,
        isPeerChanged: boolean,
        closedSignal?: AbortSignal
    ): Promise<void> {
        if (this._connection === undefined) return;

        const isClosed = (): boolean => closedSignal?.aborted === true || !this._isConnected;

        // Handle remote and shared objects on reconnect.
        // On peer change, the remote server is gone — both remote objects
        // (proxies registered here for server-owned objects) and shared objects
        // (e.g. RpcStreamSender instances this peer owns and is pushing to the
        // server) must be disposed: the new server has no corresponding entries,
        // so they would hang forever waiting for ACKs that never arrive.
        // Mirrors .NET RpcPeer.Reset (src/ActualLab.Rpc/RpcPeer.cs:430-440).
        if (isPeerChanged) {
            this.remoteObjects.disconnectAll(state.remoteObjects);
            this.sharedObjects.disconnectAll(state.sharedObjects);
        } else {
            this.remoteObjects.reconnectAll(state.remoteObjects);
        }

        // Filter calls by RemoteExecutionMode (same logic as before).
        const eligible: RpcOutboundCall[] = [];
        for (const call of state.sentCalls) {
            const mode = call.remoteExecutionMode;
            if (!(mode & 2)) {
                if (!call.result.isCompleted)
                    call.result.reject(new Error(
                        'Outbound call failed: disconnected and AllowReconnect is not set.'));
                call.onDisconnect();
                this.outboundCalls.remove(call.callId);
                continue;
            }
            if (isPeerChanged && !(mode & 4)) {
                if (!call.result.isCompleted)
                    call.result.reject(new Error(
                        'Outbound call failed: reconnected to a different peer and AllowResend is not set.'));
                call.onDisconnect();
                this.outboundCalls.remove(call.callId);
                continue;
            }
            eligible.push(call);
            // Restart the run-timeout clock — mirrors .NET's StartedAt reset in
            // GetReconnectStage (RpcOutboundCall.cs:343). Without it, a call kept
            // (server still knows it) or resent after a long outage would be
            // timed out from its stale pre-disconnect send time.
            call.sentAt = monotonicClock.nowMs();
        }

        // Reconcile with the server on same-peer reconnects (the wire shape of
        // `$sys.Reconnect` is described in `_reconcileReconnect`). On peer change
        // we skip the round-trip: the new peer knows nothing, so every call is unknown to it.
        // An empty list is reported too: the server drops the unlisted compute calls,
        // which it still has if their $sys.Cancel was lost due to the disconnect.
        let reconciliation: RpcReconciliation | null = null;
        if (!isPeerChanged) {
            reconciliation = await this._reconcileReconnect(eligible, closedSignal);
            // Disconnected meanwhile: the calls wait for the next reconnect, like .NET's
            // Resend, which starts with ThrowIfCancellationRequested on the reader token
            if (isClosed())
                return;
        }

        // Yield-batched resend. Eligible can be hundreds after a long
        // disconnect; chunking prevents a sync spike on the main thread.
        const YIELD_BATCH = 20;
        let resentSinceYield = 0;
        for (const call of eligible) {
            if (reconciliation?.knownIds.has(call.callId) === true) {
                // The server knows the call: it sends the result or the invalidation itself
                continue;
            }
            if (call.completedStage & RpcCallStage.Unregistered) {
                // Completed or invalidated while $sys.Reconnect was in flight
                continue;
            }
            if (!call.removeOnOk && call.result.isCompleted) {
                // A compute call with a result nobody tracks the invalidation of any more
                call.onDisconnect();
                this.outboundCalls.remove(call.callId);
                continue;
            }
            if (!(call.remoteExecutionMode & 4)) {
                // The server doesn't know this call (e.g. it dropped it) or can't tell, and AllowResend isn't set
                if (!call.result.isCompleted)
                    call.result.reject(new Error(
                        'Outbound call failed: the peer does not know the call after reconnect and AllowResend is not set.'));
                if (reconciliation?.isFailed === true)
                    this._sendCancel(call);
                call.onDisconnect();
                this.outboundCalls.remove(call.callId);
                continue;
            }

            call.sentAt = monotonicClock.nowMs();
            this._sendWireData(call.serializedWireData);
            resentSinceYield++;
            if (resentSinceYield >= YIELD_BATCH) {
                resentSinceYield = 0;
                await yieldToEventLoop();
                if (isClosed())
                    return;
            }
        }
    }

    /**
     * Ask the server which call IDs in `eligible` it no longer recognizes
     * via `$sys.Reconnect:3`. Returns the IDs it reported and the server knows
     * (none, if it replied with an error or a malformed result, or didn't reply).
     *
     * Wire format of the `completedStages` argument is chosen per wire format:
     *   - JSON (json5np): plain object `{"<stage>": "<base64-of-bytes>"}` —
     *     matches .NET `System.Text.Json`'s default for `Dictionary<int, byte[]>`.
     *   - MessagePack (msgpack6/msgpack6c): `Map<number, Uint8Array>` —
     *     the patched encoder (see `./msgpack-map-patch.ts`) writes this as a
     *     native msgpack `map<int, bin>`, matching .NET MessagePack-CSharp's
     *     default for `Dictionary<int, byte[]>`.
     */
    private async _reconcileReconnect(
        eligible: RpcOutboundCall[],
        closedSignal?: AbortSignal,
    ): Promise<RpcReconciliation> {
        let reconnectCall: RpcOutboundCall | undefined;
        try {
            // Group by completedStage, sort IDs, compress per-stage.
            const byStage = new Map<number, number[]>();
            for (const call of eligible) {
                const stage = call.getReconnectStage(false);
                if (stage === null) continue;
                let arr = byStage.get(stage);
                if (!arr) { arr = []; byStage.set(stage, arr); }
                arr.push(call.callId);
            }

            const isBinary = this.wireFormat.isBinary;
            const stagesArg: Map<number, Uint8Array> | Record<string, string> = isBinary
                ? new Map<number, Uint8Array>()
                : {};
            for (const [stage, ids] of byStage) {
                ids.sort((a, b) => a - b);
                const bytes = IncreasingSeqCompressor.serialize(ids);
                if (isBinary) {
                    (stagesArg as Map<number, Uint8Array>).set(stage, bytes);
                } else {
                    (stagesArg as Record<string, string>)[String(stage)] = base64Encode(bytes);
                }
            }

            // Send $sys.Reconnect via the regular call path so the server's
            // $sys.Ok reply resolves a PromiseSource we can await. The
            // first arg is the server's OWN handshake index (captured from
            // the remote handshake we just received), not ours — this
            // matches .NET's protocol, where the server validates
            // `ownHandshake.Index == handshakeIndex`.
            reconnectCall = this.call(
                RpcSystemCalls.reconnect,
                [this._remoteHandshakeIndex, stagesArg],
                {
                    remoteExecutionMode: 1, /* AwaitForConnection only; must not itself reconnect */
                    signal: closedSignal,
                },
            );
            const result = await withTimeout(reconnectCall.result.promise, this.reconnectCallTimeoutMs);
            const bytes = _toBytes(result);
            if (bytes === null)
                throw new Error('Malformed $sys.Reconnect reply.');

            const unknownIds = new Set(IncreasingSeqCompressor.deserialize(bytes));
            const knownIds = new Set<number>();
            for (const ids of byStage.values())
                for (const id of ids)
                    if (!unknownIds.has(id))
                        knownIds.add(id);
            return { knownIds, isFailed: false };
        } catch (e) {
            if (closedSignal?.aborted !== true)
                warnLog?.log(`'${this.ref}': Failed to reconcile calls on reconnect:`, e);
            // A late reply must not resolve anything, so the call is dropped. Rejecting it
            // releases its abort listener.
            if (reconnectCall !== undefined) {
                this.outboundCalls.remove(reconnectCall.callId);
                reconnectCall.result.reject(e);
            }
            return { knownIds: new Set(), isFailed: true };
        }
    }

    /** Detects a server-peer identity change by comparing the incoming
     *  handshake's `RemotePeerId` with the last one — C#
     *  `RpcHandshake.GetPeerChangeKind` keys off `RemotePeerId`, not
     *  `RemoteHubId` (an idle server peer can be replaced while keeping the
     *  same hub id). On a change it clears the inbound tracker and fires
     *  `peerChanged`; the very first handshake is `ChangedToVeryFirst`. */
    private _detectPeerChange(handshake: RemoteHandshake): RpcPeerChangeKind {
        const lastHandshake = this._lastHandshake;
        this._lastHandshake = handshake;
        if (lastHandshake === undefined)
            return RpcPeerChangeKind.ChangedToVeryFirst;

        if (handshake.RemotePeerId === lastHandshake.RemotePeerId)
            return RpcPeerChangeKind.Unchanged;

        this.inboundCalls.clear();
        // Mirrors RpcPeer.cs:439 (Peer changed branch).
        infoLog?.log(`'${this.ref}': Peer changed`);
        this.peerChanged.trigger();
        return RpcPeerChangeKind.Changed;
    }

    protected override _onHandshakeReceived(handshake: RemoteHandshake): void {
        // Also recorded here, not just on the run loop's path: `connectWith` has
        // no pending handshake, and leaving this at 0 makes every reconcile it
        // drives fail with TooLateToReconnect against a real remote index.
        this._remoteHandshakeIndex = handshake.Index ?? 0;
        this._isHandshakeReceived = true;
        this._pendingHandshake?.resolve(handshake);
    }

    override close(): void {
        this._disposed = true;
        this._stopController.abort();
        super.close();
    }
}

/** Server-side RPC peer — wraps an accepted connection. ref = "server://{uuid}". */
export class RpcServerPeer extends RpcPeer {
    /** Grace period before an idle (disconnected) server peer is stopped and
     *  removed from `hub.peers`; a re-`accept()` within it cancels removal.
     *  Snapshotted from `hub.limits` at construction (F11). */
    serverPeerCloseTimeoutMs: number;
    private _closeTimer: ReturnType<typeof setTimeout> | undefined;
    private _isClosed = false;

    constructor(hub: RpcHub, ref: string) {
        super(hub, ref);
        this.serverPeerCloseTimeoutMs = hub.limits.serverPeerCloseTimeoutMs;
    }

    /** Accept an incoming connection — sets up message handling and handshake response. */
    accept(conn: RpcConnection): void {
        // A re-accept within the close window keeps this peer (and its trackers)
        // alive for a same-peer reconnect — cancel any pending auto-removal.
        this._clearCloseTimer();
        this._setConnectionState(RpcConnectionState.Connecting);
        this.setupConnection(conn);
        // Server starts in Handshaking immediately on accept — there's no
        // separate "WS open" phase since the WS is already up by the time
        // we accept. Stay in Handshaking until the client's handshake
        // arrives in `_onHandshakeReceived` below.
        this._setConnectionState(RpcConnectionState.Handshaking);
        // When the client connection drops, clean up shared objects (stream senders).
        // Server peers don't reconnect — once the connection is gone, senders must be
        // terminated so their source iterators release resources promptly.
        conn.closed.add(() => {
            // Bail if this conn has already been replaced by a subsequent accept().
            // Without this guard, a late-firing close from the old socket would
            // disconnect shared objects that belong to the live session.
            if (this._connection !== conn && this._connection !== undefined) return;
            this.sharedObjects.disconnectAll();
            this._armCloseTimer();
        });
    }

    override close(): void {
        this._isClosed = true;
        this._clearCloseTimer();
        super.close();
    }

    private _armCloseTimer(): void {
        this._clearCloseTimer();
        // `close()` on a connected peer triggers `conn.closed` (possibly after
        // `close()` returns on async transports), which lands here — never
        // re-arm on a closed peer, or the stale timer's `close()` would later
        // evict a successor peer registered under the same ref from `hub.peers`.
        if (this._isClosed) return;
        const timeout = this.serverPeerCloseTimeoutMs;
        if (!(timeout > 0) || !Number.isFinite(timeout)) return;
        this._closeTimer = setTimeout(() => {
            this._closeTimer = undefined;
            // Not re-accepted within the window — stop and remove from hub.peers.
            if (this._connection === undefined)
                this.close();
        }, timeout);
        (this._closeTimer as { unref?: () => void }).unref?.();
    }

    private _clearCloseTimer(): void {
        if (this._closeTimer !== undefined) {
            clearTimeout(this._closeTimer);
            this._closeTimer = undefined;
        }
    }

    protected override _onHandshakeReceived(_handshake: RemoteHandshake): void {
        // Client sent its handshake → respond with our own and transition to Connected.
        if (this._connection !== undefined) {
            // Bump our own handshake index each generation so a stale
            // $sys.Reconnect referencing an older one is rejected (R16).
            this.hub.systemCallSender.handshake(
                this._connection,
                this.wireFormat,
                this.id,
                this.hub.hubId,
                this.nextOwnHandshakeIndex()
            );
            this._setConnectionState(RpcConnectionState.Connected);
        }
    }
}

/**
 * Convert a UUID string to base64url — matches .NET's Guid.ToBase64Url().
 * .NET Guid stores the first 3 groups in little-endian byte order.
 */
function guidToBase64Url(uuid: string): string {
    const hex = uuid.replace(/-/g, '');
    const bytes = new Uint8Array(16);

    // Group 1 (bytes 0-3): little-endian
    bytes[0] = parseInt(hex.slice(6, 8), 16);
    bytes[1] = parseInt(hex.slice(4, 6), 16);
    bytes[2] = parseInt(hex.slice(2, 4), 16);
    bytes[3] = parseInt(hex.slice(0, 2), 16);
    // Group 2 (bytes 4-5): little-endian
    bytes[4] = parseInt(hex.slice(10, 12), 16);
    bytes[5] = parseInt(hex.slice(8, 10), 16);
    // Group 3 (bytes 6-7): little-endian
    bytes[6] = parseInt(hex.slice(14, 16), 16);
    bytes[7] = parseInt(hex.slice(12, 14), 16);
    // Groups 4-5 (bytes 8-15): big-endian
    for (let i = 8; i < 16; i++)
        bytes[i] = parseInt(hex.slice(i * 2, i * 2 + 2), 16);

    return base64UrlEncode(bytes);
}

// Warned at most once per process: the condition is a property of the host, so
// it would otherwise repeat on every connect attempt, forever.
let isReconnectProofUnavailableWarned = false;

function warnReconnectProofUnavailable(ref: string, reason: string): void {
    if (isReconnectProofUnavailableWarned)
        return;

    isReconnectProofUnavailableWarned = true;
    warnLog?.log(
        `'${ref}': ${reason} - connecting without a reconnect proof. `
        + 'This fails if the server requires one (RequireReconnectProof).');
}

/** Coerce a `$sys.Ok` result carrying a byte[] into a Uint8Array. */
function _toBytes(value: unknown): Uint8Array | null {
    if (value instanceof Uint8Array) return value;
    if (typeof value === 'string') {
        try { return base64Decode(value); } catch { return null; }
    }
    return null;
}
