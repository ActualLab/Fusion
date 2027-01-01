import { PromiseSource } from './promise-source.js';

/** Turns a sequence of sequences into a single one. */
export function flatten<T>(source: AsyncIterable<Iterable<T> | AsyncIterable<T>>): AsyncIterable<T> {
    return {
        [Symbol.asyncIterator]: () => new FlattenIterator<T>(source[Symbol.asyncIterator]()),
    };
}

// It isn't an async generator for the same reason as BatchIterator: `return()` must reach a source that is pending
class FlattenIterator<T> implements AsyncIterator<T, undefined> {
    private readonly _waiters: PromiseSource<IteratorResult<T, undefined>>[] = [];
    private _items: Iterator<T> | AsyncIterator<T> | null = null;
    private _isServing = false;
    private _isEnded = false;

    constructor(private readonly _source: AsyncIterator<Iterable<T> | AsyncIterable<T>>) { }

    next(): Promise<IteratorResult<T, undefined>> {
        const waiter = new PromiseSource<IteratorResult<T, undefined>>();
        if (this._isEnded)
            waiter.resolve({ done: true, value: undefined });
        else {
            this._waiters.push(waiter);
            if (!this._isServing)
                void this._serve();
        }
        return waiter;
    }

    async return(): Promise<IteratorResult<T, undefined>> {
        const whenStopped = this._stop();
        for (const waiter of this._waiters.splice(0))
            waiter.resolve({ done: true, value: undefined });
        await whenStopped;
        return { done: true, value: undefined };
    }

    private async _serve(): Promise<void> {
        this._isServing = true;
        while (this._waiters.length > 0) {
            // `return()` may complete the waiters while the next item is pending
            try {
                const next = await this._next();
                this._waiters.shift()?.resolve(next);
            } catch (e) {
                this._waiters.shift()?.reject(e);
            }
        }
        this._isServing = false;
    }

    /* eslint-disable @typescript-eslint/no-unnecessary-condition -- _isEnded changes across awaits */
    private async _next(): Promise<IteratorResult<T, undefined>> {
        while (!this._isEnded) {
            if (this._items === null) {
                let items: Iterable<T> | AsyncIterable<T> | null;
                try {
                    const next = await this._source.next();
                    items = next.done === true ? null : next.value;
                } catch (e) {
                    this._isEnded = true;
                    throw e;
                }
                if (this._isEnded)
                    break;

                if (items === null) {
                    this._isEnded = true;
                    break;
                }

                try {
                    this._items = getIterator(items);
                } catch (e) {
                    await this._stop().catch(() => undefined); // The original error matters more
                    throw e;
                }
            }

            let result: IteratorResult<T, undefined>;
            try {
                const item = await this._items.next();
                result = item.done === true
                    ? { done: true, value: undefined }
                    : { done: false, value: item.value };
            } catch (e) {
                this._items = null; // It has failed, so there is nothing to stop
                await this._stop().catch(() => undefined);
                throw e;
            }
            if (this._isEnded)
                break;

            if (result.done !== true)
                return result;

            this._items = null;
        }
        return { done: true, value: undefined };
    }
    /* eslint-enable @typescript-eslint/no-unnecessary-condition */

    private async _stop(): Promise<void> {
        if (this._isEnded)
            return;

        this._isEnded = true;
        try {
            await this._items?.return?.();
        } finally {
            await this._source.return?.();
        }
    }
}

function getIterator<T>(items: Iterable<T> | AsyncIterable<T>): Iterator<T> | AsyncIterator<T> {
    const newAsyncIterator = (items as Partial<AsyncIterable<T>>)[Symbol.asyncIterator];
    return newAsyncIterator !== undefined
        ? newAsyncIterator.call(items)
        : (items as Iterable<T>)[Symbol.iterator]();
}
