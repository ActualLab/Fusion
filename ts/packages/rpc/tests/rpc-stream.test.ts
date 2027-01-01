import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import {
    RpcHub,
    RpcClientPeer,
    RpcStream,
    RpcStreamSender,
    RpcObjectKind,
    RpcType,
    parseStreamRef,
    toRpcStream,
    defineRpcService,
    createMessageChannelPair,
} from '../src/index.js';
import type { RpcServerPeer, IRpcObject } from '../src/index.js';
import { createTestHubPair, FORMATS, delay } from './rpc-test-helpers.js';
import type { TestHubPair } from './rpc-test-helpers.js';

describe('parseStreamRef', () => {
    it('should parse a valid stream reference string', () => {
        const ref = parseStreamRef('abc-123,42,10,3');
        expect(ref).not.toBeNull();
        expect(ref!.hostId).toBe('abc-123');
        expect(ref!.localId).toBe(42);
        expect(ref!.ackPeriod).toBe(10);
        expect(ref!.ackAdvance).toBe(3);
        expect(ref!.allowReconnect).toBe(true);
    });

    it('should parse allowReconnect from 5th field', () => {
        const ref1 = parseStreamRef('abc,1,10,3,1');
        expect(ref1).not.toBeNull();
        expect(ref1!.allowReconnect).toBe(true);

        const ref0 = parseStreamRef('abc,1,10,3,0');
        expect(ref0).not.toBeNull();
        expect(ref0!.allowReconnect).toBe(false);
    });

    it('should default allowReconnect to true when 5th field is missing', () => {
        const ref = parseStreamRef('abc,1,10,3');
        expect(ref).not.toBeNull();
        expect(ref!.allowReconnect).toBe(true);
    });

    it('should return null for non-string values', () => {
        expect(parseStreamRef(42)).toBeNull();
        expect(parseStreamRef(null)).toBeNull();
        expect(parseStreamRef(undefined)).toBeNull();
        expect(parseStreamRef({})).toBeNull();
    });

    describe('binary (MessagePack) format', () => {
        it('should parse binary format stream ref', () => {
            const ref = parseStreamRef({
                SerializedId: ['host-abc', 42],
                AckPeriod: 100,
                AckAdvance: 50,
                AllowReconnect: true,
            });
            expect(ref).not.toBeNull();
            expect(ref!.hostId).toBe('host-abc');
            expect(ref!.localId).toBe(42);
            expect(ref!.ackPeriod).toBe(100);
            expect(ref!.ackAdvance).toBe(50);
            expect(ref!.allowReconnect).toBe(true);
        });

        it('should use defaults when AckPeriod/AckAdvance are missing', () => {
            const ref = parseStreamRef({
                SerializedId: ['host-def', 7],
            });
            expect(ref).not.toBeNull();
            expect(ref!.hostId).toBe('host-def');
            expect(ref!.localId).toBe(7);
            expect(ref!.ackPeriod).toBe(30);
            expect(ref!.ackAdvance).toBe(61);
            expect(ref!.allowReconnect).toBe(true);
        });

        it('should parse AllowReconnect=false', () => {
            const ref = parseStreamRef({
                SerializedId: ['host-xyz', 99],
                AckPeriod: 64,
                AckAdvance: 32,
                AllowReconnect: false,
            });
            expect(ref).not.toBeNull();
            expect(ref!.allowReconnect).toBe(false);
        });

        it('should return null for invalid SerializedId (too short)', () => {
            expect(parseStreamRef({ SerializedId: ['only-one'] })).toBeNull();
        });

        it('should return null for missing SerializedId', () => {
            expect(parseStreamRef({ AckPeriod: 10 })).toBeNull();
        });

        it('should return null for non-array SerializedId', () => {
            expect(parseStreamRef({ SerializedId: 'not-an-array' })).toBeNull();
        });

        it('should return null for objects that are not stream refs', () => {
            expect(parseStreamRef({ foo: 'bar' })).toBeNull();
            expect(parseStreamRef({ name: 'test', value: 123 })).toBeNull();
        });
    });

    it('should return null for invalid format', () => {
        expect(parseStreamRef('a,b,c')).toBeNull(); // too few parts
        expect(parseStreamRef('a,b,c,d,e,f')).toBeNull(); // too many parts
        expect(parseStreamRef('a,b,c,d')).toBeNull(); // non-numeric localId
        expect(parseStreamRef('a,1,c,d')).toBeNull(); // non-numeric ackPeriod
    });
});

