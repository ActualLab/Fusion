/**
 * Cross-language E2E test script — TypeScript RPC client ↔ .NET RPC server.
 *
 * Invoked by TypeScriptRpcE2ETest.cs via: npx tsx ts/e2e/ts-dotnet-e2e.ts <scenario>
 * Environment: RPC_SERVER_URL=ws://localhost:<port>/rpc/ws
 *
 * Wire method naming: "ServiceName.MethodName:wireArgCount"
 * wireArgCount = args.length + 1 (CancellationToken slot) by default,
 * override with argCount for methods without CT.
 */

import WebSocket from 'ws';
import {
    RpcClientPeer,
    RpcError,
    RpcRefBuilder,
    RpcStream,
    RpcSystemCalls,
    defineRpcService,
    type RpcConnectionState,
    type RpcStreamOptions,
    type RpcStreamSource,
    type WebSocketLike,
} from '@actuallab/rpc';
import { Computed, ComputedState, FixedDelayer } from '@actuallab/fusion';
import {
    FusionHub,
    defineComputeService,
} from '@actuallab/fusion-rpc';
import { RetryDelaySeq } from '@actuallab/core';
import {
    TypeScriptTestComputeServiceDef as TestComputeServiceDef,
    TypeScriptTestServiceDef as TestServiceDef,
    type ITypeScriptTestComputeService,
    type ITypeScriptTestService,
} from './contracts.generated.js';

// RpcConnectionState.Connected — inlined to avoid `verbatimModuleSyntax`
// restriction on cross-package `const enum` imports.
const RPC_CONNECTED = 2 as RpcConnectionState;

const serverUrlEnv = process.env['RPC_SERVER_URL'];
if (!serverUrlEnv) {
    console.error('RPC_SERVER_URL not set');
    process.exit(1);
}
const serverUrl: string = serverUrlEnv;

const rpcFormat = process.env['RPC_FORMAT'] ?? 'json7np';
const scenario = process.argv[2] ?? 'all';

// ---------------------------------------------------------------------------
// Service definitions — using defineRpcService with overload support.
// ITypeScriptTestService & ITypeScriptTestComputeService ones are generated from the .NET
// contracts into contracts.generated.ts, see RpcTypeScriptGeneratorTest.
// ---------------------------------------------------------------------------

// Disconnect/Reconnect lifecycle matrix services — mirrors .NET pure-process tests
// (FusionRpcReconnectionMatrixTest, RpcReconnectionMatrixTest).
interface IReconnectMatrixTester {
  Compute(callKey: number, delay: number, invalidationDelay: number): Promise<number>;
  GetComputeInvocationCount(callKey: number): Promise<number>;
  GetInvalidationCount(callKey: number): Promise<number>;
  Invalidate(callKey: number): Promise<boolean>;
}
interface IReconnectMatrixRpcTester {
  Rpc(callKey: number, delay: number): Promise<number>;
  GetInvocationCount(callKey: number): Promise<number>;
}

const MatrixComputeDef = defineComputeService('IReconnectMatrixTester', {
    Compute: { args: [0, 0, 0] },
    GetComputeInvocationCount: { args: [0], callTypeId: 0 },
    GetInvalidationCount: { args: [0], callTypeId: 0 },
    Invalidate: { args: [0], callTypeId: 0 },
});
const MatrixRpcDef = defineRpcService('IReconnectMatrixRpcTester', {
    Rpc: { args: [0, 0] },
    GetInvocationCount: { args: [0] },
});

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

function assert(condition: boolean, label: string): void {
    if (condition)
        return;

    if (rpcTrace.length !== 0)
        console.error(`RPC trace:\n  ${rpcTrace.join('\n  ')}`);
    throw new Error(`Assertion failed: ${label}`);
}

// What the peer sent and received, printed when an assertion fails.
const rpcTrace: string[] = [];

function traceRpc(hub: FusionHub, peer: RpcClientPeer): void {
    const startedAt = performance.now();
    const add = (line: string): void => {
        rpcTrace.push(`${(performance.now() - startedAt).toFixed(0).padStart(5)}ms ${line}`);
    };
    const handler = hub.systemCallHandler;
    const handle = handler.handle.bind(handler);
    handler.handle = (message, args, p) => {
        add(`<- ${message.Method}#${message.RelatedId ?? 0} ${formatArgs(args)}`);
        handle(message, args, p);
    };
    const sender = hub.systemCallSender;
    const cancel = sender.cancel.bind(sender);
    sender.cancel = (conn, wireFormat, relatedId) => {
        add(`-> ${RpcSystemCalls.cancel}#${relatedId}`);
        cancel(conn, wireFormat, relatedId);
    };
    const call = peer.call.bind(peer);
    peer.call = (method, args, options) => {
        const outboundCall = call(method, args, options);
        add(`-> ${method}#${outboundCall.callId} ${formatArgs(args ?? [])}`);
        return outboundCall;
    };
    peer.connectionStateChanged.add(state => {
        const calls = [...peer.outboundCalls.values()]
            .map(c => `#${c.callId}:${c.method}@${c.completedStage}`)
            .join(', ');
        add(`state=${state} calls=[${calls}]`);
    });
}

function formatArgs(args: unknown[]): string {
    return JSON.stringify(args, (_, value: unknown): unknown => {
        if (value instanceof Uint8Array)
            return `bin[${[...value].join(',')}]`;
        if (value instanceof Map)
            return Object.fromEntries(value as Map<unknown, unknown>);

        return value;
    });
}

