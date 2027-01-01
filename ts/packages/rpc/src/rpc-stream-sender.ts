import { PromiseSource, RingBuffer, awakeClock } from '@actuallab/core';
import { getLogs } from './logging.js';
import { DEFAULT_BATCH_SIZE, clampBatchSize, isValidAckSetting } from './rpc-limits.js';
import { toExceptionInfo } from './rpc-error.js';
import type { RpcObjectId, IRpcObject } from './rpc-object.js';
import { RpcObjectKind } from './rpc-object.js';
import type { RpcPeer } from './rpc-peer.js';
import { RpcStream } from './rpc-stream.js';

const { warnLog, errorLog } = getLogs('RpcSharedStream');

/** Default ack period for server-side streams. */
const DEFAULT_ACK_PERIOD = 30;
/** Default ack advance window for server-side streams. */
const DEFAULT_ACK_ADVANCE = 61;
/** Sliding window over which minRttMs is the minimum of ack round-trip samples. */
const RTT_WINDOW_MS = 20_000;
/** Hard cap on unmatched send timestamps. They are normally drained by the next
 *  ACK, but nothing drains them while the peer is disconnected — and RTT
 *  sampling is diagnostics, so dropping the oldest half is free. */
const MAX_PENDING_SEND_TIMES = 4096;
/** An async generator that has its next item needs a few microtasks to deliver it,
 *  and every generator that wraps it adds about 4 more. */
const READY_MOVE_MICROTASKS = 16;
/** How many items the search for a restart point may reject before it lets the event loop
 *  run: acks can't arrive otherwise, if the source always has its next item. */
const SEEK_YIELD_PERIOD = 64;

/**
 * Server-side RPC stream producer — sends items to a remote consumer via
 * $sys.I / $sys.B / $sys.End system calls.
 *
 * Wire protocol (server perspective):
 * - Server returns the stream reference string as $sys.Ok
 * - Client sends Ack(0, hostId) to start the stream
 * - Server sends I (single item) / B (batch) messages
 * - Client acks every ackPeriod items for flow control
 * - Server sends End to signal completion (with optional error)
 * - Client sends AckEnd to acknowledge completion
 *
 * The sender uses a single ACK-driven loop:
 *  - On each ACK, drain the source synchronously into the ring buffer up to
 *    `effectiveBufferSize` (this lets us pre-buffer past `ackAdvance`).
 *  - For real-time, optionally compact the unsent suffix to the latest
 *    buffered `canSkipTo` item.
 *  - Send items up to the `ackAdvance` flow-control window.
 *  - Wait for the next ACK.
 *
 * Setting `bufferSize > ackAdvance` lets the sender pre-buffer items past
 * the in-flight window so a fresh ACK can be served from RAM instead of
 * waiting on the source.
 *
 * Direct port of .NET `RpcSharedStream<T>` at
 * src/ActualLab.Rpc/Infrastructure/RpcSharedStream.cs.
 */
export class RpcStreamSender<T> implements IRpcObject {
    private static readonly _emptyGuid = '00000000-0000-0000-0000-000000000000';

    readonly id: RpcObjectId;
    readonly kind = RpcObjectKind.Local;
    readonly allowReconnect: boolean;
    readonly isRealTime: boolean;
    readonly canSkipTo: (item: T) => boolean;
    readonly peer: RpcPeer;
    readonly ackPeriod: number;
    /**
     * Wire-level flow-control window: the maximum index the sender may
     * advance past the most recently acknowledged index. Mirrors .NET
     * `RpcStream.AckAdvance`.
     */
    readonly ackAdvance: number;
    /**
     * Effective local ring buffer capacity used by the pump. Set larger
     * than `ackAdvance` to pre-buffer items beyond the in-flight window;
     * values below `ackAdvance` are clamped up (with a warning) at
     * construction time. Not transmitted on the wire.
     */
    readonly bufferSize: number;
    /** How many ready items the stream may send in one $sys.B. */
    readonly batchSize: number;
    /**
     * If true, the source was produced by a factory `(abortSignal) => AsyncIterable<T>`
     * and may honor the AbortSignal to exit gracefully. `disconnect()` first aborts
     * the signal and gives the source up to `RpcStream.disconnectGracePeriodMs` ms
     * before force-closing via `iterator.return()`.
     *
     * If false, the source is a plain AsyncIterable that cannot observe the signal,
     * so `disconnect()` force-closes immediately.
     */
    readonly sourceUsesAbortSignal: boolean;