describe.each(FORMATS)('RpcStream end-to-end [%s]', (wireFormatKey) => {
    let pair: TestHubPair;

    const StreamServiceDef = defineRpcService('StreamService', {
        getNumbers: { args: [0], returns: RpcType.stream },
        getStrings: { args: [0], returns: RpcType.stream },
        failingStream: { args: [], returns: RpcType.stream },
        infiniteStream: { args: [], returns: RpcType.stream },
        emptyStream: { args: [], returns: RpcType.stream },
        unserializableStream: { args: [], returns: RpcType.stream },
    });

    beforeEach(async () => {
        pair = createTestHubPair(wireFormatKey);
        await delay(10);
    });

    afterEach(() => {
        pair.serverHub.close();
        pair.clientHub.close();
    });

    it('should stream items from server to client via async generator', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            getNumbers: async function* (count: unknown) {
                for (let i = 0; i < (count as number); i++) {
                    yield i * 10;
                }
            },
        });

        const client = pair.clientHub.addClient<{
            getNumbers(count: number): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.getNumbers(4);
        const items: number[] = [];
        for await (const item of stream) {
            items.push(item);
        }

        expect(items).toEqual([0, 10, 20, 30]);
    });

    it('should stream string items', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            getStrings: async function* (count: unknown) {
                const words = ['hello', 'world', 'foo', 'bar'];
                for (let i = 0; i < (count as number); i++) {
                    yield words[i % words.length];
                }
            },
        });

        const client = pair.clientHub.addClient<{
            getStrings(count: number): Promise<AsyncIterable<string>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.getStrings(3);
        const items: string[] = [];
        for await (const item of stream) {
            items.push(item);
        }

        expect(items).toEqual(['hello', 'world', 'foo']);
    });

    it('should handle empty stream', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            emptyStream: async function* () {
                // yield nothing
            },
        });

        const client = pair.clientHub.addClient<{
            emptyStream(): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.emptyStream();
        const items: number[] = [];
        for await (const item of stream) {
            items.push(item);
        }

        expect(items).toEqual([]);
    });

    it('should propagate server-side stream errors', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            failingStream: async function* () {
                yield 1;
                yield 2;
                throw new Error('Server stream failure');
            },
        });

        const client = pair.clientHub.addClient<{
            failingStream(): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.failingStream();
        const items: number[] = [];
        await expect(async () => {
            for await (const item of stream) {
                items.push(item);
            }
        }).rejects.toThrow('Server stream failure');

        expect(items).toEqual([1, 2]);
    });

    it('should fail the stream when an item cannot be serialized', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            unserializableStream: async function* () {
                yield 1;
                const circular: Record<string, unknown> = {};
                circular['self'] = circular;
                yield circular;
                yield 3;
            },
        });

        const client = pair.clientHub.addClient<{
            unserializableStream(): Promise<AsyncIterable<unknown>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.unserializableStream();
        const items: unknown[] = [];
        const whenConsumed = (async () => {
            for await (const item of stream)
                items.push(item);
        })();
        // Without the fix the stream never ends: the item is never sent, and neither is $sys.End
        const result = await Promise.race([
            whenConsumed.then(() => 'completed', () => 'failed'),
            delay(2000).then(() => 'timeout'),
        ]);

        expect(result).toBe('failed');
        // The ready items share a batch with the unserializable one, so none of them is sent
        expect(items).toEqual([]);
    });

    it('should support early break from client', async () => {
        let _yieldCount = 0;
        pair.serverHub.addService(StreamServiceDef, {
            infiniteStream: async function* () {
                for (let i = 0; ; i++) {
                    _yieldCount++;
                    yield i;
                    // Small delay to give the client a chance to break
                    await delay(1);
                }
            },
        });

        const client = pair.clientHub.addClient<{
            infiniteStream(): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.infiniteStream();
        const items: number[] = [];
        for await (const item of stream) {
            items.push(item);
            if (items.length === 3) break;
        }

        expect(items).toEqual([0, 1, 2]);
    });

    it('should handle disconnect during streaming', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            infiniteStream: async function* () {
                for (let i = 0; ; i++) {
                    yield i;
                    await delay(5);
                }
            },
        });

        const client = pair.clientHub.addClient<{
            infiniteStream(): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.infiniteStream();
        const items: number[] = [];

        // Disconnect after collecting some items
        setTimeout(() => {
            pair.clientPeer.close();
        }, 30);

        await expect(async () => {
            for await (const item of stream) {
                items.push(item);
            }
        }).rejects.toThrow('Peer disconnected.');

        expect(items.length).toBeGreaterThan(0);
    });

    it('should throw if client iterates the same stream twice', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            getNumbers: async function* (count: unknown) {
                for (let i = 0; i < (count as number); i++) yield i;
            },
        });

        const client = pair.clientHub.addClient<{
            getNumbers(count: number): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.getNumbers(1);
        const iter = stream[Symbol.asyncIterator]();

        expect(() => stream[Symbol.asyncIterator]()).toThrow(
            'RpcStream can only be iterated once'
        );

        await iter.return!();
    });

    it('should error on item gap when allowReconnect is false', async () => {
        const ref = { hostId: 'h', localId: 1, ackPeriod: 10, ackAdvance: 5, allowReconnect: false, isRealTime: false };
        const stream = new RpcStream<string>(ref, pair.clientPeer);
        pair.clientPeer.remoteObjects.register(stream);

        // Send item 0, then skip to item 5 (gap)
        stream.onItem(0, 'a');
        stream.onItem(5, 'f');

        const iter = stream[Symbol.asyncIterator]();
        const first = await iter.next();
        expect(first.value).toBe('a');

        await expect(iter.next()).rejects.toThrow(/gap/i);
    });

    it('should error on batch gap when allowReconnect is false', async () => {
        const ref = { hostId: 'h', localId: 2, ackPeriod: 10, ackAdvance: 5, allowReconnect: false, isRealTime: false };
        const stream = new RpcStream<string>(ref, pair.clientPeer);
        pair.clientPeer.remoteObjects.register(stream);

        // Send batch at index 0, then batch at index 10 (gap)
        stream.onBatch(0, ['a', 'b']);
        stream.onBatch(10, ['x', 'y']);

        const iter = stream[Symbol.asyncIterator]();
        const first = await iter.next();
        expect(first.value).toBe('a');
        const second = await iter.next();
        expect(second.value).toBe('b');

        await expect(iter.next()).rejects.toThrow(/gap/i);
    });

    it('should ACK buffered items only as the consumer advances', async () => {
        const ref = {
            hostId: 'h',
            localId: 3,
            ackPeriod: 3,
            ackAdvance: 5,
            allowReconnect: false,
            isRealTime: false,
        };
        const stream = new RpcStream<number>(ref, pair.clientPeer);
        pair.clientPeer.remoteObjects.register(stream);

        const ackedIndexes: number[] = [];
        const ackSender = pair.clientHub.systemCallSender;
        ackSender.ack = ((_conn, _format, _localId, nextIndex) => {
            ackedIndexes.push(nextIndex);
        }) as typeof ackSender.ack;

        const iter = stream[Symbol.asyncIterator]();
        const first = iter.next();
        expect(ackedIndexes).toEqual([0]);

        for (let i = 0; i < 5; i++)
            stream.onItem(i, i);

        await delay(0);
        expect(ackedIndexes).toEqual([0]);

        await expect(first).resolves.toMatchObject({ value: 0, done: false });
        await expect(iter.next()).resolves.toMatchObject({ value: 1, done: false });
        await expect(iter.next()).resolves.toMatchObject({ value: 2, done: false });
        expect(ackedIndexes).toEqual([0]);

        await expect(iter.next()).resolves.toMatchObject({ value: 3, done: false });
        expect(ackedIndexes).toEqual([0, 3]);

        await iter.return?.();
    });

    it('should handle multiple concurrent streams', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            getNumbers: async function* (count: unknown) {
                for (let i = 0; i < (count as number); i++) {
                    yield i;
                }
            },
        });

        const client = pair.clientHub.addClient<{
            getNumbers(count: number): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        const [stream1, stream2] = await Promise.all([
            client.getNumbers(3),
            client.getNumbers(2),
        ]);

        const [items1, items2] = await Promise.all([
            (async () => {
                const r: number[] = [];
                for await (const i of stream1) r.push(i);
                return r;
            })(),
            (async () => {
                const r: number[] = [];
                for await (const i of stream2) r.push(i);
                return r;
            })(),
        ]);

        expect(items1).toEqual([0, 1, 2]);
        expect(items2).toEqual([0, 1]);
    });

    it('should unregister a fully-consumed stream from the remote-object tracker (R3)', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            getNumbers: async function* (count: unknown) {
                for (let i = 0; i < (count as number); i++) yield i;
            },
        });

        const client = pair.clientHub.addClient<{
            getNumbers(count: number): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        const stream = await client.getNumbers(3);
        const items: number[] = [];
        for await (const item of stream) items.push(item);
        expect(items).toEqual([0, 1, 2]);
        await delay(20);

        // C# contract: OnEnd → CloseFromLock sends $sys.AckEnd and unregisters;
        // a completed stream must not stay tracked (and kept alive) forever.
        expect([...pair.clientPeer.remoteObjects.keys()]).toEqual([]);
    });

    it('should not register a returned-but-never-enumerated stream (R22)', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            getNumbers: async function* (count: unknown) {
                for (let i = 0; i < (count as number); i++) yield i;
            },
        });

        const client = pair.clientHub.addClient<{
            getNumbers(count: number): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        // Longer than the ACK window, so the stream can't complete before it's checked
        const stream = await client.getNumbers(1000);
        // Never enumerated → no remote-object lease on either peer.
        expect([...pair.clientPeer.remoteObjects.keys()]).toEqual([]);

        // Enumeration is the registration boundary (GetAsyncEnumerator parity).
        const iter = stream[Symbol.asyncIterator]();
        await iter.next();
        expect([...pair.clientPeer.remoteObjects.keys()].length).toBe(1);

        await iter.return?.();
        await delay(10);
        expect([...pair.clientPeer.remoteObjects.keys()]).toEqual([]);
    });

    it('iterator return() before the first next() stays a local no-op (R22)', async () => {
        pair.serverHub.addService(StreamServiceDef, {
            // eslint-disable-next-line @typescript-eslint/require-await
            getNumbers: async function* (count: unknown) {
                for (let i = 0; i < (count as number); i++) yield i;
            },
        });

        const client = pair.clientHub.addClient<{
            getNumbers(count: number): Promise<AsyncIterable<number>>;
                }>(pair.clientPeer, StreamServiceDef);

        let ackEndCount = 0;
        const sender = pair.clientHub.systemCallSender;
        const origAckEnd = sender.ackEnd.bind(sender);
        sender.ackEnd = ((conn, wireFormat, localId, hostId) => {
            ackEndCount++;
            origAckEnd(conn, wireFormat, localId, hostId);
        }) as typeof sender.ackEnd;

        const stream = await client.getNumbers(3);
        const iter = stream[Symbol.asyncIterator]();
        await iter.return?.();
        await delay(10);

        // C# parity: CloseFromLock sends nothing when enumeration never started.
        expect(ackEndCount).toBe(0);
        expect([...pair.clientPeer.remoteObjects.keys()]).toEqual([]);
    });
});

