// The same scenarios as in .NET RpcStreamSenderTest: source errors, a pending source,
// slow consumers, and validation of ack settings.
import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import {
    RpcHub,
    RpcClientPeer,
    RpcStream,
    RpcStreamSender,
    RpcWebSocketConnection,
    RpcWireFormat,
    parseStreamRef,
} from '../src/index.js';
import type { RpcServerPeer, RpcStreamOptions, RpcStreamSource } from '../src/index.js';
import { createMockWsPair } from './mock-ws.js';
import { delay } from './rpc-test-helpers.js';

const TIMEOUT_MS = 3000;

async function withTimeout<T>(promise: Promise<T>): Promise<T> {
    let timer: ReturnType<typeof setTimeout> | undefined;
    const timeout = new Promise<never>((_, reject) => {
        timer = setTimeout(() => reject(new Error('Timed out.')), TIMEOUT_MS);
    });
    try {
        return await Promise.race([promise, timeout]);
    } finally {
        clearTimeout(timer);
    }
}

async function when(condition: () => boolean): Promise<void> {
    for (let i = 0; i < TIMEOUT_MS / 5 && !condition(); i++)
        await delay(5);
    expect(condition()).toBe(true);
}

async function consume(stream: RpcStream<number>): Promise<{ items: number[]; error?: Error }> {
    const items: number[] = [];
    const run = async (): Promise<void> => {
        for await (const item of stream)
            items.push(item);
    };
    try {
        await withTimeout(run());
        return { items };
    } catch (e) {
        return { items, error: e as Error };
    }
}

function range(count: number): number[] {
    return [...Array(count).keys()];
}

// eslint-disable-next-line @typescript-eslint/require-await
async function* asyncRange(count: number): AsyncGenerator<number> {
    for (let i = 0; i < count; i++)
        yield i;
}

/** Yields what's written to it, and stays pending otherwise. */
class GatedSource implements AsyncIterable<number>, AsyncIterator<number> {
    private readonly _items: number[] = [];
    private readonly _waiters: ((r: IteratorResult<number>) => void)[] = [];
    nextCount = 0;
    pendingCount = 0;
    maxPendingCount = 0;
    returnCount = 0;

    write(...items: number[]): void {
        for (const item of items) {
            const waiter = this._waiters.shift();
            if (waiter)
                waiter({ done: false, value: item });
            else
                this._items.push(item);
        }
    }

    [Symbol.asyncIterator](): this {
        return this;
    }

    async next(): Promise<IteratorResult<number>> {
        this.nextCount++;
        this.maxPendingCount = Math.max(this.maxPendingCount, ++this.pendingCount);
        try {
            if (this._items.length > 0)
                return { done: false, value: this._items.shift()! };

            return await new Promise(resolve => this._waiters.push(resolve));
        } finally {
            this.pendingCount--;
        }
    }

    return(): Promise<IteratorResult<number>> {
        this.returnCount++;
        for (const waiter of this._waiters.splice(0))
            waiter({ done: true, value: undefined });
        return Promise.resolve({ done: true, value: undefined });
    }
}

