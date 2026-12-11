// What happens to compute calls across a reconnect - the .NET client's contract
// (RpcOutboundCallTracker.Reconnect + RpcOutboundComputeCall.GetReconnectStage):
// - same peer: a call the server still knows keeps its result, and the server keeps
//   tracking its invalidation; a call it doesn't know is invalidated (has a result) or resent;
// - a different peer: every call with a result is invalidated, every in-flight one is resent.
import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { AsyncContext, PromiseSource } from '@actuallab/core';
import { Computed, MutableState } from '@actuallab/fusion';
import {
    IncreasingSeqCompressor,
    RpcClientPeer,
    RpcServerPeer,
    RpcSystemCalls,
    defineRpcService,
    createMessageChannelPair,
    type RpcMessageChannelConnection,
} from '@actuallab/rpc';
import { FusionHub, defineComputeService } from '../src/index.js';

function delay(ms: number): Promise<void> {
    return new Promise(r => setTimeout(r, ms));
}

interface ICounterService {
    getCount(key: string): Promise<number>;
    getGated(key: string): Promise<number>;
}

const CounterServiceDef = defineComputeService('CounterService', {
    getCount: { args: [''] },
    getGated: { args: [''] },
});
const GatedRpcServiceDef = defineRpcService('GatedRpcService', {
    run: { args: [''] },
});

interface TestServer {
    hub: FusionHub;
    state(key: string): MutableState<number>;
    invocations(key: string): number;
    gate: PromiseSource<void>;
}

function createServer(): TestServer {
    const hub = new FusionHub();
    const states = new Map<string, MutableState<number>>();
    const invocations = new Map<string, number>();
    const server: TestServer = {
        hub,
        state(key) {
            let s = states.get(key);
            if (s === undefined) {
                s = new MutableState(0);
                states.set(key, s);
            }
            return s;
        },
        invocations: key => invocations.get(key) ?? 0,
        gate: new PromiseSource<void>(),
    };
    const countInvocation = (key: string) => invocations.set(key, server.invocations(key) + 1);
    hub.addService(CounterServiceDef, {
        getCount(key: unknown): number {
            countInvocation(key as string);
            return server.state(key as string).use();
        },
        async getGated(key: unknown): Promise<number> {
            countInvocation(key as string);
            const value = server.state(key as string).use();
            await server.gate.promise;
            return value;
        },
    });
    hub.addService(GatedRpcServiceDef, {
        async run(key: unknown): Promise<string> {
            countInvocation(`run:${key as string}`);
            await server.gate.promise;
            return key as string;
        },
    });
    return server;
}

