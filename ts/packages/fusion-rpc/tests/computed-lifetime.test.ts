// Regression tests for the compute-call ↔ Computed ownership rules (review findings
// I1 and I10). The server owns its inbound computed strongly until it has sent the
// invalidation; the client's outbound call must never own its computed at all.
// Both assert what GC reclaims, so they need `--expose-gc` (see vitest.config.ts).
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { AsyncContext } from '@actuallab/core';
import { Computed, ComputedState, MutableState } from '@actuallab/fusion';
import {
    RpcClientPeer,
    type RpcConnection,
    type RpcServerPeer,
    RpcType,
    createMessageChannelPair,
    defineRpcService,
} from '@actuallab/rpc';
import {
    FusionHub,
    RpcOutboundComputeCall,
    defineComputeService,
} from '../src/index.js';

const gc = (globalThis as { gc?: () => void }).gc;

function delay(ms: number): Promise<void> {
    return new Promise(r => setTimeout(r, ms));
}

async function collect(passes = 3): Promise<void> {
    for (let i = 0; i < passes; i++) {
        gc!();
        await delay(20);
    }
}

interface ComputeService {
    getValue(key: string): Promise<number>;
}

const ComputeDef = defineComputeService('Svc', { getValue: { args: [''] } });
const MutationDef = defineRpcService('Mut', {
    set: { args: ['', 0], returns: RpcType.noWait },
});

