// .NET counterparts:
//   RpcComputeServiceDef — extends RpcServiceDef with ComputedOptionsProvider.
//   RpcComputeMethodDef — extends RpcMethodDef with ComputedOptions and sets
//     CallType = RpcComputeCallType (custom call type with its own
//     RpcOutboundComputeCall / RpcInboundComputeCall factories).
//   RpcInboundComputeCallHandler — an IRpcMiddleware that wraps inbound compute
//     calls in a ComputeContext, captures the Computed<T> instance, and stores
//     it on RpcInboundComputeCall.Computed for invalidation tracking.
//   RemoteComputeServiceInterceptor — the client-side interceptor that creates
//     compute-aware outbound calls, tracking server invalidation signals.
//
//   In .NET this is split across ~10 files using DI, middleware, interceptors,
//   and the RpcComputeCallType custom call type.  TS consolidates it into a
//   single FusionHub subclass with two method overrides.
//
// Omitted from .NET:
//   - RpcComputeCallType / typed RpcInboundComputeCall<T> / RpcOutboundComputeCall<T> —
//     .NET uses a separate call type with custom factories, result handling, and
//     stage tracking.  TS extends the base RpcOutboundComputeCall with a
//     whenInvalidated promise (sufficient for the TS use case).
//   - ComputedOptionsProvider / ComputedOptions per method — .NET resolves
//     per-method caching/invalidation options via DI.  TS uses default
//     ComputeFunction behavior for all methods.
//   - RpcInboundComputeCallHandler middleware — .NET wraps the inbound call in
//     ComputeContext using the middleware pipeline.  TS wraps it directly in
//     _wrapServerMethod by calling cf.invoke() (which sets up
//     ComputeContext internally).
//   - LocalExecutionMode / ConstrainedEntry — .NET controls whether compute calls
//     can execute locally or must go remote (for Fusion's consistency guarantees).
//     TS always executes locally (server-side) or remotely (client-side).
//   - Invalidation via RpcInboundComputeCall.Computed.Invalidated event — .NET
//     attaches an invalidation callback to the captured Computed<T> that calls
//     SystemCallSender.Complete(peer, call, invalidatedResult).  TS uses
//     $sys-c.Invalidate system call instead (equivalent wire effect).
//   - RpcOutboundComputeCall.SetError → SetInvalidatedUnsafe — .NET invalidates
//     the local computed when an error or reroute occurs.  TS resolves
//     whenInvalidated via RpcOutboundCall.onDisconnect (peer stop, or a reconnect
//     the server doesn't know the call after).

import {
    RpcHub,
    RpcServerPeer,
    RpcWebSocketConnection,
    RpcSystemCallHandler,
    RpcSystemCallSender,
    RpcSystemCalls,
    defineRpcService,
    wireMethodName,
    type RpcConnection,
    type RpcWireFormat,
    type WebSocketLike,
    type RpcServiceDef,
    type RpcMethodDef,
    type RpcMethodDefInput,
    type RpcDispatchContext,
    type RpcPeer,
    type RpcMessage,
    type RpcCallOptions,
    getMethodsMeta,
} from '@actuallab/rpc';
import {
    ComputeFunction,
    ComputeContext,
    type Computed,
    type ComputeFunctionImpl,
} from '@actuallab/fusion';
import {
    AsyncContext,
    abortSignalKey,
    cancellationError,
    isCancellation,
} from '@actuallab/core';
import { RpcOutboundComputeCall } from './rpc-outbound-compute-call.js';

/** Call type ID for Fusion compute calls — matches .NET's RpcComputeCallType.Id. */
export const FUSION_CALL_TYPE_ID = 1;

/** Wire method name for invalidation system call. */
const FUSION_INVALIDATE_METHOD = '$sys-c.Invalidate:0';

/** Max attempts for a compute call cancelled server-side before the result —
 *  mirrors .NET ComputedCancellationReprocessingOptions.ClientDefault.MaxTryCount. */
const COMPUTE_CALL_MAX_TRY_COUNT = 3;

/** Handles Fusion-specific system calls ($sys-c.Invalidate), delegating the rest to base. */
class FusionSystemCallHandler extends RpcSystemCallHandler {
    override handle(message: RpcMessage, args: unknown[], peer: RpcPeer): void {
        const method = message.Method;
        const relatedId = message.RelatedId ?? 0;

        // The caller dropped its computed, so we no longer owe it an invalidation.
        if (method === RpcSystemCalls.cancel)
            releaseInboundComputed(peer, relatedId);

        if (method === FUSION_INVALIDATE_METHOD) {
            // C# RpcComputeSystemCalls.Invalidate: Get + type check BEFORE any
            // removal — a non-compute call with this id must not be evicted.
            const call = peer.outboundCalls.get(relatedId);
            if (call instanceof RpcOutboundComputeCall) {
                peer.outboundCalls.remove(relatedId);
                // A pre-result invalidation settles the call as cancelled
                // (SetInvalidated → ResultSource.TrySetCanceled): the compute
                // client path treats the cancellation as a transparent retry.
                if (!call.result.isCompleted)
                    call.result.reject(cancellationError('Compute call invalidated before result.'));
                call.whenInvalidated.resolve();
            }
            return;
        }

        super.handle(message, args, peer);
    }
}

