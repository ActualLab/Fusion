import Denque from 'denque';
import { PromiseSource } from '@actuallab/core';
import { getLogs } from './logging.js';
import type { RpcObjectId, IRpcObject } from './rpc-object.js';
import { RpcObjectKind } from './rpc-object.js';
import { DEFAULT_BATCH_SIZE, MAX_BATCH_SIZE, clampBatchSize, isValidAckSetting } from './rpc-limits.js';
import type { RpcPeer } from './rpc-peer.js';
import { RpcStreamSender } from './rpc-stream-sender.js';

const { warnLog } = getLogs('RpcStream');

/** Default ack period (matches .NET RpcStream defaults). */
const DEFAULT_ACK_PERIOD = 30;
/** Default ack advance window (matches .NET RpcStream defaults). */
const DEFAULT_ACK_ADVANCE = 61;

/** Parsed stream reference from the server's result payload. */
export interface RpcStreamRef {
    readonly hostId: string;
    readonly localId: number;
    readonly ackPeriod: number;
    readonly ackAdvance: number;
    readonly allowReconnect: boolean;
    readonly isRealTime: boolean;
}

/**
 * A stream source is either a plain async iterable or a factory function
 * that receives an AbortSignal and returns an async iterable.
 * The AbortSignal is aborted when the sender is disconnected, allowing
 * the source to release resources (e.g., camera, microphone) promptly.
 */
export type RpcStreamSource<T> = AsyncIterable<T> | ((abortSignal: AbortSignal) => AsyncIterable<T>);

/** Configuration options for creating a local (origin-side) RpcStream. */
export interface RpcStreamOptions<T> {
    ackPeriod?: number;
    /**
     * Wire-level flow-control window: the maximum index the sender may advance
     * past the last acknowledged index. Mirrors .NET `RpcStream.AckAdvance`.
     */
    ackAdvance?: number;
    /**
     * Local-only sender ring buffer capacity. When undefined (or smaller than
     * `ackAdvance`), `ackAdvance` is used as the buffer size.
     * Set this larger than `ackAdvance` to let the sender pre-buffer items
     * beyond the in-flight window. Not transmitted on the wire.
     */
    bufferSize?: number;
    /**
     * How many ready items the stream may send in one message: 1 to 1024, 64 by default.
     * The sender never waits for more items to fill a batch. Use a smaller value for large items.
     * Not transmitted on the wire. Mirrors .NET `RpcStream.BatchSize`.
     */
    batchSize?: number;
    allowReconnect?: boolean;
    isRealTime?: boolean;
    canSkipTo?: (item: T) => boolean;
}

/**
 * Parses a stream reference string of the form "{hostId},{localId},{ackPeriod},{ackAdvance}".
 * Returns null if the value is not a valid stream reference.
 */
export function parseStreamRef(value: unknown): RpcStreamRef | null {
    // Text format: "hostId,localId,ackPeriod,ackAdvance[,allowReconnect[,isRealTime]]"
    if (typeof value === 'string') {
        const parts = value.split(',');
        if (parts.length < 4 || parts.length > 6) return null;
        const hostId = parts[0];
        const localId = parseInt(parts[1], 10);
        const ackPeriod = parseInt(parts[2], 10);
        const ackAdvance = parseInt(parts[3], 10);
        if (isNaN(localId) || isNaN(ackPeriod) || isNaN(ackAdvance))
            return null;
        const allowReconnect = parts.length < 5 || parts[4] !== '0';
        const isRealTime = parts.length >= 6 && parts[5] === '1';
        return { hostId, localId, ackPeriod, ackAdvance, allowReconnect, isRealTime };
    }
    // Binary (MessagePack) format: { SerializedId: [hostId, localId], AckPeriod, AckAdvance, AllowReconnect }
    if (typeof value === 'object' && value !== null) {
        const obj = value as Record<string, unknown>;
        const serializedId = obj.SerializedId as unknown[];
        if (!Array.isArray(serializedId) || serializedId.length < 2)
            return null;
        const rawHostId = serializedId[0];
        const hostId = String(rawHostId);
        const localId = Number(serializedId[1]);
        const ackPeriod = Number(obj.AckPeriod ?? DEFAULT_ACK_PERIOD);
        const ackAdvance = Number(obj.AckAdvance ?? DEFAULT_ACK_ADVANCE);
        const allowReconnect = obj.AllowReconnect !== false;
        const isRealTime = obj.IsRealTime === true;
        return { hostId, localId, ackPeriod, ackAdvance, allowReconnect, isRealTime };
    }
    return null;
}

