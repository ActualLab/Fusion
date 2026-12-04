# Defects found by coverage-gap agents (phase 7)

## UnbufferedPushSequence<T>.Complete() / DisposeAsync() (cov-a, C1)

- **Type / member**: `ActualLab.Channels.UnbufferedPushSequence<T>.Complete()`, `Complete(null)`, `DisposeAsync()`
  (the `ChannelClosedException` path of `Push(Result<T>)`).
- **Expected**: completing the sequence ends the enumeration; enumerating an already completed sequence yields nothing.
- **Actual**: `_pushAllowed` is `new SemaphoreSlim(0, 1)`. The enumerator releases it once per item it waits for,
  and the closure path of `Push` releases it once more. When both happen, the second `Release()` throws
  `SemaphoreFullException`: either from `Complete()` (if the enumerator released first) or from the enumerator's
  `MoveNextAsync` (if `Complete()` released first). Only `ObjectDisposedException` is caught there. So every normal
  "push items, then `Complete()`" sequence fails, as does enumerating after `Complete()`.
  `Complete(error)` with a non-`ChannelClosedException` error goes through the regular push path and works.
- **Tests**: `ActualLab.Tests.Channels.UnbufferedPushSequenceTest.EnumerationShouldYieldPushedItemsUntilComplete`,
  `ActualLab.Tests.Channels.UnbufferedPushSequenceTest.EnumerationAfterCompleteShouldYieldNothing`.
- **Status**: Fixed in `fix: UnbufferedPushSequence completes without SemaphoreFullException`
  and `fix: UnbufferedPushSequence fails the item in flight when enumeration ends`; then the type was removed
  (owner decision: unused in Fusion, its samples and ActualChat).

## ConcurrentInt32Generator.New / ConcurrentInt64Generator.New with a non-power-of-2 concurrency level (cov-a, C7)

- Not a defect: power of 2 is the contract; `NewShouldRejectNonPowerOf2ConcurrencyLevel` pins it.

## Delay chaos maker and retry logger (cov-b, C2)

- **`DelayChaosMaker.Act` (via `ChaosMaker.Delayed`)** — `x.Delayed(d)` builds `DelayChaosMaker(d, Next: x)`,
  and `ToString` renders it as `x.Delayed(d)`, but `Act` only delays and never calls `Next.Act`.
  Expected: delay, then run `x` (e.g. `TransientError.Delayed(0, 0).Act(...)` throws `TransientException`).
  Actual: completes without running `x`. Test: `ActualLab.Tests.Resilience.ChaosMakerTest.DelayedShouldRunNextAfterDelay`.
  **Fixed in `fix: DelayChaosMaker runs Next after the delay`.**
- **`RetryLogger.LogError`** — gates on `Log.IsEnabled(LogLevel.Error)` but writes the entry with `LogWarning`.
  Expected: an Error-level entry (matching the gate and the method name). Actual: a Warning-level entry.
  Test: `ActualLab.Tests.Resilience.RetryLoggerTest.LogErrorShouldWriteOneEntryWithReason`.
  **Fixed** (owner decision: it must log at Error) in `fix: RetryLogger.LogError logs at Error level`.

## `PropertyBagExt.TryGet<T>(bag, key, out value)` ignores `key`

- Type and member: `ActualLab.Collections.PropertyBagExt.TryGet<T>(this PropertyBag, string, out T)` and the
  `MutablePropertyBag` overload.
- Expected: looks the value up by `key`, as the untyped `TryGet(bag, key, out object?)` and `Get<T>(bag, key)` do.
- Actual: reads `bag[typeof(T)]`, so `bag.Set("name", "value").TryGet<string>("name", out _)` returns `false`,
  and any key returns the keyless value of type `T` when one exists.
- Test: `ActualLab.Tests.Collections.PropertyBagExtTest.TypedTryGetShouldLookUpByTypeOnly`.
- Status: Fixed in `fix!: PropertyBagExt.TryGet<T> has no key argument`. The overloads are removed (a typed lookup
  takes no key; `KeylessTryGet<T>(out T)` is the typed lookup). Breaking change: needs a changelog entry.

