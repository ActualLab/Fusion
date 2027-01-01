// A stream sends its ready items in $sys.B batches, like .NET `RpcSharedStream.Batcher`.
// The wire calls are intercepted, so the tests control the ACKs and the source timing.
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { batch, batchAndFlatten, type BatchOptions, flatten } from '@actuallab/core';
import {
    RpcHub,
    RpcClientPeer,
    RpcStream,
    RpcStreamSender,
    createMessageChannelPair,
} from '../src/index.js';

/** Yields what's written to it, and stays pending otherwise. */
class GatedSource implements AsyncIterable<number>, AsyncIterator<number> {
    private readonly _results: IteratorResult<number>[] = [];
    private _waiter: ((r: IteratorResult<number>) => void) | null = null;

    write(...items: number[]): void {
        for (const value of items)
            this._push({ done: false, value });
    }

    end(): void {
        this._push({ done: true, value: undefined });
    }

    [Symbol.asyncIterator](): this {
        return this;
    }

    next(): Promise<IteratorResult<number>> {
        const result = this._results.shift();
        return result
            ? Promise.resolve(result)
            : new Promise(resolve => { this._waiter = resolve; });
    }

    return(): Promise<IteratorResult<number>> {
        this.end();
        return Promise.resolve({ done: true, value: undefined });
    }

    private _push(result: IteratorResult<number>): void {
        const waiter = this._waiter;
        this._waiter = null;
        if (waiter)
            waiter(result);
        else
            this._results.push(result);
    }
}

function range(start: number, count: number): number[] {
    return Array.from({ length: count }, (_, i) => start + i);
}