    // -- Pump state --
    /** Next stream index that will be sent (matches .NET's `index`). */
    private _nextIndex = 0;
    /** Torn down — `disconnect()` ran. .NET's counterpart is disposal; note it
     *  does NOT mean "an End was sent", which .NET does not track at all. */
    private _isDisposed = false;
    /** The pump has returned. .NET's `WhenRunning.IsCompleted`. */
    private _isCompleted = false;
    private _started = new PromiseSource<void>();
    private _abortController = new AbortController();
    private _iterator: AsyncIterator<T> | null = null;

    // -- RTT sampling (send → matching ack round trips, windowed minimum) --
    private _pendingSendTimes: { index: number; sentAtMs: number }[] = [];
    private _rttSamples: { atMs: number; rttMs: number }[] = [];

    // -- Recorder-controller metrics (Step 9.1) --
    /** Total items skipped via real-time `canSkipTo` compaction. */
    private _skipCount = 0;
    /** Fires after a $sys.Ack has been processed (post-compaction). The
     *  recorder's quality controller uses this to bump a "last ACK at"
     *  watchdog so it can distinguish "stuck" (no ACK > N s) from
     *  "throttled" (ACKs flowing). */
    onAckProcessed?: () => void;
    /** Fires after each item is pushed onto the local ring buffer. The
     *  argument is the buffer count *after* the push. Together with
     *  `onAckProcessed` (which is the only place items leave the buffer),
     *  this gives controllers a complete picture of buffer utilization.
     *  When `bufferedCount === bufferSize`, the source pull is paused
     *  until the next ACK frees space. Listener errors are swallowed. */
    onBuffered?: (bufferedCount: number) => void;

    get nextIndex(): number {
        return this._nextIndex;
    }
    /** The newest accepted ACK index, including one the pump hasn't processed yet. */
    get lastAckIndex(): number {
        return this._maxAckIndex;
    }
    get skipCount(): number {
        return this._skipCount;
    }
    // Windowed-MIN ack round trip (ms, -1 until sampled): converges on propagation
    // RTT — unlike a mean/EMA it is not inflated by self-induced queuing.
    get minRttMs(): number {
        const cutoffMs = awakeClock.nowMs() - RTT_WINDOW_MS;
        while (this._rttSamples.length > 0 && this._rttSamples[0].atMs < cutoffMs)
            this._rttSamples.shift();
        if (this._rttSamples.length === 0)
            return -1;

        let min = this._rttSamples[0].rttMs;
        for (const s of this._rttSamples) {
            if (s.rttMs < min)
                min = s.rttMs;
        }
        return min;
    }

    // -- Coalesced ACK state (analog of .NET's Channel<(long, bool)>) --
    // The pump reduces any queued ACKs to the newest index plus the OR of
    // `mustReset` anyway, so we accumulate exactly that at receipt: an ACK flood
    // then costs O(1) memory and O(1) work instead of an unbounded array drained
    // with repeated `shift()`.
    /** Newest unprocessed ACK index; -1 means "nothing pending". */
    private _ackIndex = -1;
    private _ackMustReset = false;
    /** Highest ACK index accepted so far — the monotonicity baseline a
     *  non-reset ACK may not regress below. */
    private _maxAckIndex = 0;
    /** Resolved on a new ACK, on `disconnect()`, and when the pending `iterator.next()` settles. */
    private _whenSignaled: PromiseSource<void> | null = null;