function timeout(ms: number, label: string): Promise<never> {
    return new Promise((_, reject) =>
        setTimeout(() => reject(new Error(label)), ms),
    );
}

function delay(ms: number): Promise<void> {
    return new Promise((r) => setTimeout(r, ms));
}

/** Resolve on the NEXT transition into `Connected`, ignoring the current
 *  state — mirrors the old `peer.connected` event semantics. */
function whenNextConnected(peer: RpcClientPeer): Promise<void> {
    return new Promise<void>((resolve) => {
        const handler = (state: RpcConnectionState): void => {
            if (state !== RPC_CONNECTED) return;
            peer.connectionStateChanged.remove(handler);
            resolve();
        };
        peer.connectionStateChanged.add(handler);
    });
}

// ---------------------------------------------------------------------------
// Main
// ---------------------------------------------------------------------------

async function run(): Promise<void> {
    console.log(`  format: ${rpcFormat}`);
    const hub = new FusionHub();
    // Bake the serialization format into the URL via ?f=... so the peer ctor
    // picks it up. Pass `mustStart=false` — we need to set webSocketFactory first.
    const peer = new RpcClientPeer(hub, RpcRefBuilder.forClient(serverUrl, rpcFormat), false);

    // wsFactory: create ws WebSocket (Node.js)
    peer.webSocketFactory = (url: string) => new WebSocket(url) as unknown as WebSocketLike;

    // Start connection loop with handshake exchange
    peer.start();
    const runPromise = peer.whenRunning;

    // Wait for connection + handshake
    await Promise.race([
        peer.whenConnected(),
        timeout(10_000, 'Connection timeout'),
    ]);

    // Small delay for handshake exchange to complete
    await delay(100);

    try {
        if (scenario === 'basic-types' || scenario === 'all')
            await testBasicTypes(hub, peer);
        if (scenario === 'error-propagation' || scenario === 'all')
            await testErrorPropagation(hub, peer);
        if (scenario === 'overload-resolution' || scenario === 'all')
            await testOverloadResolution(hub, peer);
        if (scenario === 'compute-invalidation' || scenario === 'all')
            await testComputeInvalidation(hub, peer);
        if (scenario === 'auto-reconnect' || scenario === 'all')
            await testAutoReconnect(hub, peer);
        if (scenario === 'reconnect-no-duplicate' || scenario === 'all')
            await testReconnectNoDuplicate(hub, peer);
        if (scenario === 'stream-no-reconnect' || scenario === 'all')
            await testStreamNoReconnect(hub, peer);
        if (scenario === 'stream-unwritable-item' || scenario === 'all')
            await testStreamUnwritableItem(hub, peer);
        if (scenario === 'server-stream-pump' || scenario === 'all')
            await testServerStreamPump(hub, peer);
        if (scenario === 'client-stream-pump' || scenario === 'all')
            await testClientStreamPump(hub, peer);
        if (scenario === 'reconnection-torture')
            await testReconnectionTorture(hub, peer);
        if (scenario === 'server-restart')
            await testServerRestart(hub, peer);
        if (scenario.startsWith('reconnect-matrix:'))
            await testReconnectMatrix(hub, peer, scenario.substring('reconnect-matrix:'.length));

        console.log('ALL TESTS PASSED');
    } finally {
        peer.close();
        await runPromise?.catch(() => { /* noop */ });
        // Give a moment for cleanup
        await delay(50);
    }
}

// ---------------------------------------------------------------------------
// Test: basic-types — using typed client proxy with clean method names
// ---------------------------------------------------------------------------

async function testBasicTypes(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestService>(peer, TestServiceDef);

    // Add(3, 5) → 8 (2-arg overload)
    const r1 = await svc.Add(3, 5);
    assert(r1 === 8, `Add(3,5) expected 8, got ${r1}`);

    // Add(-1, 1) → 0
    const r2 = await svc.Add(-1, 1);
    assert(r2 === 0, `Add(-1,1) expected 0, got ${r2}`);

    // Greet("World") → "Hello, World!"
    const r3 = await svc.Greet('World');
    assert(r3 === 'Hello, World!', `Greet expected "Hello, World!", got "${r3}"`);

    // Negate(true) → false
    const r4 = await svc.Negate(true);
    assert(!r4, `Negate(true) expected false, got ${r4}`);

    // Divide(10, 3) → ≈3.333
    const r5 = (await svc.Divide(10.0, 3.0));
    assert(Math.abs(r5 - 10 / 3) < 0.001, `Divide(10,3) expected ≈3.333, got ${r5}`);

    // Echo(null) → null
    // eslint-disable-next-line @typescript-eslint/no-explicit-any, @typescript-eslint/no-unsafe-argument
    const r6 = await svc.Echo(null as any);
    assert(r6 === null, `Echo(null) expected null, got ${r6}`);

    // Echo("test") → "test"
    const r7 = await svc.Echo('test');
    assert(r7 === 'test', `Echo("test") expected "test", got "${r7}"`);

    console.log('  basic-types: PASSED');
}

// ---------------------------------------------------------------------------
// Test: error-propagation — .NET server throws, TS client surfaces RpcError
// with both the original message and the .NET exception type name.
// ---------------------------------------------------------------------------

