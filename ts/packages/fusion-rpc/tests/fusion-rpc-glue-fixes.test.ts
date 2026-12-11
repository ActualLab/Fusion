import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { AsyncContext } from '@actuallab/core';
import { Computed, MutableState } from '@actuallab/fusion';
import {
    RpcClientPeer,
    RpcServerPeer,
    RpcType,
    RpcSystemCalls,
    IncreasingSeqCompressor,
    defineRpcService,
    createMessageChannelPair,
    splitFrame,
    deserializeMessage,
    type RpcConnection,
} from '@actuallab/rpc';
import {
    FusionHub,
    RpcOutboundComputeCall,
    defineComputeService,
} from '../src/index.js';

function delay(ms: number): Promise<void> {
    return new Promise(r => setTimeout(r, ms));
}

const CounterServiceDef = defineComputeService('CounterService', {
    getCount: { args: [''] },
});
const MutationServiceDef = defineRpcService('MutationService', {
    setCount: { args: ['', 0], returns: RpcType.noWait },
});
const HangingServiceDef = defineRpcService('HangingService', {
    hang: { args: [''] },
});

interface ServerHub {
    hub: FusionHub;
    store: Map<string, MutableState<number>>;
    getCountCalls: () => number;
}

function createServerHub(): ServerHub {
    const hub = new FusionHub();
    const store = new Map<string, MutableState<number>>();
    let getCountCalls = 0;

    function getState(key: string): MutableState<number> {
        let s = store.get(key);
        if (s === undefined) {
            s = new MutableState(0);
            store.set(key, s);
        }
        return s;
    }

    hub.addService(CounterServiceDef, {
        getCount(key: unknown): number {
            getCountCalls++;
            return getState(key as string).use();
        },
    });
    hub.addService(MutationServiceDef, {
        setCount(key: unknown, value: unknown) {
            getState(key as string).set(value as number);
        },
    });
    hub.addService(HangingServiceDef, {
        hang(): Promise<number> {
            // Never resolves — exercises an in-flight regular call across reconnect.
            return new Promise<number>(() => undefined);
        },
    });

    return { hub, store, getCountCalls: () => getCountCalls };
}

// Wraps the connection's `send` and collects every call id reported in a
// `$sys.Reconnect` frame (across all completedStage groups).
function captureReconnectedIds(conn: RpcConnection): () => number[] {
    const ids: number[] = [];
    const original = conn.send.bind(conn);
    conn.send = (data: string) => {
        for (const raw of splitFrame(data)) {
            if (raw.length === 0) continue;
            const { message, args } = deserializeMessage(raw);
            if (message.Method !== RpcSystemCalls.reconnect) continue;
            const stages = args[1] as Record<string, string>;
            for (const b64 of Object.values(stages)) {
                const bytes = Uint8Array.from(atob(b64), c => c.charCodeAt(0));
                for (const id of IncreasingSeqCompressor.deserialize(bytes))
                    ids.push(id);
            }
        }
        original(data);
    };
    return () => ids;
}