    constructor(
        peer: RpcPeer,
        ackPeriod = DEFAULT_ACK_PERIOD,
        ackAdvance = DEFAULT_ACK_ADVANCE,
        allowReconnect = true,
        isRealTime = false,
        canSkipTo: (item: T) => boolean = () => true,
        sourceUsesAbortSignal = false,
        bufferSize?: number,
        batchSize = DEFAULT_BATCH_SIZE,
    ) {
        const { maxAckAdvance, maxAckPeriod } = peer.hub.limits;
        if (!isValidAckSetting(ackAdvance) || !isValidAckSetting(ackPeriod))
            throw new Error(
                `Stream's ackPeriod and ackAdvance must be positive integers, but got ${ackPeriod} and ${ackAdvance}.`);
        if (ackAdvance > maxAckAdvance)
            throw new Error(
                `Stream's ackAdvance is too large: ${ackAdvance} > ${maxAckAdvance} (RpcLimits.maxAckAdvance).`);
        if (ackPeriod > maxAckPeriod)
            throw new Error(
                `Stream's ackPeriod is too large: ${ackPeriod} > ${maxAckPeriod} (RpcLimits.maxAckPeriod).`);
        if (ackPeriod > ackAdvance)
            throw new Error(`Stream's ackPeriod must not exceed ackAdvance, but ${ackPeriod} > ${ackAdvance}.`);

        const localId = peer.sharedObjects.nextId();
        // It must be the id our handshake sends as RemotePeerId: a .NET peer that reconnects
        // drops the streams with any other one (RpcRemoteObjectTracker.Maintain)
        this.id = { hostId: peer.id, localId };
        this.allowReconnect = allowReconnect;
        this.isRealTime = isRealTime;
        this.canSkipTo = canSkipTo;
        this.peer = peer;
        this.ackPeriod = ackPeriod;
        this.ackAdvance = ackAdvance;
        this.sourceUsesAbortSignal = sourceUsesAbortSignal;
        this.batchSize = clampBatchSize(batchSize);

        if (bufferSize !== undefined && bufferSize !== 0 && bufferSize < ackAdvance)
            warnLog?.log(
                `RpcStream bufferSize (${bufferSize}) is below ackAdvance (${ackAdvance}); using ackAdvance as buffer size.`,
            );
        this.bufferSize = bufferSize !== undefined && bufferSize >= ackAdvance ? bufferSize : ackAdvance;
    }

    /** AbortSignal that is aborted when the sender is disconnected. */
    get abortSignal(): AbortSignal {
        return this._abortController.signal;
    }

    /** Returns the stream reference string for the $sys.Ok response. */
    toRef(): string {
        return `${this.id.hostId},${this.id.localId},${this.ackPeriod},${this.ackAdvance},${this.allowReconnect ? '1' : '0'},${this.isRealTime ? '1' : '0'}`;
    }

    /**
     * Called by system call handler when $sys.Ack is received from the client.
     *
     * Mirrors .NET `RpcSharedStream<T>.OnAck` at
     * src/ActualLab.Rpc/Infrastructure/RpcSharedStream.cs:68-101.
     */
    onAck(nextIndex: number, hostId: string): void {
        const mustReset = hostId !== '' && hostId !== RpcStreamSender._emptyGuid;

        // Host mismatch — the consumer reconnected to a different server
        // instance, so our stream can never satisfy its acks (RpcSharedStream.cs:82-86).
        if (mustReset && hostId !== this.id.hostId) {
            this._sendDisconnect();
            return;
        }

        // A consumer can only acknowledge indexes we actually sent. A NaN,
        // fractional, negative or run-ahead index is a protocol violation, and
        // accepting one would push `_nextIndex` past the replay buffer — after
        // which the pump drains the source without ever sending again.
        if (!Number.isSafeInteger(nextIndex) || nextIndex < 0 || nextIndex > this._nextIndex) {
            this._sendDisconnect();
            return;
        }

        if (!this._started.isCompleted) {
            // A not-yet-started stream only accepts the initial connect ack.
            if (mustReset && nextIndex === 0)
                this._started.resolve();
            else {
                this._sendDisconnect();
                return;
            }
        } else if (this._isCompleted) {
            // The pump has returned — nothing left to serve. An End that was
            // merely *sent* is not terminal: the End sits in the replay buffer
            // and a reset ack re-sends it, exactly like any other item.
            this._sendDisconnect();
            return;
        } else if (mustReset && !this.allowReconnect) {
            // Reset (reconnect) ack on a non-reconnectable stream — reject.
            this._sendDisconnect();
            return;
        }

        // Only a reset may move the acknowledged position backwards; a plain
        // regression carries no window information the pump doesn't already have.
        if (!mustReset && nextIndex < this._maxAckIndex)
            return;

        this._maxAckIndex = nextIndex;
        this._sampleRtt(nextIndex, mustReset);
        this._ackIndex = nextIndex;
        this._ackMustReset ||= mustReset;
        this._signal();
    }