describe('RpcStream allowReconnect', () => {
    it('should disconnect instead of reconnect when allowReconnect is false', () => {
        const hub = new RpcHub('test-hub');
        const [cc] = createMessageChannelPair();
        const peer = new RpcClientPeer(hub, 'ws://test', false);
        peer.connectWith(cc);
        hub.addPeer(peer);

        const ref = {
            hostId: 'h',
            localId: 1,
            ackPeriod: 30,
            ackAdvance: 61,
            allowReconnect: false,
            isRealTime: false,
        };
        const stream = new RpcStream<number>(ref, peer);
        peer.remoteObjects.register(stream);

        // Start iterating so the stream is active
        const _iter = stream[Symbol.asyncIterator]();

        // Simulate reconnect — should disconnect instead
        stream.reconnect();

        // Stream should be completed with error
        // eslint-disable-next-line @typescript-eslint/no-explicit-any, @typescript-eslint/no-unsafe-member-access
        expect((stream as any)._completed).toBe(true);
        // eslint-disable-next-line @typescript-eslint/no-explicit-any, @typescript-eslint/no-unsafe-member-access
        expect((stream as any)._completionError).toBeInstanceOf(Error);
        // eslint-disable-next-line @typescript-eslint/no-explicit-any, @typescript-eslint/no-unsafe-member-access
        expect((stream as any)._completionError.message).toBe(
            'Peer disconnected.'
        );

        hub.close();
    });

    it('should reconnect normally when allowReconnect is true', () => {
        const hub = new RpcHub('test-hub');
        const [cc] = createMessageChannelPair();
        const peer = new RpcClientPeer(hub, 'ws://test', false);
        peer.connectWith(cc);
        hub.addPeer(peer);

        const ref = {
            hostId: 'h',
            localId: 2,
            ackPeriod: 30,
            ackAdvance: 61,
            allowReconnect: true,
            isRealTime: false,
        };
        const stream = new RpcStream<number>(ref, peer);
        peer.remoteObjects.register(stream);

        stream.reconnect();

        // Stream should NOT be completed — it sent a reset ack instead
        // eslint-disable-next-line @typescript-eslint/no-explicit-any, @typescript-eslint/no-unsafe-member-access
        expect((stream as any)._completed).toBe(false);
        // eslint-disable-next-line @typescript-eslint/no-explicit-any, @typescript-eslint/no-unsafe-member-access
        expect((stream as any)._completionError).toBeNull();

        hub.close();
    });

    it('should include allowReconnect in RpcStreamSender.toRef()', () => {
        const hub = new RpcHub('test-hub');
        const [, sc] = createMessageChannelPair();
        const peer = hub.getServerPeer('server://test');
        peer.accept(sc);

        const sender1 = new RpcStreamSender<number>(peer, 30, 61, true);
        expect(sender1.toRef()).toContain(',1');

        const sender0 = new RpcStreamSender<number>(peer, 30, 61, false);
        expect(sender0.toRef().endsWith(',0')).toBe(true);

        hub.close();
    });

    it('should fail immediately on disconnect (end-to-end)', async () => {
        const serverHub = new RpcHub('server-hub');
        const clientHub = new RpcHub('client-hub');

        const [cc, sc] = createMessageChannelPair();
        const clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientPeer.connectWith(cc);
        clientHub.addPeer(clientPeer);

        const serverPeer = serverHub.getServerPeer('server://test');
        serverPeer.accept(sc);
        await delay(10);

        // Create sender with allowReconnect=false on server, stream on client
        const sender = new RpcStreamSender<number>(serverPeer, 30, 61, false);
        serverPeer.sharedObjects.register(sender);
        const ref = parseStreamRef(sender.toRef())!;
        expect(ref.allowReconnect).toBe(false);

        const stream = new RpcStream<number>(ref, clientPeer);
        clientPeer.remoteObjects.register(stream);

        // Start pumping items slowly
        void (async () => {
             
            await sender['_started'].promise;
            for (let i = 0; i < 100; i++) {
                if (sender['_ended']) return;
                sender.sendItem(i);
                await delay(5);
            }
            sender.sendEnd();
        })();

        const items: number[] = [];

        // Close the client peer after collecting some items — triggers disconnectAll
        setTimeout(() => clientPeer.close(), 30);

        await expect(async () => {
            for await (const item of stream) {
                items.push(item);
            }
        }).rejects.toThrow('Peer disconnected.');

        expect(items.length).toBeGreaterThan(0);
        expect(items.length).toBeLessThan(100);

        serverHub.close();
        clientHub.close();
    });

    it('should survive disconnect+reconnect when allowReconnect is true (end-to-end)', async () => {
        const serverHub = new RpcHub('server-hub');
        const clientHub = new RpcHub('client-hub');

        const [cc, sc] = createMessageChannelPair();
        const clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientPeer.connectWith(cc);
        clientHub.addPeer(clientPeer);

        const serverPeer = serverHub.getServerPeer('server://test');
        serverPeer.accept(sc);
        await delay(10);

        // Create sender with allowReconnect=true (default) on server, stream on client
        const sender = new RpcStreamSender<number>(serverPeer, 30, 61, true);
        serverPeer.sharedObjects.register(sender);
        const ref = parseStreamRef(sender.toRef())!;
        expect(ref.allowReconnect).toBe(true);

        const stream = new RpcStream<number>(ref, clientPeer);
        clientPeer.remoteObjects.register(stream);

        // Pump all items quickly and end
        void (async () => {
             
            await sender['_started'].promise;
            for (let i = 0; i < 5; i++) sender.sendItem(i);
            sender.sendEnd();
        })();

        const items: number[] = [];
        for await (const item of stream) {
            items.push(item);
        }

        // All items should arrive since we didn't disconnect
        expect(items).toEqual([0, 1, 2, 3, 4]);

        serverHub.close();
        clientHub.close();
    });
});

