import { describe, it, expect, afterEach } from 'vitest';
import { PromiseSource, RetryDelaySeq } from '@actuallab/core';
import {
    RPC_CLOSE_CODE_UNSUPPORTED_FORMAT,
    RpcClientPeer,
    RpcHub,
    RpcMessageChannelConnection,
    RpcType,
    RpcWireFormatError,
    defaultTerminalErrorDetector,
    defineRpcService,
    type RpcTerminalErrorDetector,
    type WebSocketLike,
} from '../src/index.js';
import { delay } from './rpc-test-helpers.js';

const REJECTION_REASON = `Unsupported RPC wire format: 'msgpack7'`;
const ServiceDef = defineRpcService('TestService', {
    ping: { args: [''] },
    wait: { args: [''] },
    items: { args: [], returns: RpcType.stream },
});

interface TestClient {
    ping(value: string): Promise<string>;
    wait(value: string): Promise<string>;
    items(): Promise<AsyncIterable<number>>;
}

class FakeWebSocket implements WebSocketLike {
    readyState = 0;
    onopen: ((ev: unknown) => void) | null = null;
    onmessage: ((ev: { data: unknown }) => void) | null = null;
    onclose: ((ev: { code: number; reason: string }) => void) | null = null;
    onerror: ((ev: unknown) => void) | null = null;

    // Without a port, it's rejected the way the server does it: accepted, then closed
    constructor(private readonly _port?: MessagePort) {
        if (_port !== undefined)
            _port.onmessage = (ev: MessageEvent) => {
                if (this.readyState === 1)
                    this.onmessage?.({ data: ev.data });
            };
        setTimeout(() => {
            if (this.readyState !== 0)
                return;

            this.readyState = 1;
            this.onopen?.(undefined);
            if (this._port === undefined)
                setTimeout(() => this.close(RPC_CLOSE_CODE_UNSUPPORTED_FORMAT, REJECTION_REASON), 0);
        }, 0);
    }

    send(data: string): void {
        if (this.readyState === 1)
            this._port?.postMessage(data);
    }

    close(code?: number, reason?: string): void {
        if (this.readyState >= 2)
            return;

        this.readyState = 3;
        this._port?.close();
        this.onclose?.({ code: code ?? 1000, reason: reason ?? '' });
    }
}