    // Tells the consumer this shared stream is gone, then disposes it —
    // mirrors RpcSharedStream.SendDisconnect (RpcSharedStream.cs:284-289).
    private _sendDisconnect(): void {
        const conn = this.peer.wireConnection;
        if (conn)
            this.peer.hub.systemCallSender.disconnect(conn, this.peer.wireFormat, [this.id.localId]);

        this.disconnect();
    }

    /** Called by system call handler when $sys.AckEnd is received from the client. */
    onAckEnd(_hostId: string): void {
        this.disconnect();
    }

    /**
     * Send a single item to the client at the current `_nextIndex`.
     *
     * Advances `_nextIndex` unconditionally — even if the peer is disconnected
     * the item is considered "sent" from the pump's perspective so the replay
     * buffer indexing stays consistent. If the peer isn't connected, the wire
     * message is dropped; the item will be resent from the replay buffer
     * after a reconnect (client sends `Ack(N, mustReset=true)`).
     */
    sendItem(item: T): void {
        if (this._isDisposed) return;
        const conn = this.peer.wireConnection;
        if (conn) {
            this.peer.hub.systemCallSender.item(
                conn, this.peer.wireFormat, this.id.localId, this._nextIndex, item,
            );
            this._recordSend(this._nextIndex);
        }
        this._nextIndex++;
    }

    /** Send a batch of items to the client. See {@link sendItem} for disconnect semantics. */
    sendBatch(items: T[]): void {
        if (this._isDisposed || items.length === 0) return;
        const conn = this.peer.wireConnection;
        if (conn) {
            this.peer.hub.systemCallSender.batch(
                conn, this.peer.wireFormat, this.id.localId, this._nextIndex, items,
            );
            this._recordSend(this._nextIndex);
        }
        this._nextIndex += items.length;
    }

    /** Signal stream completion to the client. Re-sendable on purpose: if the
     *  peer was not connected the frame is dropped, and the End stays in the
     *  replay buffer for the next reset ack — .NET has no "already ended" latch
     *  (the End is an ordinary buffer entry, RpcSharedStream.cs:185/239). */
    sendEnd(error?: Error | null): void {
        if (this._isDisposed) return;
        // The End occupies an index, like any item, and advances `_nextIndex`
        // whether or not the frame went out (.NET: `_batcher.Add(index++, item)`,
        // RpcSharedStream.cs:258). Leaving it un-advanced would re-send the End
        // on a plain ack at the End's own index, and would make `onAck` reject
        // an End+1 reset ack that .NET accepts.
        const index = this._nextIndex++;
        const conn = this.peer.wireConnection;
        if (!conn) return;
        // .NET ExceptionInfo is a non-nullable value type, so we must always
        // emit a valid map shape (empty TypeRef+Message for the "no error" case).
        const errorInfo = error
            ? toExceptionInfo(error)
            : { TypeRef: '', Message: '' };
        this.peer.hub.systemCallSender.end(
            conn, this.peer.wireFormat, this.id.localId, index, errorInfo,
        );
    }