describe('RpcStream $sys.End index gate (R3/R4)', () => {
    let pair: TestHubPair;

    beforeEach(async () => {
        pair = createTestHubPair('json5np');
        await delay(10);
    });

    afterEach(() => {
        pair.serverHub.close();
        pair.clientHub.close();
    });

    function makeRemoteStream(localId: number): RpcStream<string> {
        const ref = {
            hostId: 'h', localId, ackPeriod: 10, ackAdvance: 5,
            allowReconnect: true, isRealTime: false,
        };
        const stream = new RpcStream<string>(ref, pair.clientPeer);
        pair.clientPeer.remoteObjects.register(stream);
        // A live server-side sender would still be present in real usage, so
        // register a stub for `localId`; otherwise the client's reset-ack hits
        // an unknown shared object and the server disconnects it (R10).
        const stub: IRpcObject & { onAck(): void; onAckEnd(): void } = {
            id: { hostId: 'h', localId },
            kind: RpcObjectKind.Local,
            allowReconnect: true,
            reconnect() { /* no-op */ },
            disconnect() { /* no-op */ },
            onAck() { /* no-op */ },
            onAckEnd() { /* no-op */ },
        };
        pair.serverPeer.sharedObjects.register(stub);
        return stream;
    }

    it('an in-order End completes the stream, sends $sys.AckEnd, and unregisters (R3)', async () => {
        let ackEndCount = 0;
        const sender = pair.clientHub.systemCallSender;
        const origAckEnd = sender.ackEnd.bind(sender);
        sender.ackEnd = ((conn, wireFormat, localId, hostId) => {
            ackEndCount++;
            origAckEnd(conn, wireFormat, localId, hostId);
        }) as typeof sender.ackEnd;

        const stream = makeRemoteStream(93);
        stream.onItem(0, 'a');
        stream.onItem(1, 'b');
        stream.onEnd(2, null);

        const items: string[] = [];
        for await (const item of stream) items.push(item);
        expect(items).toEqual(['a', 'b']);
        expect(ackEndCount).toBeGreaterThanOrEqual(1);
        expect(pair.clientPeer.remoteObjects.get(93)).toBeUndefined();
    });

    it('a gapped End sends a reset-ack and keeps waiting (does not complete) (R4)', async () => {
        const resetAcks: number[] = [];
        const sender = pair.clientHub.systemCallSender;
        const origAck = sender.ack.bind(sender);
        sender.ack = ((conn, wireFormat, localId, nextIndex, hostId) => {
            if (hostId && hostId !== '00000000-0000-0000-0000-000000000000')
                resetAcks.push(nextIndex);
            origAck(conn, wireFormat, localId, nextIndex, hostId);
        }) as typeof sender.ack;

        const stream = makeRemoteStream(91);
        stream.onItem(0, 'a');
        stream.onItem(1, 'b');
        stream.onEnd(5, null); // items 2..4 were lost (e.g. reconnect replay)

        const iter = stream[Symbol.asyncIterator]();
        expect((await iter.next()).value).toBe('a');
        expect((await iter.next()).value).toBe('b');

        // A gapped End must NOT complete the stream — it re-requests the tail.
        const third = await Promise.race([
            iter.next().then(r => (r.done ? 'completed' : 'item')),
            delay(200).then(() => 'pending'),
        ]);
        expect(third).toBe('pending');
        expect(resetAcks).toContain(2); // reset-ack for the missing tail

        await iter.return?.();
    });

    it('a stale End (index < expected) is ignored (R4)', async () => {
        const stream = makeRemoteStream(92);
        stream.onItem(0, 'a');
        stream.onItem(1, 'b');
        stream.onEnd(1, null); // stale: expected index is 2

        const iter = stream[Symbol.asyncIterator]();
        expect((await iter.next()).value).toBe('a');
        expect((await iter.next()).value).toBe('b');

        const third = await Promise.race([
            iter.next().then(() => 'settled'),
            delay(100).then(() => 'pending'),
        ]);
        expect(third).toBe('pending');

        await iter.return?.();
    });
});