describe('RpcClientPeer.terminalErrorDetector', () => {
    const hubs: RpcHub[] = [];

    afterEach(() => {
        for (const hub of hubs)
            hub.close();
        hubs.length = 0;
    });

    function setup(rejectCount: number, detector?: RpcTerminalErrorDetector) {
        const serverHub = new RpcHub('server-hub');
        const clientHub = new RpcHub('client-hub');
        hubs.push(serverHub, clientHub);
        if (detector !== undefined)
            clientHub.terminalErrorDetector = detector;

        const whenReleased = new PromiseSource<void>();
        const waitCalls: string[] = [];
        serverHub.addService(ServiceDef, {
            ping: (value: unknown) => value,
            wait: async (value: unknown) => {
                waitCalls.push(value as string);
                await whenReleased;
                return value;
            },
            items: () => (async function* () {
                yield 0;
                yield 1;
                await whenReleased;
                yield 2;
                yield 3;
            })(),
        });

        const tryIndexes: number[] = [];
        const delayer = clientHub.reconnectDelayer;
        delayer.delays = RetryDelaySeq.fixed(5);
        const getDelay = delayer.getDelay.bind(delayer);
        delayer.getDelay = (tryIndex, signal) => {
            tryIndexes.push(tryIndex);
            return getDelay(tryIndex, signal);
        };

        const peer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientHub.addPeer(peer);
        const rejections: string[] = [];
        peer.unsupportedFormat.add(({ reason }) => rejections.push(reason));
        const state = { rejectCount, connectCount: 0, ws: undefined as FakeWebSocket | undefined };
        peer.webSocketFactory = () => {
            state.connectCount++;
            if (state.rejectCount > 0) {
                state.rejectCount--;
                return state.ws = new FakeWebSocket();
            }

            const channel = new MessageChannel();
            serverHub.getServerPeer('server://test').accept(new RpcMessageChannelConnection(channel.port2));
            return state.ws = new FakeWebSocket(channel.port1);
        };
        const client = clientHub.addClient<TestClient>(peer, ServiceDef);
        return { clientHub, peer, client, state, rejections, tryIndexes, waitCalls, whenReleased };
    }

    it('should stop the peer on a rejected format by default', async () => {
        // arrange
        const { peer, state, rejections } = setup(1);

        // act
        peer.start();
        await peer.whenRunning;
        await delay(30);

        // assert
        expect(state.connectCount).toBe(1);
        expect(rejections).toEqual([REJECTION_REASON]);
        expect(peer.isConnected).toBe(false);
    });

    it('should complete a call made while the server rejects the format', async () => {
        // arrange
        const errors: unknown[] = [];
        const { clientHub, peer, client, state, rejections, tryIndexes } = setup(3, (_, error) => {
            errors.push(error);
            return false;
        });

        // act
        const callTask = client.ping('a');
        peer.start();
        const result = await callTask;

        // assert
        expect(result).toBe('a');
        expect(state.connectCount).toBe(4);
        expect(tryIndexes).toEqual([0, 1, 2, 3]);
        expect(rejections).toEqual([REJECTION_REASON, REJECTION_REASON, REJECTION_REASON]);
        expect(errors).toHaveLength(3);
        for (const error of errors) {
            expect(error).toBeInstanceOf(RpcWireFormatError);
            expect((error as Error).message).toBe(REJECTION_REASON);
        }
        expect(clientHub.getClientPeer('ws://test')).toBe(peer);
    });

    it('should keep a sent call and a stream while the server rejects the format', async () => {
        // arrange
        const { peer, client, state, rejections, waitCalls, whenReleased } = setup(0, () => false);
        peer.start();
        const callTask = client.wait('a');
        const items: number[] = [];
        const whenTwoItems = new PromiseSource<void>();
        const streamTask = (async () => {
            for await (const item of await client.items()) {
                items.push(item);
                if (items.length === 2)
                    whenTwoItems.resolve();
            }
        })();
        await whenTwoItems;
        expect(waitCalls).toEqual(['a']);

        // act
        state.rejectCount = 2;
        state.ws!.close(1001, 'drop');
        await delay(0);
        await peer.whenConnected();
        whenReleased.resolve();

        // assert
        expect(await callTask).toBe('a');
        await streamTask;
        expect(items).toEqual([0, 1, 2, 3]);
        expect(rejections).toHaveLength(2);
        expect(waitCalls).toEqual(['a']); // Not resent
    });

    it('should stop the peer once the detector says the error is terminal', async () => {
        // arrange
        let errorCount = 0;
        const { peer, state } = setup(10, () => ++errorCount === 3);

        // act
        peer.start();
        await peer.whenRunning;

        // assert
        expect(state.connectCount).toBe(3);
    });

    it('should use the override set on the peer', async () => {
        // arrange
        const { peer, client, state } = setup(1);
        peer.terminalErrorDetector = () => false;

        // act
        peer.start();
        const result = await client.ping('a');

        // assert
        expect(result).toBe('a');
        expect(state.connectCount).toBe(2);
    });

    it.each([['json7', 2], ['msgpack7', 1]])(
        'should let the detector decide by the format key: retry %s*', async (retriedKeyPrefix, connectCount) => {
            // arrange
            const { peer, state } = setup(1, (p, error) =>
                error instanceof RpcWireFormatError && !p.wireFormat.key.startsWith(retriedKeyPrefix));
            expect(peer.wireFormat.key).toBe('json7np');

            // act
            peer.start();
            await Promise.race([peer.whenConnected(), peer.whenRunning]);

            // assert
            expect(state.connectCount).toBe(connectCount);
            expect(peer.isConnected).toBe(connectCount === 2);
        });

    it('should let the detector stop the peer on other connection errors', async () => {
        // arrange
        const connectError = new Error('Connect failed');
        const errors: unknown[] = [];
        const { peer, rejections } = setup(0, (_, error) => {
            errors.push(error);
            return errors.length === 2;
        });
        peer.webSocketFactory = () => {
            throw connectError;
        };

        // act
        peer.start();
        await peer.whenRunning;

        // assert
        expect(errors).toEqual([connectError, connectError]);
        expect(rejections).toEqual([]);
    });

    it('should use the default detector if the custom one throws', async () => {
        // arrange
        const { peer, state } = setup(1, () => {
            throw new Error('Detector failed');
        });

        // act
        peer.start();
        await peer.whenRunning;

        // assert
        expect(state.connectCount).toBe(1);
    });

    it('should treat only a rejected format as terminal by default', () => {
        const { peer } = setup(0);
        expect(defaultTerminalErrorDetector(peer, new RpcWireFormatError())).toBe(true);
        expect(defaultTerminalErrorDetector(peer, new Error('Connection failed'))).toBe(false);
    });
});