/**
 * Dual-mode RPC stream — works as both local (origin-side) and remote (target-side).
 *
 * **Local mode**: wraps an AsyncIterable and carries streaming configuration
 * (IsRealTime, CanSkipTo, etc.). Created by service methods and sent to the
 * remote peer via RpcStreamSender.
 *
 * **Remote mode**: consumes items sent by the server via system calls
 * ($sys.I, $sys.B, $sys.End) and implements AsyncIterable for for-await-of consumption.
 *
 * This mirrors the .NET RpcStream<T> design where the same type serves both roles.
 */
export class RpcStream<T> implements AsyncIterable<T>, IRpcObject {
    /**
     * Grace period (ms) given to a factory-form local source to honor its
     * AbortSignal and exit naturally before the sender force-closes the
     * iterator via `iterator.return()`.
     *
     * Only applies to sources provided as `(abortSignal) => AsyncIterable<T>`.
     * Plain `AsyncIterable<T>` sources are force-closed immediately on disconnect.
     */
    public static disconnectGracePeriodMs = 100;

    readonly id: RpcObjectId;
    readonly kind: RpcObjectKind;
    readonly allowReconnect: boolean;
    readonly isRealTime: boolean;
    readonly canSkipTo: (item: T) => boolean;
    readonly ackPeriod: number;
    readonly ackAdvance: number;
    /**
     * Local-only ring buffer capacity hint for the sender. Undefined means
     * "use ackAdvance as the buffer size". Not part of the wire ref.
     */
    readonly bufferSize?: number;
    /** Local-only, used by the sender. Not part of the wire ref. */
    readonly batchSize: number;

    // Local (origin) mode
    readonly localSource?: RpcStreamSource<T>;

    // Remote (target) mode
    readonly peer!: RpcPeer;

    // Local-only state
    private _sender?: RpcStreamSender<T>;
    private _toRefValue?: unknown;
    private _whenSent?: Promise<void>;

    // Remote-only state
    private _buffer: Denque<T> = new Denque<T>();
    private _nextExpectedIndex = 0;
    private _consumerWaiting: PromiseSource<void> | null = null;
    private _completed = false;
    private _completionError: Error | null = null;
    private _disposed = false;
    private _started = false;
    private _iterating = false;
    private _ackSentUpTo = 0;
    // ackPeriod is chosen by the sender, and it's a part of the ack window, so it must be limited too.
    // More frequent acks are always fine, and a sender can't go past ackAdvance items without one.
    private readonly _effectiveAckPeriod: number = 0;
    private _isResetPending = false;
    private _nextConsumedIndex = 0;

    /** Create a local (origin-side) stream wrapping an async iterable or source factory with optional configuration. */
    constructor(source: RpcStreamSource<T>, options?: RpcStreamOptions<T>);
    /** Create a remote (target-side) stream from a parsed stream reference and peer. */
    constructor(ref: RpcStreamRef, peer: RpcPeer);
    constructor(
        sourceOrRef: RpcStreamSource<T> | RpcStreamRef,
        optionsOrPeer?: RpcStreamOptions<T> | RpcPeer,
    ) {
        if (_isStreamSource(sourceOrRef)) {
            // Local (origin) mode
            const options = (optionsOrPeer as RpcStreamOptions<T> | undefined) ?? {};
            this.kind = RpcObjectKind.Local;
            this.localSource = sourceOrRef;
            this.id = { hostId: '', localId: 0 };
            this.allowReconnect = options.allowReconnect ?? true;
            this.isRealTime = options.isRealTime ?? false;
            this.canSkipTo = options.canSkipTo ?? (() => true);
            this.ackPeriod = options.ackPeriod ?? DEFAULT_ACK_PERIOD;
            this.ackAdvance = options.ackAdvance ?? DEFAULT_ACK_ADVANCE;
            this.bufferSize = options.bufferSize;
            this.batchSize = clampBatchSize(options.batchSize ?? DEFAULT_BATCH_SIZE);
        } else {
            // Remote (target) mode
            const ref = sourceOrRef;
            const peer = optionsOrPeer as RpcPeer;
            this.kind = RpcObjectKind.Remote;
            this.id = { hostId: ref.hostId, localId: ref.localId };
            this.peer = peer;
            this.allowReconnect = ref.allowReconnect;
            this.isRealTime = ref.isRealTime;
            this.canSkipTo = () => true; // not serialized
            this.ackPeriod = ref.ackPeriod;
            this.ackAdvance = ref.ackAdvance;
            this._effectiveAckPeriod = Math.min(ref.ackPeriod, ref.ackAdvance, peer.hub.limits.maxAckPeriod);
            // bufferSize and batchSize are local-only; not present on the wire ref
            this.batchSize = DEFAULT_BATCH_SIZE;
        }
    }

