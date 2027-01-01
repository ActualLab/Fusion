import { startTimer } from './delay.js';
import { monotonicClock } from './monotonic-clock.js';
import { PromiseSource } from './promise-source.js';

const MaxDelayLimitMs = 2 ** 31 - 1; // Same as in .NET

/** Both limits are required; a batch is released when it hits any of them. */
export interface BatchOptions {
    /** How many items a batch may have. */
    maxSize: number;
    /** How long the first item of a batch may be delayed. */
    maxDelayMs: number;
}

/**
 * Groups the items of `source` into batches: a batch is released when it has `maxSize` items, `maxDelayMs`
 * passes after its first item, or `source` ends. An error of `source` follows the items that precede it.
 */
export function batch<T>(source: AsyncIterable<T>, options: BatchOptions): AsyncIterable<T[]> {
    return newBatchIterable<T, T[]>(source, options, (released, items) => {
        released.push(items);
        return [];
    });
}

/**
 * Same as `flatten(batch(...))`, but with fewer allocations. All items of a batch become available at once,
 * so an `RpcStream` sends them together, as far as its `batchSize` and `ackAdvance` allow that.
 */
export function batchAndFlatten<T>(source: AsyncIterable<T>, options: BatchOptions): AsyncIterable<T> {
    return newBatchIterable<T, T>(source, options, (released, items) => {
        for (const item of items)
            released.push(item);
        items.length = 0;
        return items;
    });
}

/** Returns the array to use for the next batch. */
type ReleaseBatch<T, TResult> = (released: TResult[], items: T[]) => T[];

function newBatchIterable<T, TResult>(
    source: AsyncIterable<T>,
    options: BatchOptions,
    releaseBatch: ReleaseBatch<T, TResult>,
): AsyncIterable<TResult> {
    const { maxSize, maxDelayMs } = options;
    if (!Number.isSafeInteger(maxSize) || maxSize <= 0)
        throw new RangeError(`maxSize must be a positive integer, but got ${maxSize}.`);
    if (!(maxDelayMs >= 0 && maxDelayMs <= MaxDelayLimitMs))
        throw new RangeError(`maxDelayMs must be in [0, ${MaxDelayLimitMs}] range, but got ${maxDelayMs}.`);

    return {
        [Symbol.asyncIterator]: () =>
            new BatchIterator(source[Symbol.asyncIterator](), { maxSize, maxDelayMs }, releaseBatch),
    };
}

// It isn't an async generator, because `return()` of a generator waits for its pending `await`,
// so it couldn't stop a source that has no more items yet.
class BatchIterator<T, TResult> implements AsyncIterator<TResult, undefined> {
    private readonly _waiters: PromiseSource<IteratorResult<TResult, undefined>>[] = [];
    private _batch: T[] = [];
    private _released: TResult[] = [];
    private _batchEndsAt = 0;
    private _cancelTimer: (() => void) | null = null;
    private _isPulling = false;
    private _isEnded = false;
    private _error: { value: unknown } | null = null;

    constructor(
        private readonly _source: AsyncIterator<T>,
        private readonly _options: BatchOptions,
        private readonly _releaseBatch: ReleaseBatch<T, TResult>,
    ) { }

    next(): Promise<IteratorResult<TResult, undefined>> {
        const waiter = new PromiseSource<IteratorResult<TResult, undefined>>();
        this._waiters.push(waiter);
        this._serve();
        return waiter;
    }

    async return(): Promise<IteratorResult<TResult, undefined>> {
        const mustStopSource = !this._isEnded;
        this._batch = [];
        this._released = [];
        this._error = null;
        this._end();
        if (mustStopSource)
            await this._source.return?.();
        return { done: true, value: undefined };
    }

    private _serve(): void {
        while (this._waiters.length > 0 && this._released.length > 0)
            this._waiters.shift()!.resolve({ done: false, value: this._released.shift()! });
        if (!this._isEnded) {
            this._pull();
            return;
        }

        for (const waiter of this._waiters.splice(0)) {
            const error = this._error;
            this._error = null;
            if (error !== null)
                waiter.reject(error.value);
            else
                waiter.resolve({ done: true, value: undefined });
        }
    }

    private _pull(): void {
        if (this._isPulling || this._isEnded || this._released.length > 0)
            return;

        this._isPulling = true;
        let next: Promise<IteratorResult<T>>;
        try {
            next = this._source.next();
        } catch (e) {
            this._onError(e);
            return;
        }
        next.then(r => this._onNext(r), (e: unknown) => this._onError(e));
    }

    private _onNext(result: IteratorResult<T>): void {
        this._isPulling = false;
        if (this._isEnded)
            return;

        try {
            if (result.done === true) {
                this._end();
                return;
            }

            this._batch.push(result.value);
        } catch (e) {
            this._onError(e); // A getter of the result failed
            return;
        }

        const now = monotonicClock.nowMs();
        if (this._batch.length === 1)
            this._batchEndsAt = now + this._options.maxDelayMs;
        // The timer can't fire while the source always has its next item, so the time is checked here, too
        if (now >= this._batchEndsAt) {
            this._release();
            return;
        }

        if (this._batch.length >= this._options.maxSize)
            this._release();
        else {
            this._cancelTimer ??= startTimer(() => this._release(), this._batchEndsAt - now);
            this._pull();
        }
    }

    private _onError(error: unknown): void {
        this._isPulling = false;
        if (this._isEnded)
            return;

        this._error = { value: error };
        this._end();
    }

    private _end(): void {
        this._isEnded = true;
        this._release();
    }

    private _release(): void {
        this._cancelTimer?.();
        this._cancelTimer = null;
        if (this._batch.length > 0)
            this._batch = this._releaseBatch(this._released, this._batch);
        this._serve();
    }
}