/** Sends the Fusion $sys-c.Invalidate system call — mirrors .NET's RpcComputeSystemCallSender. */
class FusionSystemCallSender extends RpcSystemCallSender {
    invalidate(
        conn: RpcConnection,
        wireFormat: RpcWireFormat,
        relatedId: number
    ): void {
        this._send(conn, wireFormat, {
            Method: FUSION_INVALIDATE_METHOD,
            RelatedId: relatedId,
        });
    }
}

/** Creates a compute service definition — all methods default to FUSION_CALL_TYPE_ID. */
export function defineComputeService(
    name: string,
    methods: Record<string, RpcMethodDefInput>
): RpcServiceDef {
    const withCallType: Record<string, RpcMethodDefInput> = {};
    for (const [methodName, input] of Object.entries(methods)) {
        withCallType[methodName] = {
            ...input,
            callTypeId: input.callTypeId ?? FUSION_CALL_TYPE_ID,
        };
    }
    return defineRpcService(name, withCallType);
}

/** Central coordinator for Fusion + RPC — manages compute services, invalidation wiring. */
export class FusionHub extends RpcHub {
    declare readonly systemCallSender: FusionSystemCallSender;

    constructor(hubId?: string) {
        super(hubId);
        this.systemCallHandler = new FusionSystemCallHandler();
        // Register Fusion-specific system call for compact format hash resolution
        this.registry.register(FUSION_INVALIDATE_METHOD);
    }

    protected override _createSystemCallSender(): FusionSystemCallSender {
        return new FusionSystemCallSender();
    }

    /** Accept an incoming WebSocket and create a server peer. */
    acceptConnection(ws: WebSocketLike): RpcServerPeer {
        const ref = `server://${crypto.randomUUID()}`;
        const conn = new RpcWebSocketConnection(ws);
        const peer = this.getServerPeer(ref);
        peer.accept(conn);
        return peer;
    }

    /** Accept an RpcConnection and create a server peer. */
    acceptRpcConnection(conn: RpcConnection): RpcServerPeer {
        const ref = `server://${crypto.randomUUID()}`;
        const peer = this.getServerPeer(ref);
        peer.accept(conn);
        return peer;
    }

    /** Delegate to the base builder, then patch callTypeId for compute methods —
     *  keeps the base's noWait / remoteExecutionMode handling instead of drifting. */
    protected override _buildServiceDef(
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
        cls: abstract new (...args: any[]) => any
    ): RpcServiceDef {
        const def = super._buildServiceDef(cls);
        const methodsMeta = getMethodsMeta(cls) ?? {};
        const methods = new Map<string, RpcMethodDef>();
        for (const [mapKey, methodDef] of def.methods) {
            const isCompute =
                (methodsMeta[methodDef.name] as { compute?: boolean } | undefined)
                    ?.compute === true;
            methods.set(
                mapKey,
                isCompute
                    ? { ...methodDef, callTypeId: FUSION_CALL_TYPE_ID }
                    : methodDef
            );
        }

        return { name: def.name, methods };
    }