    /**
     * For local streams: resolves once the consumer acknowledges the end
     * ($sys.AckEnd) or the sender is disconnected — NOT when the source drains,
     * since the sender keeps serving acks after End so a reconnect can replay it.
     * A source error reaches the consumer as $sys.End(error) instead of rejecting
     * this. Throws if `toRef()` hasn't been called yet.
     */
    get whenSent(): Promise<void> {
        if (!this._whenSent)
            throw new Error('toRef() must be called before awaiting whenSent.');
        return this._whenSent;
    }

    /** Local sender backing this stream after `toRef()` has been called.
     *  `undefined` for remote streams or before `toRef()`. */
    get sender(): RpcStreamSender<T> | undefined {
        return this._sender;
    }

    /**
     * For local streams: bind to a peer, create and register an `RpcStreamSender`,
     * start pumping items from the local source in the background, and return the
     * stream reference.
     *
     * For binary peers the ref is a MessagePack-compatible object
     * (`{ SerializedId, AckPeriod, AckAdvance, AllowReconnect, IsRealTime }`);
     * for text peers it is a comma-separated string.
     *
     * Can only be called once per stream.
     */
    toRef(peer: RpcPeer): unknown {
        if (this.kind !== RpcObjectKind.Local)
            throw new Error('toRef() is only valid for local streams.');
        if (this._sender) {
            if (this._sender.peer !== peer)
                throw new Error('toRef() was already called with a different peer.');
            // Same peer — return the cached ref
            return this._toRefValue!;
        }

        const isFactory = typeof this.localSource === 'function';
        const sender = new RpcStreamSender<T>(
            peer, this.ackPeriod, this.ackAdvance,
            this.allowReconnect, this.isRealTime, this.canSkipTo,
            isFactory, this.bufferSize, this.batchSize,
        );
        peer.sharedObjects.register(sender);
        this._sender = sender;

        // Resolve source: if it's a factory, call it with the sender's AbortSignal.
        // Its error must reach the consumer as $sys.End(error), like any other error of the source.
        let source: AsyncIterable<T>;
        try {
            source = isFactory
                ? (this.localSource as (s: AbortSignal) => AsyncIterable<T>)(sender.abortSignal)
                : this.localSource as AsyncIterable<T>;
        } catch (e) {
            source = {
                [Symbol.asyncIterator]: () => {
                    throw e;
                },
            };
        }

        // Start pumping in background (writeFrom awaits the initial Ack)
        this._whenSent = sender.writeFrom(source);

        // Cache and return ref in the format appropriate for the peer's serialization
        this._toRefValue = peer.wireFormat.isBinary
            ? {
                SerializedId: [sender.id.hostId, sender.id.localId],
                AckPeriod: sender.ackPeriod,
                AckAdvance: sender.ackAdvance,
                AllowReconnect: sender.allowReconnect,
                IsRealTime: sender.isRealTime,
            }
            : sender.toRef();
        return this._toRefValue;
    }