describe('RpcRemoteObjectTracker with shared stream ids (R21)', () => {
    it('two RpcStreams sharing one remote id keep the tracker consistent', () => {
        const pair = createTestHubPair('json5np');
        try {
            const ref = {
                hostId: 'h', localId: 7, ackPeriod: 10, ackAdvance: 5,
                allowReconnect: true, isRealTime: false,
            };
            // The same serialized stream ref appearing in two result fields
            // produces two distinct RpcStream instances for one remote id.
            const s1 = new RpcStream<number>(ref, pair.clientPeer);
            const s2 = new RpcStream<number>(ref, pair.clientPeer);

            pair.clientPeer.remoteObjects.register(s1);
            pair.clientPeer.remoteObjects.register(s2); // displaces s1
            expect(pair.clientPeer.remoteObjects.get(7)).toBe(s2);

            // ABA: disposing the displaced s1 must NOT unregister the current s2.
            s1.dispose();
            expect(pair.clientPeer.remoteObjects.get(7)).toBe(s2);
        } finally {
            pair.serverHub.close();
            pair.clientHub.close();
        }
    });

    it('toRpcStream does not register the stream until enumeration (R22)', () => {
        const pair = createTestHubPair('json5np');
        try {
            const stream = toRpcStream({ s: 'h,7,10,5,1,0' }.s, pair.clientPeer);
            expect(stream).toBeInstanceOf(RpcStream);
            expect([...pair.clientPeer.remoteObjects.keys()]).toEqual([]);
        } finally {
            pair.serverHub.close();
            pair.clientHub.close();
        }
    });
});