    protected override _wrapServerMethod(
        methodDef: RpcMethodDef,
        fn: (...args: unknown[]) => unknown,
        impl: object
    ): (...args: unknown[]) => unknown {
        if (methodDef.callTypeId !== FUSION_CALL_TYPE_ID) return fn;

        // Route through ComputeFunction + wire invalidation → $sys-c.Invalidate
        const cf = new ComputeFunction(
            methodDef.name,
            fn as ComputeFunctionImpl
        );
        return async (...args: unknown[]) => {
            const context = extractDispatchContext(args);
            // Truncate to the declared arity: ComputeFunction.buildKey folds every argument
            // into the cache key, so an extra wire argument would otherwise give the same
            // logical call a fresh key and re-run the handler on every request (I3).
            const cleanArgs = args.slice(0, methodDef.argCount);

            // Set before the invocation, so the call can be dropped on reconnect while it still runs
            const inboundCall = context?.callType === FUSION_CALL_TYPE_ID
                ? context.peer.inboundCalls.get(context.callId)
                : undefined;
            if (inboundCall !== undefined)
                inboundCall.isLongLiving = true;

            let computed: Computed<unknown>;
            try {
                computed = await cf.invoke(impl, cleanArgs);
            } catch (e) {
                if (inboundCall !== undefined)
                    inboundCall.isLongLiving = false; // No computed, so there will be no invalidation
                throw e;
            }

            // IsRegularCall parity (F7): a Regular call to a compute method returns
            // the result immediately, with no invalidation tracking.
            if (context?.callType === FUSION_CALL_TYPE_ID) {
                const { peer, callId } = context;
                // ComputedRegistry holds computeds weakly, so without this the only
                // reference left after the wrapper returns is the whenInvalidated
                // subscription stored on the computed itself — GC then takes both and
                // the caller never learns its value went stale (I1). .NET's equivalent
                // is the strong RpcInboundComputeCall.Computed, released on Unregister.
                retainInboundComputed(peer, callId, computed);
                // TODO(AY): Obsolete as of 2026-10-24, to be removed in ~6mo.
                // A cancellation result always invalidates the computed on the client at once, so this
                // invalidation is redundant for it. It's still sent, since clients that predate this rule
                // keep such a call registered until they get it. Once they are obsolete, skip it for
                // cancellation results (like C# RpcInboundComputeCall.ProcessStage1Plus) - but only after
                // isCancellationTypeName (rpc-error.ts) covers every cancellation type in use: a custom
                // OperationCanceledException subclass isn't recognized there, and relies on this message.
                // ProcessStage2 parity (F1): whenInvalidated() resolves immediately
                // for an already-invalidated computed, so an invalidation landing
                // during computation still produces the send.
                void computed.whenInvalidated(context.signal).then(
                    () => {
                        releaseInboundComputed(peer, callId);
                        // C# sends the result (ProcessStage1Plus) before the
                        // invalidation (ProcessStage2). Here the dispatch loop sends
                        // $sys.Ok after this wrapper returns, so defer past that turn —
                        // a client drops an Invalidate that precedes its result.
                        setTimeout(() => {
                            // Unregistered even if the send below is dropped (C# ProcessStage2): a client
                            // that reconnects then gets the call reported as unknown and invalidates it.
                            peer.inboundCalls.remove(callId);
                            const conn = peer.wireConnection;
                            if (conn !== undefined)
                                this.systemCallSender.invalidate(
                                    conn,
                                    peer.wireFormat,
                                    callId
                                );
                        }, 0);
                    },
                    () => releaseInboundComputed(peer, callId)
                );
            }

            return computed.value;
        };
    }

    protected override _createClientMethod(
        peer: RpcPeer,
        methodDef: RpcMethodDef
    ): (...args: unknown[]) => unknown {
        if (methodDef.callTypeId !== FUSION_CALL_TYPE_ID)
            return super._createClientMethod(peer, methodDef);

        const wireName = wireMethodName(methodDef);
        // Local ComputeFunction whose impl makes an RPC call
        const rpcImpl: ComputeFunctionImpl = async function (
            ...args: unknown[]
        ) {
            // ComputeFunction.invoke threads its child AsyncContext as a trailing argument —
            // strip it before the wire call so it's never serialized, and use it to resolve
            // the ComputeContext + caller AbortSignal synchronously (AsyncContext.current
            // won't survive the await below without ALS, K3).
            const last = args[args.length - 1];
            const threadedCtx = last instanceof AsyncContext ? last : undefined;
            const callArgs = threadedCtx ? args.slice(0, -1) : args;
            const current = threadedCtx ?? AsyncContext.current;
            const computeCtx = ComputeContext.from(current);
            const signal = current?.get(abortSignalKey);
            const callOptions: RpcCallOptions = {
                callTypeId: FUSION_CALL_TYPE_ID,
                outboundCallFactory: (id, m) =>
                    new RpcOutboundComputeCall(id, m),
                signal,
            };

            // C# RemoteComputeMethodFunction: a server-side (pre-result)
            // cancellation is retried transparently, bounded by MaxTryCount.
            let tryIndex = 0;
            for (;;) {
                // Node's AsyncLocalStorage stamps every promise created under a store with
                // a strong reference to it, and the call's `result`/`whenInvalidated` promises
                // outlive the computation inside peer.outboundCalls — created here they would
                // pin the ambient ComputeContext, and with it the computed (I10).
                const outboundCall = AsyncContext.empty.run(() =>
                    peer.call(wireName, callArgs, callOptions)
                ) as RpcOutboundComputeCall;
                try {
                    const value = await outboundCall.result;
                    bindComputeCall(peer, computeCtx, outboundCall);
                    return value;
                } catch (e) {
                    // Caller-initiated abort: never retry, never cache (K6).
                    if (signal?.aborted)
                        throw e;
                    // Server-side pre-result invalidation: retry while connected.
                    if (
                        isCancellation(e) &&
                        peer.isConnected &&
                        ++tryIndex < COMPUTE_CALL_MAX_TRY_COUNT
                    )
                        continue;

                    // Genuine remote error: still track server invalidation so
                    // the error computed is refreshed (C# SetError parity, F3).
                    bindComputeCall(peer, computeCtx, outboundCall);
                    throw e;
                }
            }
        };
        const cf = new ComputeFunction(methodDef.name, rpcImpl);
        const syntheticInstance = {};
        return (...args: unknown[]) => {
            const last = args[args.length - 1];
            const sliced = args.slice(0, methodDef.argCount);
            const invokeArgs =
                last instanceof AsyncContext ? [...sliced, last] : sliced;
            return cf.invoke(syntheticInstance, invokeArgs).then(c => c.value);
        };
    }
}

