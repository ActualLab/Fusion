import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { batch, batchAndFlatten, type BatchOptions, flatten, monotonicClock, PromiseSource } from '../src/index.js';

/** Yields what's written to it, and stays pending otherwise. */
class TestSource implements AsyncIterable<number>, AsyncIterator<number> {
    private readonly _results: (() => Promise<IteratorResult<number>>)[] = [];
    private _waiter: PromiseSource<IteratorResult<number>> | null = null;
    pullCount = 0;
    returnCount = 0;

    write(...items: number[]): void {
        for (const value of items)
            this._push(() => Promise.resolve({ done: false, value }));
    }

    end(): void {
        this._push(() => Promise.resolve({ done: true, value: undefined }));
    }

    fail(message: string): void {
        this._push(() => Promise.reject(new Error(message)));
    }

    [Symbol.asyncIterator](): this {
        return this;
    }

    next(): Promise<IteratorResult<number>> {
        this.pullCount++;
        const result = this._results.shift();
        return result ? result() : (this._waiter = new PromiseSource<IteratorResult<number>>());
    }

    return(): Promise<IteratorResult<number>> {
        this.returnCount++;
        return Promise.resolve({ done: true, value: undefined });
    }

    private _push(result: () => Promise<IteratorResult<number>>): void {
        const waiter = this._waiter;
        this._waiter = null;
        if (waiter)
            result().then(r => waiter.resolve(r), (e: unknown) => waiter.reject(e));
        else
            this._results.push(result);
    }
}