    /**
     * Consume an AsyncIterable and send all items to the client.
     *
     * Matches .NET `RpcSharedStream<T>.OnRun` at
     * src/ActualLab.Rpc/Infrastructure/RpcSharedStream.cs.
     */
    async writeFrom(source: AsyncIterable<T>): Promise<void> {
        await this._started;
        if (this._isDisposed) return;

        try {
            let iterator: AsyncIterator<T> | null = null;
            let error: unknown;
            try {
                iterator = source[Symbol.asyncIterator]();
            } catch (e) {
                error = e;
            }
            this._iterator = iterator;
            await this._run(iterator, error);
        } finally {
            this._isCompleted = true;
        }
    }

    /**
     * ACK-driven pump. Non-real-time streams apply normal backpressure at
     * `ackAdvance`; real-time streams may compact the already-buffered unsent
     * suffix to the latest buffered `canSkipTo` item after the consumer ACKs.
     * With `bufferSize > ackAdvance` the local ring buffer holds more than the
     * in-flight window — real-time mode uses the extra space to pre-buffer.
     *
     * `iterator` is null when the source failed to create it, `iteratorError` is its error then.
     */
    /* eslint-disable @typescript-eslint/no-unnecessary-condition -- _isDisposed changes across awaits */
    private async _run(iterator: AsyncIterator<T> | null, iteratorError: unknown): Promise<void> {
        const buffer = new RingBuffer<_StreamItem<T>>(this.bufferSize + 1);
        const isRealTime = this.isRealTime;
        let bufferStart = 0;
        let isFullyBuffered = false;
        let isSeeking = false;
        // There is at most one pending `iterator.next()`, and only `bufferMove` / the search below take
        // its item. So an ACK that interrupts the wait for it can neither lose nor duplicate the item.
        let move: _Move<T> | null = null;

        // Returns false if there is an ACK to process or the sender is disconnected
        const waitMove = async (): Promise<boolean> => {
            move ??= this._startMove(iterator!);
            while (!this._hasPendingAck && !this._isDisposed) {
                if (move.item !== null)
                    return true;

                await this._waitSignal();
            }
            return false;
        };

        const isMoveReady = async (): Promise<boolean> => {
            move ??= this._startMove(iterator!);
            for (let i = 0; i < READY_MOVE_MICROTASKS && move.item === null; i++)
                await Promise.resolve();
            return move.item !== null && !this._hasPendingAck && !this._isDisposed;
        };

        const bufferMove = (): void => {
            const item = move!.item!;
            move = null;
            bufferItem(item);
        };

        const bufferItem = (item: _StreamItem<T>): void => {
            buffer.pushTail(item);
            if (item.kind !== 'value')
                isFullyBuffered = true;
            else if (isRealTime)
                move ??= this._startMove(iterator!); // Prefetch
            try {
                this.onBuffered?.(buffer.count);
            } catch { /* listener errors don't break the pump */ }
        };

        // Replaces every unsent item with the error. The sent ones must stay available for resending.
        const bufferError = (error: unknown): void => {
            while (buffer.count > this._nextIndex - bufferStart)
                buffer.pullTail();
            bufferItem(_errorItem(error));
        };

        // Appends the ready values following `batch[0]`, which is at `start` in the buffer.
        // It never waits for a pending source item, which stays in `move`. Real-time streams batch only
        // what's buffered already: an item pulled here would bypass the compaction.
        const fillBatch = async (batch: T[], start: number, size: number): Promise<void> => {
            while (batch.length < size) {
                const index = start + batch.length;
                if (index === buffer.count) {
                    if (isRealTime || isFullyBuffered || !buffer.hasRemainingCapacity || !await isMoveReady())
                        break;

                    bufferMove();
                }

                const item = buffer.get(index);
                if (item.kind !== 'value')
                    break;

                batch.push(item.value);
            }
        };

        if (iterator === null) {
            buffer.pushTail(_errorItem(iteratorError));
            isFullyBuffered = true;
        }

        nextAck:
        while (true) {
            // 1. Await for an acknowledgement & process accumulated ACKs.
            while (!this._hasPendingAck && !this._isDisposed)
                await this._waitSignal();
            if (this._isDisposed)
                return;

            const ack = this._processAcks();

            // 1.1. Reconnect: real-time streams can clear stale buffered data
            // and restart from the next source item accepted by canSkipTo.
            // An ACK may interrupt this search, but it has to go on after that.
            isSeeking ||= isRealTime && ack.mustReset;
            if (isSeeking && !isFullyBuffered) {
                buffer.clear();
                bufferStart = this._nextIndex;
                for (let rejectedCount = 0; ; ) {
                    if (!await waitMove()) {
                        if (this._isDisposed)
                            return;

                        continue nextAck;
                    }

                    let item = move!.item!;
                    move = null;
                    if (item.kind === 'value') {
                        try {
                            if (!this.canSkipTo(item.value)) {
                                if (++rejectedCount % SEEK_YIELD_PERIOD === 0)
                                    await new Promise<void>(resolve => setTimeout(resolve, 0));
                                continue;
                            }
                        } catch (e) {
                            item = _errorItem(e);
                        }
                    }
                    bufferItem(item);
                    break;
                }
            }
            isSeeking = false;

            // 2. Remove what's useless from the buffer.
            const shift = _clamp(ack.nextIndex - bufferStart, 0, buffer.count);
            if (shift > 0) {
                buffer.moveHead(shift);
                bufferStart += shift;
            }

            // 3. Recalculate the next range to send.
            if (this._nextIndex < bufferStart) {
                this.sendEnd(new Error('Stream position unavailable.'));
                return;
            }
            let bufferIndex = this._nextIndex - bufferStart;

            // 3. Send as much as the current ACK window allows.
            const maxIndex = ack.nextIndex + this.ackAdvance;
            while (this._nextIndex < maxIndex) {
                if (isRealTime) {
                    // Real-time: pre-buffer aggressively up to the ring's
                    // capacity (which may exceed ackAdvance when bufferSize
                    // is set), so a freshly arrived ACK is served from RAM.
                    while (buffer.hasRemainingCapacity && !isFullyBuffered && await isMoveReady())
                        bufferMove();
                    if (bufferIndex >= buffer.count
                        && !isFullyBuffered
                        && buffer.hasRemainingCapacity
                        && await waitMove())
                        bufferMove();
                    if (this._isDisposed)
                        return;

                    if (ack.nextIndex > 0) {
                        try {
                            const result = _compactBufferedUnsentSuffix(
                                buffer, bufferIndex, this.canSkipTo);
                            bufferIndex = result.newIndex;
                            if (result.skipped > 0)
                                this._skipCount += result.skipped;
                        } catch (e) {
                            bufferError(e);
                        }
                    }

                    // Bail out so step 1 can process a mustReset ACK immediately.
                    if (this._hasPendingAck)
                        break;
                }

                // Drain buffered items until the window is full.
                while (this._nextIndex < maxIndex && bufferIndex < buffer.count) {
                    const item = buffer.get(bufferIndex++);
                    if (item.kind === 'value') {
                        const batch = [item.value];
                        const size = Math.min(this.batchSize, maxIndex - this._nextIndex);
                        await fillBatch(batch, bufferIndex - 1, size);
                        if (this._isDisposed)
                            return;
                        // The reset ACK asks for a replay, and the unsent items stay in the buffer
                        if (this._ackMustReset)
                            continue nextAck;

                        bufferIndex += batch.length - 1;
                        try {
                            if (batch.length === 1)
                                this.sendItem(item.value);
                            else
                                this.sendBatch(batch);
                        } catch (e) {
                            // The consumer would ask for the unsent item again and again,
                            // so the stream ends with the error instead (.NET: RpcSendHandlers.EndStream)
                            const error = _toError(e);
                            errorLog?.log(`Failed to send an item of stream #${this.id.localId}:`, error);
                            bufferError(error);
                            bufferIndex = buffer.count - 1;
                        }
                    } else {
                        // End (clean or error). Unlike a `return`, this keeps the
                        // pump serving acks so a reset ack replays the End from
                        // the buffer. The pump exits on AckEnd (-> disconnect) or
                        // teardown. Mirrors RpcSharedStream.OnRun, section 3.2.
                        this.sendEnd(item.kind === 'error' ? item.error : undefined);
                        continue nextAck;
                    }
                }
                if (this._nextIndex >= maxIndex || isFullyBuffered || !buffer.hasRemainingCapacity)
                    break;

                if (!isRealTime) {
                    // An ACK may arrive while the source is pending, and it must be processed right away:
                    // the consumer may need a replay
                    if (!await waitMove())
                        continue nextAck;

                    bufferMove();
                }
            }
        }
    }
    /* eslint-enable @typescript-eslint/no-unnecessary-condition */