async function testErrorPropagation(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestService>(peer, TestServiceDef);
    const message = 'boom from .NET';
    const expectedTypeName = 'System.InvalidOperationException';

    let caught: unknown = null;
    try {
        await svc.Throw(message);
    } catch (e) {
        caught = e;
    }
    assert(caught !== null, 'svc.Throw() should have rejected');
    assert(caught instanceof RpcError,
        `Expected RpcError, got ${(caught as { constructor?: { name?: string } } | null)?.constructor?.name ?? typeof caught}`);
    const err = caught as RpcError;
    assert(err.message === message,
        `Expected message "${message}", got "${err.message}"`);
    assert(err.typeName === expectedTypeName,
        `Expected typeName "${expectedTypeName}", got "${err.typeName}"`);

    console.log('  error-propagation: PASSED');
}

// ---------------------------------------------------------------------------
// Test: overload-resolution — Add(a,b) vs Add(a,b,c)
// ---------------------------------------------------------------------------

async function testOverloadResolution(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestService>(peer, TestServiceDef);

    // 2-arg overload: Add(3, 5) → wire "ITypeScriptTestService.Add:2" → 8
    const r1 = await svc.Add(3, 5);
    assert(r1 === 8, `Add(3,5) expected 8, got ${r1}`);

    // 3-arg overload: Add(1, 2, 3) → wire "ITypeScriptTestService.Add:3" → 6
    const r2 = await svc.Add(1, 2, 3);
    assert(r2 === 6, `Add(1,2,3) expected 6, got ${r2}`);

    // Verify overloads produce different results for same first two args
    const r3 = await svc.Add(10, 20);
    assert(r3 === 30, `Add(10,20) expected 30, got ${r3}`);

    const r4 = await svc.Add(10, 20, 30);
    assert(r4 === 60, `Add(10,20,30) expected 60, got ${r4}`);

    console.log('  overload-resolution: PASSED');
}

// ---------------------------------------------------------------------------
// Test: compute-invalidation — uses Computed.capture() for clean invalidation tracking
// ---------------------------------------------------------------------------

async function testComputeInvalidation(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestComputeService>(peer, TestComputeServiceDef);

    // 1. Set counter — regular call (non-compute, non-noWait)
    await svc.Set('myKey', 42);

    // 2. Capture the Computed backing GetCounter("myKey")
    const captured = await Computed.capture(() => svc.GetCounter('myKey'));
    assert(captured.value === 42, `GetCounter after Set expected 42, got ${captured.value}`);

    // 3. Increment — triggers server-side invalidation
    await svc.Increment('myKey');

    // 4. Wait for invalidation
    await Promise.race([
        captured.whenInvalidated(),
        timeout(5_000, 'Invalidation timeout — $sys-c.Invalidate not received'),
    ]);

    // 5. Re-fetch after invalidation
    const captured2 = await Computed.capture(() => svc.GetCounter('myKey'));
    assert(captured2.value === 43, `GetCounter after Increment expected 43, got ${captured2.value}`);

    console.log('  compute-invalidation: PASSED');
}

// ---------------------------------------------------------------------------
// Test: stream-no-reconnect — AllowReconnect=false stream fails on disconnect
// ---------------------------------------------------------------------------

async function testStreamNoReconnect(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestComputeService>(peer, TestComputeServiceDef);

    // 1. Verify normal stream works
    const normalStream = await svc.StreamInt32(5);
    const normalItems: number[] = [];
    for await (const item of normalStream) normalItems.push(item);
    assert(normalItems.length === 5, `StreamInt32(5) expected 5 items, got ${normalItems.length}`);
    assert(normalItems[4] === 4, `StreamInt32(5) last item expected 4, got ${normalItems[4]}`);

    // 2. Verify AllowReconnect=false stream works when connection is stable
    const stableStream = await svc.StreamInt32NoReconnect(5);
    const stableItems: number[] = [];
    for await (const item of stableStream) stableItems.push(item);
    assert(stableItems.length === 5, `StreamInt32NoReconnect(5) expected 5 items, got ${stableItems.length}`);

    // 3. Start a large AllowReconnect=false stream, then disconnect mid-stream
    const stream = await svc.StreamInt32NoReconnect(100_000);
    const items: number[] = [];
    let gotError = false;

    // Set up reconnection waiter
    const reconnectPromise = whenNextConnected(peer);

    // Disconnect after a short delay to ensure some items arrive
    setTimeout(() => peer.connection?.close(), 50);

    try {
        for await (const item of stream) {
            items.push(item);
        }
    } catch (e) {
        gotError = true;
        assert(
            (e as Error).message.includes('disconnected'),
            `Expected disconnect error, got: ${(e as Error).message}`,
        );
    }

    assert(gotError, 'AllowReconnect=false stream should have thrown on disconnect');
    assert(items.length > 0, 'Should have received some items before disconnect');
    assert(items.length < 100_000, `Should not have received all items (got ${items.length})`);

    // 4. Wait for auto-reconnection so the peer is ready for further tests
    await Promise.race([reconnectPromise, timeout(10_000, 'Auto-reconnection timeout')]);
    await delay(200);

    console.log(`  stream-no-reconnect: PASSED (received ${items.length} items before disconnect)`);
}

// ---------------------------------------------------------------------------
// Test: stream-unwritable-item — a stream item the server can't serialize fails the stream
// ---------------------------------------------------------------------------

async function testStreamUnwritableItem(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestComputeService>(peer, TestComputeServiceDef);

    // Items 0 and 1 serialize fine, item 2 throws while being serialized.
    // The server may batch them, so items 0 and 1 may fail along with it.
    const stream = await svc.StreamUnwritable(5);
    const items: unknown[] = [];
    const whenConsumed = (async () => {
        for await (const item of stream)
            items.push(item);
    })();
    // Without the server-side fix the client asks for item 2 again and again, so the stream never ends
    const result = await Promise.race([
        whenConsumed.then(() => 'completed', () => 'failed'),
        delay(10_000).then(() => 'timeout'),
    ]);

    assert(result === 'failed', `StreamUnwritable(5) expected to fail, got: ${result}`);
    assert(items.length <= 2, `StreamUnwritable(5) expected at most 2 items before the failure, got ${items.length}`);

    console.log('  stream-unwritable-item: PASSED');
}