describe('batch, batchAndFlatten, flatten', () => {
    let source: TestSource;
    /** Each row is `[time, ...items]` with the items received at that time. */
    let received: (number | string)[][];
    let startedAt: number;

    beforeEach(() => {
        vi.useFakeTimers();
        source = new TestSource();
        received = [];
        startedAt = Date.now();
    });

    afterEach(() => {
        expect(vi.getTimerCount()).toBe(0);
        vi.useRealTimers();
    });

    function record(item: number | string): void {
        const time = Date.now() - startedAt;
        const last = received.at(-1);
        if (last?.[0] === time)
            last.push(item);
        else
            received.push([time, item]);
    }

    async function consume(options: BatchOptions): Promise<void> {
        try {
            for await (const item of batchAndFlatten(source, options))
                record(item);
            record('end');
        } catch (e) {
            record((e as Error).message);
        }
    }

    const advance = (ms: number) => vi.advanceTimersByTimeAsync(ms);

    it('releases the items of a window at once, maxDelayMs after the first one', async () => {
        const whenDone = consume({ maxSize: 10, maxDelayMs: 100 });
        await advance(30); // The window starts from the first item
        source.write(1);
        await advance(60);
        source.write(2);
        await advance(39);
        source.write(3);
        expect(received).toEqual([]);
        await advance(1);
        expect(received).toEqual([[130, 1, 2, 3]]);

        await advance(70);
        source.write(4);
        await advance(100);
        expect(received).toEqual([[130, 1, 2, 3], [300, 4]]);

        source.end();
        await whenDone;
    });

    it('releases a full batch right away, and the next window starts anew', async () => {
        const whenDone = consume({ maxSize: 3, maxDelayMs: 100 });
        source.write(1);
        await advance(50);
        source.write(2, 3, 4);
        await advance(0);
        expect(received).toEqual([[50, 1, 2, 3]]);
        await advance(99);
        expect(received).toHaveLength(1);
        await advance(1);
        expect(received).toEqual([[50, 1, 2, 3], [150, 4]]);

        source.end();
        await whenDone;
    });

    it('limits the delay when the source never waits', async () => {
        let now = 0;
        const clock = vi.spyOn(monotonicClock, 'nowMs').mockImplementation(() => now);
        // eslint-disable-next-line @typescript-eslint/require-await
        const busySource = (async function* () {
            for (let i = 0; ; i++) {
                now += 50;
                yield i;
            }
        })();
        const iterator = batchAndFlatten(busySource, { maxSize: 100, maxDelayMs: 100 })[Symbol.asyncIterator]();
        expect(await iterator.next()).toEqual({ done: false, value: 0 });
        expect(now).toBe(150); // The first batch has 3 items
        await iterator.return!();
        clock.mockRestore();
    });

    it('releases the items one by one when maxDelayMs is 0', async () => {
        source.write(1, 2, 3);
        source.end();
        const batches: number[][] = [];
        for await (const items of batch(source, { maxSize: 10, maxDelayMs: 0 }))
            batches.push(items);
        expect(batches).toEqual([[1], [2], [3]]);
    });

    it('releases the last items as soon as the source ends', async () => {
        const whenDone = consume({ maxSize: 10, maxDelayMs: 100 });
        source.write(1, 2);
        await advance(20);
        source.end();
        await whenDone;
        expect(received).toEqual([[20, 1, 2, 'end']]);
    });

    it('releases the items that precede an error, and then fails', async () => {
        const whenDone = consume({ maxSize: 10, maxDelayMs: 100 });
        source.write(1, 2);
        await advance(20);
        source.fail('The source failed.');
        await whenDone;
        expect(received).toEqual([[20, 1, 2, 'The source failed.']]);
        expect(source.returnCount).toBe(0);
    });

    it('fails when next() of the source throws', async () => {
        source.next = () => { throw new Error('Sync error.'); };
        await consume({ maxSize: 10, maxDelayMs: 100 });
        expect(received).toEqual([[0, 'Sync error.']]);
    });

    it('fails when a getter of the result throws', async () => {
        source.next = () => Promise.resolve({
            done: false,
            get value(): number { throw new Error('Getter error.'); },
        });
        await consume({ maxSize: 10, maxDelayMs: 100 });
        expect(received).toEqual([[0, 'Getter error.']]);
    }, 1000);

    it('handles an empty source', async () => {
        source.end();
        await consume({ maxSize: 10, maxDelayMs: 100 });
        expect(received).toEqual([[0, 'end']]);
    });

    it('reads ahead by at most one batch and one item', async () => {
        source.write(...Array.from({ length: 100 }, (_, i) => i));
        const iterator = batchAndFlatten(source, { maxSize: 5, maxDelayMs: 100 })[Symbol.asyncIterator]();
        expect(source.pullCount).toBe(0);
        for (let i = 0; i < 20; i++) {
            expect(await iterator.next()).toEqual({ done: false, value: i });
            await advance(1000);
            expect(source.pullCount).toBeLessThanOrEqual(i + 1 + 6);
        }
        await iterator.return!();
    });

    it('serves concurrent next() calls in order', async () => {
        const iterator = batchAndFlatten(source, { maxSize: 2, maxDelayMs: 100 })[Symbol.asyncIterator]();
        const results = Promise.all([1, 2, 3, 4].map(() => iterator.next()));
        source.write(1, 2, 3);
        source.end();
        expect((await results).map(r => r.value as unknown)).toEqual([1, 2, 3, undefined]);
    });

    it('return() stops a pending source, drops the delayed items and completes next()', async () => {
        const iterator = batchAndFlatten(source, { maxSize: 10, maxDelayMs: 100 })[Symbol.asyncIterator]();
        const next = iterator.next();
        source.write(1);
        await advance(10);

        expect(await iterator.return!()).toEqual({ done: true, value: undefined });
        expect(await next).toEqual({ done: true, value: undefined });
        expect(source.returnCount).toBe(1);

        source.write(2); // A late item is ignored
        await advance(200);
        expect(await iterator.next()).toEqual({ done: true, value: undefined });
        await iterator.return!();
        expect(source.returnCount).toBe(1);
    });

    it('stops the source when the consumer breaks', async () => {
        source.write(1, 2, 3);
        for await (const item of batchAndFlatten(source, { maxSize: 2, maxDelayMs: 100 })) {
            expect(item).toBe(1);
            break;
        }
        expect(source.returnCount).toBe(1);
    });

    it.each([
        [0, 100], [-1, 100], [1.5, 100], [NaN, 100], [Infinity, 100],
        [1, -1], [1, NaN], [1, 2 ** 31], [1, Infinity],
    ])('rejects maxSize = %s with maxDelayMs = %s', (maxSize, maxDelayMs) => {
        expect(() => batch(source, { maxSize, maxDelayMs })).toThrow(RangeError);
        expect(() => batchAndFlatten(source, { maxSize, maxDelayMs })).toThrow(RangeError);
    });

    it('uses the limits it has validated', async () => {
        const options = { maxSize: 2, maxDelayMs: 100 };
        const items = batch(source, options);
        options.maxSize = Infinity;
        options.maxDelayMs = Infinity;
        source.write(1, 2, 3);
        source.end();
        const batches: number[][] = [];
        for await (const item of items)
            batches.push(item);
        expect(batches).toEqual([[1, 2], [3]]);
    }, 1000);

    it('return() of batch stops a pending source and drops the delayed items', async () => {
        const iterator = batch(source, { maxSize: 10, maxDelayMs: 2 ** 31 - 1 })[Symbol.asyncIterator]();
        source.write(1);
        const next = iterator.next();
        await advance(10);
        await iterator.return!();
        expect(await next).toEqual({ done: true, value: undefined });
        expect(source.returnCount).toBe(1);
    });

    it('batch returns arrays, and the error follows the last one', async () => {
        const batches: number[][] = [];
        const whenDone = (async () => {
            for await (const items of batch(source, { maxSize: 2, maxDelayMs: 100 }))
                batches.push(items);
        })();
        whenDone.catch(() => undefined);
        source.write(1, 2, 3);
        await advance(99);
        expect(batches).toEqual([[1, 2]]);
        await advance(1);
        expect(batches).toEqual([[1, 2], [3]]);

        source.write(4);
        source.fail('The source failed.');
        await expect(whenDone).rejects.toThrow('The source failed.');
        expect(batches).toEqual([[1, 2], [3], [4]]);
    });

    describe('flatten', () => {
        async function* toAsync<T>(items: Iterable<T>, onStop?: () => void): AsyncGenerator<T> {
            try {
                for (const item of items) {
                    await Promise.resolve();
                    yield item;
                }
            } finally {
                onStop?.();
            }
        }

        async function toArray<T>(items: AsyncIterable<T>): Promise<T[]> {
            const result: T[] = [];
            for await (const item of items)
                result.push(item);
            return result;
        }

        it('concatenates sync and async sequences', async () => {
            const sequences = [[1, 2], [], new Set([3]), toAsync([4, 5])];
            expect(await toArray(flatten(toAsync(sequences)))).toEqual([1, 2, 3, 4, 5]);
        });

        it('does the same as batchAndFlatten together with batch', async () => {
            source.write(1, 2, 3);
            source.end();
            const items = flatten(batch(source, { maxSize: 2, maxDelayMs: 100 }));
            expect(await toArray(items)).toEqual([1, 2, 3]);
        });

        it('stops both sequences when the consumer breaks', async () => {
            const stopped: string[] = [];
            const items = toAsync([1, 2], () => stopped.push('inner'));
            for await (const item of flatten(toAsync([items], () => stopped.push('outer')))) {
                expect(item).toBe(1);
                break;
            }
            expect(stopped).toEqual(['inner', 'outer']);
        });

        it('stops the source and fails when an inner sequence fails', async () => {
            let isStopped = false;
            const inner = new TestSource();
            inner.write(1);
            inner.fail('The inner one failed.');
            const iterator = flatten(toAsync([inner], () => { isStopped = true; }))[Symbol.asyncIterator]();
            expect(await iterator.next()).toEqual({ done: false, value: 1 });
            await expect(iterator.next()).rejects.toThrow('The inner one failed.');
            expect(isStopped).toBe(true);
            expect(inner.returnCount).toBe(0);
            expect(await iterator.next()).toEqual({ done: true, value: undefined });
        });

        it.each(['done', 'value'])('ends when the `%s` getter of an inner sequence throws', async name => {
            let isStopped = false;
            source.write(1);
            source.next = () => Promise.resolve(Object.defineProperty({ done: false, value: 1 }, name, {
                get: () => { throw new Error('Getter error.'); },
            }));
            const outer = toAsync([source, [2]], () => { isStopped = true; });
            const iterator = flatten<number>(outer)[Symbol.asyncIterator]();
            const results = await Promise.allSettled([iterator.next(), iterator.next()]);
            expect(results).toEqual([
                { status: 'rejected', reason: new Error('Getter error.') },
                { status: 'fulfilled', value: { done: true, value: undefined } },
            ]);
            expect(isStopped).toBe(true);
        });

        it.each(['done', 'value'])('ends when the `%s` getter of the source throws', async name => {
            const outer = new TestSource();
            outer.next = () => Promise.resolve(Object.defineProperty({ done: false, value: [1] }, name, {
                get: () => { throw new Error('Getter error.'); },
            }) as unknown as IteratorResult<number>);
            const iterator = flatten(outer as unknown as AsyncIterable<number[]>)[Symbol.asyncIterator]();
            await expect(iterator.next()).rejects.toThrow('Getter error.');
            expect(await iterator.next()).toEqual({ done: true, value: undefined });
        });

        it('keeps the original error when stopping the source fails', async () => {
            source.fail('The inner one failed.');
            const outer = toAsync([source], () => { throw new Error('The stop failed.'); });
            const iterator = flatten(outer)[Symbol.asyncIterator]();
            await expect(iterator.next()).rejects.toThrow('The inner one failed.');
            expect(await iterator.next()).toEqual({ done: true, value: undefined });
        });

        it('flattens strings', async () => {
            expect(await toArray(flatten(toAsync(['ab', '', 'c'])))).toEqual(['a', 'b', 'c']);
        });

        it('stops the source when an inner sequence cannot start', async () => {
            let isStopped = false;
            const broken: Iterable<number> = { [Symbol.iterator]: () => { throw new Error('Cannot start.'); } };
            const iterator = flatten(toAsync([broken, [1]], () => { isStopped = true; }))[Symbol.asyncIterator]();
            await expect(iterator.next()).rejects.toThrow('Cannot start.');
            expect(isStopped).toBe(true);
            expect(await iterator.next()).toEqual({ done: true, value: undefined });
        });

        it('serves concurrent next() calls in order', async () => {
            const iterator = flatten(toAsync([[1, 2], [3]]))[Symbol.asyncIterator]();
            const results = await Promise.all([1, 2, 3, 4, 5].map(() => iterator.next()));
            expect(results.map(r => r.value as unknown)).toEqual([1, 2, 3, undefined, undefined]);
        });

        it('return() completes the pending next() calls even if the inner sequence never does', async () => {
            const iterator = flatten(toAsync([source]))[Symbol.asyncIterator]();
            const results = [iterator.next(), iterator.next()];
            await advance(0);
            expect(source.pullCount).toBe(1);

            await iterator.return!();
            expect((await Promise.all(results)).map(r => r.done)).toEqual([true, true]);
            expect((await iterator.next()).done).toBe(true);
            expect(source.returnCount).toBe(1);
        }, 1000);

        it('return() reaches a pending source', async () => {
            const items = flatten(batch(source, { maxSize: 10, maxDelayMs: 100 }));
            const iterator = items[Symbol.asyncIterator]();
            const next = iterator.next();
            await advance(0);
            await iterator.return!();
            expect(await next).toEqual({ done: true, value: undefined });
            expect(source.returnCount).toBe(1);
        });
    });
});