    /** Called by system call handler when a single item arrives ($sys.I). */
    onItem(index: number, item: T): void {
        if (this._disposed || this._completed) return;

        if (!_isValidIndex(index)) {
            this._failProtocol(`invalid $sys.I index: ${String(index)}`);
            return;
        }
        if (index > this._nextExpectedIndex) {
            warnLog?.log(`item index gap: localId=${this.id.localId}, expected=${this._nextExpectedIndex}, received=${index}`);
            if (!this.allowReconnect) {
                this._complete(this._gapError(index));
                return;
            }
            this._requestReset();
            return;
        }
        if (index < this._nextExpectedIndex) {
            // Duplicate — ack and ignore
            this._maybeSendAck(Math.min(index + 1, this._nextConsumedIndex));
            return;
        }
        if (this._isBeyondAckWindow(index + 1)) {
            this._failProtocol(this._ackWindowError(index + 1));
            return;
        }

        this._buffer.push(item);
        this._nextExpectedIndex = index + 1;
        this._notifyConsumer();
    }

    /** Called by system call handler when a batch arrives ($sys.B). */
    onBatch(index: number, items: T[]): void {
        if (this._disposed || this._completed) return;

        if (!_isValidIndex(index) || !_isValidIndex(items.length)) {
            this._failProtocol(`invalid $sys.B index/length: ${String(index)}/${String(items.length)}`);
            return;
        }
        if (items.length > MAX_BATCH_SIZE) {
            this._failProtocol(`$sys.B batch is too large: ${items.length} > ${MAX_BATCH_SIZE}`);
            return;
        }
        if (index > this._nextExpectedIndex) {
            warnLog?.log(`batch index gap: localId=${this.id.localId}, expected=${this._nextExpectedIndex}, received=${index}`);
            if (!this.allowReconnect) {
                this._complete(this._gapError(index));
                return;
            }
            this._requestReset();
            return;
        }
        if (index < this._nextExpectedIndex) {
            this._maybeSendAck(Math.min(index + items.length, this._nextConsumedIndex));
            return;
        }
        if (this._isBeyondAckWindow(index + items.length)) {
            this._failProtocol(this._ackWindowError(index + items.length));
            return;
        }

        for (const item of items) this._buffer.push(item);
        this._nextExpectedIndex = index + items.length;
        this._notifyConsumer();
    }

    /** Called by system call handler when the stream ends ($sys.End). */
    onEnd(index: number, error: Error | null): void {
        if (this._disposed || this._completed) return;

        if (!_isValidIndex(index)) {
            this._failProtocol(`invalid $sys.End index: ${String(index)}`);
            return;
        }
        if (index > this._nextExpectedIndex) {
            warnLog?.log(`end index gap: localId=${this.id.localId}, expected=${this._nextExpectedIndex}, received=${index}`);
            if (!this.allowReconnect) {
                this._complete(this._gapError(index));
                return;
            }
            this._requestReset();
            return;
        }
        if (index < this._nextExpectedIndex) {
            // Stale/duplicate End — ack and ignore
            this._maybeSendAck(Math.min(index, this._nextConsumedIndex));
            return;
        }

        this._complete(error);
    }

    // -- IRpcObject --

    reconnect(): void {
        if (this.kind === RpcObjectKind.Local) return; // no-op for local streams
        if (this.allowReconnect) {
            this._requestReset();
        } else {
            this.disconnect();
        }
    }

    disconnect(): void {
        if (this.kind === RpcObjectKind.Local) {
            // Propagate to sender — aborts the AbortSignal and terminates the iterator
            this._sender?.disconnect();
            return;
        }
        if (this._completed) return;
        this._completed = true;
        this._isResetPending = false;
        this._completionError = new Error('Peer disconnected.');
        this._notifyConsumer();
    }

    // -- AsyncIterable --