// ---------------------------------------------------------------------------
// Test: server-stream-pump — .NET sender, TypeScript receiver
// ---------------------------------------------------------------------------

async function consume(stream: RpcStream<number>): Promise<string> {
    const items: number[] = [];
    let error = '';
    try {
        for await (const item of stream)
            items.push(item);
    } catch (e) {
        error = (e as Error).message;
    }
    return `${items.join(',')}|${error}`;
}

async function reconnect(peer: RpcClientPeer): Promise<void> {
    const whenConnected = whenNextConnected(peer);
    peer.connection?.close();
    await Promise.race([whenConnected, timeout(10_000, 'Auto-reconnection timeout')]);
}

async function testServerStreamPump(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestService>(peer, TestServiceDef);
    peer.hub.reconnectDelayer.delays = RetryDelaySeq.fixed(200);
    const pumpTimeout = (label: string): Promise<never> => timeout(5_000, `Timeout: ${label}`);

    // 1. An error of the source reaches the consumer
    for (const isRealTime of [false, true])
        for (const [count, expected] of [[0, ''], [3, '0,1,2']] as const) {
            const result = await Promise.race([
                consume(await svc.StreamThenThrow(count, isRealTime)),
                pumpTimeout('StreamThenThrow'),
            ]);
            assert(result === `${expected}|The source failed.`,
                `StreamThenThrow(${count}, ${isRealTime}) returned '${result}'`);
        }

    // 2. Items sent while there is no connection are resent, even though the source has nothing else
    const key = `${Date.now()}`;
    const iterator = (await svc.StreamPushed(key))[Symbol.asyncIterator]();
    await svc.PushToStream(key, [0], 0);
    const first = await Promise.race([iterator.next(), pumpTimeout('the first item')]);
    assert(first.value === 0, `StreamPushed: expected 0, got ${first.value}`);
    for (let i = 1; i < 7; i += 2) {
        await svc.PushToStream(key, [i, i + 1], 50);
        await reconnect(peer);
        for (const expected of [i, i + 1]) {
            const next = await Promise.race([iterator.next(), pumpTimeout(`item ${expected}`)]);
            assert(next.value === expected, `StreamPushed: expected ${expected}, got ${next.value}`);
        }
    }

    // 3. The pending source stops once the consumer is done
    assert(!await svc.IsPushedStreamStopped(key), 'The source must not stop before the consumer does');
    await iterator.return?.();
    let isStopped = false;
    for (let i = 0; i < 50 && !isStopped; i++) {
        await delay(50);
        isStopped = await svc.IsPushedStreamStopped(key);
    }
    assert(isStopped, 'The source must stop once the consumer is done');

    console.log('  server-stream-pump: PASSED');
}

// ---------------------------------------------------------------------------
// Test: client-stream-pump — TypeScript sender, .NET receiver
// ---------------------------------------------------------------------------

async function testClientStreamPump(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestService>(peer, TestServiceDef);
    peer.hub.reconnectDelayer.delays = RetryDelaySeq.fixed(200);

    const upload = async (
        source: RpcStreamSource<number>, delayMs = 0, options?: RpcStreamOptions<number>,
    ): Promise<string> => {
        const ref = new RpcStream<number>(source, options).toRef(peer) as RpcStream<number>;
        return Promise.race([svc.ConsumeStream(ref, delayMs), timeout(10_000, 'Timeout: ConsumeStream')]);
    };
    const count = 300;
    const range = [...Array(count).keys()].join(',');

    async function* counter(error?: string): AsyncGenerator<number> {
        for (let i = 0; i < count; i++) {
            yield i;

            if (i % 50 === 0)
                await delay(1);
        }
        if (error !== undefined)
            throw new Error(error);
    }

    // 1. Regular completion and errors of the source
    const completed = await upload(counter());
    assert(completed === `${range}|`, `Expected all items, got '${completed}'`);
    const failed = await upload(counter('The source failed.'));
    assert(failed === `${range}|Error: The source failed.`, `Expected all items and an error, got '${failed}'`);
    const failedAtOnce = await upload(() => {
        throw new Error('The factory failed.');
    });
    assert(failedAtOnce === '|Error: The factory failed.', `Expected the factory's error, got '${failedAtOnce}'`);

    // 2. Items sent while there is no connection are resent, even though the source has nothing else
    let resolveDone: () => void = () => undefined;
    const whenDone = new Promise<void>(resolve => { resolveDone = resolve; });
    let resolveLost: () => void = () => undefined;
    const whenLost = new Promise<void>(resolve => { resolveLost = resolve; });
    async function* gated(): AsyncGenerator<number> {
        yield 0;

        await whenLost;
        yield 1;
        yield 2;

        await whenDone;
    }
    const whenGated = upload(gated());
    await delay(200);
    const whenReconnected = reconnect(peer);
    await delay(50);
    resolveLost();
    await whenReconnected;
    await delay(200);
    resolveDone();
    const gatedResult = await whenGated;
    assert(gatedResult === '0,1,2|', `Expected '0,1,2|', got '${gatedResult}'`);

    // 3. A slow consumer survives several reconnects in a row
    const whenSlow = upload(counter(), 5, { ackPeriod: 3, ackAdvance: 5 });
    for (let i = 0; i < 3; i++) {
        await delay(100);
        await reconnect(peer);
    }
    const slowResult = await whenSlow;
    assert(slowResult === `${range}|`, `Expected all items from the slow consumer, got '${slowResult}'`);

    // 4. Ready items are sent in batches, and .NET gets every one of them in order
    const calls = peer.hub.systemCallSender;
    const sendBatch = calls.batch.bind(calls);
    let batchSizes: number[] = [];
    calls.batch = (conn, wireFormat, localId, index, items) => {
        batchSizes.push(items.length);
        sendBatch(conn, wireFormat, localId, index, items);
    };
    // eslint-disable-next-line @typescript-eslint/require-await
    async function* ready(): AsyncGenerator<number> {
        for (let i = 0; i < count; i++)
            yield i;
    }
    // It can start from item 0, but can't skip anything after it
    const realTime: RpcStreamOptions<number> = { isRealTime: true, canSkipTo: x => x === 0 };
    const batchCases: [RpcStreamOptions<number>, number][] = [
        [{}, 61], // Limited by the default ackAdvance
        [{ batchSize: 7 }, 7],
        [{ batchSize: 1 }, 0], // No batches
        [{ batchSize: 1024, ackPeriod: 1024, ackAdvance: 2048 }, count],
        [realTime, 61],
        [{ ...realTime, batchSize: 7 }, 7],
    ];
    for (const [options, expectedMaxSize] of batchCases) {
        batchSizes = [];
        const result = await upload(ready(), 0, options);
        const title = JSON.stringify(options);
        assert(result === `${range}|`, `${title}: expected all items, got '${result}'`);
        const maxSize = Math.max(0, ...batchSizes);
        assert(maxSize === expectedMaxSize, `${title}: expected batches of up to ${expectedMaxSize} items, got ${maxSize}`);
    }
    calls.batch = sendBatch;

    console.log('  client-stream-pump: PASSED');
}

