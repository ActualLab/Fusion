using System.Diagnostics;
using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.Client.Internal;
using ActualLab.Fusion.Diagnostics;
using ActualLab.Fusion.Interception;
using ActualLab.Fusion.Internal;
using ActualLab.Interception;
using ActualLab.Interception.Internal;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Infrastructure;
using Errors = ActualLab.Fusion.Internal.Errors;

namespace ActualLab.Fusion.Client.Interception;

#pragma warning disable VSTHRD103

/// <summary>
/// A strongly-typed <see cref="RemoteComputeMethodFunction"/> that creates
/// <see cref="RemoteComputed{T}"/> instances for remote compute method calls.
/// </summary>
public sealed class RemoteComputeMethodFunction<T>(
    FusionHub hub,
    ComputeMethodDef methodDef,
    RpcMethodDef rpcMethodDef
    ) : RemoteComputeMethodFunction(hub, methodDef, rpcMethodDef)
{
    protected override Computed NewComputed(ComputeMethodInput input)
        => new ComputeMethodComputed<T>(ComputedOptions, input);

    protected override Computed NewRemoteComputed(ComputeMethodInput input, Result output, RpcCacheEntry? cacheEntry, RpcOutboundComputeCall? call = null)
        => new RemoteComputed<T>(ComputedOptions, input, output, cacheEntry, call);

    protected override IRemoteComputedCache NewDefaultValueCache()
        => new DefaultValueRemoteComputedCache(default(T));
}