describe('Compute calls across a reconnect', () => {
    let server: TestServer;
    let clientHub: FusionHub;
    let clientPeer: RpcClientPeer;
    let serverPeer: RpcServerPeer;
    let clientConn: RpcMessageChannelConnection;
    let serverConn: RpcMessageChannelConnection;
    let client: ICounterService;

    beforeEach(async () => {
        AsyncContext.current = undefined;
        server = createServer();
        clientHub = new FusionHub('client');
        [clientConn, serverConn] = createMessageChannelPair();
        clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientPeer.connectWith(clientConn);
        clientHub.addPeer(clientPeer);
        serverPeer = server.hub.acceptRpcConnection(serverConn);
        client = clientHub.addClient<ICounterService>(clientPeer, CounterServiceDef);
        await delay(10);
    });

    afterEach(() => {
        server.gate.resolve();
        clientConn.close();
        serverConn.close();
        server.hub.close();
        clientHub.close();
    });

    async function disconnect(): Promise<void> {
        clientConn.close();
        serverConn.close();
        await delay(10);
    }

    async function reconnect(
        toServer: TestServer = server,
        beforeConnect?: (clientConn: RpcMessageChannelConnection) => void,
    ): Promise<void> {
        [clientConn, serverConn] = createMessageChannelPair();
        beforeConnect?.(clientConn);
        if (toServer === server) {
            serverPeer.accept(serverConn);
            clientPeer.connectWith(clientConn, false);
        } else {
            toServer.hub.acceptRpcConnection(serverConn);
            clientPeer.connectWith(clientConn, true);
        }
        await delay(30);
    }

    it('keeps a result across a same-peer reconnect, and gets its invalidation later', async () => {
        const computed = await Computed.capture(() => client.getCount('x'));
        expect(computed.value).toBe(0);

        await disconnect();
        await reconnect();

        expect(computed.isConsistent).toBe(true);
        const again = await Computed.capture(() => client.getCount('x'));
        expect(again).toBe(computed);
        expect(server.invocations('x')).toBe(1);

        // The server still tracks the call, so its invalidation arrives over the new connection
        server.state('x').set(1);
        await Promise.race([computed.whenInvalidated(), delay(1_000)]);
        expect(computed.isConsistent).toBe(false);
        const updated = await Computed.capture(() => client.getCount('x'));
        expect(updated.value).toBe(1);
        expect(server.invocations('x')).toBe(2);
    });

    it('invalidates a result the server invalidated during the outage', async () => {
        const computed = await Computed.capture(() => client.getCount('x'));
        await disconnect();

        // The invalidation the server sends now is lost, but it forgets the call
        server.state('x').set(1);
        await delay(10);
        expect(computed.isConsistent).toBe(true);

        await reconnect();
        expect(computed.isConsistent).toBe(false);
        const updated = await Computed.capture(() => client.getCount('x'));
        expect(updated.value).toBe(1);
    });

    it('invalidates every result on a reconnect to a different peer', async () => {
        const computed = await Computed.capture(() => client.getCount('x'));
        await disconnect();

        const otherServer = createServer();
        otherServer.state('x').set(42);
        try {
            await reconnect(otherServer);
            expect(computed.isConsistent).toBe(false);
            const updated = await Computed.capture(() => client.getCount('x'));
            expect(updated.value).toBe(42);
            expect(otherServer.invocations('x')).toBe(1);
        } finally {
            otherServer.hub.close();
        }
    });

    it('does not resend an in-flight call the server still runs after a same-peer reconnect', async () => {
        const computedTask = Computed.capture(() => client.getGated('x'));
        await delay(10);
        expect(server.invocations('x')).toBe(1);

        await disconnect();
        await reconnect();
        server.gate.resolve();

        const computed = await computedTask;
        expect(computed.value).toBe(0);
        expect(server.invocations('x')).toBe(1);

        // The server tracks the invalidation of the call it completed after the reconnect
        server.state('x').set(1);
        await Promise.race([computed.whenInvalidated(), delay(1_000)]);
        expect(computed.isConsistent).toBe(false);
    });

    it('resends an in-flight call on a reconnect to a different peer', async () => {
        const computedTask = Computed.capture(() => client.getGated('x'));
        await delay(10);
        await disconnect();

        const otherServer = createServer();
        otherServer.state('x').set(42);
        otherServer.gate.resolve();
        try {
            await reconnect(otherServer);
            const computed = await computedTask;
            expect(computed.value).toBe(42);
            expect(computed.isConsistent).toBe(true);
            expect(otherServer.invocations('x')).toBe(1);
        } finally {
            otherServer.hub.close();
        }
    });

    it('invalidates and refetches a result when the server rejects $sys.Reconnect', async () => {
        const computed = await Computed.capture(() => client.getCount('x'));
        await disconnect();

        serverPeer.tryClaimReconnect = () => false; // The server replies TooLateToReconnect
        await reconnect();

        expect(computed.isConsistent).toBe(false);
        const updated = await Computed.capture(() => client.getCount('x'));
        expect(updated).not.toBe(computed);
        expect(updated.isConsistent).toBe(true);
        expect(updated.value).toBe(0);
    });

    it('drops a call invalidated while $sys.Reconnect is in flight instead of resending it', async () => {
        const computed = await Computed.capture(() => client.getCount('x'));
        const call = [...clientPeer.outboundCalls.values()][0];
        await disconnect();

        let release = (): void => undefined;
        let sentFrames: string[] = [];
        await reconnect(server, conn => ({ release, sentFrames } = holdReconnectFrames(conn)));

        // The server is connected, so its invalidation arrives before its $sys.Reconnect reply
        server.state('x').set(1);
        await delay(20);
        expect(computed.isConsistent).toBe(false);
        expect(clientPeer.outboundCalls.get(call.callId)).toBeUndefined();

        sentFrames.length = 0;
        release();
        await delay(20);
        expect(sentFrames.filter(f => f.includes('getCount'))).toEqual([]);
        expect(server.invocations('x')).toBe(1);
    });

    it('keeps results when the connection drops while $sys.Reconnect is in flight', async () => {
        const computed = await Computed.capture(() => client.getCount('x'));
        await disconnect();

        await reconnect(server, conn => holdReconnectFrames(conn));
        await disconnect();
        expect(computed.isConsistent).toBe(true);

        await reconnect();
        expect(computed.isConsistent).toBe(true);
        server.state('x').set(1);
        await Promise.race([computed.whenInvalidated(), delay(1_000)]);
        expect(computed.isConsistent).toBe(false);
        expect(server.invocations('x')).toBe(1);
    });

    it('does not resend a regular call that completed while $sys.Reconnect was in flight', async () => {
        const call = clientPeer.call('GatedRpcService.run:2', ['y']);
        await delay(10);
        expect(server.invocations('run:y')).toBe(1);
        await disconnect();

        let release = (): void => undefined;
        let sentFrames: string[] = [];
        await reconnect(server, conn => ({ release, sentFrames } = holdReconnectFrames(conn)));

        // The result arrives over the new connection before the $sys.Reconnect reply
        server.gate.resolve();
        await delay(20);
        expect(await call.result.promise).toBe('y');

        // The reply then lists the call as unknown
        serverPeer.inboundCalls.remove(call.callId);
        sentFrames.length = 0;
        release();
        await delay(20);
        expect(sentFrames.filter(f => f.includes('GatedRpcService'))).toEqual([]);
        expect(server.invocations('run:y')).toBe(1);
    });

    it('handles every call as unknown when the $sys.Reconnect reply times out', async () => {
        const computed = await Computed.capture(() => client.getCount('x'));
        await disconnect();

        clientPeer.reconnectCallTimeoutMs = 50;
        await reconnect(server, conn => holdReconnectFrames(conn));
        await delay(100);

        expect(computed.isConsistent).toBe(false);
        const updated = await Computed.capture(() => client.getCount('x'));
        expect(updated.isConsistent).toBe(true);
        expect(updated.value).toBe(0);
    });

    it('answers a well-formed $sys.Reconnect with the unknown call ids', () => {
        expect(handleReconnect({ '1': callIdsBase64([1_000]) })).toEqual(['ok']);
    });

    it.each([
        ['not an object', 'garbage'],
        ['a binary value', new Uint8Array(0)],
        ['an array', []],
        ['not call id bytes', { '1': 42 }],
        ['a stage key with trailing junk', { '1junk': callIdsBase64([1_000]) }],
        ['an empty stage key', { '': callIdsBase64([1_000]) }],
        ['a negative stage key', { '-1': callIdsBase64([1_000]) }],
        ['a fractional stage key', { '1.5': callIdsBase64([1_000]) }],
    ])('answers a malformed $sys.Reconnect (%s) with an error, not with "all known"', (_, stages) => {
        expect(handleReconnect(stages)).toEqual(['error']);
    });

    function handleReconnect(stages: unknown): string[] {
        const replies: string[] = [];
        const sender = server.hub.systemCallSender;
        sender.ok = () => replies.push('ok');
        sender.error = () => replies.push('error');
        server.hub.systemCallHandler.handle(
            { Method: RpcSystemCalls.reconnect, RelatedId: 1 },
            [serverPeer.ownHandshakeIndex, stages],
            serverPeer);
        return replies;
    }
});

function callIdsBase64(ids: number[]): string {
    return btoa(String.fromCharCode(...IncreasingSeqCompressor.serialize(ids)));
}

// Holds back the `$sys.Reconnect` frames `conn` sends until `release` is called
function holdReconnectFrames(conn: RpcMessageChannelConnection): {
    release: () => void;
    sentFrames: string[];
} {
    const send = conn.send.bind(conn);
    const heldFrames: string[] = [];
    const sentFrames: string[] = [];
    conn.send = data => {
        if (data.includes(RpcSystemCalls.reconnect)) {
            heldFrames.push(data);
            return;
        }

        sentFrames.push(data);
        send(data);
    };
    const release = (): void => {
        for (const frame of heldFrames.splice(0))
            send(frame);
    };
    return { release, sentFrames };
}