// Strong Computed references the server owes an invalidation for, keyed by inbound
// call id. Per peer, so they die with the peer even if the caller never releases them.
const inboundComputeds = new WeakMap<RpcPeer, Map<number, Computed<unknown>>>();

function retainInboundComputed(
    peer: RpcPeer,
    callId: number,
    computed: Computed<unknown>
): void {
    let computeds = inboundComputeds.get(peer);
    if (computeds === undefined) {
        computeds = new Map<number, Computed<unknown>>();
        inboundComputeds.set(peer, computeds);
    }
    computeds.set(callId, computed);
}

function releaseInboundComputed(peer: RpcPeer, callId: number): void {
    inboundComputeds.get(peer)?.delete(callId);
}

// The TS analogue of .NET's `~RemoteComputed() => Dispose()`: the computed becoming
// unreachable is what unregisters its outbound call and notifies the server.
const outboundCallReleaser = new FinalizationRegistry<{
    peer: RpcPeer;
    call: RpcOutboundComputeCall;
}>(({ peer, call }) => {
    if (peer.outboundCalls.remove(call.callId) === undefined)
        return;

    call.whenInvalidated.resolve();
    const conn = peer.wireConnection;
    if (conn !== undefined)
        peer.hub.systemCallSender.cancel(conn, peer.wireFormat, call.callId);
});

// Wires both directions of the client computed ↔ outbound compute call binding:
//   - server invalidation → local computed invalidation (BindWhenInvalidatedToCall)
//   - local computed invalidation → release the call + $sys.Cancel, unless the
//     server already invalidated it (BindToCallFromOnInvalidated parity, F4).
function bindComputeCall(
    peer: RpcPeer,
    computeCtx: ComputeContext | undefined,
    call: RpcOutboundComputeCall
): void {
    const computed = computeCtx?.computed;
    if (computed === undefined)
        return;

    // Two things conspire to pin `computed` here, both fixed below (I10):
    // - V8 gives every closure declared in one scope the same Context object, so the
    //   call-side reaction must live in its own function or it reaches `computed`
    //   strongly through the computed-side one;
    // - Node's AsyncLocalStorage stamps every promise created under a store with a strong
    //   reference to it, so a reaction created under the ambient ComputeContext pins the
    //   very computed we only mean to hold weakly.
    const computedRef = new WeakRef(computed);
    AsyncContext.empty.run(() => bindCallToComputed(call, computedRef));
    AsyncContext.empty.run(() => bindComputedToCall(peer, call, computed));
    outboundCallReleaser.register(computed, { peer, call }, computed);
}

// A compute call stays registered in peer.outboundCalls after $sys.Ok, so this reaction
// must reach the computed weakly — a strong capture pins it and its whole result payload
// from a GC root, and ComputedRegistry's WeakRef can then never be reclaimed (I10).
function bindCallToComputed(
    call: RpcOutboundComputeCall,
    computedRef: WeakRef<Computed<unknown>>
): void {
    void call.whenInvalidated.then(() => computedRef.deref()?.invalidate());
}

function bindComputedToCall(
    peer: RpcPeer,
    call: RpcOutboundComputeCall,
    computed: Computed<unknown>
): void {
    computed.onInvalidated(() => {
        outboundCallReleaser.unregister(computed);
        if (call.whenInvalidated.isCompleted)
            return;
        if (peer.outboundCalls.remove(call.callId) === undefined)
            return;
        call.whenInvalidated.resolve();
        const conn = peer.wireConnection;
        if (conn !== undefined)
            peer.hub.systemCallSender.cancel(conn, peer.wireFormat, call.callId);
    });
}

function extractDispatchContext(
    args: unknown[]
): RpcDispatchContext | undefined {
    const last = args[args.length - 1];
    if (last !== null && typeof last === 'object' && '__rpcDispatch' in last) {
        return last as RpcDispatchContext;
    }
    return undefined;
}