    private get _hasPendingAck(): boolean {
        return this._ackIndex >= 0;
    }

    private _startMove(iterator: AsyncIterator<T>): _Move<T> {
        const move: _Move<T> = { item: null };
        const complete = (item: _StreamItem<T>): void => {
            move.item = item;
            // The iterator is completed, so `disconnect()` has nothing to close
            if (item.kind !== 'value' && this._iterator === iterator)
                this._iterator = null;
            this._signal();
        };
        try {
            iterator.next().then(
                r => {
                    let item: _StreamItem<T>;
                    try {
                        item = r.done === true ? _endItem : { kind: 'value', value: r.value };
                    } catch (e) {
                        item = _errorItem(e); // A getter of the result failed
                    }
                    complete(item);
                },
                (e: unknown) => complete(_errorItem(e)));
        } catch (e) {
            complete(_errorItem(e));
        }
        return move;
    }

    /** Consume the coalesced ACK state; there must be a pending ACK.
     *  A reconnect's reset ACK may be coalesced with the regular consumption
     *  ACKs the client sends right after it, so `mustReset` accumulates across
     *  the whole batch — the newest ACK alone can't represent it. */
    private _processAcks(): { nextIndex: number; mustReset: boolean } {
        const nextIndex = this._ackIndex;
        const mustReset = this._ackMustReset;
        this._ackIndex = -1;
        this._ackMustReset = false;
        if (mustReset || this._nextIndex < nextIndex)
            this._nextIndex = nextIndex;

        try {
            this.onAckProcessed?.();
        } catch { /* listener errors don't break the pump */ }
        return { nextIndex, mustReset };
    }