describe('RpcStreamSender batching', () => {
    let hub: RpcHub;
    let peer: RpcClientPeer;
    /** Each row is `[index, ...items]`; $sys.End has no items. */
    let sent: number[][];
    let endErrors: string[];
    let failBatches: boolean;

    beforeEach(() => {
        vi.useFakeTimers();
        sent = [];
        endErrors = [];
        failBatches = false;
        hub = new RpcHub('client-hub');
        const [cc] = createMessageChannelPair();
        peer = new RpcClientPeer(hub, 'ws://test', false);
        peer.connectWith(cc);
        hub.addPeer(peer);
        const calls = hub.systemCallSender;
        vi.spyOn(calls, 'item').mockImplementation((_c, _f, _id, index, item) => {
            sent.push([index, item as number]);
        });
        vi.spyOn(calls, 'batch').mockImplementation((_c, _f, _id, index, items) => {
            if (failBatches)
                throw new Error('Too big.');

            // A single item must be sent as $sys.I
            sent.push(items.length > 1 ? [index, ...items as number[]] : [index, NaN]);
        });
        vi.spyOn(calls, 'end').mockImplementation((_c, _f, _id, index, error) => {
            sent.push([index]);
            endErrors.push((error as { Message: string }).Message);
        });
        vi.spyOn(calls, 'disconnect').mockImplementation(() => undefined);
    });

    afterEach(() => {
        hub.close();
        vi.useRealTimers();
        vi.restoreAllMocks();
    });

    async function flush(): Promise<void> {
        await vi.advanceTimersByTimeAsync(0);
    }

    interface StartOptions {
        batchSize?: number;
        ackAdvance?: number;
        isRealTime?: boolean;
        canSkipTo?: (item: number) => boolean;
        /** Items the source has before the stream starts. */
        backlog?: number[];
    }

    async function start(options: StartOptions = {}) {
        const { batchSize, ackAdvance = 8, isRealTime = false, canSkipTo = () => true, backlog = [] } = options;
        const sender = new RpcStreamSender<number>(
            peer, 1, ackAdvance, true, isRealTime, canSkipTo, false, undefined, batchSize);
        peer.sharedObjects.register(sender);
        const source = new GatedSource();
        source.write(...backlog);
        const pump = sender.writeFrom(source);
        sender.onAck(0, sender.id.hostId);
        await flush();
        return { sender, source, pump };
    }

    async function stop(sender: RpcStreamSender<number>, pump: Promise<void>): Promise<void> {
        sender.onAckEnd('');
        await pump;
    }

    it('sends a ready backlog as one batch', async () => {
        const { sender, pump } = await start({ backlog: range(10, 5) });
        expect(sent).toEqual([[0, 10, 11, 12, 13, 14]]);
        await stop(sender, pump);
    });

    it('batches the items of an async generator', async () => {
        const { sender, pump } = await start();
        await stop(sender, pump);
        sent = [];

        const generatorSender = new RpcStreamSender<number>(peer, 1, 8);
        peer.sharedObjects.register(generatorSender);
        // eslint-disable-next-line @typescript-eslint/require-await
        const generatorPump = generatorSender.writeFrom((async function* () {
            yield* range(10, 5);
        })());
        generatorSender.onAck(0, generatorSender.id.hostId);
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12, 13, 14], [5]]);
        await stop(generatorSender, generatorPump);
    });

    it.each([1, 2, 3])('batches the items of a source wrapped into %i async generators', async depth => {
        async function* wrap(source: AsyncIterable<number>): AsyncGenerator<number> {
            for await (const x of source)
                yield x;
        }
        let source: AsyncIterable<number> = (async function* () {
            await Promise.resolve();
            yield* range(10, 5);
        })();
        for (let i = 0; i < depth; i++)
            source = wrap(source);

        const sender = new RpcStreamSender<number>(peer, 1, 8);
        peer.sharedObjects.register(sender);
        const pump = sender.writeFrom(source);
        sender.onAck(0, sender.id.hostId);
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12, 13, 14], [5]]);
        await stop(sender, pump);
    });

    it.each([
        ['batchAndFlatten', batchAndFlatten],
        ['flatten(batch())', (x: GatedSource, options: BatchOptions) => flatten(batch(x, options))],
    ])('sends every batch of %s in one message', async (_, toBatched) => {
        const source = new GatedSource();
        const sender = new RpcStreamSender<number>(peer, 1, 8);
        peer.sharedObjects.register(sender);
        const pump = sender.writeFrom(toBatched(source, { maxSize: 3, maxDelayMs: 100 }));
        sender.onAck(0, sender.id.hostId);
        for (let i = 0; i < 5; i++) {
            source.write(10 + i);
            await vi.advanceTimersByTimeAsync(20);
        }
        expect(sent).toEqual([[0, 10, 11, 12]]);
        await vi.advanceTimersByTimeAsync(100);
        expect(sent).toEqual([[0, 10, 11, 12], [3, 13, 14]]);
        await stop(sender, pump);
    });

    it('splits a batch of batchAndFlatten by the ACK window', async () => {
        const source = new GatedSource();
        const sender = new RpcStreamSender<number>(peer, 1, 4);
        peer.sharedObjects.register(sender);
        source.write(...range(10, 6));
        const pump = sender.writeFrom(batchAndFlatten(source, { maxSize: 3, maxDelayMs: 100 }));
        sender.onAck(0, sender.id.hostId);
        await flush();
        expect(sent.flatMap(x => x.slice(1))).toEqual(range(10, 4));

        sender.onAck(4, '');
        await flush();
        expect(sent.flatMap(x => x.slice(1))).toEqual(range(10, 6));
        expect(sent.at(-1)).toEqual([4, 14, 15]);
        await stop(sender, pump);
    });

    it('sends the items of a slow source one by one and without delay', async () => {
        const { sender, source, pump } = await start();
        const timerCount = vi.getTimerCount();
        for (let i = 0; i < 3; i++) {
            source.write(10 + i);
            await flush();
            expect(sent).toHaveLength(i + 1);
        }
        expect(sent).toEqual([[0, 10], [1, 11], [2, 12]]);
        expect(vi.getTimerCount()).toBe(timerCount);
        await stop(sender, pump);
    });

    it('limits a batch to batchSize', async () => {
        const { sender, pump } = await start({ batchSize: 3, backlog: range(10, 7) });
        expect(sent).toEqual([[0, 10, 11, 12], [3, 13, 14, 15], [6, 16]]);
        await stop(sender, pump);
    });

    it('never batches past the ACK window', async () => {
        const { sender, pump } = await start({ ackAdvance: 3, backlog: range(10, 8) });
        expect(sent).toEqual([[0, 10, 11, 12]]);

        sender.onAck(2, '');
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12], [3, 13, 14]]);
        await stop(sender, pump);
    });

    it('replays from a reset ACK inside a batch', async () => {
        const { sender, pump } = await start({ ackAdvance: 3, backlog: range(10, 5) });

        sender.onAck(2, sender.id.hostId);
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12], [2, 12, 13, 14]]);
        expect(sender.nextIndex).toBe(5);
        await stop(sender, pump);
    });

    it('sends the batch before End', async () => {
        const { sender, source, pump } = await start();
        source.write(10, 11, 12);
        source.end();
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12], [3]]);
        expect(endErrors).toEqual(['']);
        await stop(sender, pump);
    });

    it('sends the batch before the error of the source', async () => {
        const sender = new RpcStreamSender<number>(peer, 1, 8);
        peer.sharedObjects.register(sender);
        // eslint-disable-next-line @typescript-eslint/require-await
        const pump = sender.writeFrom((async function* () {
            yield* range(10, 3);
            throw new Error('The source failed.');
        })());
        sender.onAck(0, sender.id.hostId);
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12], [3]]);
        expect(endErrors).toEqual([expect.stringContaining('The source failed.')]);
        await stop(sender, pump);
    });

    it('sends End after the next ACK when the batch fills the window', async () => {
        const { sender, source, pump } = await start({ ackAdvance: 3 });
        source.write(10, 11, 12);
        source.end();
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12]]);

        sender.onAck(1, '');
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12], [3]]);
        await stop(sender, pump);
    });

    it('ends the stream with an error when a batch cannot be sent', async () => {
        failBatches = true;
        const { sender, pump } = await start({ backlog: range(10, 3) });
        expect(sent).toEqual([[0]]);
        expect(endErrors).toEqual([expect.stringContaining('Too big.')]);
        await stop(sender, pump);
    });

    it.each([1, 3])('sends only the error after a failed send, batchSize = %i', async batchSize => {
        const { sender, source, pump } = await start({ batchSize, ackAdvance: 8 });
        source.write(10);
        await flush();
        vi.spyOn(hub.systemCallSender, batchSize === 1 ? 'item' : 'batch').mockImplementation(() => {
            throw new Error('Too big.');
        });
        source.write(...range(11, 6));
        await flush();
        expect(sent).toEqual([[0, 10], [1]]);

        // Neither a regular ACK nor a replay may bring the items back
        sender.onAck(1, '');
        await flush();
        expect(sent).toEqual([[0, 10], [1]]);
        sender.onAck(1, sender.id.hostId);
        await flush();
        expect(sent).toEqual([[0, 10], [1], [1]]);
        expect(endErrors).toEqual(Array(2).fill(expect.stringContaining('Too big.')));
        await stop(sender, pump);
    });

    describe('when the source triggers it in the middle of a batch', () => {
        // Calls `action` when the source is asked for the 4th item of a batch
        async function startWithAction(action: (sender: RpcStreamSender<number>) => void) {
            const sender = new RpcStreamSender<number>(peer, 1, 8);
            peer.sharedObjects.register(sender);
            let pullCount = 0;
            const source = {
                [Symbol.asyncIterator]: () => ({
                    next: (): Promise<IteratorResult<number>> => {
                        // Item 0 is sent alone, so the batch starts from item 1
                        if (pullCount === 4)
                            action(sender);
                        const value = 10 + pullCount++;
                        return value === 11
                            ? new Promise(resolve => setTimeout(() => resolve({ done: false, value }), 10))
                            : Promise.resolve({ done: false, value });
                    },
                }),
            };
            const pump = sender.writeFrom(source);
            sender.onAck(0, sender.id.hostId);
            await flush();
            expect(sent).toEqual([[0, 10]]);
            await vi.advanceTimersByTimeAsync(10);
            return { sender, pump };
        }

        const sentItems = () => sent.slice(1).flatMap(([index, ...items]) => items.map((x, i) => [index + i, x]));

        it('a regular ACK loses and repeats nothing', async () => {
            const { sender, pump } = await startWithAction(x => x.onAck(1, ''));
            expect(sentItems()).toEqual(range(1, 8).map(i => [i, 10 + i]));
            await stop(sender, pump);
        });

        it('a reset ACK replays from its index', async () => {
            const { sender, pump } = await startWithAction(x => x.onAck(0, x.id.hostId));
            expect(sentItems()).toEqual(range(0, 8).map(i => [i, 10 + i]));
            await stop(sender, pump);
        });

        it('a reset ACK followed by a regular one still replays', async () => {
            const { sender, pump } = await startWithAction(x => {
                x.onAck(0, x.id.hostId);
                x.onAck(1, '');
            });
            expect(sentItems()).toEqual(range(1, 8).map(i => [i, 10 + i]));
            await stop(sender, pump);
        });

        it('a disconnect sends nothing more', async () => {
            const { pump } = await startWithAction(x => x.disconnect());
            expect(sentItems()).toEqual([]);
            await pump;
        });
    });

    it('batches the ready items of a real-time stream', async () => {
        const { sender, source, pump } = await start({ isRealTime: true, backlog: range(10, 3) });
        expect(sent).toEqual([[0, 10, 11, 12]]);

        source.write(13);
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12], [3, 13]]);
        await stop(sender, pump);
    });

    it('sends the items of a real-time stream one by one with batchSize = 1', async () => {
        const { sender, pump } = await start({ isRealTime: true, batchSize: 1, backlog: range(10, 3) });
        expect(sent).toEqual([[0, 10], [1, 11], [2, 12]]);
        await stop(sender, pump);
    });

    it('compacts the unsent items of a real-time stream before batching them', async () => {
        const { sender, source, pump } = await start({
            isRealTime: true, ackAdvance: 4, backlog: range(10, 4), canSkipTo: x => x % 10 === 0,
        });
        expect(sent).toEqual([[0, 10, 11, 12, 13]]);

        source.write(18, 19, 20, 21, 22);
        sender.onAck(4, '');
        await flush();
        expect(sent).toEqual([[0, 10, 11, 12, 13], [4, 20, 21, 22]]);
        expect(sender.skipCount).toBe(2);
        await stop(sender, pump);
    });

    it.each([
        [undefined, 64],
        [0, 1],
        [5, 5],
        [5000, 1024],
        [2.5, 2],
        [NaN, 1],
    ])('limits batchSize %s to %s', (batchSize, expected) => {
        const stream = new RpcStream<number>(new GatedSource(), { batchSize });
        expect(stream.batchSize).toBe(expected);

        stream.toRef(peer);
        expect(stream.sender!.batchSize).toBe(expected);
        stream.sender!.disconnect();
    });

    it('reports the highest accepted ACK before the pump processes it', async () => {
        const { sender, pump } = await start({ backlog: range(10, 5) });

        sender.onAck(4, '');
        expect(sender.lastAckIndex).toBe(4);
        sender.onAck(2, '');
        expect(sender.lastAckIndex).toBe(4);
        sender.onAck(2, sender.id.hostId);
        expect(sender.lastAckIndex).toBe(2);
        await stop(sender, pump);
    });

    it('samples RTT on an ACK inside a batch, and once per batch', async () => {
        const { sender, source, pump } = await start();
        source.write(10);
        await flush();
        await vi.advanceTimersByTimeAsync(50);
        sender.onAck(1, '');
        await flush();
        expect(sender.minRttMs).toBe(50);

        source.write(11, 12, 13, 14);
        await flush();
        await vi.advanceTimersByTimeAsync(5);
        // Confirms items 1 and 2 of the batch sent at index 1
        sender.onAck(3, '');
        expect(sender.minRttMs).toBe(5);
        await vi.advanceTimersByTimeAsync(15_000);
        sender.onAck(5, ''); // The same batch, so it isn't measured again
        await vi.advanceTimersByTimeAsync(10_000);
        expect(sender.minRttMs).toBe(-1); // The only sample is out of the 20s window
        await stop(sender, pump);
    });
});