    [Symbol.asyncIterator](): AsyncIterator<T> {
        // Local mode: delegate to the local source
        if (this.kind === RpcObjectKind.Local) {
            const source = typeof this.localSource === 'function'
                ? this.localSource(new AbortController().signal)
                : this.localSource!;
            return source[Symbol.asyncIterator]();
        }

        // Remote mode: buffer-based consumption
        if (this._iterating)
            throw new Error('RpcStream can only be iterated once.');
        this._iterating = true;

        return {
            next: async (): Promise<IteratorResult<T>> => {
                // Lazy start: register with the peer and send the initial ack on
                // the first next() call — a never-enumerated remote stream must
                // create no lease on either peer (RpcStream.GetAsyncEnumerator parity).
                if (!this._started) {
                    this._started = true;
                    this._start();
                }
                if (this._isResetPending && this._canSendReset())
                    this._sendAck(this._nextExpectedIndex, true);
                else if (!this._completed)
                    this._maybeSendAck(this._nextConsumedIndex);

                // Read from buffer or wait for new data
                for (;;) {
                    if (!this._buffer.isEmpty()) {
                        // shift() is O(1) on Denque and releases the slot so the
                        // ring buffer can be reclaimed as the consumer drains.
                        const value = this._buffer.shift()!;
                        this._nextConsumedIndex++;
                        return { value, done: false };
                    }

                    if (this._completed) {
                        this.dispose();
                        if (this._completionError) throw this._completionError;
                        return { value: undefined as T, done: true };
                    }

                    // Wait for more data
                    this._consumerWaiting = new PromiseSource<void>();
                    await this._consumerWaiting;
                }
            },

            return: (): Promise<IteratorResult<T>> => {
                // Before the lazy start nothing was sent or registered, so
                // disposal must stay a local no-op (C#: CloseFromLock sends
                // nothing when the remote channel was never created).
                if (this._started && !this._completed)
                    this._sendAckEnd();

                this.dispose();
                return Promise.resolve({ value: undefined as T, done: true });
            },
        };
    }

    dispose(): void {
        if (this._disposed) return;
        this._disposed = true;
        this._completed = true;
        this._isResetPending = false;
        if (this.kind === RpcObjectKind.Remote) {
            this.peer.remoteObjects.unregister(this);
        }
        this._notifyConsumer();
    }

    // -- Private --

    private _start(): void {
        if (this._completed)
            return; // Disconnected before the iteration started, so there is nothing to ask the sender for

        const { ackAdvance, ackPeriod } = this;
        const { maxAckAdvance } = this.peer.hub.limits;
        if (!isValidAckSetting(ackAdvance) || !isValidAckSetting(ackPeriod)) {
            this._failProtocol(`invalid ackPeriod/ackAdvance: ${ackPeriod}/${ackAdvance}`);
            return;
        }

        if (ackAdvance > maxAckAdvance) {
            this._failProtocol(
                `Stream's ackAdvance is too large: ${ackAdvance} > ${maxAckAdvance} (RpcLimits.maxAckAdvance)`);
            return;
        }

        this.peer.remoteObjects.register(this);
        this._sendAck(0, true);
    }

    // A reset lets the sender run ackAdvance items past _nextExpectedIndex no matter how many items are still
    // unread. So if there are too many of them, e.g. after a few reconnects in a row, it waits for the consumer.
    private _requestReset(): void {
        if (this._canSendReset())
            this._sendAck(this._nextExpectedIndex, true);
        else
            this._isResetPending = true;
    }

    private _canSendReset(): boolean {
        return this._nextExpectedIndex - this._nextConsumedIndex <= this.ackAdvance;
    }

    // Mirrors .NET RpcStream.CloseFromLock: acknowledge the end to the sender
    // (so its RpcSharedStream is released) and unregister immediately.
    private _complete(error: Error | null): void {
        if (this._completed) return;
        this._completed = true;
        this._isResetPending = false;
        this._completionError = error;
        this._sendAckEnd();
        if (this.kind === RpcObjectKind.Remote)
            this.peer.remoteObjects.unregister(this);
        this._notifyConsumer();
    }

    // Terminates the stream the way the non-reconnectable gap path does: the
    // consumer sees the error and the sender gets $sys.AckEnd, so nothing is
    // left pumping into a stream we no longer read.
    private _failProtocol(message: string): void {
        warnLog?.log(`localId=${this.id.localId}: ${message}`);
        this._complete(new Error(message));
    }