describe('RpcStreamSender direct', () => {
    let serverHub: RpcHub;
    let clientHub: RpcHub;
    let clientPeer: RpcClientPeer;
    let serverPeer: RpcServerPeer;

    beforeEach(async () => {
        serverHub = new RpcHub('server-hub');
        clientHub = new RpcHub('client-hub');

        const [cc, sc] = createMessageChannelPair();

        clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientPeer.connectWith(cc);
        clientHub.addPeer(clientPeer);

        serverPeer = serverHub.getServerPeer('server://test');
        serverPeer.accept(sc);

        await delay(10);
    });

    afterEach(() => {
        serverHub.close();
        clientHub.close();
    });

    it('should send batch of items', async () => {
        // Create sender on server side, register with server peer
        const sender = new RpcStreamSender<number>(serverPeer);
        serverPeer.sharedObjects.register(sender);
        const ref = parseStreamRef(sender.toRef())!;

        // Create consumer on client side
        const stream = new RpcStream<number>(ref, clientPeer);
        clientPeer.remoteObjects.register(stream);

        // Pump items via batch
        void (async () => {
             
            await sender['_started'].promise;
            sender.sendBatch([10, 20, 30]);
            sender.sendEnd();
        })();

        const items: number[] = [];
        for await (const item of stream) {
            items.push(item);
        }

        expect(items).toEqual([10, 20, 30]);
    });

    it('should allocate unique IDs for multiple senders', () => {
        const sender1 = new RpcStreamSender<number>(serverPeer);
        const sender2 = new RpcStreamSender<number>(serverPeer);

        expect(sender1.id.localId).not.toBe(sender2.id.localId);
    });

    it('should unregister on AckEnd', () => {
        const sender = new RpcStreamSender<number>(serverPeer);
        serverPeer.sharedObjects.register(sender);

        expect(serverPeer.sharedObjects.get(sender.id.localId)).toBe(sender);

        sender.onAckEnd('test');

        expect(serverPeer.sharedObjects.get(sender.id.localId)).toBeUndefined();
    });
});