describe.skipIf(gc === undefined)('Compute call ↔ Computed lifetime (I1, I10)', () => {
    let serverHub: FusionHub;
    let clientHub: FusionHub;
    let clientPeer: RpcClientPeer;
    let serverPeer: RpcServerPeer;
    let clientConn: RpcConnection;
    const store = new Map<string, MutableState<number>>();

    function getState(key: string): MutableState<number> {
        let state = store.get(key);
        if (state === undefined) {
            state = new MutableState(0);
            store.set(key, state);
        }
        return state;
    }

    function waitForOutboundCallCount(count: number): Promise<void> {
        return vi.waitFor(async () => {
            await collect(1);
            expect(clientPeer.outboundCalls.size).toBe(count);
        }, 5000);
    }

    beforeEach(async () => {
        AsyncContext.current = undefined;
        store.clear();
        serverHub = new FusionHub('server');
        clientHub = new FusionHub('client');
        serverHub.addService(ComputeDef, {
            getValue: key => getState(key as string).use(),
        });
        serverHub.addService(MutationDef, {
            set: (key, value) => getState(key as string).set(value as number),
        });

        const [conn, serverConn] = createMessageChannelPair();
        clientConn = conn;
        clientPeer = new RpcClientPeer(clientHub, 'ws://test', false);
        clientPeer.connectWith(clientConn);
        clientHub.addPeer(clientPeer);
        serverPeer = serverHub.acceptRpcConnection(serverConn);
        await delay(20);
    });

    afterEach(() => {
        serverHub.close();
        clientHub.close();
    });

    it('I1: a server-side computed still invalidates after a GC', async () => {
        const call = clientPeer.call('Svc.getValue:2', ['x'], {
            callTypeId: 1,
            outboundCallFactory: (id, m) => new RpcOutboundComputeCall(id, m),
        }) as RpcOutboundComputeCall;
        expect(await call.result.promise).toBe(0);
        await collect();

        clientPeer.callNoWait('Mut.set:3', ['x', 42]);
        await delay(100);

        expect(call.whenInvalidated.isCompleted).toBe(true);
    });

    it('I10: a collected client computed unregisters its outbound call', async () => {
        const proxy = clientHub.addClient<ComputeService>(clientPeer, ComputeDef);

        let collectedCount = 0;
        const watcher = new FinalizationRegistry(() => {
            collectedCount++;
        });
        for (let i = 0; i < 50; i++) {
            const computed = await Computed.capture(() => proxy.getValue(`k${i}`));
            watcher.register(computed, i);
        }
        expect(clientPeer.outboundCalls.size).toBe(50);

        await collect();

        expect(collectedCount).toBeGreaterThan(40);
        expect(clientPeer.outboundCalls.size).toBeLessThan(10);
    });

    it('a loop awaiting whenInvalidated with a live signal keeps running', async () => {
        const proxy = clientHub.addClient<ComputeService>(clientPeer, ComputeDef);
        const values: number[] = [];
        const abortController = new AbortController();
        // Only the signal references this loop and the computed it waits for
        void (async signal => {
            for (let i = 0; i <= 3; i++) {
                const computed = await Computed.capture(() => proxy.getValue('loop'));
                values.push(computed.value);
                await computed.whenInvalidated(signal);
            }
        })(abortController.signal);
        await delay(50);

        for (let i = 1; i <= 3; i++) {
            await collect();
            getState('loop').set(i);
            await vi.waitFor(() => expect(values.at(-1)).toBe(i));
        }
        expect(abortController.signal.aborted).toBe(false); // Also keeps the signal alive
    });

    it('neither a wait nor a handler keeps the call', async () => {
        const proxy = clientHub.addClient<ComputeService>(clientPeer, ComputeDef);
        await (async () => {
            const computed = await Computed.capture(() => proxy.getValue('handler'));
            void computed.whenInvalidated();
            computed.onInvalidated(() => undefined);
        })();
        expect(clientPeer.outboundCalls.size).toBe(1);

        await waitForOutboundCallCount(0);
    });

    it('an unreferenced state releases the calls of its remote dependencies', async () => {
        const proxy = clientHub.addClient<ComputeService>(clientPeer, ComputeDef);
        await (async () => {
            const state = new ComputedState<number>(() => proxy.getValue('state'));
            await state.update();
        })();
        expect(clientPeer.outboundCalls.size).toBe(1);

        await waitForOutboundCallCount(0);
    });

    it('an aborted whenInvalidated does not keep the call', async () => {
        const proxy = clientHub.addClient<ComputeService>(clientPeer, ComputeDef);
        const abortController = new AbortController();
        const whenInvalidated = (async () => {
            const computed = await Computed.capture(() => proxy.getValue('aborted'));
            await computed.whenInvalidated(abortController.signal);
        })();
        await delay(50);
        await collect();
        expect(clientPeer.outboundCalls.size).toBe(1);

        abortController.abort();
        await expect(whenInvalidated).rejects.toThrow();

        await waitForOutboundCallCount(0);
    });

    it.each([0, 1])('calls released while disconnected are dropped by the server (%i kept)', async keptCount => {
        serverPeer.inboundCalls.completedCallsLimit = 1; // It must not evict compute calls
        const proxy = clientHub.addClient<ComputeService>(clientPeer, ComputeDef);
        const kept: Computed<number>[] = [];
        for (let i = 0; i < keptCount; i++)
            kept.push(await Computed.capture(() => proxy.getValue(`kept${i}`)));
        const dropped: Computed<number>[] = [];
        for (let i = 0; i < 20; i++)
            dropped.push(await Computed.capture(() => proxy.getValue(`dropped${i}`)));
        expect(serverPeer.inboundCalls.size).toBe(20 + keptCount);

        clientConn.close();
        await delay(20);
        expect(serverPeer.inboundCalls.size).toBe(20 + keptCount);
        dropped.length = 0;
        await waitForOutboundCallCount(keptCount);
        const [newClientConn, newServerConn] = createMessageChannelPair();
        serverPeer.accept(newServerConn);
        clientPeer.connectWith(newClientConn, false);
        await vi.waitFor(() => {
            const pendingCalls = [...serverPeer.inboundCalls.values()].filter(c => c.isLongLiving);
            expect(pendingCalls.length).toBe(keptCount);
        });

        for (let i = 0; i < keptCount; i++) {
            expect(kept[i].isConsistent).toBe(true);
            getState(`kept${i}`).set(1);
            await vi.waitFor(() => expect(kept[i].isConsistent).toBe(false));
        }
    });

    it('I10: a live client computed keeps its outbound call registered', async () => {
        const proxy = clientHub.addClient<ComputeService>(clientPeer, ComputeDef);
        const computed = await Computed.capture(() => proxy.getValue('kept'));

        await collect();

        expect(clientPeer.outboundCalls.size).toBe(1);
        expect(computed.isConsistent).toBe(true);

        getState('kept').set(7);
        await delay(100);

        expect(computed.isConsistent).toBe(false);
    });
});