// ---------------------------------------------------------------------------
// Test: auto-reconnect — verifies RPC client auto-reconnects after disconnect
// ---------------------------------------------------------------------------

async function testAutoReconnect(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestComputeService>(peer, TestComputeServiceDef);
    const basicSvc = hub.addClient<ITypeScriptTestService>(peer, TestServiceDef);

    // 1. Set initial counter value and capture computed
    await svc.Set('reconnKey', 100);
    const captured = await Computed.capture(() => svc.GetCounter('reconnKey'));
    assert(captured.value === 100, `Expected 100 before disconnect, got ${captured.value}`);
    assert(captured.isConsistent, 'Computed should be consistent before disconnect');

    // 2. Set up reconnection waiter before disconnecting
    const reconnectPromise = whenNextConnected(peer);

    // 3. Close WebSocket to simulate disconnect
    peer.connection?.close();

    // 4. Wait for auto-reconnection (run() loop reconnects automatically)
    await Promise.race([reconnectPromise, timeout(10_000, 'Auto-reconnection timeout')]);
    await delay(200); // Wait for handshake exchange to complete

    // 5. A reconnect to the same server keeps the computed: the server still tracks its invalidation
    assert(captured.isConsistent, 'Computed should stay consistent across a same-server reconnect');

    // 6. Verify basic RPC calls work after reconnection
    const addResult = await basicSvc.Add(10, 20);
    assert(addResult === 30, `Add(10,20) after reconnect expected 30, got ${addResult}`);

    // 7. Re-fetch counter value — the same computed, no recompute
    const captured2 = await Computed.capture(() => svc.GetCounter('reconnKey'));
    assert(captured2 === captured, 'GetCounter after reconnect should return the computed it had before');

    // 8. Verify the server's invalidation still reaches it after reconnection
    await svc.Increment('reconnKey');
    await Promise.race([
        captured2.whenInvalidated(),
        timeout(5_000, 'Post-reconnect invalidation timeout'),
    ]);

    // 9. Confirm updated value
    const captured3 = await Computed.capture(() => svc.GetCounter('reconnKey'));
    assert(captured3.value === 101, `GetCounter after post-reconnect Increment expected 101, got ${captured3.value}`);

    console.log('  auto-reconnect: PASSED');
}

// ---------------------------------------------------------------------------
// Test: reconnect-no-duplicate — verifies the $sys.Reconnect:3 protocol
// prevents the server from invoking a long-running call's handler twice
// when the WebSocket bounces while the call is still in flight.
//
// This is the end-to-end guard for Bug 3 (see docs/RPC_TS_FIXES): TS client
// must group in-flight call IDs by completedStage, compress them with
// IncreasingSeqCompressor, and send them to the .NET server as
// Dictionary<int, byte[]> in a format the .NET server can deserialize
// (JSON: {"stage":"base64"}, MessagePack: map<int, bin>). The .NET server
// replies with a byte[] of unknown IDs; TS only resends those.
//
// With the bug: every reconnect spawns a second invocation on the server —
// for streaming calls like PushAudio this meant every audio frame was
// processed twice. With the fix the server sees exactly one invocation.
// ---------------------------------------------------------------------------