// -- RpcStream dual-mode (local + remote) --

describe('RpcStream local mode', () => {
    it('should create a local stream from async iterable', () => {
        // eslint-disable-next-line @typescript-eslint/require-await
        async function* source() { yield 1; yield 2; }
        const stream = new RpcStream(source());
        expect(stream.kind).toBe(RpcObjectKind.Local);
        expect(stream.localSource).toBeDefined();
        expect(stream.allowReconnect).toBe(true);
        expect(stream.isRealTime).toBe(false);
        expect(stream.ackPeriod).toBe(30);
        expect(stream.ackAdvance).toBe(61);
    });

    it('should accept configuration options', () => {
        // eslint-disable-next-line @typescript-eslint/require-await
        async function* source() { yield 1; }
        const canSkip = (x: number) => x % 10 === 0;
        const stream = new RpcStream(source(), {
            isRealTime: true,
            canSkipTo: canSkip,
            ackPeriod: 5,
            ackAdvance: 10,
            allowReconnect: false,
        });
        expect(stream.isRealTime).toBe(true);
        expect(stream.canSkipTo).toBe(canSkip);
        expect(stream.ackPeriod).toBe(5);
        expect(stream.ackAdvance).toBe(10);
        expect(stream.allowReconnect).toBe(false);
    });

    it('should be iterable (delegates to local source)', async () => {
        // eslint-disable-next-line @typescript-eslint/require-await
        async function* source() { yield 10; yield 20; yield 30; }
        const stream = new RpcStream(source());
        const items: number[] = [];
        for await (const item of stream) items.push(item);
        expect(items).toEqual([10, 20, 30]);
    });

    it('should have no-op reconnect and disconnect', () => {
        // eslint-disable-next-line @typescript-eslint/require-await
        async function* source() { yield 1; }
        const stream = new RpcStream(source());
        // Should not throw
        stream.reconnect();
        stream.disconnect();
    });

    it('should throw whenSent before toRef is called', () => {
        // eslint-disable-next-line @typescript-eslint/require-await
        async function* source() { yield 1; }
        const stream = new RpcStream(source());
        expect(() => stream.whenSent).toThrow(/toRef/);
    });

    it('should throw toRef on remote stream', () => {
        const ref = { hostId: 'h', localId: 1, ackPeriod: 30, ackAdvance: 61, allowReconnect: true, isRealTime: false };
        const hub = new RpcHub('test-hub');
        const [cc] = createMessageChannelPair();
        const peer = new RpcClientPeer(hub, 'ws://test', false);
        peer.connectWith(cc);
        hub.addPeer(peer);
        const stream = new RpcStream<number>(ref, peer);
        expect(() => stream.toRef(peer)).toThrow(/local/i);
        hub.close();
    });

    it('should accept independent bufferSize (local-only)', () => {
        // eslint-disable-next-line @typescript-eslint/require-await
        async function* source() { yield 1; }
        const stream = new RpcStream(source(), {
            ackPeriod: 5,
            ackAdvance: 20,
            bufferSize: 200,
        });
        expect(stream.ackAdvance).toBe(20);
        expect(stream.bufferSize).toBe(200);
    });

    it('should default bufferSize to undefined', () => {
        // eslint-disable-next-line @typescript-eslint/require-await
        async function* source() { yield 1; }
        const stream = new RpcStream(source(), { ackAdvance: 10 });
        expect(stream.ackAdvance).toBe(10);
        expect(stream.bufferSize).toBeUndefined();
    });
});

describe('RpcStreamRef wire format', () => {
    it('text format: AckAdvance is the 4th field; bufferSize is not present', () => {
        // hostId, localId, ackPeriod, ackAdvance, allowReconnect, isRealTime
        const ref = parseStreamRef('h,1,3,77,1,0');
        expect(ref).not.toBeNull();
        expect(ref!.ackPeriod).toBe(3);
        expect(ref!.ackAdvance).toBe(77);
        // RpcStreamRef intentionally has no bufferSize field — local-only.
        expect((ref as unknown as { bufferSize?: number }).bufferSize).toBeUndefined();
    });

    it('binary format: AckAdvance key is read; legacy BufferSize key is ignored', () => {
        // The wire key was renamed BufferSize → AckAdvance. Legacy senders
        // emitting "BufferSize" no longer match (intentional break), so the
        // default 128 is used.
        const refLegacy = parseStreamRef({
            SerializedId: ['h', 7],
            AckPeriod: 3,
            BufferSize: 999,
        });
        expect(refLegacy).not.toBeNull();
        expect(refLegacy!.ackAdvance).toBe(61); // default — BufferSize key is unrecognized

        const refNew = parseStreamRef({
            SerializedId: ['h', 7],
            AckPeriod: 3,
            AckAdvance: 999,
        });
        expect(refNew!.ackAdvance).toBe(999);
    });

    it('RpcStreamSender.toRef emits ackAdvance at field 3 (text format)', () => {
        const hub = new RpcHub('test-hub');
        const [cc] = createMessageChannelPair();
        const peer = new RpcClientPeer(hub, 'ws://test', false);
        peer.connectWith(cc);
        hub.addPeer(peer);
        try {
            const sender = new RpcStreamSender<number>(peer, 7, 99, true, false);
            const text = sender.toRef();
            const parts = text.split(',');
            expect(parts[2]).toBe('7'); // ackPeriod
            expect(parts[3]).toBe('99'); // ackAdvance (was bufferSize before rename)
        } finally {
            hub.close();
        }
    });
});