for (const format of ['json5np', 'msgpack6']) {
    describe(`RpcStream pump (${format})`, () => {
        let serverHub: RpcHub;
        let clientHub: RpcHub;
        let clientPeer: RpcClientPeer;
        let serverPeer: RpcServerPeer;
        let handshakeIndex: number;
        const unhandled: unknown[] = [];
        const onUnhandled = (e: unknown): void => { unhandled.push(e); };

        beforeEach(async () => {
            handshakeIndex = 0;
            unhandled.length = 0;
            process.on('unhandledRejection', onUnhandled);
            serverHub = new RpcHub('server-hub');
            clientHub = new RpcHub('client-hub');
            clientPeer = new RpcClientPeer(clientHub, `ws://test?f=${format}`, false);
            clientHub.addPeer(clientPeer);
            serverPeer = serverHub.getServerPeer(`server://test?f=${format}`);
            await connect();
        });

        afterEach(async () => {
            serverHub.close();
            clientHub.close();
            await delay(5);
            process.off('unhandledRejection', onUnhandled);
            expect(unhandled).toEqual([]);
        });

        async function connect(): Promise<void> {
            const wireFormat = RpcWireFormat.get(format);
            const [clientWs, serverWs] = createMockWsPair();
            const cc = new RpcWebSocketConnection(clientWs, wireFormat.isBinary, wireFormat, clientHub.registry);
            const sc = new RpcWebSocketConnection(serverWs, wireFormat.isBinary, wireFormat, serverHub.registry);
            clientPeer.connectWith(cc, handshakeIndex === 0);
            serverPeer.accept(sc);
            await delay(5);
            clientHub.systemCallSender.handshake(
                cc, clientPeer.wireFormat, clientPeer.id, clientHub.hubId, ++handshakeIndex);
            await delay(10);
        }

        // The sender lives on the client peer: unlike a server peer, it keeps its shared
        // objects on disconnect, so these tests can control when it's reconnected.
        function share(source: RpcStreamSource<number>, options?: RpcStreamOptions<number>): RpcStream<number> {
            const ref = new RpcStream<number>(source, options).toRef(clientPeer);
            return new RpcStream<number>(parseStreamRef(ref)!, serverPeer);
        }

        async function reconnect(whileDisconnected?: () => void): Promise<void> {
            clientPeer.connection?.close();
            await delay(10);
            whileDisconnected?.();
            await delay(10);
            await connect();
            serverPeer.remoteObjects.reconnectAll();
        }

        const isReleased = (): boolean => [...clientPeer.sharedObjects.keys()].length === 0;

        function getSender(): RpcStreamSender<number> {
            const [localId] = clientPeer.sharedObjects.keys();
            return clientPeer.sharedObjects.get(localId) as RpcStreamSender<number>;
        }

        // Source errors

        const failingSources: [string, (count: number) => RpcStreamSource<number>][] = [
            ['the factory', () => () => {
                throw new Error('The source failed.');
            }],
            ['Symbol.asyncIterator', () => ({
                [Symbol.asyncIterator]: () => {
                    throw new Error('The source failed.');
                },
            })],
            ['next()', count => ({
                [Symbol.asyncIterator]: () => {
                    let i = 0;
                    return {
                        next: () => {
                            if (i >= count)
                                throw new Error('The source failed.');

                            return Promise.resolve({ done: false, value: i++ });
                        },
                    };
                },
            })],
            ['a result of next()', count => ({
                [Symbol.asyncIterator]: () => {
                    let i = 0;
                    return {
                        next: () => Promise.resolve({
                            done: false,
                            get value(): number {
                                if (i >= count)
                                    throw new Error('The source failed.');

                                return i++;
                            },
                        }),
                    };
                },
            })],
            ['a promise of next()', count => (async function* () {
                for (let i = 0; i < count; i++)
                    yield i;

                await delay(5);
                throw new Error('The source failed.');
            })()],
        ];
        for (const [name, newSource] of failingSources) {
            for (const count of name.includes('next') ? [0, 3] : [0]) {
                for (const isRealTime of [false, true]) {
                    it(`reports an error of ${name} after ${count} items, isRealTime=${isRealTime}`, async () => {
                        const { items, error } = await consume(share(newSource(count), { isRealTime }));

                        expect(items).toEqual(range(count));
                        expect(error?.message).toContain('The source failed.');
                        await when(isReleased);
                    });
                }
            }
        }

        it('reports an error that cannot be converted to string', async () => {
            const { items, error } = await consume(share({
                [Symbol.asyncIterator]: () => ({
                    // eslint-disable-next-line @typescript-eslint/prefer-promise-reject-errors
                    next: () => Promise.reject(Object.create(null)),
                }),
            }));

            expect(items).toEqual([]);
            expect(error?.message).toContain('Unknown error.');
            await when(isReleased);
        });

        for (const isLate of [false, true]) {
            it(`reports an error of canSkipTo, isLate=${isLate}`, async () => {
                let callCount = 0;
                const { items, error } = await consume(share(asyncRange(1000), {
                    isRealTime: true,
                    ackPeriod: 2,
                    ackAdvance: 4,
                    canSkipTo: () => {
                        if (++callCount > (isLate ? 1 : 0))
                            throw new Error('canSkipTo failed.');

                        return true;
                    },
                }));

                expect(items.length > 0).toBe(isLate);
                expect(items).toEqual([...items].sort((a, b) => a - b));
                expect(error?.message).toContain('canSkipTo failed.');
                await when(isReleased);
            });
        }

        // Pending source

        for (const isRealTime of [false, true]) {
            it(`stops a pending source on disposal, isRealTime=${isRealTime}`, async () => {
                const source = new GatedSource();
                source.write(0);
                const iterator = share(source, { isRealTime })[Symbol.asyncIterator]();
                expect((await withTimeout(iterator.next())).value).toBe(0);

                await iterator.return!();

                await when(isReleased);
                await when(() => source.returnCount === 1);
                expect(source.maxPendingCount).toBe(1);
            });

            it(`resends lost items while the source is pending, isRealTime=${isRealTime}`, async () => {
                const source = new GatedSource();
                source.write(0);
                const iterator = share(source, { isRealTime })[Symbol.asyncIterator]();
                expect((await withTimeout(iterator.next())).value).toBe(0);

                for (let i = 1; i <= 5; i += 2) {
                    // Real-time streams restart from a new item instead of resending the lost ones
                    await reconnect(() => source.write(i, i + 1));
                    if (isRealTime)
                        source.write(100 + i);
                    const next = await withTimeout(iterator.next());
                    if (isRealTime)
                        expect(next.value).toBeGreaterThanOrEqual(i);
                    else {
                        expect(next.value).toBe(i);
                        expect((await withTimeout(iterator.next())).value).toBe(i + 1);
                    }
                }
                expect(source.maxPendingCount).toBe(1);
                await iterator.return!();
            });
        }

        it('has a single pending read no matter how many acks it gets', async () => {
            const source = new GatedSource();
            source.write(0, 1, 2);
            const iterator = share(source)[Symbol.asyncIterator]();
            for (let i = 0; i < 3; i++)
                await withTimeout(iterator.next());

            const sender = getSender();
            for (let i = 0; i < 1000; i++) {
                sender.onAck(3, '');
                if (i % 10 === 0)
                    await Promise.resolve();
            }
            await delay(5);

            expect(source.nextCount).toBe(4);
            source.write(3);
            expect((await withTimeout(iterator.next())).value).toBe(3);
            await iterator.return!();
        });

        it('stops the search for a restart point on disposal', async () => {
            let callCount = 0;
            const stream = share(asyncRange(Number.MAX_SAFE_INTEGER), {
                isRealTime: true,
                canSkipTo: () => {
                    callCount++;
                    return false;
                },
            });
            const iterator = stream[Symbol.asyncIterator]();
            const whenNext = iterator.next();
            await when(() => callCount > 100);

            await iterator.return!();

            await when(isReleased);
            const lastCallCount = callCount;
            await delay(20);
            expect(callCount).toBe(lastCallCount);
            await withTimeout(whenNext.catch(() => undefined));
        });

        it('keeps searching for a restart point when an ordinary ack interrupts the search', async () => {
            const source = new GatedSource();
            source.write(0);
            const iterator = share(source, {
                isRealTime: true,
                canSkipTo: (x: number) => x % 10 === 0,
            })[Symbol.asyncIterator]();
            expect((await withTimeout(iterator.next())).value).toBe(0);
            await reconnect();

            const sender = getSender();
            source.write(11);
            await delay(5);
            sender.onAck(1, '');
            await delay(5);
            source.write(12, 20, 21);

            expect((await withTimeout(iterator.next())).value).toBe(20);
            await iterator.return!();
        });

        // Acks

        it('survives reconnects with a slow consumer', async () => {
            const count = 100;
            const iterator = share(asyncRange(count), { ackPeriod: 3, ackAdvance: 5 })[Symbol.asyncIterator]();
            const items = [(await withTimeout(iterator.next())).value as number];

            for (let i = 0; i < 5; i++)
                await reconnect();
            for (;;) {
                const next = await withTimeout(iterator.next());
                if (next.done)
                    break;

                items.push(next.value);
            }

            expect(items).toEqual(range(count));
        });

        it('uses the id sent in the handshake as hostId', () => {
            // .NET RpcRemoteObjectTracker.Maintain drops the streams with any other hostId on reconnect
            const ref = parseStreamRef(new RpcStream<number>(asyncRange(1)).toRef(clientPeer));

            expect(ref?.hostId).toBe(clientPeer.id);
        });

        // Validation

        for (const [ackPeriod, ackAdvance, isValid] of [
            [30, 2048, true],
            [1024, 2048, true],
            [5, 5, true],
            [30, 2049, false],
            [1025, 2048, false],
            [6, 5, false],
            [0, 5, false],
            [1, 0, false],
            [1.5, 5, false],
            [1, Number.NaN, false],
        ] as [number, number, boolean][]) {
            it(`validates ackPeriod=${ackPeriod}, ackAdvance=${ackAdvance} on sharing`, async () => {
                const newStream = (): RpcStream<number> => share(asyncRange(3), { ackPeriod, ackAdvance });
                if (isValid) {
                    expect((await consume(newStream())).items).toEqual([0, 1, 2]);
                    return;
                }

                expect(newStream).toThrow(/ack/);
                expect(() => new RpcStreamSender(clientPeer, ackPeriod, ackAdvance)).toThrow(/ack/);
                expect(isReleased()).toBe(true);
            });
        }

        const invalidSettings = [[1, 2049], [1, 0], [1, -1], [1, Number.NaN], [0, 5], [1, 1.5]] as const;
        for (const [ackPeriod, ackAdvance] of invalidSettings) {
            it(`fails a received stream with ackPeriod=${ackPeriod}, ackAdvance=${ackAdvance}`, async () => {
                const source = new GatedSource();
                const sender = new RpcStreamSender<number>(clientPeer);
                clientPeer.sharedObjects.register(sender);
                void sender.writeFrom(source);
                const ref = { ...parseStreamRef(sender.toRef())!, ackPeriod, ackAdvance };

                const { items, error } = await consume(new RpcStream<number>(ref, serverPeer));

                expect(items).toEqual([]);
                expect(error?.message).toMatch(/ackAdvance/);
                expect([...serverPeer.remoteObjects.keys()]).toEqual([]);
                await when(isReleased);
            });
        }

        for (const ackPeriod of [256, 2_000_000_000]) {
            it(`acks in time when a received ackPeriod=${ackPeriod} exceeds ackAdvance`, async () => {
                const sender = new RpcStreamSender<number>(clientPeer, 1, 8);
                clientPeer.sharedObjects.register(sender);
                void sender.writeFrom(asyncRange(100));
                const ref = { ...parseStreamRef(sender.toRef())!, ackPeriod };

                const { items, error } = await consume(new RpcStream<number>(ref, serverPeer));

                expect(error).toBeUndefined();
                expect(items).toEqual(range(100));
            });
        }

        it('fails a stream disconnected before its iteration without starting its sender', async () => {
            const source = new GatedSource();
            const stream = share(source);
            stream.disconnect();

            const { items, error } = await consume(stream);

            expect(items).toEqual([]);
            expect(error?.message).toContain('disconnected');
            expect([...serverPeer.remoteObjects.keys()]).toEqual([]);
            expect(source.nextCount).toBe(0);
        });

        for (const isRealTime of [false, true]) {
            for (const allowReconnect of [false, true]) {
                it(`keeps isRealTime=${isRealTime}, allowReconnect=${allowReconnect} in its ref`, () => {
                    const ref = new RpcStream<number>(asyncRange(1), { isRealTime, allowReconnect }).toRef(clientPeer);

                    expect(typeof ref).toBe(format.startsWith('json') ? 'string' : 'object');
                    expect(parseStreamRef(ref)).toMatchObject({
                        isRealTime, allowReconnect, ackPeriod: 30, ackAdvance: 61,
                    });
                });
            }
        }
    });
}