    // The remote advertised `ackAdvance` as the furthest it may run ahead of our
    // last acknowledged index. The sending side is the only place that window
    // was ever enforced, which left a flooding remote free to grow our buffer
    // without bound (I6) — so we enforce our half of the contract here.
    //
    // The window is credited by consumption, never by `_ackSentUpTo`: a reset ack
    // re-bases to what we've *received*, so crediting it would let a peer ratchet
    // its own limit up by alternating "fill the window" with a forced gap.
    // Twice ackAdvance is what a conforming sender can leave buffered (ackAdvance
    // in steady state, plus ackAdvance more after a reset re-bases it), and
    // the ack period covers the lag of acks behind consumption.
    private _isBeyondAckWindow(nextExpectedIndex: number): boolean {
        return nextExpectedIndex > this._nextConsumedIndex + this._ackWindowSize();
    }

    private _ackWindowSize(): number {
        return 2 * this.ackAdvance + this._effectiveAckPeriod;
    }

    private _ackWindowError(nextExpectedIndex: number): string {
        return `Stream ran past its ack window: reached ${nextExpectedIndex}, `
            + `consumed ${this._nextConsumedIndex}, ackAdvance ${this.ackAdvance}`;
    }

    private _gapError(index: number): Error {
        return new Error(
            `Stream gap at index ${index} (expected ${this._nextExpectedIndex}); reconnect not allowed`
        );
    }

    private _notifyConsumer(): void {
        if (this._consumerWaiting !== null) {
            this._consumerWaiting.resolve();
            this._consumerWaiting = null;
        }
    }

    private _maybeSendAck(nextIndex: number): void {
        const threshold = this._ackSentUpTo + this._effectiveAckPeriod;
        if (nextIndex >= threshold) {
            this._sendAck(nextIndex, false);
        }
    }

    private static readonly _emptyGuid = '00000000-0000-0000-0000-000000000000';

    private _sendAck(nextIndex: number, mustReset: boolean): void {
        this._ackSentUpTo = nextIndex;
        if (mustReset)
            this._isResetPending = false;
        // A dropped ack is recovered by the reset ack `reconnect()` sends once
        // connected — see `RpcPeer.wireConnection` for why this is gated.
        const conn = this.peer.wireConnection;
        if (conn) {
            const hostId = mustReset ? this.id.hostId : RpcStream._emptyGuid;
            this.peer.hub.systemCallSender.ack(
                conn,
                this.peer.wireFormat,
                this.id.localId,
                nextIndex,
                hostId
            );
        }
    }

    private _sendAckEnd(): void {
        // A dropped AckEnd just means the sender terminates via
        // disconnect/keep-alive instead.
        const conn = this.peer.wireConnection;
        if (conn) {
            this.peer.hub.systemCallSender.ackEnd(
                conn,
                this.peer.wireFormat,
                this.id.localId,
                this.id.hostId
            );
        }
    }
}

function _isValidIndex(index: number): boolean {
    return Number.isSafeInteger(index) && index >= 0;
}

/** @internal Type guard for RpcStreamSource (AsyncIterable or factory function). */
function _isStreamSource<T>(value: unknown): value is RpcStreamSource<T> {
    if (typeof value === 'function') return true;
    return (
        value !== null &&
        typeof value === 'object' &&
        Symbol.asyncIterator in (value)
    );
}

/**
 * Converts a wire value that *is* a stream reference — the comma-separated
 * string the text formats use, or the object shape the binary ones use — into a
 * live remote {@link RpcStream}. Returns `null` when the value is not a
 * reference.
 *
 * Call results are deliberately **not** scanned for stream references. A
 * TypeScript client has no typed method definitions, so "is this string a
 * stream ref?" can only be a shape heuristic, and ordinary data matches it
 * constantly ("1,2,3,4", a CSV row, a coordinate tuple). Deciding that a value
 * is a stream is therefore the caller's job — it is the only side that knows
 * which positions carry streams.
 */
export function toRpcStream<T>(value: unknown, peer: RpcPeer): RpcStream<T> | null {
    const ref = parseStreamRef(value);
    if (ref === null)
        return null;

    // Registration is deferred to the first iteration (see RpcStream's
    // lazy-start), so a stream that is never enumerated leases nothing on
    // either peer.
    return new RpcStream<T>(ref, peer);
}