describe('RpcStreamSender bufferSize validation', () => {
    let hub: RpcHub;
    let peer: RpcClientPeer;

    beforeEach(() => {
        hub = new RpcHub('test-hub');
        const [cc] = createMessageChannelPair();
        peer = new RpcClientPeer(hub, 'ws://test', false);
        peer.connectWith(cc);
        hub.addPeer(peer);
    });

    afterEach(() => {
        hub.close();
    });

    it('bufferSize undefined → falls back to ackAdvance (no warning)', () => {
        const sender = new RpcStreamSender<number>(
            peer, /* ackPeriod */ 5, /* ackAdvance */ 20,
        );
        expect(sender.ackAdvance).toBe(20);
        // bufferSize is the resolved, effective size — equals ackAdvance here.
        expect(sender.bufferSize).toBe(20);
    });

    it('bufferSize >= ackAdvance → accepted as-is', () => {
        const sender = new RpcStreamSender<number>(
            peer, 5, 20, true, false, () => true, false, /* bufferSize */ 100,
        );
        expect(sender.bufferSize).toBe(100);
    });

    it('bufferSize < ackAdvance → clamped up to ackAdvance (warning logged)', () => {
        // bufferSize is resolved at construction time: an under-sized request
        // is clamped up to ackAdvance and the resolved value is stored on the
        // sender. A warning is logged before clamping.
        const sender = new RpcStreamSender<number>(
            peer, 5, 20, true, false, () => true, false, /* bufferSize */ 3,
        );
        expect(sender.ackAdvance).toBe(20);
        expect(sender.bufferSize).toBe(20);
    });
});

describe('RpcStream local mode E2E (service returns RpcStream)', () => {
    let pair: TestHubPair;

    const ConfigStreamServiceDef = defineRpcService('ConfigStreamService', {
        getStream: { args: [], returns: RpcType.stream },
    });

    beforeEach(async () => {
        pair = createTestHubPair('json5np');
        await delay(10);
    });

    afterEach(() => {
        pair.serverHub.close();
        pair.clientHub.close();
    });

    it('should propagate config via toRef and consume real-time items', async () => {
        pair.serverHub.addService(ConfigStreamServiceDef, {
            getStream() {
                // eslint-disable-next-line @typescript-eslint/require-await
                async function* source() {
                    for (let i = 0; i < 20; i++) yield i;
                }
                return new RpcStream(source(), {
                    isRealTime: true,
                    ackPeriod: 5,
                    ackAdvance: 10,
                });
            },
        });

        const client = pair.clientHub.addClient<{
                getStream(): Promise<AsyncIterable<number>>;
                    }>(pair.clientPeer, ConfigStreamServiceDef);

        const stream = (await client.getStream()) as RpcStream<number>;

        // The client-side stream should have the config from the server
        expect(stream.isRealTime).toBe(true);
        expect(stream.ackPeriod).toBe(5);
        expect(stream.ackAdvance).toBe(10);

        // Real-time streams may compact the producer-side buffer before
        // anything is sent, so this only verifies the stream remains consumable.
        const items: number[] = [];
        for await (const item of stream) items.push(item);
        expect(items.length).toBeGreaterThan(0);
        expect(items).toEqual([...items].sort((a, b) => a - b));
    });

    it('should expose whenSent that resolves after stream completes', async () => {
        let streamInstance: RpcStream<number> | undefined;
        pair.serverHub.addService(ConfigStreamServiceDef, {
            getStream() {
                // eslint-disable-next-line @typescript-eslint/require-await
                async function* source() {
                    for (let i = 0; i < 5; i++) yield i;
                }
                streamInstance = new RpcStream(source(), { ackPeriod: 3, ackAdvance: 10 });
                return streamInstance;
            },
        });

        const client = pair.clientHub.addClient<{
                getStream(): Promise<AsyncIterable<number>>;
                    }>(pair.clientPeer, ConfigStreamServiceDef);

        const remoteStream = await client.getStream();

        // Consume all items
        const items: number[] = [];
        for await (const item of remoteStream) items.push(item);
        expect(items).toEqual([0, 1, 2, 3, 4]);

        // The server-side stream's whenSent should now resolve
        expect(streamInstance).toBeDefined();
        await streamInstance!.whenSent;
    });
});