async function testReconnectNoDuplicate(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestService>(peer, TestServiceDef);

    // 1. Start from a clean counter.
    await svc.ResetSlowEchoCounter();
    const before = await svc.GetSlowEchoInvocationCount();
    assert(before === 0, `Counter should start at 0, got ${before}`);

    // 2. Kick off a slow call; hold the promise without awaiting.
    //    The delay must cover:
    //      * pre-disconnect observation window (100ms)
    //      * the client's auto-reconnect back-off (~1s default)
    //      * post-reconnect $sys.Reconnect round-trip (~200ms)
    //      * enough slack after to let us assert the handler is still running.
    //    3 seconds is comfortably above the ~1.3s worst-case.
    const slowDelayMs = 3_000;
    const slowPromise = svc.SlowEcho('hello', slowDelayMs);
    slowPromise.catch(() => { /* prevent unhandled-rejection noise */ });

    // 3. Give the server enough time to register the inbound call.
    await delay(100);

    // 4. Force a same-peer reconnect in the middle of the slow call.
    //    .NET server's inbound tracker still has the call, so when TS
    //    sends $sys.Reconnect the server answers "I know this call",
    //    and the client MUST NOT resend.
    const reconnectPromise = whenNextConnected(peer);
    peer.connection?.close();
    await Promise.race([reconnectPromise, timeout(15_000, 'Reconnect timeout')]);
    await delay(200); // wait for handshake + $sys.Reconnect round-trip

    // 5. The original call should resolve normally.
    const result = await Promise.race([
        slowPromise,
        timeout(10_000, 'SlowEcho did not complete after reconnect'),
    ]);
    assert(result === 'hello', `SlowEcho expected 'hello', got '${result}'`);

    // 6. THE invariant: the server invoked SlowEcho exactly ONCE.
    //    Without the $sys.Reconnect protocol the client would blind-resend,
    //    and the server would start a second SlowEcho handler — counter = 2.
    const after = await svc.GetSlowEchoInvocationCount();
    assert(after === 1,
        `Server invocation count should be 1 after reconnect, got ${after} — ` +
        'suggests client blind-resent the call instead of honoring the ' +
        '$sys.Reconnect protocol.');

    console.log('  reconnect-no-duplicate: PASSED');
}

// ---------------------------------------------------------------------------
// Test: reconnection-torture — stress-tests eventual consistency across many disconnects
// ---------------------------------------------------------------------------

async function testReconnectionTorture(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestComputeService>(peer, TestComputeServiceDef);

    // Helper: wait for connection to be fully established (WS open + handshake)
    async function waitForConnection(): Promise<void> {
        if (peer.isConnected) {
            await delay(100);
            return;
        }
        await Promise.race([
            whenNextConnected(peer),
            timeout(10_000, 'Reconnection timeout'),
        ]);
        await delay(200); // wait for handshake exchange
    }

    // Helper: disconnect and wait for auto-reconnection
    async function disconnectAndReconnect(): Promise<void> {
        const reconnectPromise = whenNextConnected(peer);
        peer.connection?.close();
        await Promise.race([reconnectPromise, timeout(10_000, 'Reconnection timeout')]);
        await delay(200); // wait for handshake exchange
    }

    // 1. Set initial counter value
    await svc.Set('tortureKey', 0);

    // 2. Perform increments with periodic disconnections
    const totalIncrements = 20;
    const disconnectInterval = 3; // disconnect every N successful increments
    let successCount = 0;
    let disconnectCount = 0;

    while (successCount < totalIncrements) {
        try {
            await svc.Increment('tortureKey');
            successCount++;

            // Disconnect periodically (not after the last batch)
            if (successCount % disconnectInterval === 0 && successCount < totalIncrements) {
                disconnectCount++;
                await disconnectAndReconnect();
            }
        } catch {
            // Call failed due to disconnection — wait for reconnection and retry
            await waitForConnection();
        }
    }

    // 3. Ensure connection is stable
    await waitForConnection();

    // 4. Get raw counter value (non-compute) — this is the ground truth
    const rawValue = await svc.GetCounterNonCompute('tortureKey');

    // Raw value may exceed totalIncrements if some in-flight increments
    // were processed by the server but their responses were lost during disconnect
    assert(rawValue >= totalIncrements,
        `Raw counter ${rawValue} should be >= ${totalIncrements}`);

    // 5. Verify eventual consistency: computed value must match raw value
    const computed = await Computed.capture(() => svc.GetCounter('tortureKey'));
    assert(computed.value === rawValue,
        `Eventual consistency violated: computed=${computed.value}, raw=${rawValue}`);

    console.log(
        `  reconnection-torture: PASSED ` +
    `(${disconnectCount} disconnects, ${successCount} successful increments, final value=${rawValue})`,
    );
}

// ---------------------------------------------------------------------------
// Test: server-restart — verifies ComputedState resets after real .NET server restart
// ---------------------------------------------------------------------------