## Suspected: `RpcInboundContext` names the wrong expected call type

- **Type / member:** `ActualLab.Rpc.Infrastructure.RpcInboundContext` constructor
  (`src/ActualLab.Rpc/Infrastructure/RpcInboundContext.cs:70-72`).
- **Expected:** when an inbound message's call type id is rejected, the
  `RpcInboundInvalidCallTypeCall` error ("Invalid CallTypeId: ... expected 'X', but got 'Y'") names the
  call type of the method that was called.
- **Actual:** the constructor sets `MethodDef = NotFoundMethodDef` first and then passes
  `MethodDef.CallType.Id` as the expected call type, so the message always names the NotFound
  method's call type (Regular). For regular methods this is the same; for compute methods the
  message names the wrong expected type.
- **Test:** none fails on it. `RpcInboundInvalidCallTypeCallTest.UnsupportedCallTypeShouldBeRejected`
  covers the regular-method path only (ActualLab.Tests has no compute methods).
- **Status:** Fixed in `fix: RpcInboundInvalidCallTypeCall names the called method's call type`.

## FlushingRemoteComputedCache.Get returns values removed by Clear

- **Type / member:** `FlushingRemoteComputedCache.Get(RpcCacheKey, CancellationToken)` after
  `InMemoryRemoteComputedCache.Clear` (found through `SharedRemoteComputedCache`, which delegates to it).
- **Expected:** after `Set(key, value)` and `await Clear()`, `Get(key)` returns `null`.
- **Actual:** `Get(key)` returns the cleared value. `DelayedFlush` assigns `FlushingQueue = FlushQueue` and never
  resets it after the flush completes, and `Get` checks `FlushingQueue` before `Fetch`. `Clear` empties only the
  backing store, so the stale `FlushingQueue` keeps serving the value until the next flush replaces it.
- **Tests:** `ActualLab.Fusion.Tests.SharedRemoteComputedCacheTest.ClearShouldDropValuesSetBeforeIt`,
  `ActualLab.Fusion.Tests.FlushingRemoteComputedCacheTest.GetShouldReadTheStoreOnceFlushCompletes`.
- **Status:** Fixed in `fix: FlushingRemoteComputedCache.Get stops serving flushed entries`.

## FlushingRemoteComputedCache stops flushing after an idle or zero-delay flush (found in review)

- **Type / member:** `FlushingRemoteComputedCache.Set`, `Remove`, `Flush()` (`FlushTask ??= DelayedFlush(...)`).
- **Actual:** when `WhenInitialized` is complete and there is no delay to wait for, `DelayedFlush` runs its swap
  section synchronously and sets `FlushTask = null`; then `??=` stores the returned task in `FlushTask`, and nothing
  resets it again. So after an idle `Flush()` / `Clear()`, on construction of a versioned cache (`Initialize` calls
  `Clear()` on an idle cache), or on the first `Set` with `FlushDelay = Zero`, every later `Set` / `Remove` stays
  in `FlushQueue` and is never written, and `Set(k, v); await Clear(); Get(k)` returns `v`.
- **Tests:** `FlushingRemoteComputedCacheTest.FlushShouldWriteSetsMadeAfterAnIdleFlush`,
  `ClearShouldDropValuesSetBeforeItAfterAnIdleClear` (unversioned and `Version = "v1"`),
  `ZeroFlushDelayShouldFlushEverySet`.
- **Status:** Fixed in `fix: FlushingRemoteComputedCache keeps flushing after an idle or zero-delay flush`.

## `AsyncChainExt.RetryForever` / `Retry` (found while fixing the items above)

- `RetryForever` built the chain name as `x.RetryForever(<delays>` with no closing paren, and
  `Retry(retryDelays, tryCount: null, clock, log)` dropped `clock` when it delegated to `RetryForever`.
- **Status:** Fixed in `fix: AsyncChain.RetryForever name and Retry(tryCount: null) clock`;
  `AsyncChainTest.RetryWithoutTryCountShouldRetryForever` checks the closing paren.