describe('Fusion-over-RPC glue fixes', () => {
    let server: ServerHub;
    let clientHub: FusionHub;

    beforeEach(() => {
        AsyncContext.current = undefined;
        server = createServerHub();
        clientHub = new FusionHub('client');
    });

    afterEach(() => {
        server.hub.close();
        clientHub.close();
    });

    // I3
    it('ignores wire arguments past the declared arity of a compute method', async () => {
        const [clientConn, serverConn] = createMessageChannelPair();
        const clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientPeer.connectWith(clientConn);
        clientHub.addPeer(clientPeer);
        server.hub.acceptRpcConnection(serverConn);
        await delay(10);

        for (let i = 0; i < 5; i++) {
            const call = clientPeer.call('CounterService.getCount:2', ['x', `junk-${i}`], {
                callTypeId: 1,
                outboundCallFactory: (id, m) => new RpcOutboundComputeCall(id, m),
            }) as RpcOutboundComputeCall;
            expect(await call.result.promise).toBe(0);
        }

        expect(server.getCountCalls()).toBe(1);

        clientConn.close();
    });

    // F6
    it('reports compute calls that have their result in $sys.Reconnect and keeps them on a same-peer reconnect', async () => {
        const [clientConn1, serverConn1] = createMessageChannelPair();
        const clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientPeer.connectWith(clientConn1);
        clientHub.addPeer(clientPeer);
        const serverPeer: RpcServerPeer = server.hub.acceptRpcConnection(serverConn1);
        await delay(10);

        // A compute call that has its result: kept registered until invalidated
        const computeCall = clientPeer.call('CounterService.getCount:2', ['x'], {
            callTypeId: 1,
            outboundCallFactory: (id, m) => new RpcOutboundComputeCall(id, m),
        }) as RpcOutboundComputeCall;
        await computeCall.result.promise;

        // Regular in-flight call: server method hangs, so it never completes.
        const hangingCall = clientPeer.call('HangingService.hang:2', ['y']);
        await delay(10);
        expect(hangingCall.result.isCompleted).toBe(false);

        // Same-peer reconnect: capture the $sys.Reconnect frame the client sends.
        const [clientConn2, serverConn2] = createMessageChannelPair();
        const reportedIds = captureReconnectedIds(clientConn2);
        const serverReplies: string[] = [];
        const origSend = serverConn2.send.bind(serverConn2);
        serverConn2.send = data => { serverReplies.push(data); origSend(data); };
        serverPeer.accept(serverConn2);
        clientPeer.connectWith(clientConn2, false);
        await delay(30);

        // The reconciled path, not the blind-resend fallback: that needs the
        // client to hold the server's current handshake index, which it only has
        // if it waited for the handshake before reconciling.
        expect(serverReplies.some(f => f.includes('TooLateToReconnect'))).toBe(false);
        expect(reportedIds()).toContain(hangingCall.callId);
        expect(reportedIds()).toContain(computeCall.callId);
        // The server still knows the call, so the client keeps its result
        expect(computeCall.whenInvalidated.isCompleted).toBe(false);
        expect(clientPeer.outboundCalls.get(computeCall.callId)).toBe(computeCall);

        clientConn1.close();
        clientConn2.close();
    });

    // F8
    it('returns the same client proxy per (peer, service) and shares one RPC call across consumers', async () => {
        const [clientConn, serverConn] = createMessageChannelPair();
        const clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientPeer.connectWith(clientConn);
        clientHub.addPeer(clientPeer);
        server.hub.acceptRpcConnection(serverConn);
        await delay(10);

        const c1 = clientHub.addClient<{ getCount(key: string): Promise<number> }>(
            clientPeer, CounterServiceDef);
        const c2 = clientHub.addClient<{ getCount(key: string): Promise<number> }>(
            clientPeer, CounterServiceDef);
        expect(c1).toBe(c2);

        const [a, b] = await Promise.all([
            Computed.capture(() => c1.getCount('x')),
            Computed.capture(() => c2.getCount('x')),
        ]);
        expect(a.value).toBe(0);
        expect(b.value).toBe(0);
        // Shared key space → one computed, one server-side invocation.
        expect(a).toBe(b);
        expect(server.getCountCalls()).toBe(1);

        clientConn.close();
    });

    // F8 — a later def registered under the same service name must extend the
    // shared proxy, not silently return the first (method-less-for-the-caller)
    // one. Mirrors ts-dotnet-perf.ts splitting ITypeScriptTestComputeService
    // into a call-methods def and a stream def.
    it('extends the shared proxy when a later def adds methods under the same service name', () => {
        const clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientHub.addPeer(clientPeer);

        const callsDef = defineComputeService('SplitService', {
            Add: { args: [0, 0], callTypeId: 0 },
            GetValue: { args: [0] },
        });
        const streamDef = defineRpcService('SplitService', {
            StreamInt32: { args: [0], returns: RpcType.stream, wireArgCount: 1 },
        });

        const svc = clientHub.addClient<Record<string, unknown>>(clientPeer, callsDef);
        const streamSvc = clientHub.addClient<Record<string, unknown>>(clientPeer, streamDef);

        expect(streamSvc).toBe(svc);
        expect(typeof svc['Add']).toBe('function');
        expect(typeof svc['GetValue']).toBe('function');
        expect(typeof svc['StreamInt32']).toBe('function');
        expect(typeof streamSvc['StreamInt32']).toBe('function');
    });

    it('throws on a conflicting re-registration of a method under the same service name', () => {
        const clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientHub.addPeer(clientPeer);

        const computeDef = defineComputeService('ConflictService', { Value: { args: [0] } });
        const rpcDef = defineRpcService('ConflictService', { Value: { args: [0] } });

        clientHub.addClient(clientPeer, computeDef);
        expect(() => clientHub.addClient(clientPeer, rpcDef)).toThrow(/conflicting definition/);
    });

    it('leaves the shared proxy unchanged when a partially conflicting def is rejected', () => {
        const clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientHub.addPeer(clientPeer);

        const baseDef = defineComputeService('PartialService', { Value: { args: [0] } });
        const badDef = defineRpcService('PartialService', {
            Extra: { args: [0] },
            Value: { args: [0] },
        });
        const goodDef = defineRpcService('PartialService', { Extra: { args: [0] } });

        const svc = clientHub.addClient<Record<string, unknown>>(clientPeer, baseDef);
        expect(() => clientHub.addClient(clientPeer, badDef)).toThrow(/conflicting definition/);
        expect(svc['Extra']).toBeUndefined();

        const extended = clientHub.addClient<Record<string, unknown>>(clientPeer, goodDef);
        expect(extended).toBe(svc);
        expect(typeof svc['Extra']).toBe('function');
        expect(typeof svc['Value']).toBe('function');
    });

    it('mints distinct proxies for different peers', async () => {
        const [clientConnA, serverConnA] = createMessageChannelPair();
        const [clientConnB, serverConnB] = createMessageChannelPair();
        const peerA = new RpcClientPeer(clientHub, 'ws://a', false);
        const peerB = new RpcClientPeer(clientHub, 'ws://b', false);
        peerA.connectWith(clientConnA);
        peerB.connectWith(clientConnB);
        clientHub.addPeer(peerA);
        clientHub.addPeer(peerB);
        server.hub.acceptRpcConnection(serverConnA);
        server.hub.acceptRpcConnection(serverConnB);
        await delay(10);

        const cA = clientHub.addClient(peerA, CounterServiceDef);
        const cB = clientHub.addClient(peerB, CounterServiceDef);
        expect(cA).not.toBe(cB);

        clientConnA.close();
        clientConnB.close();
    });
});