async function testServerRestart(hub: FusionHub, peer: RpcClientPeer): Promise<void> {
    const svc = hub.addClient<ITypeScriptTestComputeService>(peer, TestComputeServiceDef);

    // 1. Set counter to a known value
    await svc.Set('rstKey', 42);

    // 2. Create ComputedState backed by the compute method
    const state = new ComputedState(() => svc.GetCounter('rstKey'), {
        updateDelayer: FixedDelayer.get(300), // 300ms — ensures recomputation happens after handshake
    });
    await Promise.race([
        state.whenFirstTimeUpdated(),
        timeout(5_000, 'ComputedState first update timeout'),
    ]);
    assert(state.value === 42, `Expected 42 initially, got ${state.value}`);
    console.log('  server-restart: initial value confirmed (42)');

    // 3. Signal the .NET server to restart (fire-and-forget)
    //    The C# test method receives this signal, stops the host, and restarts it.
    peer.callNoWait('IServerControlService.RequestRestart:0', []);
    console.log('  server-restart: restart requested');

    // 4. Wait for reconnection to the restarted server
    await Promise.race([
        whenNextConnected(peer),
        timeout(15_000, 'Reconnection timeout after server restart'),
    ]);
    await delay(200); // wait for handshake exchange to complete
    console.log('  server-restart: reconnected');

    // 5. Wait for ComputedState to settle to 0 (server restarted = in-memory state is gone)
    const deadline = Date.now() + 15_000;
    while (state.valueOrUndefined !== 0) {
        await Promise.race([
            state.whenUpdated(),
            delay(500),
        ]);
        if (Date.now() > deadline)
            throw new Error(`ComputedState did not reset to 0 after server restart (current value: ${state.valueOrUndefined})`);
    }
    assert(state.value === 0, `Expected 0 after server restart, got ${state.value}`);
    console.log('  server-restart: value reset to 0 confirmed');

    // 6. Verify mutations work on the new server
    const update2 = state.whenUpdated();
    await svc.Set('rstKey', 99);
    await Promise.race([
        update2,
        timeout(5_000, 'ComputedState did not update after Set on new server'),
    ]);
    // Allow a couple more updates if the first one was transitional
    for (let i = 0; i < 5 && state.value !== 99; i++) {
        await Promise.race([state.whenUpdated(), delay(500)]);
    }
    assert(state.value === 99, `Expected 99 after Set on new server, got ${state.value}`);
    console.log('  server-restart: post-restart mutation confirmed (99)');

    state.dispose();
    console.log('  server-restart: PASSED');
}

// ---------------------------------------------------------------------------
// Test: reconnect-matrix — Disconnect/Reconnect lifecycle matrix for TS client.
// Each cell mirrors a [Fact] in FusionRpcReconnectionMatrixTest /
// RpcReconnectionMatrixTest. See plans/sleepy-purring-porcupine.md.
//
// Cells F1..F6 (Fusion compute), R1..R3 (regular RPC).
// Outage duration is controlled via `hub.reconnectDelayer.delays`.
// ---------------------------------------------------------------------------

async function testReconnectMatrix(hub: FusionHub, peer: RpcClientPeer, cell: string): Promise<void> {
    const callKey = 1;
    traceRpc(hub, peer);
    switch (cell) {
    case 'F1': await runF1(hub, peer, callKey); break;
    case 'F2': await runF2(hub, peer, callKey); break;
    case 'F3': await runF3(hub, peer, callKey); break;
    case 'F4': await runF4(hub, peer, callKey); break;
    case 'F5': await runF5(hub, peer, callKey); break;
    case 'F6': await runF6(hub, peer, callKey); break;
    case 'R1': await runR1(hub, peer, callKey); break;
    case 'R2': await runR2(hub, peer, callKey); break;
    case 'R3': await runR3(hub, peer, callKey); break;
    default:
        throw new Error(`Unknown reconnect-matrix cell: ${cell}`);
    }
    console.log(`  reconnect-matrix:${cell}: PASSED`);
}

// Configure auto-reconnect delay so the outage is approximately `outageMs`.
function setReconnectDelay(peer: RpcClientPeer, outageMs: number): void {
    peer.hub.reconnectDelayer.delays = RetryDelaySeq.fixed(outageMs);
}

// Close the WS and wait for the peer to come back via auto-reconnect.
async function disconnectAndAwaitReconnect(peer: RpcClientPeer, outageMs: number): Promise<void> {
    setReconnectDelay(peer, outageMs);
    const reconnected = whenNextConnected(peer);
    peer.connection?.close();
    await Promise.race([reconnected, timeout(15_000, 'Reconnect timeout')]);
    await delay(200); // wait for handshake + $sys.Reconnect round-trip
}

async function assertCompute(
    server: IReconnectMatrixTester, callKey: number, expectedInvocations: number,
): Promise<void> {
    const invocations = await server.GetComputeInvocationCount(callKey);
    assert(invocations === expectedInvocations,
        `compute invocation count for callKey=${callKey}: expected ${expectedInvocations}, got ${invocations}`);
}

async function assertRpc(
    server: IReconnectMatrixRpcTester, callKey: number, expectedInvocations: number,
): Promise<void> {
    const invocations = await server.GetInvocationCount(callKey);
    assert(invocations === expectedInvocations,
        `rpc invocation count for callKey=${callKey}: expected ${expectedInvocations}, got ${invocations}`);
}

// F1: DC@stage 0 (peer disconnected first) → RC@stage 1.
async function runF1(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixTester>(peer, MatrixComputeDef);
    setReconnectDelay(peer, 200);
    const reconnected = whenNextConnected(peer);
    peer.connection?.close();
    // Issue the call immediately after close — it queues until the reconnect.
    const task = svc.Compute(callKey, 200, 200);
    await Promise.race([reconnected, timeout(15_000, 'Reconnect timeout')]);

    const result = await Promise.race([task, timeout(5_000, 'Compute timeout')]);
    assert(result === callKey, `F1 result ${result} !== ${callKey}`);
    await assertCompute(svc, callKey, 1);
}

// F2: DC@stage 1, body still S-Working → RC.
async function runF2(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixTester>(peer, MatrixComputeDef);
    const task = svc.Compute(callKey, 400, 400);
    await delay(100);
    await disconnectAndAwaitReconnect(peer, 50);

    const result = await Promise.race([task, timeout(5_000, 'Compute timeout')]);
    assert(result === callKey, `F2 result ${result} !== ${callKey}`);
    await assertCompute(svc, callKey, 1);
}