## Suspected: `SymbolModelBinder` / `TypeRefModelBinder` bind a missing value (cov-g)

- **Type / member:** `SymbolModelBinder.BindModelAsync` and `TypeRefModelBinder.BindModelAsync`
  (`src/ActualLab.Fusion.Server/Internal/SymbolModelBinder.cs:16-20`, `TypeRefModelBinder.cs:16-20`).
- **Expected:** a missing request value leaves the model unbound (or fails), as `MomentModelBinder` does.
- **Actual:** `FirstValue ?? ""` turns a missing value into `Symbol.Empty` / `TypeRef("")` and reports success.
  Neither `new Symbol(string)` nor `new TypeRef(string)` throws, so the `catch` -> `Failed()` branch looks
  unreachable.
- **Test:** none pins it; `SymbolModelBinderTest` / `TypeRefModelBinderTest` cover only present values.
- **Status:** fixed (owner decision): a missing value fails binding, like `MomentModelBinder`.

## Suspected: `DbHintFormatterOptionsExtension` configures a throwaway formatter (cov-g)

- **Type / member:** `DbHintFormatterOptionsExtension.ApplyServices`
  (`src/ActualLab.Fusion.EntityFramework/Internal/DbHintFormatterOptionsExtension.cs:18-20`).
- **Actual:** it calls `Configure(services)` on an instance made by `CreateInstance()` and then registers the
  formatter *type*, so EF creates a different instance. Any state `Configure` sets on itself is lost; only its
  service registrations survive.
- **Test:** none.
- **Status:** fixed (owner decision): the configured instance itself is registered.

## Suspected: a throwing factory stays in the `ComponentInfo` / `ParameterComparerProvider` caches (cov-g)

- **Type / member:** `ComponentInfo.Get` (`src/ActualLab.Fusion.Blazor/ParameterComparison/ComponentInfo.cs:27`)
  and `ParameterComparerProvider.Get(Type?)` (`ParameterComparerProvider.cs:38`).
- **Actual:** `GetOrAdd` stores the `LazySlim` entry before its factory runs. When the factory throws
  (a non-component type, a non-comparer type), the entry stays in the static cache and rethrows on each access,
  so every distinct invalid type grows the cache permanently.
- **Test:** `ComponentInfoTest.GetShouldRejectNonComponentTypes` and
  `ParameterComparerProviderTest.GetShouldRejectNonComparerTypes` check only the exception.
- **Status:** fixed (owner decision): the type is validated before the cache lookup.

## A disposed `ComputedState` stayed reachable from a thread-static field

- **Test**: `ActualLab.Fusion.Tests.ComputedStateDisposalTest.DisposedStateShouldNotStayInDependantsTest`
  ("Expected weakState.IsAlive to be False, but found True").
- **Observed**: it fails 100% when run in isolation, already at the baseline commit d5f5a985d; it passes when other
  tests of its class (or of the time-sensitive slice) ran first, which is how the baseline recorded it as passed.
  Disposing the service containers of earlier tests in the same process also made it fail (fixed in the test
  infrastructure by not disposing them, as before the restructuring).
- **Ruled out** (by the phase 4 agent): the test infrastructure (logging, `ITestOutputHelper`), the pooled
  `ArrayBuffer`s and the other `src` changes of 49d846e0a, `GracefulDisposeDelay`, tiered JIT.
- **Root cause** (found with a console repro + process dumps): `ExecutionContextExt.Start` stored its task factory in a
  `[ThreadStatic]` field and never cleared it. `ComputedState` starts its update cycle with
  `ExecutionContextExt.Start(Default, UpdateCycle)`, a delegate bound to the state, so the thread that started it kept
  the state alive until that thread called `Start` again or exited (a pool thread retires after ~20 s idle). SOS `gcroot`
  doesn't report thread-static roots, which is why the dumps showed "0 roots" for a live object. The same applied to
  every other `Start` caller (`RemoteComputeMethodFunction`).