/// <summary>
/// A <see cref="ComputeMethodFunction"/> that handles remote (RPC) compute method calls,
/// with support for caching, synchronization, and rerouting.
/// </summary>
public abstract class RemoteComputeMethodFunction(
    FusionHub hub,
    ComputeMethodDef methodDef,
    RpcMethodDef rpcMethodDef
    ) : ComputeMethodFunction(hub, methodDef)
{
    private string? _toString;
    private IRemoteComputedCache? _defaultValueCache;

    protected readonly (LogLevel LogLevel, int MaxDataLength) LogCacheEntryUpdateSettings
        = hub.RemoteComputeServiceInterceptorOptions.LogCacheEntryUpdateSettings;
    protected ILogger CacheLog => Hub.RemoteComputedCacheLog;

    public readonly RpcHub RpcHub = hub.RpcHub;
    public readonly RpcMethodDef RpcMethodDef = rpcMethodDef;
    public readonly IRemoteComputedCache? RemoteComputedCache = hub.RemoteComputedCache;

    public override string ToString()
        => _toString ??= "*" + base.ToString();

    public object? RemoteComputeServiceInterceptorHandler(Invocation invocation)
    {
        var input = new ComputeMethodInput(this, MethodDef, invocation);
        var cancellationToken = invocation.Arguments.GetCancellationToken(CancellationTokenIndex); // Auto-handles -1 index
        try {
            var context = ComputeContext.Current;
            // Must precede GetOrProduceValuePromise: CaptureInvalidation implies GetExisting, and
            // TryUseExisting short-circuits on that - so the call would be silently unrecorded.
            if (context.CallOptions.HasFlag(CallOptions.CaptureInvalidation)) {
                context.CaptureInvalidation(NewServiceCall(invocation.Arguments));
                return MethodDef.DefaultResult;
            }
            if (context.CallOptions.HasFlag(CallOptions.RouteInvalidation)) {
                // The call result is default too, but since the remote result type may differ,
                // and the only thing that matters is whether it failed or not,
                // we return the expected default or throw an error here.
                var whenInvalidated = RouteInvalidation(input, invocation, context);
                return MethodDef.AwaitAndReturnDefaultResult.Invoke(whenInvalidated);
            }

            var task = input.GetOrProduceValuePromise(context, ComputedSynchronizer.Current, cancellationToken);
            return MethodDef.WrapAsyncInvokerResultOfAsyncMethodUntyped(task);
        }
        finally {
            if (cancellationToken.CanBeCanceled)
                // ComputedInput is stored in ComputeRegistry, so we remove CancellationToken there
                // to prevent memory leaks + possible unexpected cancellations on .Update calls.
                invocation.Arguments.SetCancellationToken(CancellationTokenIndex, default);
        }
    }

    // Protected methods

    protected internal override async ValueTask<Computed> ProduceComputedImpl(
        ComputedInput input, Computed? existing, CancellationToken cancellationToken)
    {
        var typedInput = (ComputeMethodInput)input;
        var tryIndex = 0;
        var rerouteCount = 0;
        var startedAt = CpuTimestamp.Now;
        var context = ComputeContext.Current;

        // If we're here, it's either a client or distributed service, i.e., it can't be a pure server.
        // So the only possible routing modes are Inbound and Outbound, but not Prerouted.
        var routingMode = context.CallOptions.HasFlag(CallOptions.InboundRpc)
            ? RpcRoutingMode.Inbound
            : RpcRoutingMode.Outbound;
        while (true) {
            try {
                var peer = RpcMethodDef.RouteCall(typedInput.Invocation.Arguments, routingMode);
                peer.Route.RerouteIfChanged();

                if (peer.ConnectionKind is RpcPeerConnectionKind.Local) {
                    // Local computation / no RPC call scenario
                    // Proxy is either:
                    // - a pure client (interface proxy), so InvokeIntercepted will fail for it
                    //   (there is no base.Method)
                    // - or a Distributed mode service, so its base.Method should be invoked
                    var computed = NewComputed(typedInput);
                    using var _ = Computed.BeginCompute(computed);
                    try {
                        var route = peer.Route;
                        var linkedCts = await route
                            // ReSharper disable once PossiblyMistakenUseOfCancellationToken
                            .PrepareLocalExecution(RpcMethodDef, addDependency: true, cancellationToken)
                            .ConfigureAwait(false);
                        try {
                            var result = await typedInput
                                .InvokeInterceptedUntyped(linkedCts?.Token ?? cancellationToken)
                                .ConfigureAwait(false);
                            computed.TrySetValue(result);
                            return computed;
                        }
                        // ReSharper disable once PossiblyMistakenUseOfCancellationToken
                        catch (OperationCanceledException e) when (route.MustConvertToRpcRerouteException(e, linkedCts, cancellationToken)) {
                            throw RpcRerouteException.MustReroute();
                        }
                        finally {
                            linkedCts.CancelAndDisposeSilently();
                        }
                    }
                    catch (Exception e) {
                        var delayTask = ComputedImpl.FinalizeAndTryReprocessInternalCancellation(
                            nameof(ProduceComputedImpl), computed, e, startedAt, ref tryIndex, Log, cancellationToken);
                        if (delayTask == SpecialTasks.MustThrow)
                            throw;
                        if (delayTask == SpecialTasks.MustReturn)
                            return computed;

                        await delayTask.ConfigureAwait(false);
                        continue;
                    }
                }

                try {
                    var cache = GetCache(typedInput);
                    // existing is not null -> it's invalidated, and since the cached value is even more outdated,
                    // it doesn't make sense to fetch it
                    return existing is null && cache is not null
                        ? await ComputeCachedOrRpc(typedInput, cache, peer, cancellationToken)
                            .ConfigureAwait(false)
                        : await ComputeRpc(typedInput, cache, existing, peer, cancellationToken)
                            .ConfigureAwait(false);
                }
                catch (Exception e) {
                    var delayTask = TryReprocessServerSideCancellation(typedInput, e, startedAt, ref tryIndex, cancellationToken);
                    if (delayTask == SpecialTasks.MustThrow)
                        throw;

                    await delayTask.ConfigureAwait(false);
                }
            }
            catch (RpcRerouteException) {
                Services.ThrowIfDisposedOrDisposing();
                // An inbound call can't be rerouted, so it only waits for its shard to come back -
                // pointless once the peer is gone, and it keeps the input lock for the whole wait.
                if (routingMode is RpcRoutingMode.Inbound
                    && RpcInboundContext.Current?.Call is { } inboundCall
                    && inboundCall.TryAbortIfDisconnected())
                    throw new OperationCanceledException(inboundCall.CallCancelToken);

                if (routingMode is RpcRoutingMode.Inbound
                    && rerouteCount >= RpcHub.InternalServices.OutboundCallOptions.MaxInboundReroutes)
                    throw;

                ++rerouteCount;
                Log.LogWarning("Rerouting #{RerouteCount}: {Input}", rerouteCount, typedInput);
                await RpcHub.InternalServices.OutboundCallOptions.ReroutingDelayer
                    .Invoke(RpcMethodDef, rerouteCount, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    // Invalidates the value on the host that owns it: the same routing an ordinary call gets,
    // so a shard that moved is followed, and a target that resolves to this host is invalidated
    // in place. The RPC is awaited - its caller needs a failure to surface, not to be swallowed.
    protected async Task RouteInvalidation(
        ComputeMethodInput input, Invocation invocation, ComputeContext context)
    {
        // ProduceContext consumes an ambient RpcOutboundCallSetup, so a caller that pinned
        // the target peer keeps it; otherwise this routes exactly like an ordinary call
        var outboundContext = RpcOutboundCallSetup.ProduceContext();
        // Not a Compute call: this one wants no result, no cache entry and no invalidation
        // subscription - just "invalidate it there", with an error if that didn't happen
        outboundContext.CallTypeId = RpcInvalidateCallType.Value.Id;
        var call = outboundContext.PrepareCall(RpcMethodDef, invocation.Arguments);
        if (call is null) {
            // Routed to this host: there is a real ComputeMethodComputed here, so invalidate it
            ComputedImpl.TryUseExisting(input.GetExistingComputed(), context);
            return;
        }

        await call.Invoke().ConfigureAwait(false);
    }

    public async Task<Computed> ComputeRpc(
        ComputeMethodInput input,
        IRemoteComputedCache? cache,
        Computed? existing,
        RpcPeer peer,
        CancellationToken cancellationToken)
    {
        var existingRemoteComputed = existing as IRemoteComputed;
        var existingCacheEntry = existingRemoteComputed?.CacheEntry;

        // The call is never held back waiting for a connection: it is registered and, if there is a
        // transport, sent. ConnectTimeout is enforced by the peer-level disconnect watcher, and the
        // same-service check by RpcOutboundComputeCall.GetOwnHubCallError once the peer handshakes -
        // this one only makes that failure immediate when we already know the answer.
        // Non-null only once the handshake is done, so it answers "connected?" and "own hub?" at once
        var transport = peer.InternalServices.Transport;
        if (transport is { IsOwnHub: true } && input.Invocation.Proxy is not InterfaceProxy)
            throw Errors.RemoteComputeMethodCallFromTheSameService(RpcMethodDef, peer.Ref);

        var cacheInfoCapture = cache is not null
            ? new RpcCacheInfoCapture(existingCacheEntry ?? RpcCacheEntry.RequestHash)
            : null;
        var sendTask = SendRpcCall(input, peer, cacheInfoCapture, cancellationToken);

        // A call with an entry raises WhenCacheFallback once the peer stays away for
        // CacheFallbackDelay (RpcOutboundComputeCall.OnCacheFallbackDelay, driven by the peer-level
        // disconnect watcher) - whether it was sent or is still queued, which is why the two cases
        // read the same here. The call is NOT abandoned then: it stays registered, still carrying the
        // entry's hash, and ApplyRpcResult applies its eventual response to the value served here.
        if (existingCacheEntry is not null && !sendTask.IsCompleted) {
            var sendTaskAsTask = sendTask.AsTaskSafely();
            var winner = await Task.WhenAny(sendTaskAsTask, cacheInfoCapture!.WhenCacheFallback).ConfigureAwait(false);
            if (winner != sendTaskAsTask) {
                // The operation tag keeps telling the two apart: a call that never left because the
                // peer was already down, vs one whose connection died under it
                var staleComputed = NewStaleComputed(
                    input, existingRemoteComputed!, transport is not null ? "active_call" : "connection_check");
                // Suppressed execution context - see ComputeCachedOrRpc
                _ = ExecutionContextExt.Start(
                    ExecutionContextExt.Default,
                    () => ApplyRpcResult(input, cache!, staleComputed, sendTaskAsTask.ToValueTask(), cacheInfoCapture));
                return staleComputed;
            }
        }

        var (result, call) = await sendTask.ConfigureAwait(false);
        var (value, error) = result;
        if (error is OperationCanceledException e) { // Also handles RpcRerouteException
            // WriteLine($"ComputeRpc got OCE: {e}");
            throw e; // We treat server-side cancellations the same way as client-side cancellations
        }

        RpcCacheEntry? cacheEntry = null;
        if (cacheInfoCapture is not null && cacheInfoCapture.HasKeyAndValue(out var cacheKey, out var cacheValueOrError)) {
            // dataSource.Task should be already completed at this point, so no WaitAsync(cancellationToken)
            var cacheValue = cacheValueOrError as RpcCacheValue;

            if (existingCacheEntry is null)
                cacheEntry = UpdateCache(cache!, cacheKey, cacheValue, value);
            else {
                if (cacheValue is not null && IsIntact(existingCacheEntry, cacheValue))
                    cacheEntry = existingCacheEntry;
                else
                    cacheEntry = UpdateCache(cache!, cacheKey, cacheValue, value, existing);
            }
        }

        var computed = NewRemoteComputed(input, result, cacheEntry, call);
        existingRemoteComputed?.SynchronizedSource.TrySetResult();
        return computed;
    }

    public async ValueTask<Computed> ComputeCachedOrRpc(
        ComputeMethodInput input,
        IRemoteComputedCache cache,
        RpcPeer peer,
        CancellationToken cancellationToken)
    {
        var cacheInfoCapture = new RpcCacheInfoCapture(RpcCacheInfoCaptureMode.KeyOnly);
        // This is a fake call that only captures the cache key.
        // No actual RPC call happens here, and SendRpcCall completes synchronously here.
        var sendTask = SendRpcCall(input, peer, cacheInfoCapture, cancellationToken);
        if (!sendTask.IsCompleted)
            throw ActualLab.Internal.Errors.InternalError($"{nameof(SendRpcCall)} must complete synchronously here.");

        if (cacheInfoCapture.Key is not { } cacheKey) {
            // cacheKey wasn't captured - a weird case that normally shouldn't happen.
            // The best we can do here is to proceed assuming that the cache entry is missing,
            // i.e., perform an RPC call and update the cache.
            return await ComputeRpc(input, cache, null, peer, cancellationToken).ConfigureAwait(false);
        }

        var cacheEntry = await cache.Get(input, cacheKey, cancellationToken).ConfigureAwait(false);
        if (cacheEntry is null)
            // No cacheEntry was captured -> perform RPC call and update cache
            return await ComputeRpc(input, cache, null, peer, cancellationToken).ConfigureAwait(false);

        var cachedComputed = NewRemoteComputed(input, Result.NewUntyped(cacheEntry.DeserializedValue), cacheEntry);

        // We suppress execution context flow here to ensure that
        // "true" computed won't be registered as a dependency -
        // which is correct, coz its cached version already became a dependency, and once
        // the true computed is created, its cached (prev.) version will be invalidated.
        //
        // And we can't use cancellationToken from here:
        // - We're completing the computation w/ cached value here
        // - But the code below starts the async task running the actual RPC call
        // - And if this task gets canceled, the subscription to invalidation won't be set up,
        //   and thus the result may end up being stale forever.
        _ = ExecutionContextExt.Start(
            ExecutionContextExt.Default,
            () => ApplyRpcUpdate(input, cache, cachedComputed, peer));
        return cachedComputed;
    }

    public async Task ApplyRpcUpdate(
        ComputeMethodInput input,
        IRemoteComputedCache cache,
        Computed cachedComputed,
        RpcPeer peer)
    {
        // 0. Await for RPC call delay
        var delayTask = Caching.RemoteComputedCache.HitToCallDelayer?.Invoke(input, peer);
        if (delayTask is { IsCompleted: false })
            await delayTask.SilentAwait(false);

        // 1. Send the RPC call - it waits for the connection by staying registered, not by
        // blocking here, and reroute or a same-service peer reaches it as an error on its result.
        var existingCacheEntry = ((IRemoteComputed)cachedComputed).CacheEntry;
        var cacheInfoCapture = new RpcCacheInfoCapture(existingCacheEntry ?? RpcCacheEntry.RequestHash);
        var sendTask = SendRpcCall(input, peer, cacheInfoCapture, default);
        await ApplyRpcResult(input, cache, cachedComputed, sendTask, cacheInfoCapture).ConfigureAwait(false);
    }

    // The tail of ApplyRpcUpdate, split out so the mid-call fallback can feed it an already-sent
    // call. A "match" response confirms cachedComputed in place; a fresh value displaces it.
    public async Task ApplyRpcResult(
        ComputeMethodInput input,
        IRemoteComputedCache cache,
        Computed cachedComputed,
        ValueTask<(Result Result, RpcOutboundComputeCall? Call)> sendTask,
        RpcCacheInfoCapture cacheInfoCapture)
    {
        var remoteCachedComputed = (IRemoteComputed)cachedComputed;
        var existingCacheEntry = remoteCachedComputed.CacheEntry;
        var (result, call) = await sendTask.ConfigureAwait(false);
        var (value, error) = result;
        if (call is null) {
            const string reason =
                $"<FusionRpc>.{nameof(ApplyRpcUpdate)}: {nameof(SendRpcCall)} requested rerouting (call is null)";
            await InvalidateToReroute(cachedComputed, result.Error, reason).ConfigureAwait(false);
            return;
        }
        if (error is RpcRerouteException) {
            const string reason =
                $"<FusionRpc>.{nameof(ApplyRpcUpdate)}: {nameof(SendRpcCall)} requested rerouting ({nameof(RpcRerouteException)})";
            await InvalidateToReroute(cachedComputed, result.Error, reason).ConfigureAwait(false);
            return;
        }

        // 3. Handle OperationCanceledException: the call is already invalidated (see RpcOutboundComputeCall.SetError)
        if (error is OperationCanceledException e) {
            // The call was cancelled on the server side - e.g. due to peer termination.
            // Retrying is the best we can do here, so cachedComputed is invalidated after a delay.
            var cancellationReprocessingOptions = cachedComputed.Options.CancellationReprocessing;
            var delay = cancellationReprocessingOptions.RetryDelays[1];
            Log.LogWarning(e,
                "ApplyRpcUpdate was cancelled on the server side for {Category}, will invalidate IComputed in {Delay}",
                input.Category, delay.ToShortString());
            await Task.Delay(delay).ConfigureAwait(false);
            const string reason =
                $"<FusionRpc>.{nameof(ApplyRpcUpdate)}: {nameof(SendRpcCall)} got server-side cancellation";
            cachedComputed.Invalidate(immediately: true, new InvalidationSource(reason));
            return;
        }

        // 4. Bind the call to cachedComputed
        if (!remoteCachedComputed.BindToCall(call)) {
            // A weird case: cachedComputed is already invalidated (manually?).
            // This means the call is already aborted (see BindToCall logic),
            // and since we're performing a background update, we can just exit.
            return;
        }

        // 5. Get cached key and data
        if (!cacheInfoCapture.HasKeyAndValue(out var cacheKey, out var cacheValueOrError)) {
            // The call failed before it was ever sent, so there is no key to update the cache with.
            // The value served against it must not stay: invalidate it and let the error surface.
            const string reason =
                $"<FusionRpc>.{nameof(ApplyRpcResult)}: the call failed before it was sent";
            await InvalidateOnError(cachedComputed, error, reason).ConfigureAwait(false);
            return;
        }

        var cacheValue = cacheValueOrError as RpcCacheValue;

        // 6. Re-entering the lock and check if cachedComputed is still consistent
        using var releaser = await InputLocks.Lock(input).ConfigureAwait(false);
        if (!cachedComputed.IsConsistent())
            return; // Since the call was bound to cachedComputed, it's properly cancelled already

        releaser.MarkLockedLocally(unmarkOnRelease: false);

        // 7. Update cache
        RpcCacheEntry? cacheEntry;
        if (existingCacheEntry is null)
            cacheEntry = UpdateCache(cache, cacheKey, cacheValue, value);
        else {
            if (cacheValue is not null && cacheValue.HashOrDataEquals(existingCacheEntry.Value)) {
                // cachedComputed is still valid, but its cache entry may need the new hash
                if (!IsIntact(existingCacheEntry, cacheValue)) {
                    cacheEntry = UpdateCache(cache, cacheKey, cacheValue, value, cachedComputed);
                    remoteCachedComputed.CacheEntry = cacheEntry ?? existingCacheEntry;
                }
                remoteCachedComputed.SynchronizedSource.TrySetResult();
                return;
            }
            cacheEntry = UpdateCache(cache, cacheKey, cacheValue, value, cachedComputed);
        }

        // 8. Create the new computed - it invalidates the cached one upon registering.
        // The call is handed off to it here, so invalidating the displaced cachedComputed
        // (which shares the same call) won't poison the call & the new computed (audit item 16).
        call.MarkHandedOff();
        var computed = NewRemoteComputed(input, result, cacheEntry, call);
        // The successor's constructor synchronously displaces & invalidates cachedComputed (or, in the
        // predecessor-already-invalidated race, is itself born invalidated), which consumes the marker.
        Debug.Assert(!call.IsHandOffPending,
            "Hand-off marker must be consumed by the time the successor's constructor returns.");
        computed.RenewTimeouts(true);
        remoteCachedComputed.SynchronizedSource.TrySetResult();
    }

    // Protected methods

    protected async ValueTask<(Result Result, RpcOutboundComputeCall? Call)> SendRpcCall(
        ComputeMethodInput input,
        RpcPeer peer,
        RpcCacheInfoCapture? cacheInfoCapture,
        CancellationToken cancellationToken)
    {
        var invocation = input.Invocation;
        var proxy = (IProxy)invocation.Proxy;
        var remoteComputeServiceInterceptor = (RemoteComputeServiceInterceptor)proxy.Binding.Interceptor;
        var rpcInterceptor = remoteComputeServiceInterceptor.RpcInterceptor;

        var ctIndex = input.MethodDef.CancellationTokenIndex;
        if (ctIndex >= 0 && invocation.Arguments.GetCancellationToken(ctIndex) != cancellationToken) {
            // Fixing invocation: set CancellationToken + Context
            var arguments = invocation.Arguments.Duplicate();
            arguments.SetCancellationToken(ctIndex, cancellationToken);
            invocation = invocation.With(arguments);
        }

        var (result, call) = await SendRpcCallOnce(input, invocation, rpcInterceptor, peer, cacheInfoCapture)
            .ConfigureAwait(false);
        if (cacheInfoCapture is null || result.Error is not RpcHashMismatchException)
            return (result, call);

        // It must be a new call: the server responds to a resent one based on the hash it got originally
        cacheInfoCapture.RequestValue();
        return await SendRpcCallOnce(input, invocation, rpcInterceptor, peer, cacheInfoCapture).ConfigureAwait(false);
    }

    protected async ValueTask<(Result Result, RpcOutboundComputeCall? Call)> SendRpcCallOnce(
        ComputeMethodInput input,
        Invocation invocation,
        Interceptor rpcInterceptor,
        RpcPeer peer,
        RpcCacheInfoCapture? cacheInfoCapture)
    {
        RpcOutboundComputeCall? call = null;
        try {
            var settings = new RpcOutboundCallSetup(peer) {
                CacheInfoCapture = cacheInfoCapture,
                // A service's own proxy must never reach the hub it came from - see GetOwnHubCallError
                MustNotCallOwnHub = invocation.Proxy is not InterfaceProxy,
            };
            using (settings.Activate()) {
                // No "await" inside this block!
                _ = input.MethodDef.InterceptorAsyncInvoker.Invoke(rpcInterceptor, invocation);
            }
            call = settings.ProducedContext!.Call as RpcOutboundComputeCall;
            if (call is null) { // This should never happen, but it's better to be safe than sorry
                Log.LogWarning(
                    "SendRpcCall({Input}, {Peer}, ...) got null call somehow - will try to reroute...",
                    input, peer);
                throw RpcRerouteException.MustReroute();
            }

            var resultTask = call.ResultTask;
            if (resultTask.IsCompletedSuccessfully)
                return (Result.NewUntyped(resultTask.GetAwaiter().GetResult()), call);

            var result = await resultTask.ConfigureAwait(false);
            return (Result.NewUntyped(result), call);
        }
        catch (Exception e) {
            return (Result.NewUntypedError(e), call);
        }
    }

    // Shared by both stale branches
    protected Computed NewStaleComputed(ComputeMethodInput input, IRemoteComputed existing, string operation)
    {
        var cacheEntry = existing.CacheEntry!;
        var staleComputed = NewRemoteComputed(input, Result.NewUntyped(cacheEntry.DeserializedValue), cacheEntry);
        existing.ChainSynchronizedSourceTo((IRemoteComputed)staleComputed);
        if (FusionInstruments.RemoteComputedCacheStaleValueCount.IfEnabled() is { } staleValueCounter) {
            var tags = new TagList { { "operation", operation } };
            staleValueCounter.Add(1, tags);
        }
        return staleComputed;
    }

    // If the hash is different, the entry must be updated even when the data is the same (e.g. the hasher was changed):
    // otherwise every next call sends the old hash and gets the same data again
    protected static bool IsIntact(RpcCacheEntry cacheEntry, RpcCacheValue newValue)
        => newValue.HasHash
            ? newValue.HashEquals(cacheEntry.Value)
            : newValue.DataEquals(cacheEntry.Value);

    protected RpcCacheEntry? UpdateCache(
        IRemoteComputedCache cache,
        RpcCacheKey key,
        RpcCacheValue? value,
        object? deserializedValue,
        Computed? existing = null)
    {
        // ReturnDefault: the entry is always the default one, whatever the call produced
        if (cache is DefaultValueRemoteComputedCache defaultValueCache)
            return defaultValueCache.NewEntry(key);

        var updateLogLevel = LogCacheEntryUpdateSettings.LogLevel;
        if (existing is not null && CacheLog.IfEnabled(updateLogLevel) is { } cacheLog) {
            if (LogCacheEntryUpdateSettings.MaxDataLength is var maxDataLength and > 0)
                cacheLog.Log(updateLogLevel, "Entry update: {Input}, value: {OldValue} -> {NewValue}",
                    existing.Input, ((IRemoteComputed)existing).CacheEntry?.Value.ToString(maxDataLength), value?.ToString(maxDataLength));
            else
                cacheLog.Log(updateLogLevel, "Entry update: {Input}", existing.Input);
        }

        try {
            if (value is null) {
                cache.Remove(key); // Error -> wipe cache entry
                return null;
            }

            cache.Set(key, value);
        }
        catch (Exception e) {
            // The call result is still valid, so it's used as if nothing was cached for it
            Log.LogWarning(e, "Cache update failed for key `{Key}`", key);
            return null;
        }

        return new RpcCacheEntry(key, value, deserializedValue);
    }

    protected IRemoteComputedCache? GetCache(ComputeMethodInput input)
        => input.MethodDef.ComputedOptions.RemoteComputedCacheMode switch {
            RemoteComputedCacheMode.Cache => RemoteComputedCache,
            RemoteComputedCacheMode.ReturnDefault => _defaultValueCache ??= NewDefaultValueCache(),
            _ => null,
        };

    protected Task TryReprocessServerSideCancellation(ComputeMethodInput input,
        Exception error,
        CpuTimestamp startedAt,
        ref int tryIndex,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || error is not OperationCanceledException || error is RpcRerouteException)
            return SpecialTasks.MustThrow;

        // If we're here, the cancellation is triggered on the server side / due to connectivity issue

        var cancellationReprocessingOptions = input.MethodDef.ComputedOptions.CancellationReprocessing;
        if (++tryIndex > cancellationReprocessingOptions.MaxTryCount)
            return SpecialTasks.MustThrow;
        if (startedAt.Elapsed > cancellationReprocessingOptions.MaxDuration)
            return SpecialTasks.MustThrow;

        var delay = cancellationReprocessingOptions.RetryDelays[tryIndex];
        Log.LogWarning(error,
            "{Method} #{TryIndex} was cancelled on the server side for {Category}, will retry in {Delay}",
            nameof(ComputeRpc), tryIndex, input.Category, delay.ToShortString());
        return Task.Delay(delay, cancellationToken);
    }

    // InvalidateXxx

    protected Task InvalidateOnError(Computed computed, Exception? error, string source)
    {
        if (error is RpcRerouteException)
            return InvalidateToReroute(computed, error, source);

        InvalidateToProduceError(computed, error, source);
        return Task.CompletedTask;
    }

    protected void InvalidateToProduceError(Computed computed, Exception? error, string source)
    {
        Log.LogWarning(error, "Invalidating to produce error: {Input}", computed.Input);
        computed.Invalidate(immediately: true, new InvalidationSource(source));
    }

    protected async Task InvalidateToReroute(Computed computed, Exception? error, string source)
    {
        Log.LogWarning(error, "Invalidating to reroute: {Input}", computed.Input);
        await RpcMethodDef.Hub.InternalServices.OutboundCallOptions.ReroutingDelayer
            .Invoke(RpcMethodDef, 1, default)
            .ConfigureAwait(false);
        computed.Invalidate(immediately: true, new InvalidationSource(source));
    }

    // Abstract methods

    protected abstract Computed NewRemoteComputed(
        ComputeMethodInput input,
        Result output,
        RpcCacheEntry? cacheEntry,
        RpcOutboundComputeCall? call = null);

    protected abstract IRemoteComputedCache NewDefaultValueCache();
}