// F3: DC@stage 1 → server reaches S-ResultReady during outage → RC.
// The server invalidates only on an explicit Invalidate call (invalidationDelay -1): with a timer,
// a slow reconnect let the invalidation land before the capture, which then recomputed.
async function runF3(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixTester>(peer, MatrixComputeDef);
    const task = svc.Compute(callKey, 200, -1);
    await delay(50);
    await disconnectAndAwaitReconnect(peer, 300);

    const result = await Promise.race([task, timeout(5_000, 'Compute timeout')]);
    assert(result === callKey, `F3 result ${result} !== ${callKey}`);

    const computed = await Computed.capture(() => svc.Compute(callKey, 200, -1));
    assert(computed.isConsistent, 'F3 captured computed should be consistent');
    assert(await svc.Invalidate(callKey), 'F3 server should know the computed to invalidate');
    await Promise.race([
        computed.whenInvalidated(),
        timeout(5_000, 'F3 invalidation timeout'),
    ]);
    await assertCompute(svc, callKey, 1);
}

// F4: DC@stage 1 → server invalidates during outage → RC.
async function runF4(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixTester>(peer, MatrixComputeDef);
    const task = svc.Compute(callKey, 100, 100);
    await delay(30);
    await disconnectAndAwaitReconnect(peer, 400);

    const result = await Promise.race([task, timeout(5_000, 'Compute timeout')]);
    assert(result === callKey, `F4 result ${result} !== ${callKey}`);

    const computed = await Computed.capture(() => svc.Compute(callKey, 100, 100));
    await Promise.race([
        computed.whenInvalidated(),
        timeout(5_000, 'F4 invalidation timeout'),
    ]);
    await assertCompute(svc, callKey, 2);
}

// F5: DC@stage 2 (result received) → RC; server still S-ResultReady.
// The server invalidates only on an explicit Invalidate call (invalidationDelay -1), see F3.
// The computed survives the reconnect, so the invalidation must come from the server.
async function runF5(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixTester>(peer, MatrixComputeDef);
    const result = await Promise.race([
        svc.Compute(callKey, 200, -1),
        timeout(5_000, 'Compute timeout'),
    ]);
    assert(result === callKey, `F5 result ${result} !== ${callKey}`);
    const computed = await Computed.capture(() => svc.Compute(callKey, 200, -1));
    assert(computed.isConsistent, 'F5 captured computed should be consistent');

    await disconnectAndAwaitReconnect(peer, 100);
    assert(computed.isConsistent, 'F5 computed should stay consistent across the reconnect');
    assert(await svc.Invalidate(callKey), 'F5 server should know the computed to invalidate');

    await Promise.race([
        computed.whenInvalidated(),
        timeout(5_000, 'F5 invalidation timeout'),
    ]);
    await assertCompute(svc, callKey, 1);
}

// F6: DC@stage 2 → server invalidates during outage → RC.
async function runF6(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixTester>(peer, MatrixComputeDef);
    const result = await Promise.race([
        svc.Compute(callKey, 100, 100),
        timeout(5_000, 'Compute timeout'),
    ]);
    assert(result === callKey, `F6 result ${result} !== ${callKey}`);
    const computed = await Computed.capture(() => svc.Compute(callKey, 100, 100));

    await disconnectAndAwaitReconnect(peer, 300);

    await Promise.race([
        computed.whenInvalidated(),
        timeout(5_000, 'F6 invalidation timeout'),
    ]);
    await assertCompute(svc, callKey, 1);
}

// R1: DC@stage 0 (peer disconnected first) → RC@stage 1.
async function runR1(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixRpcTester>(peer, MatrixRpcDef);
    setReconnectDelay(peer, 200);
    const reconnected = whenNextConnected(peer);
    peer.connection?.close();
    const task = svc.Rpc(callKey, 200);
    await Promise.race([reconnected, timeout(15_000, 'Reconnect timeout')]);

    const result = await Promise.race([task, timeout(5_000, 'Rpc timeout')]);
    assert(result === callKey, `R1 result ${result} !== ${callKey}`);
    await assertRpc(svc, callKey, 1);
}

// R2: DC@stage 1, body still S-Working → RC.
async function runR2(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixRpcTester>(peer, MatrixRpcDef);
    const task = svc.Rpc(callKey, 400);
    await delay(100);
    await disconnectAndAwaitReconnect(peer, 50);

    const result = await Promise.race([task, timeout(5_000, 'Rpc timeout')]);
    assert(result === callKey, `R2 result ${result} !== ${callKey}`);
    await assertRpc(svc, callKey, 1);
}

// R3: DC@stage 1 → body completes during outage → RC; client should resend.
async function runR3(hub: FusionHub, peer: RpcClientPeer, callKey: number): Promise<void> {
    const svc = hub.addClient<IReconnectMatrixRpcTester>(peer, MatrixRpcDef);
    const task = svc.Rpc(callKey, 100);
    await delay(30);
    await disconnectAndAwaitReconnect(peer, 200);

    const result = await Promise.race([task, timeout(5_000, 'Rpc timeout')]);
    assert(result === callKey, `R3 result ${result} !== ${callKey}`);
    await assertRpc(svc, callKey, 2);
}

// ---------------------------------------------------------------------------
// Entry point
// ---------------------------------------------------------------------------

run().then(
    () => process.exit(0),
    (err: unknown) => {
        console.error('FAILED:', err);
        process.exit(1);
    },
);