- **Status:** fixed in `fix: ExecutionContextExt.Start doesn't keep its task factory alive`; regression test
  `ExecutionContextExtTest.StartShouldNotKeepTaskFactoryTargetAlive` (fails without the fix); the Fusion test now passes
  in isolation.

## RpcHttpClient's request headers wait for an unrelated HTTP/2 flush (phase 8, flake triage)

- **Type / member:** `ActualLab.Rpc.Clients.Internal.DuplexHttpContent.SerializeToStreamAsync`
  (`src/ActualLab.Rpc/Clients/Internal/DuplexHttpContent.cs:23`), used by `RpcHttpClient.CreateConnection`.
- **Expected:** the duplex POST gets its response headers as soon as the server responds.
- **Actual:** SocketsHttpHandler queues the HEADERS frame of a request with content with `mustFlush: false`
  (`Http2Connection.SendAsync`: only `Expect: 100-continue` and extended CONNECT requests flush it), and
  `DuplexHttpContent` writes nothing until the response arrives. So the headers leave the client only when an
  unrelated write flushes the connection - on a new connection, usually the SETTINGS ack. If the server's SETTINGS
  is processed before the headers are queued (a timing that load makes likely), or the connection is already idle,
  the request sits in the client's buffer until the connect timeout. Seen as
  `RpcHttpReconnectTest.ConcurrentDuplexPostsNeedSeparateHttpClientsTest` failing after 20 s with
  `TaskCanceledException` in `Http2Stream.ReadResponseHeadersAsync` (run 261203-164910, phase A).
  Deterministic repro: a duplex POST on an HTTP/2 connection warmed up by a GET hangs every time (2/2, 20 s).
  In production this shows up as a sporadic `RpcHttpClient` connect timeout followed by a reconnect.
  The same bug caused every recorded failure of `RpcHttpBasicTest.UnsupportedFormatTest_PeerStateMonitor`
  (runs 261122-203959, 261129-234059, 261203-144926): the first connect timed out after 10 s, so the peer
  terminated with `RpcTimeoutException` and the monitor never saw the expected `RpcWireFormatException`.
- **Test:** `ActualLab.Tests.Rpc.RpcHttpReconnectTest.DuplexPostOnIdleConnectionShouldGetResponseHeaders`.
- **Status:** Fixed in `fix: DuplexHttpContent flushes the HTTP/2 request headers`
  (`SerializeToStreamAsync` flushes the request stream before handing it out).

## RedisQueue.Dequeue ignores cancellation while the queue is empty (phase 8, flake triage)

- **Type / member:** `ActualLab.Redis.RedisQueue.Dequeue` and `RedisQueue<T>.Dequeue`
  (`src/ActualLab.Redis/RedisQueue.cs:52`, `:126`).
- **Expected:** cancelling the token ends a pending `Dequeue` with `OperationCanceledException`.
- **Actual:** the loop waits for the enqueue notification with `WaitResultAsync`, which reports cancellation as a
  `Result` with an error instead of throwing; `Dequeue` ignores the error and loops. `RedisDb.Database.Get(token)`
  completes synchronously once the database is resolved, so it never observes the token either. A cancelled
  `Dequeue` on an empty queue keeps issuing RPOP against Redis with no delay until an item arrives, and then
  returns it to a caller that has given up on it.
- **Found by:** rewriting `RedisQueueTest.DistributionTest` to stop its readers by cancellation (it hung).
- **Test:** `ActualLab.Tests.Redis.RedisQueueTest.DequeueShouldStopOnCancellation` (fails after 10 s without the fix).
- **Status:** Fixed in `fix: RedisQueue.Dequeue honors cancellation`.

## RedisQueue.Dequeue spins after the queue is disposed (phase 8 review follow-up)

- **Type / member:** `RedisQueue.Dequeue` and `RedisQueue<T>.Dequeue` (`src/ActualLab.Redis/RedisQueue.cs`).
- **Expected:** a `Dequeue` pending on an empty queue ends when the queue is disposed.
- **Actual:** a disposed `RedisTaskSub` cancels the pending message source and hands out pre-cancelled ones after
  that, so `WaitResultAsync` returns at once on every iteration and the loop issues RPOP against Redis with no delay,
  forever, unless the caller's token is cancelled. Predates the cancellation fix above.