    private _signal(): void {
        this._whenSignaled?.resolve();
        this._whenSignaled = null;
    }

    private async _waitSignal(): Promise<void> {
        await (this._whenSignaled ??= new PromiseSource<void>());
    }

    // `index` is the first one of the sent items: an ACK inside a batch must match the batch too
    private _recordSend(index: number): void {
        this._pendingSendTimes.push({ index, sentAtMs: awakeClock.nowMs() });
        if (this._pendingSendTimes.length > MAX_PENDING_SEND_TIMES)
            this._pendingSendTimes.splice(0, MAX_PENDING_SEND_TIMES >> 1);
    }

    // One RTT sample per ack: time from sending the newest acked item to the
    // ack's arrival (a slight upper bound — includes the server's ack cadence).
    private _sampleRtt(ackNextIndex: number, mustReset: boolean): void {
        if (mustReset) {
            this._pendingSendTimes.length = 0;
            return;
        }

        let sentAtMs = -1;
        while (this._pendingSendTimes.length > 0 && this._pendingSendTimes[0].index < ackNextIndex) {
            sentAtMs = this._pendingSendTimes[0].sentAtMs;
            this._pendingSendTimes.shift();
        }
        if (sentAtMs < 0)
            return;

        const nowMs = awakeClock.nowMs();
        const cutoffMs = nowMs - RTT_WINDOW_MS;
        while (this._rttSamples.length > 0 && this._rttSamples[0].atMs < cutoffMs)
            this._rttSamples.shift();
        this._rttSamples.push({ atMs: nowMs, rttMs: nowMs - sentAtMs });
    }