- **Test:** `ActualLab.Tests.Redis.RedisQueueTest.DequeueShouldStopWhenQueueIsDisposed` (times out after 10 s without
  the fix).
- **Status:** Fixed in `fix: RedisQueue.Dequeue stops when the queue is disposed`: the loop throws
  `ObjectDisposedException` once the subscription's `StopToken` is cancelled.

## The TypeScript client recomputes every remote computed after a reconnect (phase 8, flake triage)

- **Type / member:** `RpcClientPeer._reconnect` (`ts/packages/rpc/src/rpc-peer.ts`),
  the `RpcOutboundComputeCall.getReconnectStage` override (removed), and on the
  TS server side, the invalidation callback in `FusionHub._wrapServerMethod` (`ts/packages/fusion-rpc/src/fusion-hub.ts`).
- **Expected (the .NET client's contract):** a reconnect to the same server peer reports every sent call in
  `$sys.Reconnect` with its stage; a compute call the server still knows keeps its result, and the server sends its
  invalidation when it's due. Only a call the server doesn't know (e.g. invalidated during the outage), a failed
  reconciliation, or a peer change invalidates a compute call that has its result; in-flight calls are resent in the
  same cases.
- **Actual:** the TS client left compute calls that had their result out of `$sys.Reconnect` and invalidated all of
  them on every reconnect, so each one cost a second server call after even a brief outage. Confirmed by the owner
  as unintended, a leftover of the port. A TS server also kept an inbound compute call registered after it had sent
  its invalidation, so with the client fixed alone, an invalidation lost during an outage would never be redelivered.
- **Found by:** the triage of `TypeScriptRpcE2ETest.ReconnectMatrix(F3)` (plan.md, flaky item 2).
- **Tests:** `fusion-rpc-reconnect-semantics.test.ts` (5 cases: same-peer result kept, invalidated during the outage,
  peer change, in-flight call on the same / a different peer); `TypeScriptRpcE2ETest`: `ReconnectMatrix(F5)` and
  `AutoReconnection` now assert the computed stays consistent across a reconnect, `ReconnectMatrix(F6)` checks the
  invocation count like the .NET cell.
- **Status:** Fixed in `fix(ts): compute calls keep their results across a reconnect, like the .NET client`.

## RpcSharedObjectTracker never checks the limits of a peer that reconnects often (phase 8, flake triage)

- **Type / member:** `ActualLab.Rpc.Infrastructure.RpcSharedObjectTracker.Maintain`
  (`src/ActualLab.Rpc/Infrastructure/RpcObjectTrackers.cs`), started by `RpcPeer.OnRun` for every connection.
- **Expected:** `RpcLimits.CallCountLimit` and `ObjectCountLimit` are checked at least once per
  `ObjectReleasePeriod` (10 s by default) of the peer's lifetime; a peer over a limit is reset and disconnected.
- **Actual:** every new connection started a fresh `Maintain`, which waited a full `ObjectReleasePeriod` before its
  first check. A same-peer reconnect keeps inbound calls and shared objects, so a client that reconnected more often
  than the period kept them on the server and never had its limits checked: the server-side protection was bypassed.
- **Found by:** the fix of the `RpcInboundCallAbortTest.CallCountLimitResetShouldCancelRunningInboundCalls` flake.
- **Tests:** `ActualLab.Tests.Rpc.RpcInboundCallAbortTest.CallCountLimitShouldBeEnforcedWhenPeerReconnectsOften`
  (the server peer is over the limit and reconnects every ~250 ms with a 1 s period; without the fix its calls are
  still running after 5 s; the test also checks that no connection outlived the period);
  `RpcLimitsTest.OutboundBacklogShouldNotTripCallCountLimitRightAfterReconnect` (200 calls queued during an outage
  must not reset the client peer when it reconnects past the check time).
- **Status:** Fixed in `fix: RpcSharedObjectTracker checks limits even when a peer reconnects more often than
  ObjectReleasePeriod` and its follow-up: the next check time is a tracker field that survives reconnects, so a
  reconnect past it checks the limits right away. Until the connection is `ObjectReleasePeriod` old, the check counts
  only what the remote peer controls (inbound calls and shared objects, not the outbound backlog of the outage), and
  stale shared objects aren't released, so the remote peer can re-ack the streams it reconnects to first.

## G4 coverage exceptions

No method that both baseline runs covered is left uncovered: each of the 13 methods the restructuring stopped
covering, and the portable `Read` / `Write` / `WriteWithArgumentData` of `RpcByteMessageSerializerV4Compact` and
`V5Compact` (item R4), now has a direct test. What remains partial depends on the OS, not on the tests:

- `FilePath.IsWritableByOtherUsers` (`IO/FilePathTest`): on Windows and on .NET Framework the method returns `false`
  before reading permission bits, so only Unix runs (Linux/macOS CI) execute the `UnixFileMode` branch the test
  checks there.
- The portable serializer paths are selected only on big-endian hardware (`SupportsNativeLittleEndian` is
  `BitConverter.IsLittleEndian`; no setting or input shape selects them), so no RPC traffic in the suite reaches them
  on x64/ARM64. `Rpc/RpcByteMessageSerializerPortablePathTest` calls them directly and checks that they produce and
  read the same bytes as the `NativeLittleEndian` paths, which is the wire compatibility a big-endian peer relies on.

## Changelog notes

- **Breaking:** `PropertyBagExt.TryGet<T>(this PropertyBag, string key, out T)` and its `MutablePropertyBag`
  overload are removed; they ignored `key`. Use `KeylessTryGet<T>(out T)` to look a value up by type,
  or `TryGet(key, out object?)` to look it up by key.
- **Breaking:** `UnbufferedPushSequence<T>` (ActualLab.Channels) is removed; nothing used it.
- `RetryLogger.LogError` logs at Error level (it used to write a Warning while checking for Error).
- When a remote computed cache flush fails, `Get` stops serving its entries right away instead of serving them
  until the next flush.
- `RpcHttpClient` no longer hits a sporadic connect timeout: the HTTP/2 request headers are flushed right away.
- `RedisQueue.Dequeue` / `RedisQueue<T>.Dequeue` honor cancellation (they used to keep polling Redis).
  Behavior change: a `Dequeue` whose token is already cancelled now throws `OperationCanceledException` even when
  the queue isn't empty (it used to return an item). A `Dequeue` on a disposed queue, or pending when the queue is
  disposed, throws `ObjectDisposedException` (it used to poll Redis forever).
- Fusion.Server: `SymbolModelBinder` / `TypeRefModelBinder` fail binding on a missing value; an optional `Symbol?` /
  `TypeRef?` action parameter now gets null or its declared default instead of an empty instance.
- Fusion.Blazor: `ComponentInfo.Get` validates its argument up front; `Get(null)` throws `ArgumentOutOfRangeException`
  instead of `ArgumentNullException`, and the error names the `componentType` parameter.
- Core: `ExecutionContextExt.Start` no longer keeps the task factory (and so its target, e.g. a disposed
  `ComputedState`) alive in a `[ThreadStatic]` field.
- Rpc: `RpcLimits.CallCountLimit` and `ObjectCountLimit` are enforced on a peer that reconnects more often than
  `ObjectReleasePeriod`; such a peer used to skip the check entirely.

- **Behavior change (TypeScript client):** a reconnect to the same server no longer invalidates remote computeds
  that have their values; they stay consistent and get invalidated by the server, as on the .NET client. A
  reconnect to a different (e.g. restarted) server still invalidates them. Code that relied on a reconnect
  refreshing every remote computed must invalidate them itself.
- **Upgrade order (TypeScript):** a client that keeps compute results across a reconnect relies on the server
  unregistering a compute call once its invalidation is due. A TS-hosted server (`@actuallab/fusion-rpc`) must be
  upgraded before or together with TS clients; .NET servers are unaffected.