    // -- IRpcObject --

    reconnect(): void {
        // Server-side streams don't support reconnection — the client
        // creates a new stream on reconnect.
    }

    disconnect(): void {
        if (this._isDisposed) return;
        this._isDisposed = true;
        this._abortController.abort();
        if (!this._started.isCompleted) {
            this._started.resolve();
        }
        this._signal();
        this.peer.sharedObjects.unregister(this);

        // Iterator force-close policy:
        //  - Plain AsyncIterable: abortSignal is unobserved, so force-close now.
        //  - Factory source (abortSignal-aware): give it a grace period to exit
        //    gracefully, then force-close if still pumping.
        const iterator = this._iterator;
        if (!iterator) return;
        if (!this.sourceUsesAbortSignal) {
            this._iterator = null;
            this._forceCloseIterator(iterator);
            return;
        }
        setTimeout(() => {
            if (this._iterator === iterator) {
                this._iterator = null;
                this._forceCloseIterator(iterator);
            }
        }, RpcStream.disconnectGracePeriodMs);
    }

    private _forceCloseIterator(iterator: AsyncIterator<T>): void {
        try {
            const ret = iterator.return?.(undefined);
            if (ret) void ret.catch(() => { /* ignore */ });
        } catch { /* ignore */ }
    }
}

// -- Internal helpers (file-local) --

/** Wrapper matching .NET's `Result<T>` — value, end-of-stream, or error. */
type _StreamItem<T> =
    | { kind: 'value'; value: T }
    | { kind: 'end' }
    | { kind: 'error'; error: Error };

/** Singleton "source exhausted" marker (matches .NET's `NoMoreItemsTag`). */
const _endItem: _StreamItem<never> = { kind: 'end' };

/** An `iterator.next()` call: `item` is null until it settles. */
interface _Move<T> {
    item: _StreamItem<T> | null;
}

function _errorItem(error: unknown): _StreamItem<never> {
    return { kind: 'error', error: _toError(error) };
}

function _toError(error: unknown): Error {
    if (error instanceof Error)
        return error;

    try {
        return new Error(String(error));
    } catch {
        return new Error('Unknown error.'); // E.g. String(Object.create(null)) throws
    }
}

function _clamp(value: number, min: number, max: number): number {
    return value < min ? min : value > max ? max : value;
}

function _compactBufferedUnsentSuffix<T>(
    buffer: RingBuffer<_StreamItem<T>>,
    firstUnsentIndex: number,
    canSkipTo: (item: T) => boolean,
): { newIndex: number; skipped: number } {
    // Keep items that have already been assigned RPC stream indexes, then
    // collapse the unsent suffix to the latest buffered restart point. The
    // surviving suffix is intentionally sent under fresh RPC stream indexes;
    // item-level timestamps/frame indexes are the caller's responsibility.
    let skipToIndex = -1;
    for (let i = firstUnsentIndex; i < buffer.count; i++) {
        const item = buffer.get(i);
        if (item.kind === 'value' && canSkipTo(item.value))
            skipToIndex = i;
    }
    if (skipToIndex <= firstUnsentIndex)
        return { newIndex: firstUnsentIndex, skipped: 0 };

    const cutFrom = firstUnsentIndex;
    const cutTo = skipToIndex;

    const items = buffer.toArray();
    buffer.clear();
    for (let i = 0; i < cutFrom; i++)
        buffer.pushTail(items[i]);
    for (let i = cutTo; i < items.length; i++)
        buffer.pushTail(items[i]);
    return { newIndex: firstUnsentIndex, skipped: skipToIndex - firstUnsentIndex };
}
