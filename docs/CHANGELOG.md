# Changelog

All notable changes to **ActualLab.Fusion** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

`+HexNumber` after version number is the commit hash of this version.
It isn't included into the NuGet package version.

To track updates in real time, see ["Fusion/🎉Releases" on Voxt.ai](https://voxt.ai/chat/s-1KCdcYy9z2-uJVPKZsbEo).


## 17.0.10+e0649a85f | npm: 17.0.10

Release date: 2027-01-01

A small release that lets TypeScript clients keep retrying when a server doesn't support their wire format yet.
There are no breaking changes, and the .NET packages differ from 17.0.8 only in a doc comment.

### Added
- `RpcHub.terminalErrorDetector` and `RpcClientPeer.terminalErrorDetector` in TypeScript, the counterpart of .NET
  `RpcPeerOptions.TerminalErrorDetector`. Return `false` for `RpcWireFormatError` to make the client retry when
  the server rejects its wire format, e.g. during a rolling update, rather than stop. A rejected format is still
  terminal by default, see [Terminal errors](./PartTS-Rpc.md#terminal-errors).

### Changed
- `RpcClientPeer.unsupportedFormat` in TypeScript is triggered on every rejection, so it no longer means that the peer
  has stopped if your `terminalErrorDetector` lets it retry.

## 17.0.8+c303054ca | npm: 17.0.8

Release date: 2027-01-01

This release adds helpers that batch the items of async sequences, in both .NET and TypeScript, and makes TypeScript
stream senders send ready items in one message, like .NET ones do. There are no breaking changes.

### Added
- `Batch`, `BatchAndFlatten` and `Flatten` for `IAsyncEnumerable<T>` in `ActualLab.Core`, and the same `batch`,
  `batchAndFlatten` and `flatten` in `@actuallab/core`. `Batch` groups the items of a sequence into arrays, limited by
  size and delay, see `BatchOptions`. `BatchAndFlatten` releases them together without creating an array per batch,
  so `RpcStream` can send a batch in one message, see [Batching Items by Time](./PartR-RpcStream.md#batching-items-by-time).

### Changed
- TypeScript stream senders send the items that are ready in one message, like .NET ones: up to 64 items by default,
  and never more than `ackAdvance` allows.
  The new `batchSize` option of `RpcStream` changes this limit; use a smaller one for large items. The sender never waits
  for more items, so a slow source still sends them one by one. This applies to real-time streams, too.
  If an item can't be serialized, the ones in the same message aren't sent either.
  Use `batchSize: 1` to send a stream that .NET reads as `RpcStream<byte>` in a JSON format: .NET expects a Base64
  string there instead of an array.
- `RpcStreamSender.lastAckIndex` in TypeScript returns the latest acknowledgement as soon as it's received. It used to
  change only when the sender processed it; use `onAckProcessed` to track that.

### Fixed
- When a TypeScript stream couldn't serialize an item, it could send the next ones after the error. Now the error is
  the last thing it sends, and a reconnect gets the same error.
- `RpcStreamSender.minRttMs` in TypeScript takes the items sent with `sendBatch` into account. Their acknowledgements
  used to give no sample, or one that's too high.
- `TestExt.When` in `ActualLab.Testing` ignored failures of assertions like `Contain(...)`, the ones that support `.Which`,
  on every check but the first one, so it could return before its condition is met. Tests that passed because of that may
  fail now.

## 17.0.4+f43a73775 | npm: 17.0.4

Release date: 2027-01-01

This release adds version 7 of the RPC formats, which need noticeably less traffic, and contains the fixes from
a large audit of the Fusion codebase. Three of them matter most: the RPC call of a remote computed value is released
once nothing references the value, servers are better protected from untrusted clients, and calls and streams survive
reconnects more reliably. Thanks to Valerii Abrosimov for the audit reports.

Read "Breaking Changes" before you update. V7 formats are the default, so update servers before clients, or pin
the old format if you can't.

### Breaking Changes

**RPC: compatibility with older peers**
- The default RPC format is `msgpack7` instead of `msgpack6`, and `json7np` instead of `json5np` in the TypeScript
  client. Older servers don't serve V7 formats and reject such clients, so update servers before clients. If servers
  call each other, or a client has to work with an older server, pin the old format until everything is updated:
  `rpc.ConfigureWireFormats(f => f.DefaultFormat = f["msgpack6"])` in .NET,
  `RpcRefBuilder.forClient(url, "json5np")` in TypeScript. Older clients can connect to newer servers:
  they specify their format, and a custom client that doesn't (the `f` URL parameter) now gets `msgpack7`.
  See [Default Format](./PartR-Serialization.md#default-format).
- Formats older than V7 are a bit less efficient for compute methods than before: hashes of cached values are
  binary now, and these formats have to convert them to base64 text and back.
- `RequireReconnectProof` is `true` by default. A server rejects reconnects without a proof to a live
  peer. Set it to `false` while you still have clients that don't send one: .NET clients of earlier versions
  with a custom `ConnectionUriResolver`, .NET and TypeScript clients older than v14.2, and TypeScript clients
  in a page served over plain `http`. A custom `connectionUrlResolver` in TypeScript has to add
  `peer.computeReconnectProof()` itself. See [RequireReconnectProof](./PartR-CO.md#requirereconnectproof).
- `RpcStream.AckAdvance` can't exceed the new `RpcLimits.MaxAckAdvance` (2048), and `AckPeriod` can exceed
  neither `RpcLimits.MaxAckPeriod` (1024) nor `AckAdvance`. Sending a stream with other values fails, and so does
  receiving one whose `AckAdvance` is over the limit. If you use larger values, lower them or raise the limits on
  both sides.
- The keyed MessagePack formats write a `[DataContract]` enum as a number instead of a map. Older and newer
  peers can't read each other's values of such enums, so update both sides together if you use these formats.
- The HTTP/2 RPC endpoint responds with 415 unless the content type is `application/octet-stream`.
  Fusion clients send it already.

**RPC: headers, hashes and formats**
- `RpcOutboundCallOptions.Hasher` returns `byte[]` instead of a string, and the default one returns 9 bytes instead
  of 18. Older peers can still talk to newer ones, but they refetch the cached values whose hash changed.
- `RpcCacheValue.Hash` is `byte[]`, and it's serialized as bytes. `RemoteComputedCache` with a non-empty `Version`
  is cleared once after the update. If your cache serializes `RpcCacheValue` in some other way, drop its old data.
- `RpcHeader` stores either text or bytes: use `AsText()` or `AsBytes()` instead of `Value`. `RpcHeader` and
  `RpcHeaderKey` aren't serializable anymore.
- Custom `RpcMessageSerializer`s: `Read` and `Write` get the previous message of the same frame, and
  the `NativeLittleEndian` members are removed.
- `IRemoteComputed.CacheEntry` has a setter now, so custom implementations must add it.

**RPC and commands**
- `ISystemCommand` is an `IBackendCommand<Unit>` now, and `AuthBackend_SetSessionOptions` is a backend command,
  so only backend peers can send them. `ILocalCommand` never runs via RPC, even from a backend peer.
- `[RpcMethod]` without an explicit `RemoteExecutionMode` keeps the mode of its service instead of resetting it.
- Disconnected server peers are removed sooner, and their number is limited: they're kept for 1 minute, or for 25%
  of the total connected time (3-15 minutes) if the client was connected for at least a minute. See
  `RpcPeerOptions.ServerPeerShutdownTimeoutProvider` and `ServerPeerPoolFactory`.
- `RpcMethodDef.HasPolymorphicArguments` is a property, and `RpcFrameBasedTransport.DecodeFrame` requires
  `maxFrameSize`. This affects only custom transports and code compiled against an earlier version.

**Fusion**
- Waiting for a remote computed value doesn't keep it alive, same as for a local one. If nothing else references
  the value, `WhenInvalidated`, `When` and `Changes` may never complete, and `Invalidated` handlers may never run;
  an unreferenced `ComputedState<T>` stops updating. Reference the value or a state that uses it, or pass
  a `CancellationToken` that stays in use, such as the `stoppingToken` of a hosted service. The same is true
  in TypeScript. See
  [Waiting Doesn't Keep Computed Values Alive](./PartF-MM.md#waiting-doesn-t-keep-computed-values-alive).
- Custom implementations of `IRemoteComputed` and `IComputedMethodComputed` must implement
  `IRegisteredComputed.WeakRef`. `RemoteComputed.Dispose` invalidates the computed.
- A distributed service fails at startup if its implementation enables consolidation for an RPC method.
  Such a setting was silently ignored before. Remove it, or move it to a compute method that isn't called via RPC.
- `OperationEvent.SetDelayBy` throws if `LoggedAt` isn't set yet, so call it after `Operation.AddEvent`. This also
  affects `IOperationEventSource` implementations calling it in `ToOperationEvent`. Previously such an event
  was due immediately.
- An invalidation recorded for an inherited method of a client proxy names the client's own interface. If its base
  interface is registered as a service too, hosts running an earlier version drop such invalidations during
  a rolling update.

**Authentication and servers**
- `IAuth.GetUser(session)` returns identities with blank secrets. Use `IAuthBackend.GetUser` if you need them.
- `Auth_SignOut` that kicks several sessions tries all of them, and throws if any of the sign-outs fails.
- `AddControllerFilter` removes the controllers its filter rejects. It had no effect before, so check your filters.
- `RenderModeHelper.GetModeChangeUrl` returns a URL relative to the app's base URI.

**Core**
- `IConfiguration.GetSettings` and `IServiceCollection.AddSettings` moved to the `ActualLab.Rpc.Server` package.
  The namespace is the same, so you only need to reference the package. It doesn't target .NET Standard and
  .NET Framework; bind settings with `Microsoft.Extensions.Configuration.Binder` there. Settings are also validated
  against every validation attribute rather than just `[Required]`.
- `IResult.Value` throws if the result is an error, like `Result<T>.Value`, and so does the untyped
  `UICommander.Call(ICommand)` when its command fails. Use the new `IResult.ValueOrNull` to get `null` instead;
  custom `IResult` implementations must add it.
- The untyped `Deconstruct` gives `null` rather than `default(T)` for a failed `Result<T>` or `UIActionResult<T>`,
  and the one of `State` is an explicit `IResult` member.
- `ListParser` keeps a trailing empty item: `"a,"` is `["a", ""]` rather than `["a"]`.
- `Require()` uses the `MustExist` requirement declared by the type, if there is one.
- `Add` of `HashSetSlim`, `RefHashSetSlim` and `SafeHashSetSlim` types returns `false` for a duplicate.
- `StochasticCounter` stops at its bounds.
- `Temporary<T>` is removed.
- `ApiNullable8.From` returns `ApiNullable8<T>` rather than `ApiNullable<T>`.

**Redis**
- `RedisConnector` no longer replaces its connection after a disconnect, because StackExchange.Redis restores it,
  along with the subscriptions. `Reconnect`, `WatchdogTestPeriod` and `WatchdogReconnectDelay` are removed,
  `ReconnectDelays` is renamed to `ConnectRetryDelays`, `GetMultiplexer` returns the multiplexer itself, and
  `RedisComponent<T>.GetTemporary` is removed: use `Get`. The connection factory isn't called again once
  connected, so new credentials it could return aren't picked up.
- `AddRedisDb<T>` doesn't replace the connector of the untyped `RedisDb`.

**RestEase and dependency injection**
- The handler turning HTTP 500 responses into exceptions is added only to the clients registered with
  `AddClient`, not to every `IHttpClientFactory` client. `AddHttpMessageHandlerToAllClients()` brings the old behavior back.
- `services.Configure<TOptions>(...)` callbacks accumulate. Fusion's overload used to drop the callback if the same
  options were already configured.
- `ReplaceFactory` wraps the last registration of any kind, not only a factory.

**Interception and plugins**
- `protected internal` virtual methods are proxied, and the interceptor of typed factories is transient.
- `FileSystemPluginFinder` matches its exclusion regex against file names rather than full paths, and its
  `CacheDir` is empty by default: the directory is resolved on use.

### Added
- Version 7 of RPC formats: `msgpack7`, `msgpack7c`, `json7`, `json7np`, and the opt-in `msgpack7k`, `msgpack7ck`,
  `mempack7(c)` and `nmsgpack7(c)`. In a simulated reconnect that revalidates 1,500 cached values, `msgpack7c` sends
  and receives 29% less data than `msgpack6c` without compression, and 30% less with LZ4.
  The TypeScript client supports `json7`, `json7np`, `msgpack7` and `msgpack7c`. See [Version 7](./PartR-Serialization.md#version-7).
- `msgpack7cp`, a variant of `msgpack7c` that sends 2 bytes of a cached value's hash instead of 9. It reduces outbound
  traffic at the cost of inbound one.
- `DeflateByteCodec` for the `-d` and `-df` variants of RPC formats. It works on every platform except
  .NET Framework, and compresses small frames better than LZ4.
- `RpcWireFormat.Hasher` and `HashPrefixSize`.
- `TypeRef.ResolveFilter` can reject a type name before the type is loaded. Set it if untrusted clients can send
  polymorphic arguments. See
  [Limiting the Types a Client Can Name](./PartR-Serialization.md#limiting-the-types-a-client-can-name).
- `RpcServerPeerPool` limits the number of disconnected server peers.
- `RpcLimits.ReconnectCallTimeout` (30 seconds): if a peer doesn't reply to `$sys.Reconnect` in time, the calls with
  `AllowResend` are resent, and the others fail.
- `Invalidation.IsActiveOrCapturing`, `User.WithoutIdentitySecrets()` and `ValueTaskExt.AsTaskSafely`.
- `StatefulComponentBase.OwnsState`: set it to `false` if the state is shared, so the component won't dispose it.

### Changed
- `RpcCompressionOptions.MinCompressedFrameSize` is 32 bytes by default (was 256). It's local to the sender, so peers
  may use different values.
- The first frame of a compressed RPC connection is never compressed, because it may contain the reconnect secret.
- If a cached remote value is unchanged, but its hash is different, the new hash is stored in the cache.
- The command duration metric has a new `reroute` outcome, and a cancellation that the caller didn't ask for is
  an `error` rather than `cancel`, so check your dashboards and alerts.
- `ComputedStateComponent` uses `UseParametersSetAsyncRenderPoint` for its second render point again, so render
  counts change for components that enable only one of the two.
- TypeScript stream senders use the same defaults as .NET: an ack period of 30 and an ack advance of 61, rather
  than 256 and 128.
- MemoryPack 1.22.0 is the minimum version now. It fixes reads outside of the buffer on malformed data
  ([GHSA-4pfq-6gc2-qch5](https://github.com/Cysharp/MemoryPack/security/advisories/GHSA-4pfq-6gc2-qch5)), also in your own
  `VersionTolerant` types. The binary format is the same. On targets older than .NET 10, its generator warns about
  `DateTimeOffset` members (`MEMPACK043`), because their layout depends on the runtime.
- MessagePack 4.1.2 is the minimum version now. If you stored your own `[DataContract]` collection classes, such as
  `class Tags : List<string>`, with MessagePack 4.0.0 - 4.1.1, read its
  [compatibility note](https://github.com/MessagePack-CSharp/MessagePack-CSharp/releases/tag/v4.1.2) before you update.
  The format of `ApiList`, `ApiMap` and `ApiSet` is the same.
- Nerdbank.MessagePack 1.4.108 is the minimum version now.
- `ActualLab.Core` no longer depends on the `Microsoft.Extensions.Configuration` packages.

### Documentation
- [Memory management](./PartF-MM.md) describes the lifetime of remote computed values.
- The [commands](./PartC-CI.md) docs warn about exposing methods that accept any command via RPC.
- The [authentication](./PartAA.md) docs say that Fusion's authentication is a prototype to build on.

### Fixed

**RPC and Fusion clients**
- The RPC call of a remote computed value is released once nothing references the value. Previously every value
  that wasn't invalidated stayed in memory and in the call lists of both peers. TypeScript clients no longer
  evict compute calls as completed ones.
- An idle peer no longer keeps its last inbound call in memory, with its computed value and everything
  the value depends on. Cancellation callbacks see `RpcInboundContext.Current` of their own call.
- A peer could stay "connected" to a dead connection forever, because concurrent `Cancel` and
  `CancelAndDisposeSilently` calls could drop cancellation callbacks.
- A new non-reconnectable stream could fail right after connecting, and a stream sent from TypeScript to .NET
  didn't survive a reconnect.
- A stream sender stops its source as soon as the client is done, even while the source is pending.
- Value-type items of polymorphic streams are delivered.
- A call cancelled before it's sent isn't sent, a call whose message can't be prepared fails instead of
  hanging, and a reconnect doesn't make the server send the same result twice.
- An error in one call's routing or delay handler doesn't affect other calls.
- A new connection of a server peer doesn't wait for the handshake of the one it replaces.
- A failed cache write doesn't fail the call, and an explicit flush of the remote computed cache can't deadlock.

**Security and untrusted input**
- Malformed or deeply nested data fails with an exception instead of a stack overflow or
  a read outside of the buffer, in the MemoryPack formatters, the LZ4 decoder and serialized envelopes.
- A client that doesn't specify its format is rejected if the server's default format is backend-only. Previously
  it got this format. `RpcWireFormatResolver.GetClientRejectionReason` takes `RpcRef` instead of a format key.
- Arguments of abstract types are checked on every call from a non-backend peer, so a backend command
  can't be passed as an argument of another type.
- The size limit that applies before the handshake covers decompressed frames.
- The redirect for an invalid session stays on the same site, and `RedirectUrlHelper` accepts only `http` and
  `https` URLs.
- Sanitized values are masked in the command payload on traces, and the query is masked in the
  WebSocket server's logs on .NET Framework.

**Commands and invalidation**
- Recorded calls of inherited and overloaded methods are invalidated properly, and invalidation failures of
  `ValueTask<T>` methods are reported.
- Handlers of a service added twice are registered once, and `[DeferredInvalidationMode]` works on
  `ICommandHandler<T>` implementations.
- Client interfaces sharing an inherited compute method have their own options.
- `ComputedCancellationReprocessingOptions.None` turns the retries off; it still allowed one before.
- Operation scopes and deferred invalidation contexts can't be opened while invalidations are captured, same as
  during invalidation.

**Entity Framework**
- `DbEntityResolver` no longer queries the keys left from earlier batches.
- Operation and event log trimmers work with EF Core versions without `ExecuteDeleteAsync`.
- A transient error wrapped into `RetryLimitExceededException` is retried.
- Paging extensions support nullable keys.

**Servers and Blazor**
- `AddAuthControllers` registers everything `AuthController` needs.
- `exposeBackend: true` keeps the RPC server options configured earlier.
- Render mode URLs work when the app is hosted under a sub-path.
- `StatefulComponentBase` removes its state event handler on disposal, `SuspendStateHasChanged` suspends renders, and
  a component may override a parameter of its base type.

**Core, serialization and plugins**
- `IndexOf` and `LastIndexOf` for `IReadOnlyList<T>` no longer overflow the stack for `List<T>`.
- The untyped `Deconstruct` of a failed `Computed<T>` or state returns the error instead of throwing it.
- `Connector<T>` doesn't publish a connection that was dropped right after it was established.
- Serializing an argument list while another one is being serialized on the same thread doesn't corrupt it.
- `NewtonsoftJsonSerializer` reads characters that don't fit into the caller's buffer.
- Method parameters named like something in the generated code don't break generated proxies and TypeScript clients.
- A native DLL in the plugin folder and a corrupted plugin cache don't fail the startup.
- A failed subscription of `RedisSubBase` descendants, such as `RedisActionSub`, can be retried.
- Many smaller fixes in `ActualLab.Core` types, such as `ArrayBuffer<T>`, `RefHolder`, `RadixHeapSet` and `ExceptionExt`.

## 16.2.63+d59064f79 | npm: 16.2.63

Release date: 2026-12-22

Secrets that commands carry no longer have to end up in the operation log and in database backups:
the Operations Framework now masks sanitized values in the commands it stores.

### Breaking Changes
- An `ICompletion<TCommand>` handler gets a command with masked `SanitizedString<T>` members and
  `Sanitizer.MaybeSanitize<T>(...)` getters on every host except the one that ran the command.
  If your handlers need the actual values there, turn masking off:
  `services.AddSingleton(_ => DbLogEntrySerializer.Default with { UseSanitization = false })`.
- `SanitizedString<T>` is now serialized masked inside a `Sanitization.Begin()` scope; earlier
  its serializers ignored the scope. Outside of a scope, which is where RPC and your own
  serialization code run unless you open one, it's still serialized as the raw value.

### Added
- `DbLogEntrySerializer.UseSanitization`, `true` by default: sanitized values are masked in the command
  stored in `_Operations`, and in the one inside an `OperationCompletion` event in `_Events`.
  Command events stay raw, because they're executed later, and so do the arguments of recorded
  invalidation calls. `Session` is stored raw as well. No migration is needed. See
  [Operations Framework Serialization](./PartO-Serialization.md#sanitization).

### Fixed
- A log sink that serializes its arguments, rather than calling `ToString()` on them, no longer gets
  the raw value of `SanitizedString<T>` from `SanitizingLogger`, provided it serializes them during
  the log call.

## 16.2.60+907c7ded0 | npm: 16.2.60

Release date: 2026-12-13

### Fixed
- Fusion: a computed invalidated through an already-invalidated dependency no longer records
  itself as the source of its own invalidation. Under `InvalidationTrackingMode.WholeChain`,
  the self-referencing source made `GetInvalidationOrigin()` and `InvalidationSource.Origin`
  spin forever on the resulting cycle — including inside `FusionMonitor`.

## 16.2.58+7601bbb60 | npm: 16.2.58

Release date: 2026-12-12

No functional changes: this release has the same code as 16.2.52, so 16.2.52's notes below still apply.
It also publishes the packages to GitHub Packages, which failed for 16.2.52.

## 16.2.52+b5345fb2b | npm: 16.2.52

Release date: 2026-12-11

A CommandR fix for meshes and sharded backends: a rerouted command now runs in a new operation.
Thanks to Dmitrii Filippov for the fix. Read "Breaking Changes" first if a command handler of yours
calls another command that can run on a different host.

### Breaking Changes
- A nested command can't run on another host. It runs as a part of its outer command's operation,
  so `RpcCommandHandler` now throws `InvalidOperationException` when a nested command is routed
  to a remote peer, or rerouted after a shard move. Such commands used to run on the other node
  silently, outside the outer operation and its transaction. Call them with
  `Commander.Call(command, isOutermost: true, ...)`, or make the outer command an `IDelegatingCommand`.

### Fixed
- A rerouted command runs in a new operation
  ([#218](https://github.com/ActualLab/Fusion/pull/218) by Dmitrii Filippov).
  When a shard moved mid-execution, the reroute retried the command in the same `CommandContext`,
  so the retry reused the failed attempt's closed `DbOperationScope`: it failed with
  "Operation scope is already closed", and the pooled `DbContext` got disposed twice, so later
  reads failed with `ObjectDisposedException` long after the move.
  `DbOperationScope.DisposeAsync` is idempotent now, and a command that has already committed
  its operation isn't re-executed by a reroute.


## 16.2.45+ee2af59fc | npm: 16.2.45

Release date: 2026-12-07

An RPC fix for clients that go offline: they no longer report every failed reconnect attempt
as an unhandled error. Thanks to Dmitrii Filippov for the fix.
The npm packages are the same as 16.2.28 except for the version.

### Fixed
- An offline RPC client no longer raises `TaskScheduler.UnobservedTaskException` on every reconnect
  attempt ([#210](https://github.com/ActualLab/Fusion/pull/210) by Dmitrii Filippov).
  `RpcWebSocketClient.ConnectRemote` stops waiting for a connect once `RpcLimits.ConnectTimeout` fires,
  but DNS lookups and TCP connects to an unreachable host ignore cancellation, so the abandoned connect
  failed later with a `WebSocketException` that nothing observed. Crash reporters such as Sentry
  recorded each one as an unhandled error: thousands a week from a few dozen offline users of one app.
  The abandoned connect is now observed, and so are a handshake abandoned on `RpcLimits.HandshakeTimeout`
  and a WebSocket close abandoned on `CloseTimeout`, which could fail the same way.


## 16.2.28+655509a6d | npm: 16.2.28

Release date: 2026-12-05

Faster client startup: method invokers no longer need runtime code generation on clients and NativeAOT.
The npm packages are the same as 16.2.23 except for the version.

### Added
- `ArgumentList.GetInvoker` now uses precompiled static invokers on clients (WebAssembly, MAUI) and
  under NativeAOT. On a CoreCLR client, every invoked method used to cost a `DynamicMethod` JIT-compiled
  with full optimization: ActualChat's Android app compiled 10 of them, one per RPC system call, before its
  splash screen went away. Under NativeAOT, invokers ran on the expression interpreter. Servers keep
  emitted `DynamicMethod`s, which are 1.1-1.6x faster per call; set `ArgumentList.PreferDynamicInvokers`
  to change the default.
- Generated proxies' `KeepCode()` roots the static invoker of every proxied method, so NativeAOT apps get
  them for their own services as well as for RPC system calls. With the `ArgumentList.AllowGenerics`
  feature switch off, the trimmer removes their generic-list code path.


## 16.2.23+9940aaecd | npm: 16.2.23

Release date: 2026-12-05

More NativeAOT coverage: these gaps were found while bringing up ActualChat's Android client on NativeAOT.
The npm packages are the same as 16.2.19 except for the version.

### Breaking Changes
- A proxy's generated `KeepCode()` is no longer a `[ModuleInitializer]`. Each assembly now gets a single
  `ActualLabProxyRoots` module initializer that calls `KeepCode()` of every non-generic proxy under one
  `CodeKeeper.AlwaysFalse` check. This affects you only if you called `KeepCode()` yourself.

### Added
- A generic proxy's `KeepCode()` is a public static method of the generic proxy class, so an app can root
  the closed types it uses, e.g. `if (CodeKeeper.AlwaysFalse) ActualLabProxies.IFooProxy<Bar>.KeepCode();`.

### Fixed
- Serialization roots now cover the type arguments of generic method calls (explicit, inferred and method
  groups), e.g. `Kvas.Get<ChatId[]>(...)` or `StateFactory.NewKvasStored<Box<bool>>(...)`: no signature or
  data member names these types, so their formatters failed with `TypeLoadException` under NativeAOT.
  Calls in `.razor` `@code` blocks aren't seen: source generators don't see the Razor generator's output.
- `RpcStream<T>` with a value-type `T` works under NativeAOT: the roots now include `T[]`, which its
  batches are sent as.
- Value-type `ComputedState<T>` and `ComputedStateComponent<T>` work under NativeAOT: the generic factories
  they close with `MakeGenericType` are now kept.
- `UICommander.Run`/`Start(ICommand)` with a command returning a value type (e.g. `Unit`) no longer throws
  `NotSupportedException` under NativeAOT.


## 16.2.19+3e0263467 | npm: 16.2.19

Release date: 2026-12-04

NativeAOT coverage for enums. The npm packages are the same as 16.2.17 except for the version.

### Fixed
- Enums used only as RPC arguments or results work under NativeAOT in apps that define
  `ACTUALLAB_SERIALIZATION_ROOTS`. MessagePack's source generator emits no formatter for an enum no
  `[MessagePackObject]` member uses, and closing `EnumFormatterFactory<T>` at run time fails under NativeAOT.
  The serialization roots now create the same `Enum{Byte..UInt64}Formatter`s it picks, so the bytes don't
  change. Enums with a type-level `[MessagePackFormatter]` are left to MessagePack's source generator.

## 16.2.17+e2b4867b4 | npm: 16.2.17

Release date: 2026-12-04

System.Reactive 7, and NativeAOT coverage for generic MessagePack types of your own and for `RpcStream<T>`.
The npm packages are the same as 16.2.14 except for the version.

### Breaking Changes
- Rx's UI schedulers (`DispatcherScheduler`, `ControlScheduler`, ...) moved to `System.Reactive.Wpf` /
  `.Windows.Forms` / `.WindowsRuntime`: reference the one you use. Rx 7 also drops its .NET 6/7 builds;
  those targets get its .NET Standard 2.0 build.
- If you replace `DefaultMessagePackFormatterFactory.Factories` or `KeyedMessagePackFormatterFactory.Factories`,
  put `PrecompiledMessagePackFormatterFactory.Instance` first there, or mapped types get MessagePack's
  default handling.
- `RpcStream<T>` lost `[MessagePackObject(true)]`: `RpcStreamMessagePackFormatter` serves it, with the same
  wire format. A use no serialization roots registered is closed with `MakeGenericType`, and where that
  fails (NativeAOT) it throws `MessagePackSerializationException` instead of being written in another layout.

### Added
- `[assembly: MessagePackGenericFormatter(typeof(Change<>), typeof(ChangeFormatter<,,>))]` maps a generic type
  to its MessagePack formatter, generic `[MessagePackObject]` types included; only the assembly declaring the
  type can map it. `PrecompiledMessagePackFormatterFactory` serves mapped types ahead of MessagePack's generated
  formatters, so they keep their layout in every process, and the serialization roots create the formatter of
  each closed use with `new`, so it works under NativeAOT. `PrecompiledMessagePackFormatterFactory.AotInstance`
  never closes formatters at run time, which makes missing roots visible in tests. Warning `ALG0006` reports
  invalid or conflicting mappings. See
  [Your own generic types](https://fusion.actuallab.net/PartAOT#your-own-generic-types).

### Changed
- System.Reactive 7.0.0. Every Rx 6.x package had a `net6.0-windows10.0.19041` build referencing the Windows
  Desktop framework, so an app targeting `net*-windows10.0.19041+` (e.g. a MAUI Windows app) got all of WPF
  and WinForms as dependencies. Rx 7 moved UI support into separate packages.
- `RpcStream<T>` works under NativeAOT in apps that define `ACTUALLAB_SERIALIZATION_ROOTS`.

## 16.2.14+705eeb246 | npm: 16.2.14

Release date: 2026-12-04

A small hardening release. The npm packages are the same as 16.2.11 except for the version.

### Changed
- `MessagePackByteSerializer` throws `ArgumentException` when its options carry a `MessageProcessor`, e.g.
  MessagePack's LZ4 compression: it reads values one at a time via `MessagePackReader`, which rejects
  one, so such options used to write bytes it couldn't read back. Compress at the transport level
  instead, e.g. with RPC's compressed wire formats.

### Tests
- The serialization golden files cover keyed MessagePack (`msgpack6k` / `msgpack6ck`).

## 16.2.11+48a00e303 | npm: 16.2.11

Release date: 2026-12-04

A compatibility fix for keyed MessagePack (`msgpack6k` / `msgpack6ck`, the formats TypeScript clients
use): it serializes types the same way 16.1 did again. The npm packages are the same as 16.2.1 except for
the version.

### Fixed
- `StringKeyObjectMessagePackFormatter` follows MessagePack v3's `forceStringKey` rules, as 16.1 did.
  16.2.1's version failed to read types whose only usable constructor is non-public (an internal
  `[SerializationConstructor]`, or any constructor under `[MessagePackObject(AllowPrivate = true)]`),
  wrote get-only members 16.1 left out, and ignored `DataMember.Order`, member-level
  `[MessagePackFormatter]` and readonly fields under `AllowPrivate`. Checked against 16.1's output over
  every contract type of a production app: keyed bytes match.

### Changed
- In the keyed formats, a constructor parameter whose key is absent gets its member type's default, as
  in 16.1; MessagePack v4's generated formatters, used by the default formats, pass the parameter's
  declared default. See [Migrating from v16.1 to v16.2](Migration/To-v16.2.md).

## 16.2.1+d64087110 | npm: 16.2.1

Release date: 2026-12-04

Fusion moves to MessagePack for C# v4 on every target framework. The wire format doesn't change, so
v16.1 peers and stored MessagePack data keep working; custom MessagePack formatters and resolvers must
be ported. See [Migrating from v16.1 to v16.2](Migration/To-v16.2.md).

### Breaking Changes

- MessagePack for C# 4.x replaces 2.x (.NET Standard, .NET 5-7) and 3.x (.NET 8+). Formatters are generic
  over MessagePack's buffers, resolvers are formatter factories, and `[Union]` is `[UnionTag]`.
- Fusion's resolvers are formatter factories: `DefaultMessagePackResolver` → `DefaultMessagePackFormatterFactory`,
  `KeyedMessagePackResolver` / `StringKeyMessagePackResolver` → `KeyedMessagePackFormatterFactory` /
  `StringKeyMessagePackFormatterFactory`; `MessagePackByteSerializer.DefaultResolver` is a
  `MessagePackFormatterResolver`, and `MessagePackByteSerializer.NewResolver(factory)` creates one.
- A type MessagePack can't serialize throws `InvalidOperationException` (was `MessagePackSerializationException`).
- On .NET Standard and .NET 5-8, `System.Collections.Immutable` and `System.IO.Pipelines` 8.0+ and
  `System.Text.Json` 8.0.5+ are required.
- `ActualLab.Rpc.TypeScript.Generator` must be the same Fusion version as your contracts.
- SignalR's MessagePack hub protocol (`Microsoft.AspNetCore.SignalR.Protocols.MessagePack`, built on MessagePack 2.x)
  and MagicOnion (built on 3.x) fail with `MissingMethodException` next to MessagePack v4. For SignalR, use
  [`MessagePackV4HubProtocol`](https://github.com/ActualLab/Fusion.Samples/blob/master/src/RpcBenchmark/Shared/MessagePackV4HubProtocol.cs), aspnetcore's protocol ported to v4, instead of `AddMessagePackProtocol()`
  (see [the migration guide](Migration/To-v16.2.md#signalr-and-magiconion)); MagicOnion has no workaround yet.
- NativeAOT: MessagePack v4 can't close generic formatters there, so `ActualLab.Generators` emits
  `ActualLabMessagePackFormatterFactory` with the closed formatters of ActualLab's generic types your contracts
  use (see [Serialization Roots](PartAOT.md#serialization-roots)); ALG0005 now asks to declare closed generic
  `[MessagePackObject]` types with `[MessagePackSerializable]`.

### Changed

- Keyed MessagePack (`msgpack6k` / `msgpack6ck`, read by TypeScript clients) no longer reflects into
  MessagePack's internals: `StringKeyMessagePackFormatterFactory` writes the maps v3 wrote. Its `TypeFilter`
  picks the types it serves.
- Map-form (`[MessagePackObject(true)]`) types with inherited members, e.g. `SessionInfo`, write the base
  type's members first; readers match keys by name.

### Performance

- Types with `[MessagePackObject]` and `[Key(n)]` get source-generated formatters that are about 2x faster
  than v3's: in `RpcBenchmark`, calls are 6-10% faster and streams 9-12%. `[DataContract]`-only types go
  through MessagePack's reflection tier and gain much less.

### Fixed

- RPC: a dropped connection, a terminal peer error or a `WhenConnectedOrReroute` wait with a timeout no longer
  leaves unobserved faulted tasks behind, which crash reporters such as Sentry recorded as unhandled errors
  ([#198](https://github.com/ActualLab/Fusion/pull/198), [#204](https://github.com/ActualLab/Fusion/pull/204),
  [#205](https://github.com/ActualLab/Fusion/pull/205)).
- `ConsolidatingComputed` logs rerouting and source disposal at Debug, not Error
  ([#200](https://github.com/ActualLab/Fusion/pull/200)).

## 16.1.30+856431f6c | npm: 16.1.30

Release date: 2026-12-04

A fix release: most of these defects were found by the rebuilt test suite. The TypeScript client now keeps
remote computeds across a reconnect to the same server, as the .NET client does. The Mesh routing and
sharding foundation from Voxt (`ActualLab.Fusion.Mesh`) is a work in progress and partly included;
an update follows over the next few days.

### Breaking Changes

- `PropertyBagExt.TryGet<T>(this PropertyBag, string key, out T)` and its `MutablePropertyBag` overload are
  removed: they ignored `key`. Use `KeylessTryGet<T>(out T)` to look a value up by type, or
  `TryGet(key, out object?)` to look it up by key.
- `UnbufferedPushSequence<T>` (`ActualLab.Channels`) is removed; nothing used it.
- `RedisQueue.Dequeue` / `RedisQueue<T>.Dequeue` honor cancellation: a `Dequeue` whose token is already
  cancelled throws `OperationCanceledException` even when the queue isn't empty (it used to return an item),
  and a `Dequeue` on a disposed queue, or pending when the queue is disposed, throws `ObjectDisposedException`
  (it used to poll Redis forever).
- An async RPC server method that throws an `OperationCanceledException` subclass reports that exception
  (type and message) to the caller instead of a `TaskCanceledException`.
- TypeScript: a reconnect to the same server no longer invalidates remote computeds that have their values;
  they stay consistent and get invalidated by the server. A reconnect to a different (e.g. restarted) server
  still invalidates them. Code that relied on a reconnect refreshing every remote computed must invalidate
  them itself. A TS-hosted server (`@actuallab/fusion-rpc`) must be upgraded before or together with
  TS clients; .NET servers are unaffected.

### Fixed

- `ExecutionContextExt.Start` no longer keeps its task factory alive in a `[ThreadStatic]` field, which kept
  its target (e.g. a disposed `ComputedState`) alive.
- `RpcLimits.CallCountLimit` and `ObjectCountLimit` are enforced on a peer that reconnects more often than
  `ObjectReleasePeriod`; such a peer used to skip the check entirely. Right after a reconnect, only what the
  remote peer controls is counted, so a backlog of calls queued during an outage doesn't trip the limit.
- A server-thrown `RpcRerouteException` reaches the caller as a reroute instead of a plain
  `OperationCanceledException`.
- `RpcHttpClient` no longer hits a sporadic connect timeout: the HTTP/2 request headers are flushed right away.
- When a remote computed cache flush fails, `Get` stops serving its entries right away instead of serving them
  until the next flush; the cache also keeps flushing after an idle or zero-delay flush.
- TypeScript: `$sys.Reconnect` gets a timeout and strict request validation, and calls dropped by `rejectAll`,
  `invalidateAll` or `clear` are marked unregistered.
- `RetryLogger.LogError` logs at Error level (it used to write a Warning).
- Fusion.Server: `SymbolModelBinder` / `TypeRefModelBinder` fail binding on a missing value; an optional
  `Symbol?` / `TypeRef?` action parameter gets null or its declared default instead of an empty instance.
- Fusion.EntityFramework: `UseHintFormatter` registers the formatter instance it configured.
- Fusion.Blazor: `ComponentInfo.Get` and `ParameterComparerProvider.Get` validate the type before caching it;
  `ComponentInfo.Get(null)` throws `ArgumentOutOfRangeException` naming `componentType`.
- `DelayChaosMaker` runs the next chaos maker after the delay; `AsyncChain.RetryForever` has the right name,
  and `Retry(tryCount: null)` uses its clock; `RpcInboundInvalidCallTypeCall` names the called method's
  call type.

### Tests

- The test suite is split into per-area projects with typed categories, `quick` / `fast` / `full` run modes,
  standard RPC and Fusion test hosts, and an RPC conformance suite over five transports and the core formats;
  see `tests/README.md`.

## 16.1.17+1b4dc24a6 | npm: 16.1.17

Release date: 2026-12-03

`ComputedSynchronizer` now actually waits for the remote dependencies of regular computed values
and computed states, and `RpcStream` fails with `RpcRerouteException` when its peer's route changes.
The npm packages are the same as 16.1.13 except for the version.

### Breaking Changes

- `Synchronize`, `WhenSynchronized` and `IsSynchronized` on a regular computed value (e.g. a client-side
  compute method calling remote ones) and on a `ComputedState` now wait for its remote dependencies.
  They used to return at once with a value built from a cached or default remote result, so code calling
  them may now wait: with `ComputedSynchronizer.Precise` that is until the connection is restored,
  `ComputedSynchronizer.Safe` caps each pass at 5 s. A `ComputedState` counts as synchronized only once
  it has a value and its computed value's dependencies are synchronized.
- Remote `RpcStream` enumeration throws `RpcRerouteException` once the route of the stream's peer changes
  (reroutable refs only; static routes are unaffected). Streams aren't rerouted: they are pinned to the peer
  they came from. A stream that ended before the route changed still ends normally.

### Fixed

- `Computed.CopyDependenciesTo` never advanced the buffer's count, so every caller saw no dependencies;
  `ComputedImpl.CopyAllDependenciesTo` now also returns each transitive dependency once.
- `Synchronize` no longer hangs when a remote dependency is invalidated before it synchronizes.

## 16.1.13+ebeae6258 | npm: 16.1.13

Release date: 2026-12-02

A consistent disposal model for `ComputedState` and disposable compute services, which also fixes
a leak of disposed states. Thanks to Wolfgang Dichler, who reported the leak.
The npm packages are the same as 16.1.8 except for the version.

### Breaking Changes

- `ComputedState.DefaultOptions.GracefulDisposeDelay` and `ComputedGraphPruner.Settings.DisposedComputedInvalidationDelay`
  are removed: use `ComputedSourceDisposePolicy.InvalidationDelay` (10 s) instead. The pruner used to invalidate
  the outputs of disposed compute services after 5 s, now it's 10 s.
- A recompute of a disposed compute service (`IHasDisposeStatus.IsDisposed`) fails with `SourceDisposedException`
  after `ComputedSourceDisposePolicy.ErrorDelay` (20 s) instead of never completing.

### Added

- `ComputedSourceDisposePolicy`: `InvalidationDelay` (how long the last value of a disposed source stays consistent)
  and `ErrorDelay` (how long a recompute of a disposed source takes before it fails).
- `SourceDisposedException` (`ActualLab.Resilience`): a terminal `ObjectDisposedException` thrown by a recompute
  of a disposed state or compute service.
- `ComputedStateComponent.RecomputeState()`: recomputes the component's state with its `GracefulDisposeToken`.

### Changed

- Disposed states and disposed compute services behave the same way: their last value is invalidated
  after `InvalidationDelay` (states: at `Dispose` + `GracefulDisposeDelay`; services: once `ComputedGraphPruner`
  finds them), and a later recompute never runs user code: it waits `ErrorDelay` with the caller's token,
  then fails with `SourceDisposedException` and logs a warning. Callers cancelled during that wait (e.g. the
  states of the same Blazor circuit) exit quietly, and a disposed consumer state doesn't publish the error;
  consumers that outlive the disposed scope get the error once and keep it, since it's terminal.

### Fixed

- A disposed `ComputedState` stayed among the dependants of its dependencies until they got invalidated,
  which kept e.g. Blazor Server circuits alive. Its last value is now invalidated, which detaches it.
- `ComputedState.WhenSynchronized` no longer hangs for a state disposed before its first update.
- Requests to a disposed state or service no longer wait for a lock held by a computation that ignores
  cancellation, and retries after an internal cancellation stop once the source is disposed.
- `ComputedStateComponent` and `MixedStateComponent` recompute their state with its `GracefulDisposeToken`,
  so a recompute racing with the component's disposal exits quietly.


## 16.1.8+c3f1686b3 | npm: 16.1.8

Release date: 2026-12-01

Faster startup, continued: property and field accessors no longer emit and JIT a dynamic method each
before they're used often enough to pay off. Blazor apps benefit most: every component `[Parameter]` used to
get one. The TypeScript packages are unchanged.

### Breaking Changes

- `MemberInfoExt.GetGetter` / `GetSetter` return `LazyGetter<TSource, TValue>` / `LazySetter<TSource, TValue>`
  instead of a `Func` / `Action`. Append `.Func` / `.Action` to get the delegate right away (the old behavior),
  or `.LazyFunc` / `.LazyAction` to get a delegate that switches to the generated one later; `Invoke` calls
  the accessor directly. The non-generic `GetGetter(member, Type, bool)` / `GetSetter(...)` overloads are gone.
- `ComponentParameterInfo.Getter` / `Setter` and `Commander.ChainIdSetter` are `LazyGetter` / `LazySetter` now;
  call `Invoke` on them, or use `.LazyFunc` / `.LazyAction` where a delegate is expected.

### Added

- `LazyGetter` and `LazySetter`: accessors that use reflection for their first calls and build a delegate
  after `MemberInfoExt.AccessorDelegateThreshold` calls (128 by default, 512 on Android and iOS), or
  `FieldAccessorDelegateThreshold` calls for fields on .NET 9+ (2048 / 8192), where field reflection
  is only 2-4x slower than a delegate. Both can also wrap an existing `Func` / `Action`.

### Performance

- Blazor `ComponentInfo.ShouldSetParameters` no longer builds a getter delegate per component parameter
  on first use; in Voxt, these were 130 of the first 131 delegates built at startup.
- `RadixHeapSet` and `Computed.RenewTimeouts` aren't marked with `AggressiveOptimization` anymore:
  such methods are excluded from ReadyToRun images and JIT-compiled on their first call
  (~9 ms of startup JIT on Android).


## 16.1.4+69367f3bf | npm: 16.1.4

Release date: 2026-12-01

Faster startup: Fusion no longer emits and JITs a dynamic method for every constructor it calls once
or a few times at startup, which mattered most on Android. The TypeScript packages are unchanged.

### Breaking Changes

- **NativeAOT only:** if your app roots `MessagePackByteSerializer<T>` or `MemoryPackByteSerializer<T>`
  by hand for a struct `T`, root `MessagePackByteSerializer.TypedFactory<T>` (or
  `MemoryPackByteSerializer.TypedFactory<T>`) instead &mdash; otherwise the first (de)serialization of `T` throws
  `NotSupportedException`. `CodeKeeper.KeepSerializable<T>` and the proxy-generated roots already do this.
- `ActivatorExt.CreateInstance` throws `MissingMethodException` rather than `NullReferenceException`
  when the type has no matching constructor. `GetConstructorDelegate` still returns `null` there.

### Added

- `ActivatorExt.ConstructorDelegateThreshold`: how many times `CreateInstance` calls a constructor via
  reflection before it builds a delegate for it. 128 by default, 512 on Android and iOS.
- `RpcCallType.InboundCallFactoryType` and `OutboundCallFactoryType`: optional factories creating
  the call objects of a custom call type. A call type without them keeps working as before.

### Performance

- `ActivatorExt.CreateInstance` doesn't build a constructor delegate until a constructor is called
  `ConstructorDelegateThreshold` times. On .NET 11, building one costs ~25 us, and a reflection call ~0.2 us.
  Without dynamic code support (NativeAOT, iOS), it never builds one: reflection is faster there.
- Compute method functions, RPC calls, MessagePack / MemoryPack typed serializers, `CommandContext.New`
  and `Completion.New` create their generic instances with typed factories instead of runtime-generated
  constructor delegates. In a test client with 60 compute methods, constructor delegates created at startup
  dropped from 176 to 12, and JIT time from ~315 to ~230 ms; `Completion.New` takes ~11 ns instead of ~90.

## 16.1.1+0a8f02f72 | npm: 16.1.1

Release date: 2026-11-30

Clocks that count device sleep: `CpuClock` in .NET and `monotonicClock` in TypeScript, and RPC timings based on them.
If your app shows a reconnect banner, check the first breaking change below.

### Breaking Changes

- **RPC timings moved from `SystemClock` to `CpuClock`**, so compare them with `Moment.CpuNow` or
  `RpcHub.CpuClock.Now` instead of `Moment.Now`. **If your app displays a reconnect banner, a countdown,
  or anything else based on them, you likely need to change the clock there.** The old code compiles,
  but mixes two clocks, which drift apart when the system date changes. It's about:
  - `RpcPeer.LastKeepAliveAt` and `IRpcSharedObject.LastKeepAliveAt`
  - `RpcPeer.CreatedAt`
  - `RpcClientPeer.ReconnectsAt`, `RpcClientPeerReconnectDelayer.Clock` and the delays it returns
  - `RpcPeerStateMonitor.Now`, `LastReconnectDelayCancelledAt`, `RpcPeerRawState.EnteredAt` and the moments
    in its descendants. `RpcPeerState.ReconnectsIn` is still a duration, so add it to any clock,
    but use the same one to count it down
  - `RpcAlternatingClient.State.LastConnectionStartedAt`.
- `RpcOutboundCall.StartedAt` is a `Moment` property relative to `Moment.CpuNow` (was a `CpuTimestamp` field):
  replace `call.StartedAt.Elapsed` with `Moment.CpuNow - call.StartedAt`.
  So the time the client sleeps counts toward `RunTimeout` and `DelayTimeout` on every OS
  (it was only Windows): the server keeps working on the call meanwhile.
- `RpcOutboundCall.TrySendRegistered` takes the transport its call was registered with, or `null`.
- `TestClock` runs on `CpuClock` rather than `SystemClock`.
- **TypeScript:** `RpcClientPeer.reconnectsAt` and `RetryDelay.endsAt` are relative to `monotonicClock.nowMs()`
  rather than `Date.now()`, and so are `startedAt` / `sentAt` of outbound calls, so their timeouts count sleep.
  Reconnect banners likely have to change the clock here, too.

### Added

- `CpuClockSource`, `CpuClock.Source`, `IsFallback` and `FallbackReason`: the clock's source can be
  inspected and replaced. See [CpuClock and device sleep](PartCore-Time.md#cpuclock-and-device-sleep).
- `RpcHub.CpuClock`.
- **TypeScript:** `MonotonicClock` in `@actuallab/core`, and its shared instances: `monotonicClock`, which counts
  sleep, and `awakeClock`, which ignores date changes and counts sleep only where `performance.now()` does.
- **TypeScript:** `startTimer` in `@actuallab/core`: a `setTimeout` that fires within 10 seconds after a sleep,
  if it came due during it. `throttle`, `debounce`, `RetryDelayer`, `FixedDelayer` and `UIUpdateDelayer` use it.

### Changed

- **`CpuClock` and `Moment.CpuNow` count device sleep** on Windows, Linux, Android, iOS and macOS, stay
  independent of system date changes, never go backward while their source is monotonic, and fall back
  to a managed source if the native one fails. `CpuTimestamp` is unchanged. Timers based on `CpuClock` that came due during a sleep fire
  soon after the wake. It's also the preferable clock for measuring time deltas in your own code.

### Fixed

- **RPC keep-alive doesn't depend on the system date.** A backward date change could hide a dead connection
  until the date caught up, and a forward one could drop a healthy connection. WebAssembly uses the managed
  fallback, for which a forward date change still looks like a sleep.
- **A call queued while its peer was disconnected** is timed from the moment it's sent. `RunTimeout` used to
  count the outage as well, so it could fail right after the reconnect.
- `RpcPeerStateMonitor` doesn't spin while its stopped peer is still in the hub: it waits for `RestartDelay`
  (1 second by default) before it restarts with the same peer.
- `FixedTimerSet` rechecks its clock at least every 30 seconds, so its items aren't late after a sleep.
- `RetryDelayer` and `TestClock` recheck their clock at least every 10 seconds, so after a sleep a delay ends
  within 10 seconds of its due time, or of the wake if it came due during the sleep.
- `TestClock.Now` and `TestClock.Delay` use the same clock.
- **TypeScript:** the keep-alive watchdog is on `monotonicClock`, so a dead connection is dropped within 10 seconds
  after a sleep longer than `keepAliveTimeoutMs`. It could take the whole timeout.
- **TypeScript:** run timeouts apply right after a reconnect. After a long outage they were skipped
  until the first keep-alive.
- **TypeScript:** a backward date change doesn't freeze `debounce`, `UIUpdateDelayer`, `RpcPeerStateMonitor`
  and call timeouts anymore. A forward one still looks like a sleep to `monotonicClock`.

## 16.0.52+d2eeecd11 | npm: 16.0.52

Release date: 2026-11-24

A packaging release: `ActualLab.Serialization.MemoryPack` no longer pulls in the Fusion extensions
and Newtonsoft.Json, and the key-value stores are gone.

### Breaking Changes

- **The key-value stores are removed:** `IKeyValueStore`, `ISandboxedKeyValueStore`, their commands,
  `KeyValueStoreExt`, `SandboxedKeyValueStoreExt`, `InMemoryKeyValueStore`, `DbKeyValueStore`,
  `DbKeyValue`, `DbKeyValueTrimmer` and the `Add*KeyValueStore` helpers. If you use them, copy their
  v15 sources into your app; the `_KeyValues` table isn't touched.
- **MemoryPack can't serialize `NewtonsoftJsonSerialized<T>` and
  `TypeDecoratingNewtonsoftJsonSerialized<TSchema, T>` anymore.** If you need it, register a
  formatter with `MemoryPackSerialization.RegisterGenericType`.

### Changed

- **Package dependencies.** `ActualLab.Serialization.MemoryPack` depends only on `ActualLab.Fusion`
  (it referenced `ActualLab.Fusion.Ext.Backend.Contracts`, and through it Newtonsoft.Json). The
  formatters of `User`, `SessionInfo`, `PageRef<T>`, the auth commands, etc. moved into
  `ActualLab.Fusion.Ext.Contracts` / `.Ext.Backend.Contracts`, which now reference MemoryPack and
  no longer reference Newtonsoft.Json. Their MemoryPack output is unchanged. A client referencing
  `ActualLab.Fusion` and `ActualLab.Serialization.MemoryPack` doesn't get Newtonsoft.Json.
  See [Package Dependencies](NuGet-Packages.md#package-dependencies).

### Added

- `MemoryPackSerialization.RegisterGenericType` registers a MemoryPack formatter for a generic type
  of your own, so `MemoryPackSerialization.Register<T>()` closes it as well.

## 16.0.50+910509349 | npm: 16.0.50

Release date: 2026-11-23

A fix release on top of 16.0.47.

### Fixed

- **CommandR:** `AddCommander()` works without RPC. A container with `AddCommander()` but no
  `AddRpc()` / `AddFusion()` failed on its first command with "No service for type
  'ActualLab.Rpc.RpcHub'"; `RpcCommandHandler` now passes commands through when there's no
  `RpcHub`. The bug predates v16.

## 16.0.47+230e52097 | npm: 16.0.47

Release date: 2026-11-23

The first v16 release with a changelog entry; it covers 16.0.4 as well. v16 moves the optional
serializers out of `ActualLab.Core`, makes RPC wire formats per-container, adds frame compression
codecs and lets the source generator root what serializers need under NativeAOT. **Read the
[v15 &rarr; v16 migration guide](Migration/To-v16.md)**: it opens with a complete "What's new" and
walks through every breaking change step by step.

### Breaking Changes

- **Serialization:** Newtonsoft.Json, MemoryPack and Nerdbank.MessagePack support moved to the
  `ActualLab.Serialization.*` packages; `ApiOption` / `ApiNullable` / `ApiNullable8` moved with
  MemoryPack. RPC wire formats are configured per DI container via
  `rpc.ConfigureWireFormats(f => ...)`.
- **RPC compression:** `AddLZ4Variants` / `WithLZ4` are replaced with
  `AddCompressedVariants(suffix, codec, mode)` / `WithCompression(...)`; compression is configured
  with `ByteCodec` records (`LZ4ByteCodec`, `ZstdByteCodec`, `SelectingByteCodec`). The `-lz4` /
  `-lz4f` keys are unchanged, so v15 and v16 peers still agree.
- **RPC streams:** a class deriving directly from `RpcStream` must implement the new
  `OnItemDeserializationError`.
- **Core:** `ActivatorExt.New<T>()` is removed; `Microsoft.Extensions.Hosting` and
  `Options.DataAnnotations` are no longer referenced (reference the hosting packages you use).
- See [Other Breaking Changes](Migration/To-v16.md#other-breaking-changes) for the rest.

### Added

- **NativeAOT and trimming:** with `ACTUALLAB_SERIALIZATION_ROOTS` defined, `ActualLab.Generators`
  roots the closed generic MessagePack formatters and System.Text.Json converters RPC contracts
  need, and checks contracts against `JsonSerializerContext`s; also `ACTUALLAB_NO_PROXIES` and the
  `NativeAotFull` sample.
- **RPC compression:** built-in LZ4 with preset dictionaries, Zstandard on .NET 11, per-frame codec
  selection, and presets such as `SelectingByteCodec.LZ4HL16_And_Zstd_At1K`.
- **RPC:** keyed MessagePack formats `msgpack6k` / `msgpack6ck` (`f.AddKeyedMessagePack()`).

### Changed

- **RPC:** `RpcCompressionOptions.MinCompressedFrameSize` defaults to 256 bytes (was 512).
- **Core:** fewer dependencies (Rpc and everything above inherit them): no Newtonsoft.Json,
  MemoryPack.Core, K4os.Compression.LZ4, CommunityToolkit.HighPerformance, System.Linq.Async,
  Ulid / Ulid.MessagePack, Microsoft.Extensions.Hosting (now `.Hosting.Abstractions`) or
  Microsoft.Extensions.Options.DataAnnotations packages.

### Fixed

- **RPC streams:** an item that can't be serialized or deserialized ends the stream with an error
  instead of being resent forever (.NET and TypeScript).
- **.NET Framework:** `EncoderExt` / `DecoderExt` null-pointer and empty-input fixes, `TypeRef`
  resolves GAC assemblies, `TickSource` waiters resume on the thread pool, `PruningCache` works,
  and `ActualLab.Rpc.Server.NetFx` rejects an unsupported format with a terminal close code (4001)
  instead of HTTP 400.
- **Operations:** `DbOperationLogReader` no longer drops entries whose change notification was missed.
- **Fusion:** `FusionBuilder.WithServiceMode` no longer leaves `Tag` null.
- **Blazor:** `ClientAuthHelper` ignores a disconnected circuit.


## 15.1.62+bbb4b64e4 | npm: 15.1.62

Release date: 2026-11-19

A small cleanup release for `ActualLab.Fusion.Blazor`: clearer exception messages, no behavior
changes. The npm packages are identical to 15.1.59 except for the version.

### Changed

- **Blazor:** `ComponentInfo` and `ParameterComparerProvider` reject a type that isn't an
  `IComponent` / a `ParameterComparer` with an `ArgumentOutOfRangeException` that names the
  expected type; before, it had no message.
- **Blazor:** its exceptions with messages are created by the new
  `ActualLab.Fusion.Blazor.Internal.Errors`; the messages are unchanged.


## 15.1.59+cf3d01506 | npm: 15.1.59

Release date: 2026-11-19

An idle-CPU release for the .NET packages, worth taking for mobile and other battery-powered clients:
an idle app on Fusion no longer wakes up several times per second. Thanks to Dmitrii Filippov for
finding and fixing the idle wakeups ([#174](https://github.com/ActualLab/Fusion/pull/174)) and for
reporting the `GetStateOptions` issue ([#167](https://github.com/ActualLab/Fusion/issues/167)).
The npm packages are identical to 15.1.38 except for the version.

### Breaking Changes

- **Core:** `CoarseSystemClock`, `CoarseClockHelper`, `NonCapturingTimer` and
  `MomentClockSet.CoarseSystemClock` are removed, and the `MomentClockSet` constructor no longer takes
  a coarse clock. Fusion never read this clock, yet every process using RPC ran its 20 Hz timer. If you
  used it, switch to `MomentClockSet.SystemClock`. If you need something cheaper than `Moment.Now`:
  - pair `CpuTimestamp` with `Moment.Now`, re-reading `Moment.Now` periodically;
  - or use `Environment.TickCount64` for a very cheap value straight from the OS. It changes every
    ~15.6 ms on Windows and every 4 ms on a 250 Hz Linux kernel, and doesn't advance during device
    sleep on Android or on Windows with .NET 11.

  Read costs (BenchmarkDotNet, .NET 11, Windows x64, Ryzen 9 9950X3D): `Environment.TickCount64`
  1.77 ns, `CpuTimestamp.Now` 15.30 ns, `Moment.Now` 20.31 ns.

### Performance

- **Core:** an idle `TimerSet` sleeps until its earliest timer instead of ticking every quantum.
  `Timeouts.KeepAlive` and `Timeouts.Generic` used to wake up 5 times per second for the whole
  process lifetime, since on a client neither of them ever empties.
  ([#174](https://github.com/ActualLab/Fusion/pull/174) by Dmitrii Filippov)
- **Core:** an idle `BatchProcessor` (e.g. the one behind every `DbEntityResolver`) checks its queue
  once per `CollectorCycle` (5 s) instead of every 150 ms. The first item dequeued after idle wakes
  it up, so the start of a load is still noticed within ~150 ms.
  ([#174](https://github.com/ActualLab/Fusion/pull/174) by Dmitrii Filippov)

  Together with the coarse clock removal, this took an idle, backgrounded Android app from 6.9% to
  ~1.15% CPU, and its .NET timer thread from ~123 to ~5.6 wakeups per second. Android kills cached
  processes that exceed 2-25% CPU, which is how this was found.

### Added

- **Blazor:** in a Debug build, `ComputedStateComponent.GetStateOptions(Type, factory)` throws
  `InvalidOperationException` when the factory captures the component instance or a local. Options
  are cached per component type, so such a factory gave every later instance the first instance's
  options. Set `ComputedStateComponent.StateOptionsFactoryValidator = null` to turn the check off.
  ([#175](https://github.com/ActualLab/Fusion/pull/175), reported by Dmitrii Filippov in
  [#167](https://github.com/ActualLab/Fusion/issues/167))
- **Core:** `TimerSetOptions.MaxSleepDuration` (30 s by default, at most 1 hour, zero = tick every
  quantum) caps how long an idle `TimerSet` sleeps. It's also the longest a change of `Clock.Now`
  that `Clock.Delay` doesn't see (a `ServerClock` offset change, a system sleep on Windows) may
  delay a timer.
- **Core:** `AssemblyExt.IsDebugBuild()`, `DelegateExt.IsCaptureFree()` and
  `RadixHeapSet.TryGetMinPriorityLowerBound()`.

### Changed

- **Core:** a `TimerSet` fires a quantum's timers only once `Clock.Now` reaches its end, so a set
  on a paused or slowed clock (e.g. `TestClock`) now waits, where it used to fire one quantum per
  real tick.
- **Core:** `RadixHeapSet.ExtractMinSet(priority)` on an empty heap raises `MinPriority`, so adding
  a lower priority after it throws, as it does on a non-empty heap.
- **Core:** an idle `BatchProcessor` notices a `WorkerPolicy` change after up to `CollectorCycle`
  (was ~150 ms).

### Documentation

- Benchmark pages use .NET 11 and Fusion 15.1.38 numbers, and a new post compares Fusion RPC with
  gRPC and other .NET RPC stacks.


## 15.1.38+b373fd2eb | npm: 15.1.38

Release date: 2026-11-13

A performance release for the .NET RPC stack: no fixes or new APIs. The npm packages are identical
to 15.1.30 except for the version.

### Performance

- **RPC:** a received `RpcStream` batch is handed to the reader as a whole instead of item by item:
  about +5-7% on the `Stream1` test of `RpcBenchmark`.
- **RPC:** argument lists are serialized without boxing value-type arguments, with one serializer
  cache lookup per list instead of one per argument: about +2% on the `Sum` test of `RpcBenchmark`.
- **RPC:** `NoWait` system calls (`Ok`, `I`, `B`, `Ack`, `Invalidate`) no longer write the
  `AsyncLocal` behind `RpcInboundContext.Current`, which allocated an `ExecutionContext` per inbound
  message.
- **RPC:** an inbound call no longer registers its own callback on the peer's shared cancellation
  token; the peer cancels its inbound calls with a single registration instead: about +1-3% on `Sum`.

### Changed

- **RPC:** `RpcPeer.Reset` cancels the inbound calls it drops. Before, it only unregistered them
  and left the cancellation to the peer change or the disconnect around it.
- **RPC:** a handler of a `NoWait` system call has to read `RpcInboundContext.Current` before its
  first `await`. This matters only if you add your own system calls.
- **RPC:** `RpcInboundCallTracker.Clear()` is removed, use `Abort()`, which also cancels the calls.
- **Fusion:** handlers of a remote computed's invalidation no longer inherit the `ExecutionContext`
  of the peer's message processing loop.


## 15.1.30+6deb7cbc6 | npm: 15.1.30

Release date: 2026-11-13

A bug-fix release for the .NET packages: errors swallowed by `SilentAwait` no longer surface later as
unobserved task exceptions. Worth taking if you report `TaskScheduler.UnobservedTaskException` (e.g.
to Sentry) and see `ChannelClosedException: Connection is closed prematurely.` there. The npm
packages are identical to 15.1.26 except for the version.

### Fixed

- **Core:** `SilentAwait()` on a faulted `Task` didn't mark its error as observed, so the GC later
  reported it via `TaskScheduler.UnobservedTaskException`. RPC transports await their completion
  this way on shutdown, so a connection closed with an error could produce such a report. The
  parameterless `SuppressExceptions()` overloads had the same problem. Both now observe the error,
  and `SilentAwait()` on a `ValueTask` / `ValueTask<T>` does too.
- **Core:** `ResultAwait()` and `SuppressCancellationAwait()` on a `ValueTask` now consume it exactly
  once, so a pooled `IValueTaskSource` behind it is always released. Before, `ResultAwait()` skipped
  a successfully completed non-generic `ValueTask`, and `SuppressCancellationAwait()` skipped a
  canceled one and consumed a faulted one twice. `ValueTaskExt.ToResultSynchronously()` is fixed
  the same way.


## 15.1.26+0452192c1 | npm: 15.1.26

Release date: 2026-11-11

The `net11.0` assets now depend on the released .NET 11 packages instead of RC2. No API or behavior
changes; the npm packages are identical to 15.1.24 except for the version.

### Changed

- **Updated to .NET 11 (`11.0.100` SDK).** On `net11.0`, ASP.NET Core, Blazor and
  `Microsoft.Extensions.*` dependencies are `11.0.0` (was `11.0.0-rc.2.26504.105`), so a `net11.0`
  app on the released packages no longer gets a prerelease floor from Fusion.
- **EF Core in this repository's own tests and samples is `11.0.0-rc.3.26522.148`** on `net11.0`
  (was RC1), not `11.0.0`: `Npgsql.EntityFrameworkCore.PostgreSQL` has no `11.0.0` release yet, and
  its `11.0.0-rc.3` pins that exact EF Core build. So `ActualLab.Fusion.EntityFramework.Npgsql`
  requires `Npgsql.EntityFrameworkCore.PostgreSQL` `11.0.0-rc.3` or later on `net11.0`.
  `ActualLab.Fusion.EntityFramework` itself still accepts any EF Core 10+ there.


## 15.1.24+22b84116c | npm: 15.1.24

Release date: 2026-11-07

A small follow-up to 15.1.22: a shorter way to invalidate only the consolidation sources of
consolidating compute methods. Nothing else changed.

### Added

- **Fusion:** `Invalidation.Begin(bool bypassConsolidation, ...)` overloads (with an explicit
  `InvalidationSource`, or with caller info like `Invalidation.Begin()`).
  `Invalidation.Begin(bypassConsolidation: true)` starts an invalidation block where consolidating
  compute methods invalidate only their consolidation sources, so their targets compare the recomputed
  output - the same as `Invalidation.Begin()` + `Consolidation.Bypass()`. Other invalidations in the
  block work as usual. `Consolidation.Bypass()` remains for invalidation blocks you don't start yourself,
  e.g. a command handler's.


## 15.1.22+ac4c838b4 | npm: 15.1.22

Release date: 2026-11-07

**Check this one if you use `ConsolidationDelay`.** Invalidating a consolidating compute method now
acts as if there is no consolidation, and the new `Consolidation.Bypass()` gives you the old
"invalidate the source and compare" behavior where you need it. The release also fixes a race that let
a read issued right after an invalidation return the pre-invalidation value of any compute method.

### Breaking Changes

- **Fusion:** a plain invalidation of a consolidating compute method (`Invalidation.Begin()` + call)
  invalidates both its consolidation source and the consolidation target, the source first, like a
  dependency and its dependant. It used to invalidate only the source, so the target compared the
  recomputed output and could swallow the invalidation. **Migration:** a consolidating method without
  Fusion dependencies (e.g. one reading the database) relies on that comparison, since an explicit
  invalidation is the only thing triggering it, so wrap its invalidation calls into
  `Consolidation.Bypass()` (inside the invalidation block - it has to be the inner scope):
  ```cs
  using (Invalidation.Begin())
  using (Consolidation.Bypass())
      _ = GetSummary(session, default); // Only the source: the target compares
  ```
  The TodoApp sample's `InMemoryTodoApi` does exactly that. Invalidations captured by `Replicated` and
  `Distributed` operations are replayed without it, so they invalidate both.
- **Fusion:** `ConsolidationDelay` combined with `InvalidationDelay > 0` on the same method is rejected
  when the service is resolved: a consolidating method is always invalidated immediately, and
  `ConsolidationDelay` is the way to postpone its update. Remove `InvalidationDelay` there.

### Added

- **Fusion:** `CallOptions.BypassConsolidation` - a call of a consolidating method acts on its
  consolidation source, combined with the other options: a regular call depends on the source,
  `Capture` / `GetExisting` return it, and `Invalidate` invalidates only it.
- **Fusion:** `Consolidation.Bypass(bool isolate = false)` adds it to the current context, so it works
  inside compute methods (the calls still become dependencies, unless `isolate: true`) and inside
  invalidation blocks, including the ones Fusion runs for command handlers. A compute method can now
  read the non-consolidated variant of a consolidating method instead of having a separate twin method.
- **Fusion:** `Computed.Capture(bool bypassConsolidation, ...)` overloads and
  `Computed.BeginCapture(bool bypassConsolidation)` capture the consolidation source computed.

### Fixed

- **Fusion:** a computed invalidated while it was computing briefly became `Consistent` with the output
  it had already been invalidated for, until the deferred invalidation was applied. A lock-free read in
  that window - the fast path of every compute method call - could use it, i.e. a read issued after the
  invalidation call returned could still get the old value. Such a computed now goes straight to
  `Invalidated` (unless its `InvalidationDelay` is positive, which still delays the invalidation).
- **Fusion:** a consolidation no longer adopts a newly computed source into a target invalidated in the
  meantime, and it skips the recompute if the target is already inconsistent.

### Documentation

- `PartF-CO.md` describes the new invalidation rules for consolidating methods, `Consolidation.Bypass()`,
  capturing the consolidation source, and the `InvalidationDelay` restriction.


## 15.1.15+08ae374c8 | npm: 15.1.15

Release date: 2026-11-06

**Take this one if you use `ActualLab.Rpc.TypeScript.Generator` and your contracts don't reference
exactly the same `ActualLab.*` version as the generator.** The `15.1.11` generator couldn't load
contracts built against a newer `ActualLab.*`: every service type failed to load, so it wrote a
TypeScript file with no services, and with `CI=true` it failed the build for a stale file.

### Fixed

- **RPC:** the TypeScript generator reads contracts built against a newer `ActualLab.*` than its own
  (e.g. ones built from source). It loads them into a separate assembly load context that reuses the
  generator's own assemblies by name, whatever version the contracts reference. Before, the default
  load context refused such references and the generator only printed warnings like
  `Could not load file or assembly 'ActualLab.Rpc, Version=...'`.


## 15.1.11+7f26e3d19 | npm: 15.1.11

Release date: 2026-11-06

**TypeScript contracts can now be generated from .NET RPC services, and consolidating compute
methods no longer lose invalidations.** The new `ActualLab.Rpc.TypeScript.Generator` package adds an
MSBuild target that writes TypeScript interfaces, DTOs and `defineRpcService` definitions for the
services of your contracts project on every build, so TypeScript clients no longer mirror .NET
contracts by hand. `15.1.6` shipped the same packages; this entry covers both.

Thanks to Timurbek Saburov ([#173](https://github.com/ActualLab/Fusion/pull/173), the TypeScript
contracts generator) and Wu Shuwen ([#170](https://github.com/ActualLab/Fusion/pull/170), the first
consolidation invalidation fix) for their contributions!

### Added

- **RPC:** `ActualLab.Rpc.TypeScript` &mdash; a generator of TypeScript interfaces, DTOs and
  `defineRpcService` definitions from the `RpcServiceDef` metadata the server uses
  ([#173](https://github.com/ActualLab/Fusion/pull/173) by Timurbek Saburov).
- **RPC:** `ActualLab.Rpc.TypeScript.Generator` &mdash; a development-only package with an MSBuild
  target that regenerates the TypeScript file after each build. Set `ActualLabRpcTypeScriptOutput` to
  enable it; `ActualLabRpcTypeScriptServices` selects services by patterns like `ITodo*,IStockApi`;
  on CI (`CI=true`) it fails the build if the file is out of date instead of updating it. Use it
  with the same version as your `ActualLab.*` packages. See [PartTS-Contracts.md](PartTS-Contracts.md).
- **Fusion:** `ComputeMethodInput.Lookup` and `ComputedRegistry.Get(in ComputeMethodInput.Lookup)`
  are public.

### Fixed

- **Fusion:** a consolidating compute method no longer loses an invalidation.
  `Invalidation.Begin()` on it now invalidates the source registered for the call, including one a
  running consolidation is still computing, and invalidating a consolidating computed directly
  invalidates its source too. Invalidating a consolidating method whose computed isn't registered
  invalidates the source as well ([#170](https://github.com/ActualLab/Fusion/pull/170) by Wu Shuwen).
- **Fusion:** a remote computed with `RemoteComputedCacheMode.Cache` or `ReturnDefault` stays alive
  for 10 seconds after invalidation
  (`ComputedRegistry.Settings.PostInvalidateKeepAliveDurationForRemoteComputedWithCacheOrReturnDefaultCacheMode`).
  Before, a GC between the invalidation and a dependant's recompute sent that recompute down the
  first-call path: `ReturnDefault` returned `default(T)` mid-session, and `Cache` served a stale value
  again.


## 15.0.21+dc319975e | npm: 15.0.21

Release date: 2026-10-24

**An inbound call to a `Distributed` service no longer waits for its shard forever, and no longer holds
its key while it waits.** A call that lands on a host that doesn't own the shard is retried in place
&mdash; in `RemoteComputeMethodFunction` for compute methods, and in `RpcInterceptor` for regular
methods whose shard moves mid-execution &mdash; while it holds the compute input lock of its key.
If the caller was gone, nothing ended that wait until the server-side `RpcServerPeer` gave up on it
(33% of the peer's age, clamped to 3&ndash;15 minutes). If the caller was alive but its shard map was
stale, or the shard had moved for good, the wait never ended. Either way every other call with the
same key, even a local one, waited with it. **Take this one if you run `Distributed` services** and
see calls to the same key stuck after a node restart, a reconnect, or a shard move. This release
ships the TypeScript client changes too and moves npm to `15.0.21`, in line with NuGet.

### Breaking Changes

- The inbound shard wait is now bounded: after `RpcOutboundCallOptions.MaxInboundReroutes` reroutes
  (default 5, about 1.1 s with the default `ReroutingDelays`) the host answers with
  `RpcRerouteException` and releases the key. A caller that can't reroute (a static route or a plain
  client) now gets that exception after about 1.1 s instead of waiting. Such a client shouldn't call a
  `Distributed` service anyway: if the shard is foreign from the start, the route validator already
  answers with it at once. `int.MaxValue` restores the unlimited wait.
- A call with `AllowReconnect` but without `AllowResend` &mdash; any method with a non-default
  `RemoteExecutionMode` &mdash; used to hang forever when the peer reported it unknown after a
  reconnect. It now fails with `RpcException` ("Outbound call failed: the peer doesn't know the call
  after reconnect and `AllowResend` is not set."). Older .NET clients still hang there.
- TypeScript clients: a server-side cancellation of a compute call used to be cached as an ordinary
  error for about 1 second. It's now an `AbortError`: retried up to `COMPUTE_CALL_MAX_TRY_COUNT`,
  never cached, and the call is unregistered at once. Regular calls keep a plain `RpcError`.

### Added

- **RPC:** `RpcOutboundCallOptions.MaxInboundReroutes`.
- **RPC:** `Errors.OutboundCallFailedUnknownAfterReconnect`.

### Fixed

- **RPC:** an inbound call whose peer is disconnected, or that is no longer registered, is cancelled
  on its next reroute attempt (`RpcInboundCall.TryAbortIfDisconnected`) instead of waiting for the
  server-side peer to give up. The call is unregistered first, so a `$sys.Reconnect` arriving in
  between reports it as unknown and the client re-sends it. A connected peer keeps the old behavior.
- **RPC:** a cancellation result (`OperationCanceledException`, `RpcRerouteException` included)
  invalidates the computed at once on the client, without waiting for `$sys.Invalidate`. The result
  is never cached. The host still sends `$sys.Invalidate` for it, because older clients wait for it.
- **RPC:** `RemoteComputeMethodFunction` checks for a cancellation result before binding the
  computed to the call, then waits `RetryDelays[1]` and invalidates the cached computed, as before.
- **TypeScript RPC:** a call the peer reports unknown after a same-peer reconnect fails the same way
  when `AllowResend` is not set.

### Documentation

- `PartR-CallRouting.md`: the `AllowReconnect` / `AllowResend` rows of the flags table are reworded,
  and there's a new "Inbound Rerouting Limit" section. `PartR-CO.md` lists `MaxInboundReroutes`.

### Tests

- `MeshInboundDisconnectTest` covers a disconnected caller and the reroute limit; the TypeScript
  packages got matching reconnect-protocol and cancellation-result tests.

## 15.0.17+ec689cffc | npm: 15.0.17

Release date: 2026-10-14

**A peer's keep-alive no longer depends on how its remote objects behave.** In `RpcRemoteObjectTracker`
the loop that sends `$sys.KeepAlive` also reconnected every remote object and awaited all of them in
one go, so a single reconnect that hung stalled the loop, and a single failed keep-alive send ended it.
Either way the peer stopped sending keep-alives, and the other side dropped the connection at its
`KeepAliveTimeout` &mdash; 25 seconds by default, seen as a cut at the 30-second check. **Take this
one if you see connections dropped for no visible reason**, in particular right after a reconnect
while a stream or another remote object is open. This release also ships the TypeScript client
equivalent and moves npm to `15.0.17`, in line with NuGet.

### Fixed

- **RPC:** `RpcRemoteObjectTracker.Maintain` starts each object's reconnect without waiting for it,
  disconnects an object whose reconnect fails, and catches a failed keep-alive send, logs it, and
  tries again on the next period.
- **RPC:** `RpcSharedObjectTracker` logs a warning with the keep-alive age and the limit before it
  disconnects a peer that stopped sending keep-alives, so such a drop is now visible in the log.
- **TypeScript RPC:** a failed `$sys.KeepAlive` send no longer throws out of the keep-alive timer;
  it's logged and the next tick retries. `reconnectAll()` on the remote object tracker disconnects an
  object whose `reconnect()` throws and still reconnects the others.

### Changed

- Updated to .NET 11 RC2 (`11.0.100-rc.2`). EF Core stays on RC1, as `efcore.pg` has no RC2 release
  yet.
- Updated `MessagePack` to `3.1.12` (`2.5.307` on the 2.x line) and `Nerdbank.MessagePack` to
  `1.4.82`.

### Tests

- Added `RpcKeepAliveTest` cases for a remote object whose reconnect hangs or fails, and for a
  failed keep-alive send; the TypeScript package got the matching keep-alive and tracker tests.

## 15.0.12+b453b5bef | npm: 14.4.14

Release date: 2026-10-04

**`IgnoreUnusedOperationsFrameworkColumns` no longer drops the column older events live in.** Under
`DataFormat.Bytes` it mapped `DbEvent.ValueJson` away, and an event is the one payload whose rows can
outlive a format change by an unbounded margin: a delayed event sits at `State = New` until its
`DelayUntil` arrives, which may be months. Dropping that column stranded exactly those rows. **Take
this one if you call that helper**, and especially if you took 15.0.8 and already did &mdash; this is
a NuGet-only release, npm stays at `14.4.14`.

`_Operations` is unaffected and needs no equivalent: its rows are consumed by the log readers and
then removed by the trimmer on age, so nothing older than `MaxEntryAge` survives to be read.

### Added

- **`DbLogEntrySerializer.MustDeserializeLegacyEvents`**, `true` by default. It keeps
  `DbEvent.ValueJson` mapped under `DataFormat.Bytes`, so an event written by an older version still
  deserializes. Nothing else changes: `Bytes` remains the written format, and a read already
  preferred `ValueData` and fell back to the text column, so the cost is one always-`NULL` column.
  Under `DataFormat.Text` the property does nothing &mdash; `ValueJson` is the written column there
  and mapped either way. Set it to `false` once no event predates your current format.
- **An `IgnoreUnusedOperationsFrameworkColumns` overload taking the serializer** rather than a bare
  `DataFormat`:

  ```cs
  modelBuilder.IgnoreUnusedOperationsFrameworkColumns(DbLogEntrySerializer.Default);
  ```

  This removes the way the call could disagree with the serializer the app registered. Passing
  `DataFormat.Text` because you "always used JSON", while the registered serializer still has its
  default `Bytes`, unmaps the column the writer is using &mdash; and loses the payload silently. The
  `DataFormat` overload remains, with an optional `mustDeserializeLegacyEvents` that defaults to
  `true`, so existing calls compile unchanged and get the safe behaviour.

### Documentation

- [Migrating to 15.0](./Migration/To-v15.md) no longer tells you to drain `_Events` to zero before
  upgrading. That isn't something a deployment can always do &mdash; a delayed event won't clear
  before it's due &mdash; and it was never needed for the payload to survive: 15.0 reads whichever
  column holds it, and its text path is the same `NewtonsoftJsonSerializer` on the same
  `typeof(object)` that 14.x wrote with. Draining is about not handing a 14.x *command* event to a
  15.0 handler, and the step now says so, with a query that separates what's due from what isn't.
- The guide also notes what a green build won't tell you: a missed EF migration for the
  `_Operations` / `_Events` changes surfaces at runtime as
  `column "CommandData" of relation "_Operations" does not exist` on the first command.

## 15.0.8+22fb34a25 | npm: 14.4.14

Release date: 2026-10-03

**The Operations Framework no longer replays a command handler to invalidate what the handler
changed.** A handler declares its invalidations with `Invalidation.Defer(...)`, and a
`[DeferredInvalidationMode]` on it says how far they have to reach. **Every app with an Operations
Framework command handler has to change**, and `_Operations` / `_Events` need a migration that
requires draining both tables first &mdash;
**[Migrating to 15.0](./Migration/To-v15.md) is the guide, and worth reading before you upgrade.**
This is a NuGet-only release, npm stays at `14.4.14`.

The goal was to simplify, and replay was the ugly part of the old design. To learn what a handler
invalidated, the framework ran its body a second time with `Invalidation.IsActive` true and expected
the handler to notice and touch only the compute methods it wanted invalidated. One body served two
purposes, every mutating handler opened with a branch unrelated to its job, and the framework
re-executed arbitrary application code whose side effects it couldn't know.

Replay wasn't ugly by accident, though, and what it bought is worth stating because this release
gives some of it up. Under replay the only thing that crossed hosts was **the command**, and each
host re-ran *its own* copy of the handler to decide what to invalidate &mdash; so during a rolling
deployment an old host replaying a new host's command, or the reverse, mostly worked: if the command
deserialized, the rest followed. 15.0 sends **the invalidation calls themselves** &mdash; a service
type, a method, its arguments &mdash; which the receiving host has to still have, with the same
shape. While two versions coexist, invalidation works only where the invalidated methods exist on
both with matching signatures; elsewhere a recorded call is dropped and those caches stay stale. **The
trade is explicit: a simpler invalidation block, paid for with upgrades that need more care.** It
isn't that the new model is less clever &mdash; it's different, and easier to understand, and what
got harder is version-to-version evolution of server-side code.

One other cost: recorded calls are serialized, so their *number* now matters. Under replay a command
could invalidate an arbitrarily large set for free, because nothing was stored. Keep it reasonable.

What it buys, first: **the same invalidation block works everywhere.** The block is a closure naming
compute methods, so it doesn't depend on the mode at all &mdash; `Local`, `Replicated` and
`Distributed` change only how far the result travels, never what you write. One of Fusion's core
premises is that you write code once and then move it, gradually, to a more scalable execution model,
and invalidation now follows that premise instead of working against it.

And second: **it's geared toward `Distributed`, which is now the primary mode.** `Replicated` is
simple but scales badly &mdash; every host applies every invalidation, so the cost of one grows with
the cluster. `Distributed` routes each call to the host that owns the value, so the per-invalidation
cost stays flat as hosts are added, which is what makes effectively unbounded horizontal scaling
possible. Replay fit `Replicated` naturally and `Distributed` badly; this is the other way round.

### Added

- **`Invalidation.Defer(...)` and `[DeferredInvalidationMode]`.** The three modes differ only in how
  far the invalidation travels, never in which values a block names:
  - `Local` &mdash; the blocks run in-process once the commit is verified.
  - `Replicated` &mdash; the calls travel on the operation log row, and every host applies them as
    it reads the log.
  - `Distributed` &mdash; the origin applies them locally, then routes each one over RPC to the host
    that owns the value, with an `_Events` row for recovery.

  An operation gets one mode, and it comes from the **first handler that defers a block**, not from
  the outermost command. A handler that defers nothing has no say, which is what lets a command
  delegate to handlers whose mode it doesn't know; two handlers that need different modes throw
  rather than one of them being silently narrowed.
- **`ServiceCall` and `ServiceTypeResolver`** in `ActualLab.CommandR.Operations`. `ServiceCall`
  records a service-method call; `ServiceTypeResolver` maps an implementation to the type it's
  registered as, and back.
- **`Operation.InvalidationCalls`**, with `AddInvalidationCall(s)`, `RemoveInvalidationCall(s)` and
  `RemoveEvents(...)` to shape what an operation carries.
- **`OperationCompletion`**, handled by `OperationCompletionHandler` (CommandR) and
  `FusionOperationCompletionHandler` (Fusion). `CommanderBuilder.AddOperationCompletionHandler`
  wires the handler, the completion listener and the chain entry in one call &mdash; and replaces
  them together, so a custom handler can't end up half-registered.
- **`InvalidationGuard`** rejects a command started inside an invalidation pass. Nothing replays a
  handler anymore, so such a command would silently skip its operation scope; it now throws instead.
- **`DeferredInvalidationScopeProvider`** opens the invalidation scope below every operation scope
  provider, which is what makes `Invalidation.Defer(...)` work from a handler's first statement.
- **`DbLogEntrySerializer` with `DataFormat`.** `DbOperation` and `DbEvent` gained `byte[]` payload
  columns beside the existing `*Json` ones; the serializer's format switches new rows between them
  and a read takes whichever column carries the payload, so the format can change without a
  migration. `IgnoreUnusedOperationsFrameworkColumns(format)` maps away the columns a schema never
  writes, trading that migration-free switch for the leaner table.
- **`RpcCallTypeIds.Invalidate`** and its plumbing: `RpcOutboundMessage.CallTypeId` overrides the
  method's own call type, the byte message serializers read and write it, and a peer that doesn't
  know `Invalidate` is sent something it does understand. An inbound invalidation is accepted only
  from a backend peer &mdash; cache-busting an arbitrary key is a capability the mesh has and a
  client does not.
- `RpcRoute.GetConnectionKind` as the single derivation of a route's connection kind;
  `RpcMethodDef.GetOutboundCallRoute`, which lets `IsLocalCall` answer "do I own this?" from the
  route without minting a peer for a host it has no intention of calling; and
  `MethodDef.AwaitAndReturnDefaultResult` for a call that produces no result.
- **A quantized event delay is spread by a hash of its uuid prefix.**
  `OperationEvent.SetDelayUntil`/`SetDelayBy` with a quanta round `DelayUntil` up onto a lattice and
  put the resulting instant into the `Uuid`, so repeated producers of one logical event deduplicate.
  Every prefix used to land on the same lattice, so an hourly schedule fired as an hourly storm. The
  lattice is now offset per prefix: everything sharing one still lands on a single instant, which is
  what the `Uuid` needs, while different prefixes spread across the quanta. `Moment.Floor`,
  `Ceiling` and `Round` take an `offset`; `TimeSpanExt.GetHashBasedOffset(source, unit)` derives it
  (`XxHash3`, so it's identical on every host and in every process); and an overload taking the
  offset explicitly &mdash; `TimeSpan.Zero` for the bare lattice &mdash; sits right after the quanta.
  One consequence worth knowing: the cell seam now falls at the prefix's offset rather than at a
  round boundary, so producers that must deduplicate have to agree on the instant they target, not
  merely on the hour.
- `Moment.Floor`/`Ceiling`/`Round` return the value unchanged for a zero unit instead of throwing
  `DivideByZeroException`, which was reachable &mdash; `SetDelayUntil` only rejects a *negative*
  quanta, and zero legitimately means "no quantization".
- `TypeExt.GetInterfacesByDependency` &mdash; a type's interfaces, most derived first.
  `Type.GetInterfaces()` has no specified order, so any "first match wins" lookup over it can
  resolve differently between runs; this is that lookup's deterministic order. Also
  `MethodInfoExt`'s RPC-style method naming and lookup, which lets a recorded call name a method the
  way RPC already does, and `ArrayPools.SharedTypePool`.

### Breaking Changes

[Migrating to 15.0](./Migration/To-v15.md) has the ordered procedure, the schema migration and the
before/after handler; this is the inventory.

- **Replay is gone.** A command handler that mutates state must call `Invalidation.Defer(...)` and
  declare `[DeferredInvalidationMode(...)]` &mdash; on the method, on its declaring or implementation
  type, or on the service interface it's registered as. A handler that defers without a declared
  mode throws. Handlers that used `if (Invalidation.IsActive) { ... return ...; }` blocks should move
  those compute-method calls into `Invalidation.Defer(() => ...)` at the end of the body.
- **Database migration**, and it's easy to miss because the build stays green: `_Operations` drops
  `ItemsJson` and `NestedOperations`, gains `CommandData` / `InvalidationCallsJson` /
  `InvalidationCallsData`, and `_Events` gains `ValueData`; the `*Json` columns become nullable. If
  you use EF migrations, that's a `dotnet ef migrations add` &mdash; without it the first command
  fails with `column "CommandData" of relation "_Operations" does not exist`. **Declare both column
  families and don't call `IgnoreUnusedOperationsFrameworkColumns` during the upgrade**: your
  existing rows live in the `*Json` columns, and 15.0 reads whichever column holds a payload, so
  unmapping that side is what would strand them. A delayed event can sit in `_Events` with
  `DelayUntil` months out, so "drain everything first" isn't available as an alternative.
- `Operation.Items` is removed: it existed to carry data into the replayed branch, and a deferred
  block closes over the handler's own locals instead. `Operation.NestedOperations`, the
  `NestedOperation` type and `Operation.SuppressNestedOperationLogging()` go with it &mdash; a nested
  handler's blocks join the one operation. `Operation.ClearEvents()` is now `RemoveEvents()`, which
  also takes a predicate overload.
- `InMemoryOperationScope` and `InMemoryOperationScopeProvider` are now `TransientOperationScope` and
  `TransientOperationScopeProvider`.
- `RpcArgumentSerializer` and its byte/text implementations are now `ArgumentListSerializer` in
  **`ActualLab.Interception`**, together with the type serializers, `NullValue` and
  `RpcSerializableAttribute`. Argument serialization isn't RPC-specific: anything that records a call
  and replays its arguments needs it, and `ActualLab.Interception` is where `ArgumentList` lives.
- **Two command handler priorities moved**, which matters only for custom filters that sit between
  them: `DbOperationScopeProvider` goes from `1000` to `9900`, and the new
  `DeferredInvalidationScopeProvider` sits at `9000` &mdash; below every operation scope provider, so
  a scope is always open before anything can be deferred.
- `ArrayBuffer.MustClean` is now `MustClear`.

### Changed

- **EF Core on `net11.0` moves from `11.0.0-preview.6` to `11.0.0-rc.1.26425.128`**, the build the
  SDK and the ASP.NET Core packages already carried. efcore.pg exact-pins EF Core, so this repo's EF
  version is whatever its newest prerelease names; it now ships `11.0.0-rc.1.1`, which pins that
  build. This concerns the packages' `net11.0` assets only &mdash;
  `ActualLab.Fusion.EntityFramework` still declares an open `[10.0.0,)` range there, so an app on
  EF 10 is unaffected.

### Documentation

- The Operations Framework docs are rewritten for the new model. The previous text still described
  operations as "logged and replayed", and roughly 40 example handlers mutated and deferred without
  declaring a mode, so they would have thrown as printed. Three claims were wrong rather than merely
  stale: the operation's mode was said to come from the outermost command, `Local` was described as
  the default, and the cheat sheet recommended a method that no longer exists.
- New sections for what had none: the `Operation` mutation API, `OperationCompletionHandler` as an
  extension point, `InvalidationGuard`, glossary entries for the new nouns, and an old-to-new
  migration table.

## 14.4.16+509f8d69f | npm: 14.4.14

Release date: 2026-09-15

**Restores the execution context isolation that 14.4.14 dropped, and unifies the two state-change
notification paths into one.** 14.4.14 fixed the renderer `SynchronizationContext` leak by removing
the `ExecutionContext.SuppressFlow()` around `StatefulComponentBase`'s notification &mdash; which
also removed the thing that kept the caller's `AsyncLocal` values out of the render. This release
brings the isolation back using an empty `ExecutionContext` rather than a suppressed one, so both
properties hold at once. **Skip 14.4.14 and take this one**; it is a NuGet-only release, npm stays
at `14.4.14`.

Why the isolation matters more than it looks: `StateHasChanged()` is not a flag flip. It calls the
virtual `ShouldRender()`, and if no render batch is already in progress it runs `ProcessRenderQueue()`
inline &mdash; every queued component's render fragment, child parameter diffing with the
synchronous prefixes of their lifecycle methods, and the disposal queue. A notification that
inherited an *invalidating* `ComputeContext` would therefore run all of that with
`Invalidation.IsActive` true, turning the render's own compute calls into invalidations. And it is
not only the `Invalidated` event that can arrive that way: `StateEventKind.Updated` reaches the
handler from whatever context called it, including a manual `Recompute()` outside the update cycle.

### Fixed

- **State-change notifications are isolated from the caller's `AsyncLocal` values again.**
  `StatefulComponentBase` now notifies via `NotifyStateHasChanged(isolate: true)`, which posts the
  render under `ExecutionContextExt.Default`. That keeps `ComputeContext`, `CommandContext` and the
  rest out of the render while still leaving `ExecutionContext.Capture()` non-null, which is what
  stops the renderer's `SynchronizationContext` from stranding on a pool thread &mdash; the
  14.4.14 bug. `SuppressFlow()` gave the first property and broke the second; an empty context
  gives both.
- **The leak guard no longer sits behind a parameter.** For callers that don't ask for isolation it
  is now unconditional: a post goes out under an empty context whenever the flow is suppressed and
  the dispatcher is Blazor's own. There is no longer a way to switch the protection off by accident.

### Changed

- **One implementation instead of two.** `NotifyStateHasChanged` lives on `FusionComponentBase` and
  is available on every Fusion component; `ComponentExt.NotifyStateHasChanged` forwards to it and
  keeps its own equivalent path only for components that don't derive from it. The two used to
  disagree about when to isolate and about which condition counts as unsafe.
- Only the posted branch does execution-context work now. When `CheckAccess()` is already true the
  render happens in place, nothing is captured, and there is nothing to isolate &mdash; so that path
  costs nothing at all, where 14.4.11 paid for a `SuppressFlow()`/`RestoreFlow()` pair on it.

### Breaking Changes

All of these only affect code written against 14.4.14, which shipped a day earlier.

- `ComponentExt.NotifyStateHasChanged(component, bool useSafeDispatcher = true)` is now
  `NotifyStateHasChanged(component, bool isolate = false)`. Callers that never named the parameter
  are unaffected, including everything written against 14.4.11 and earlier.
- The instance method moved from `CircuitHubComponentBase` to `FusionComponentBase`, and its
  signature is `NotifyStateHasChanged(bool isolate = false)`.
- `CircuitHub.GetDispatcher(bool useSafeDispatcher)` is removed. `CircuitHub.SafeDispatcher` stays,
  for application code that dispatches to the renderer directly.

## 14.4.14+6bc9cb898 | npm: 14.4.14

Release date: 2026-09-15

**Blazor Server could render one component from two threads at once, and Fusion was what made
it happen.** Blazor's own dispatcher may run a queued work item inline on whichever thread frees
the renderer next. Queued without an `ExecutionContext` &mdash; which is exactly what
`ExecutionContext.SuppressFlow()` produces &mdash; that work item leaves the renderer's
`SynchronizationContext` behind on the thread that ran it, because a resumed continuation with no
execution context never restores its thread's synchronization context. From then on
`Dispatcher.CheckAccess()` answers `true` on an unrelated thread-pool thread, which renders past
the dispatcher's queue. `StatefulComponentBase` notified under `SuppressFlow()` on every state
change of every component, so a rare race became a routine one. Filed upstream as
[dotnet/aspnetcore#69323](https://github.com/dotnet/aspnetcore/issues/69323).

Only Blazor's own dispatcher is affected, so this matters for **Blazor Server / `InteractiveServer`
circuits** and for static SSR and prerendering. MAUI, WPF and WinForms `BlazorWebView` supply their
own dispatchers, and WebAssembly compares thread ids rather than synchronization contexts &mdash;
none of them can hit this.

### Added

- **`SafeDispatcher`** &mdash; a `Dispatcher` wrapper that never queues a work item without an
  `ExecutionContext`. `SafeDispatcher.WrapIfUnsafe(dispatcher)` returns the wrapper only for
  dispatchers that need it and the original instance otherwise, so it costs nothing everywhere
  else. `SafeDispatcher.IsUnsafe(...)` exposes the same test, and `SafeDispatcher.IsEnabled`
  turns the whole thing off. All four `InvokeAsync` overloads route through cached delegates, so
  the guarded path allocates nothing beyond what the underlying dispatcher does.
- **`CircuitHub.SafeDispatcher`** alongside `CircuitHub.Dispatcher`, plus
  `CircuitHub.GetDispatcher(bool useSafeDispatcher)`. The safe one is the wrapper on Blazor
  Server and the very same instance as `Dispatcher` everywhere else.
- **`CircuitHubComponentBase.NotifyStateHasChanged(bool useSafeDispatcher = true)`** &mdash; the
  component-level entry point, which skips the render-handle lookup the extension method needs.
- **`ExecutionContextExt.RunWithDefaultExecutionContext`, `StartWithDefaultExecutionContext` and
  `IsDefault`** &mdash; run a callback with no `AsyncLocal` values while still leaving
  `ExecutionContext.Capture()` non-null. That distinction is the whole bug in miniature:
  `SuppressFlow()` blocks the values *and* removes the context object the runtime uses as its
  restore hook, while an empty context blocks the values and keeps the hook. It is also ~3-4x
  faster than the `SuppressFlow()`/`RestoreFlow()` pair and allocation-free where that pair
  allocated on every call.
- **npm: `RetryDelayer.getDelayMs(tryIndex)`** as a `protected` override point, so a subclass can
  shape retry delays without replacing the `RetryDelays` instance.

### Changed

- **`StatefulComponentBase.StateChanged` no longer suppresses execution flow.** It previously ran
  `NotifyStateHasChanged()` inside `ExecutionContext.SuppressFlow()`, which kept `AsyncLocal`
  values &mdash; `ComputeContext`, `CommandContext`, `Activity.Current` &mdash; out of the
  notification. Those values now flow into it. This is only observable when a state change is
  raised from a context that carries them, most plausibly `MutableState.Set(...)` called inside a
  command handler or an `Invalidation.Begin()` block; the update cycle itself runs with an empty
  context either way.
- **`ComponentExt.NotifyStateHasChanged` takes an optional `useSafeDispatcher` parameter**
  (default `true`) and forwards to the `CircuitHubComponentBase` overload when it can. Source
  compatible; recompile anything that called it through a compiled reference.

### Fixed

- **The renderer context leak itself**, by routing component state notifications through
  `SafeDispatcher`. Regression tests cover both halves: that Blazor's own dispatcher still leaks
  (which is also the signal for when this workaround can be dropped), and that the wrapper
  doesn't.

## 14.4.11+6b3f92d0b | npm: 14.4.11

Release date: 2026-09-10

**.NET 11 rc.1 on NuGet, and a TypeScript RPC client that can no longer talk over its own
handshake.** There are no C# source changes in this release &mdash; the NuGet side moves only
its `net11.0` dependency versions to `11.0.0-rc.1.26425.128` and raises the
`StackExchange.Redis` floor. The npm side carries the real fix: anything a TS peer wrote while
still connecting or handshaking reached the wire ahead of `$sys.Handshake`, and the server
answered by rejecting the connection.

### Changed

- **`net11.0` assets now depend on `11.0.0-rc.1.26425.128`** for ASP.NET Core, Blazor and
  `Microsoft.Extensions.*` (was `11.0.0-preview.7.26381.103`). This is the first non-preview
  `net11.0` build Fusion ships against; expect one more move when .NET 11 goes RTM.
- **EF Core deliberately stays on `11.0.0-preview.6.26359.118`** on `net11.0`, unchanged from
  14.3.18. `Npgsql.EntityFrameworkCore.PostgreSQL` still has no build past preview 6, and its
  `.nuspec` pins `Microsoft.EntityFrameworkCore` and `.Relational` to that exact build, so
  moving the other providers forward would break restore in any app that references efcore.pg
  alongside `Sqlite`, `SqlServer` or `InMemory`. Only
  `ActualLab.Fusion.EntityFramework.Npgsql` is affected; the provider-agnostic
  `ActualLab.Fusion.EntityFramework` still declares its open `[10.0.0,)` range.
- **`StackExchange.Redis` minimum is now `3.1.31`** (was `3.1.13`) in `ActualLab.Redis` and
  `ActualLab.Fusion.EntityFramework.Redis`, on every target framework. A floor bump only; 3.1
  is still the boundary that matters, for the delegate-layout reason described in 14.3.18.
- **npm: `RpcStream.whenSent` resolves on `AckEnd` or disconnect, not when the source drains**,
  and a source error now arrives at the consumer as `$sys.End(error)` instead of rejecting the
  promise. The sender's pump outlives its source so it can replay on a reset ack, so "the
  source finished" was never the event `whenSent` could report.

### Fixed

- **npm: a write issued before the handshake completed broke the connection.** `RpcPeer`'s
  connection field is set before the socket opens and stays set through the handshake, and
  `RpcConnection` buffers pre-OPEN sends and flushes them from `onopen` &mdash; so a keep-alive
  ping, a deferred `$sys.Ok`, a `$sys.Cancel`, a stream ack or a `fusion-hub` invalidation
  landing in that window went out ahead of `$sys.Handshake`, and the remote closed the
  connection with `Handshake failed: expected $sys.Handshake, got $sys.I`. Every non-handshake
  write now goes through `RpcPeer.wireConnection`, the port of C#'s `RpcPeer.Transport`, which
  hides the transport until the handshake completes. Dropped writes are not lost: inbound
  replies come back through `resendResult` on `$sys.Reconnect`, and stream items replay from
  the sender's buffer.
- **npm: a re-accepted server peer left that gate open.** The connected flag was cleared only
  on the transition to `Disconnected`, so a peer re-`accept()`ed mid-session went
  `Connected -> Connecting -> Handshaking` with it still set. It now clears on leaving
  `Connected` for any state, and the keep-alive watchdog disarms there too &mdash; the previous
  generation's silence timer could otherwise force-close the new connection mid-handshake.
- **npm: an `End` dropped while disconnected ended the stream for good.** The shared-stream
  port conflated "torn down" with "an `End` was sent", so a send that failed during an outage
  was latched and the consumer received `$sys.Disconnect` rather than a clean completion. The
  two states are now separate, and the pump keeps serving acks after `End` so a reset ack
  replays it.
- **npm: a real-time stream could not resume behind a stalled source.** The pump blocked on the
  source read, so a reconnect waited on a producer that had stopped &mdash; a paused camera, a
  frozen screen share. It now races the source read against the ack channel, matching
  `RpcSharedStream<T>`. The non-real-time branch still blocks, which is deliberate backpressure
  in both languages.

## 14.4.3+eec6e3076 | npm: 14.4.3

Release date: 2026-09-05

**A disconnected client can now keep serving what it already has, and `ConnectTimeout` finally
governs reconnections.** A remote compute call with a cached value no longer waits for the peer to
come back: once it stays away for `CacheFallbackDelay` (default `0` — serve at once), the cached
value is returned and the call stays registered to validate it, so a "match" reply confirms the
value in place and a different result displaces it. `ConnectTimeout` now covers every registered
call while the peer is away — including one that was already sent — instead of only a call waiting
for its first connection, and it applies to reconnections, not just the initial connect. Both
deadlines are delivered by one watcher per outage rather than a per-call wait, so a connected peer
runs no timeout machinery at all. npm moves from `14.3.34` to `14.4.3`, carrying the same
sent-call `ConnectTimeout` rule.

### Breaking Changes

- **`MustRenderAfterEvent` now defaults to `true` for most stateful components.**
  `StatefulComponentBase` no longer sets it to `false`; `ComputedRenderStateComponent` is the only
  one that does. So `ComputedStateComponent<T>`, `MixedStateComponent<,>` and anything else derived
  from `StatefulComponentBase` call `StateHasChanged()` after every event handler again. Set
  `MustRenderAfterEvent = false` in the component's constructor to keep the old behavior.
- **`ComputedRenderStateComponent.IsRenderStateChanged()` is replaced by
  `MustUpdateRenderState(oldRenderState, newRenderState)`** — a pure predicate that also owns the
  consistency / `RenderInconsistentState` check. `ShouldRender` is now the only writer of
  `RenderState`, so the snapshot advances only when a render actually happens.
- **`RpcCallTimeouts` validates its arguments.** `double.NaN` no longer means "no timeout" — pass
  `double.PositiveInfinity` (or `null`) instead — and negative values throw
  `ArgumentOutOfRangeException` rather than being clamped to zero. `double.NaN` keeps its "use the
  default" meaning in `[RpcMethod]` / `[ComputeMethod]` attributes.
- **`RpcPeer.OnHandshake(RpcHandshake)` is now `OnHandshake(RpcHandshake handshake, RpcHandshake
  ownHandshake)`** — update overrides.
- **Removed**: `ComputedOptions.HasMinCacheDuration`, `HasInvalidationDelay` and
  `HasTransientErrorInvalidationDelay`; `RpcOutboundCallOptions.ToTimeout(double?)`;
  `RpcLimits.CallAbortCyclePeriod`; `RpcOutboundCallTracker.AbortOwnHubCalls`.
  `RpcOutboundCallTracker.Abort` is now `void` (a single sweep), `Register` returns `bool`, and
  `RpcOutboundCall.SendRegistered(RpcTransport)` is now `ResendRegistered()`.

### Added

- `RemoteComputedCacheMode.ReturnDefault` — a cache mode that behaves like `Cache` except every
  lookup "hits" with `default(T)` and nothing is read from or written to the cache. Lets a client
  render immediately from a placeholder and replace it when the real value arrives, with no cache
  store registered.
- `RpcCallTimeouts.CacheFallbackDelay` — how long a call with something to fall back to waits for a
  disconnected peer before serving it. Zero (the default) serves at once; the call never fails here.
  Configurable per method via `[RpcMethod(CacheFallbackDelay = ...)]`.
- `RpcTimeoutException` (a transient `TimeoutException`) with `RpcTimeoutKind` — `Connect`, `Run`,
  `Delay`, `Handshake`, `KeepAlive`, or `Unknown` for one rebuilt from a remote error. RPC timeouts
  previously threw a bare `TimeoutException`, so existing `catch` blocks still match.
- `TimeSpanExt.Infinite` (= `TimeSpan.MaxValue`) and `AsTimeout()`, the single validating converter
  behind the timeout convention below. `ToShortString()` prints `inf` / `-inf`.
- `RpcLimits.DisconnectCheckPeriod` — safety-poll period of the per-outage watcher, which runs only
  while a peer is disconnected.
- `RpcTransport.Handshake`, `OwnHandshake` and `IsOwnHub`, set once per connection by `OnHandshake`.
- `ComputedRenderStateComponent.StateEqualityComparer` — when set, two consecutive error-free
  snapshots with equal values don't re-render.

### Changed

- **One "no timeout" value.** `TimeSpanExt.Infinite` (= `TimeSpan.MaxValue`) is the only "never",
  and zero always means "instantly" — it is no longer overloaded to mean "infinite" anywhere.
- **Calls are never held back waiting for a connection.** An outbound call is registered and sent if
  there is a transport; otherwise it is sent when the peer connects. Rerouting, cancellation and
  timeouts all reach it as an error on its result rather than by unblocking a wait.
- A call registered on a peer that has already rerouted or terminated is completed rather than left
  pending — with a reroute error where the route changed, which for a compute call means
  invalidation and a retry on the new target.

### Fixed

- `RpcPeerStateMonitor` reported a meaningless cancellation instead of the peer's terminal error
  when the peer stopped before the monitor read its state — so a terminal failure such as an
  unsupported serialization format never surfaced to `LastError`.
- `TimeSpanExt.ToShortString(TimeSpan.MinValue)` overflowed on `Math.Abs(long.MinValue)`.
- **TypeScript**: a call that was already sent when the connection dropped was capped by no timeout
  at all — the connect rule only covered unsent calls and the run rule only applied while
  connected — so it waited indefinitely for reconnect and replay.

## 14.3.40+2dc3129be | npm: 14.3.34

Release date: 2026-09-03

**Every hand-written MessagePack formatter now reads `nil` as `default`.** 14.3.38 fixed this for
`ApiArray<T>` alone; the same slot-predates-the-property case hits every other custom formatter
whose deserializer opens with `ReadArrayHeader()` or `ReadInt64()`. The motivating case is a type
that gained members between app versions: ActualChat had to carry its own nil-tolerant `ApiArray<T>`
formatter so a notification type extended in 2.18 could still read rows persisted by 2.17, and
[dropped it on 14.3.38](https://github.com/Actual-Chat/actual-chat/commit/1ba45305c1d1570a3a4fd364a41a5187613ed16c).
One caveat stays on the consumer's side: a formatter only runs for a slot that is present but
`nil`. A key the row never had is assigned from a local that defaults to `null`, so a `string`
member that must stay non-null still needs a coalescing `init` accessor. NuGet-only release (npm
stays at `14.3.34`).

### Fixed

- **`Option<T>`, `ApiOption<T>`, `Result<T>`, `Moment` and `CpuTimestamp` read `nil` as `default`**
  in both the MessagePack-CSharp formatters and the Nerdbank converters.
- **`PropertyBag<T>`, `PropertyBagItem<T>` and `TypeDecoratingUniSerialized<,>`** drop their
  explicit *"Unexpected nil"* exception for the same `default`; the Nerdbank `PropertyBag<T>`
  converter already behaved that way.
- **The Nerdbank converters for `RpcObjectId`, `RpcHeader`, `RpcHeaderKey` and `RpcMethodRef`**
  get the same guard. Their MessagePack-CSharp counterparts are source-generated and still throw
  on `nil`, as MessagePack-CSharp does for every struct it generates a formatter for.
- Serialization is unchanged throughout, so blobs written by this version stay readable by older
  ones. `Unit`, `Symbol`, `FilePath`, `TypeRef`, `SanitizedString<T>`, `ByteString`,
  `MessagePackData`, `ApiNullable<T>` and `ApiNullable8<T>` already read `nil` as `default`;
  the new `MessagePackNilTest` pins all of them for both serializers.


## 14.3.38+7777cee66 | npm: 14.3.34

Release date: 2026-09-03

**Adding an `ApiArray<T>` property to a MessagePack type no longer makes old blobs unreadable.**
An `ApiArray<T>` property added to an array-form `[MessagePackObject]` reads as `nil` from
blobs written before the property existed. Both MessagePack deserializers &mdash; the
MessagePack-CSharp formatter in `ActualLab.Core` and the converter in
`ActualLab.Serialization.NerdbankMessagePack` &mdash; called `ReadArrayHeader()` on that `nil`
and threw *"Unexpected msgpack code 192 (nil) encountered"*, so every such persisted blob failed
to load. Worth taking if you persist MessagePack-serialized types that contain `ApiArray<T>` and
evolve them over time. NuGet-only release (npm stays at `14.3.34`).

### Fixed

- **`ApiArray<T>` MessagePack deserializers read `nil` as `ApiArray<T>.Empty`** instead of
  throwing, in both the MessagePack-CSharp formatter and the Nerdbank converter. Serialization
  is unchanged &mdash; an empty `ApiArray<T>` is still written as an empty array header &mdash;
  so blobs produced by this version stay readable by older ones.


## 14.3.36+d6866aa40 | npm: 14.3.34

Release date: 2026-09-02

**A stopping server now turns new RPC connections away.** During a rolling restart a client
that reconnects can land on a replica that has already received its stop signal; until now
that replica accepted the connection and then cut it off a few seconds later, so the client
paid for two reconnects instead of one. `RpcWebSocketServer` and `RpcHttpServer` now answer
every new connection with `503 Service Unavailable` once
`IHostApplicationLifetime.ApplicationStopping` fires, and the client's regular reconnect
backoff carries it to a live replica. Existing connections are not touched - closing them
is the host's call, and it can do that by disposing the peers in `RpcHub.InternalServices.Peers`.
NuGet-only release (npm stays at `14.3.34`).

### Added

- **`MustRejectOnApplicationStopping`** on `RpcWebSocketServerOptions` and
  `RpcHttpServerOptions`, `true` by default. Set it to `false` to keep the previous
  behavior. Hosts without `IHostApplicationLifetime` in DI are unaffected either way.
- **`IHostApplicationLifetime.IsApplicationStopping()`** extension in `ActualLab.Core`.


## 14.3.34+3f794818c | npm: 14.3.34

Release date: 2026-08-21

**A reconnect no longer destroys the calls it just delivered.** A call issued while the
client was disconnected &mdash; `RemoteExecutionMode.AwaitForConnection` without
`AllowReconnect`, the combination you use for one-shot control messages &mdash; waited for
a connection exactly as designed, went out on the wire the moment one arrived, and was then
rejected by that same connection's reconnect pass with *"Outbound call failed: disconnected
and AllowReconnect is not set."* The server had already received and executed it, so the
caller saw a failure for work that succeeded. Worth taking if any of your `[RpcMethod]`s
set `AwaitForConnection` without `AllowReconnect`; in the TypeScript client that
combination was self-defeating on every cold connect. Published to both NuGet and npm.

### Fixed

- **Reconnect processing now applies only to calls that were actually sent.**
  `RpcOutboundCallTracker.Reconnect` swept every registered call, so a call still parked on
  `WhenConnected` was judged by `AllowReconnect` / `AllowResend` &mdash; flags that describe
  what happens to a call that was *in flight* when a link broke. A call that never reached
  the transport has nothing to reconcile: the reconnect that would sweep it is the very one
  about to send it. The sweep now runs over a snapshot of sent calls alone, taken **before**
  the new connection state is exposed &mdash; past that point `SetConnectionState` has
  released every queued call, and a queued one is indistinguishable from an in-flight one.
  Filtering later would have raced the `WhenConnected` continuations, since `Reconnect` runs
  alongside them in the maintenance task. The same reordering also stops a queued
  `AllowReconnect` call from being sent twice: once by the flush, once by the resend.
- **The TypeScript client no longer runs reconnect processing on its very first handshake.**
  The port collapsed .NET's three-state `RpcPeerChangeKind` into a boolean that read `false`
  for both "same peer" and "first handshake ever", losing the `ChangedToVeryFirst` guard
  .NET applies in `RpcPeer.OnRun`. A cold connect therefore swept calls that had been
  waiting for it, which is how the symptom above became deterministic rather than occasional in the
  browser. First-ness is now keyed off whether a previous handshake exists, not off
  `RemotePeerId` &mdash; a legacy server sends none, and keying on the id would have
  classified every one of its handshakes as the first and disabled the sweep entirely.

### Breaking Changes

- `RpcOutboundCallTracker.Reconnect` takes a `List<RpcOutboundCall> sentCalls` parameter
  before `isPeerChanged`, instead of reading the tracker itself. Only affects code that
  calls this `Infrastructure` method directly; pass `OutboundCalls.GetSentCalls()`, captured
  before the connection state is published.

### Added

- `RpcOutboundCall.IsSent` &mdash; `false` only while a call is still waiting for a
  connection &mdash; and `RpcOutboundCallTracker.GetSentCalls()`, which snapshots the calls
  reconnect processing applies to.
- TypeScript: `RpcPeerChangeKind` (`Unchanged` / `ChangedToVeryFirst` / `Changed`) is now
  exported from `@actuallab/rpc`, mirroring the .NET enum, and the handshake log line
  reports the kind instead of a bare `peerChanged=` boolean.


## 14.3.32+40349e1ec | npm: 14.3.32

Release date: 2026-08-20

**The npm packages have README pages now.** All five `@actuallab/*` packages showed a blank
page on npmjs.com; each one now carries its own README. There is no code in this release
&mdash; the published JavaScript is byte-for-byte what `14.3.26` shipped &mdash; but an npm
page only refreshes when a new version is published, so the docs needed a version to ride
on. Nothing to gain by upgrading unless you want the version numbers to line up. npm-only
release (NuGet stays at `14.3.29`).

### Documentation

- **Every published npm package now has a README.** `@actuallab/core`, `@actuallab/rpc`,
  `@actuallab/fusion`, `@actuallab/fusion-rpc`, and `@actuallab/fusion-react` each get
  badges, install instructions, a quick start, an API table, and links back to the full
  reference on the docs site. The `ts/` workspace gets one too &mdash; package table, dev
  commands, layout &mdash; though that one is repo-facing and isn't published. Contributed
  by [Timurbek Saburov](https://github.com/TimurbekDev) in
  [#164](https://github.com/ActualLab/Fusion/pull/164), a first-time contributor.


## 14.3.29+7a15b6788 | npm: 14.3.26

Release date: 2026-08-18

**A disposed `ComputedState` no longer storms.** Disposing a state while it was mid-update
made Fusion retry a computation that could never succeed, once per backoff step until the
reprocessing budget ran out, then latch the cancellation into the state. Worth taking if
you use `ComputedStateComponent` or any `ComputedState` on a client that can be slow enough
to be updating when a component goes away. NuGet-only release (npm stays at `14.3.26`).

### Fixed

- **A dispose landing mid-update is no longer misread as an internal cancellation.**
  `ComputedState` keeps updating on `GracefulDisposeToken` after `DisposeToken` fires &mdash;
  deliberately, so in-flight RPC calls can finish and cache entries can populate. But that
  leaves the computation cancelled by one token while the update cycle awaits on another,
  and the retry classifier only knew about the caller's. It read the mismatch as an
  *internal* cancellation and retried &mdash; always in vain, because a disposed state hands
  back the very same cancelled task on every attempt &mdash; until `MaxDuration` (2s by
  default) expired, then stored the cancellation as the state's error. In a log it looks
  like a burst of `ProduceComputedFromLock #N for ... was cancelled internally, will retry
  in 50.057ms`, nine or so per state, several states at once when a screen's components are
  disposed together. `FinalizeAndTryReprocessInternalCancellation` now accepts a second
  token that counts as "ours" exactly like the first, and `State` passes `ComputedState`'s
  `DisposeToken` through a new `OwnDisposeToken` hook. This makes the graceful path behave
  like the `GracefulDisposeDelay = 0` one, where both tokens are the same source and the
  cancellation already passed straight through. The window is widest on a starved main
  thread, which is why it showed up on Android/MAUI first and is hard to reproduce on a
  desktop WASM client.


## 14.3.26+b857325de | npm: 14.3.26

Release date: 2026-08-18

**A hang fix worth taking.** Completing an RPC call at the same instant its cancellation
token fired could deadlock two threads permanently, wedging the peer's run loop and, with
it, disposal of the whole `RpcHub`. Nothing recovers from it &mdash; the affected threads
stay parked for the life of the process. Everything else here is distributed-mesh
correctness: a rerouted call now tells the peer it left to stop. Published to both NuGet
and npm.

### Fixed

- **A call completing while its cancellation token fires no longer deadlocks.**
  `RpcOutboundCall` released its cancellation registration with
  `CancellationTokenRegistration.Dispose()` while holding the call's lock. `Dispose()`
  blocks until a concurrently running callback returns, and that callback is `Cancel()`,
  which wants the same lock &mdash; so a result arriving exactly when the token fired
  parked the read loop in `WaitForCallbackToComplete` holding the lock, and the timer
  thread in `Monitor.Enter` inside it. The peer's `OnRun` then never exited, so disposing
  the hub never completed. `Unregister()` replaces `Dispose()` at every such site: it
  releases without waiting, and a callback still in flight finds the result already set
  and does nothing. Two more places had the same shape, both reachable under `Computed`'s
  lock via the inline invoke in its `Invalidated` add accessor &mdash; `ComputedExt`'s
  precise-timer invalidation and `WhenInvalidated`. All three are covered by tests that
  hang if the change is reverted.
- **A rerouted call now sends `$sys.Cancel` to the peer it left.** When a call's
  `RpcRoute` changed, it was completed as if already cancelled, so the old target was
  never told to stop and ran the method to completion while the call re-executed on the
  new target. An ordinary shard move or load-balancer switch therefore applied a
  non-idempotent operation twice, with the caller seeing a single success. Rerouting also
  moved earlier in the teardown, ahead of the peer's disposal, because that is the last
  moment the connection can still carry the cancellation; delivery stays best-effort if
  the connection is already down.
- **`RpcLocalExecutionMode.Constrained` aborts local execution on a route change again.**
  The route-change-linked `CancellationTokenSource` was created only when
  `LocalExecutionAwaiter` completed asynchronously. On the synchronous path &mdash; the
  steady-state case &mdash; `Constrained` silently degraded to `ConstrainedEntry`: the
  call ran with the caller's original token and kept executing on the stale shard owner
  after a migration, which is exactly what the mode exists to prevent.

### Changed

- **`$sys.Reconnect` is accepted once per connection.** The handshake index it carries
  stays valid for the life of a connection, so a peer could replay the call indefinitely,
  each time paying for the call-id decompression and a reconciliation walk over every id
  it names. A connection's single allowance is now claimed on `RpcPeerConnectionState`
  (`TryClaimReconnect`) and repeats are rejected with `TooLateToReconnect`; the next
  connection gets a fresh one. No conforming peer is affected &mdash; the .NET and
  TypeScript clients both send it once per connection, from their reconnect
  reconciliation, and a rejected repeat falls back to resending every in-flight call,
  which the receiving side deduplicates. The TypeScript handler enforces the same rule
  for TS-hosted servers.

### Added

- **`CancellationTokenRegistration.Unregister()` on `netstandard`.** A polyfill for the
  .NET Core method, so the same call compiles across every target framework. It keeps the
  old blocking behavior there, since `netstandard` offers no way to avoid it.


## 14.3.18+11fea4e10 | npm: 14.3.16

Release date: 2026-08-14

**.NET 11 preview 7.** The `net11.0` assets move from preview 6 to preview 7, and the
`StackExchange.Redis` floor rises on *every* target framework &mdash; the one change here
that reaches you even if you never touch .NET 11. NuGet-only release (npm stays at
`14.3.16`).

### Changed

- **`net11.0` assets now depend on `11.0.0-preview.7.26381.103`** for ASP.NET Core,
  Blazor and `Microsoft.Extensions.*`. `net11.0` stays preview-grade until .NET 11 ships,
  so expect to move again at preview 8.
- **EF Core deliberately stays on `11.0.0-preview.6.26359.118`** on `net11.0`.
  `Npgsql.EntityFrameworkCore.PostgreSQL` has no preview 7 build, and its preview 6
  `.nuspec` pins `Microsoft.EntityFrameworkCore` and `.Relational` to that exact build,
  so moving the other providers forward would break restore in any app that references
  efcore.pg alongside `Sqlite`, `SqlServer` or `InMemory`. Only
  `ActualLab.Fusion.EntityFramework.Npgsql` is affected by the pin; the provider-agnostic
  `ActualLab.Fusion.EntityFramework` still declares its open `[10.0.0,)` range.
- **`StackExchange.Redis` minimum is now `3.1.13`** (was `3.0.17`) in `ActualLab.Redis`
  and `ActualLab.Fusion.EntityFramework.Redis`, on `netstandard2.0` through `net11.0`
  alike. Versions below 3.1 read `MulticastDelegate._invocationList` through
  `UnsafeAccessor` on every `net8.0+` asset, and .NET 11 preview 7 reworked the delegate
  layout &mdash; that field is gone. The lookup throws `MissingFieldException` on a thread
  pool thread, which takes the whole process down rather than failing anything you can
  catch. It bites on the *runtime*, not the target framework, so a `net10.0` build that
  rolls forward onto .NET 11 hits it too. 3.1 switched to the public
  `Delegate.EnumerateInvocationList` and ships the same target frameworks as 3.0.17, so
  the upgrade is a drop-in one.


## 14.3.16+fe3695af4 | npm: 14.3.16

Release date: 2026-08-08

The receiving side of `RpcStream<T>` never enforced the flow-control window it advertises, so a peer
that ignores acknowledgements could push unbounded items into an unbounded channel until the
consumer ran out of memory. Take this one if you accept `RpcStream<T>` arguments from clients, or if
your clients consume streams returned by a server. Both NuGet and npm are updated — the first npm
change since `14.3.5`.

### Fixed

- **A stream sender can no longer flood its consumer.** `RpcStream<T>` buffers incoming items in
  `Channel.CreateUnbounded<T>()` and accepted every in-order one without ever checking how far the
  sender had run past the last acknowledged index. The entire `AckAdvance`/`AckPeriod` protocol was
  enforced **only by the sender** (`RpcSharedStream<T>.OnRun`), so it protected against a slow peer
  but not a hostile one. It bites in both directions: a client passing an `RpcStream<T>` argument
  makes the server the consumer and can flood `$sys.I`/`$sys.B` at line rate, and a compromised
  server can do the same to a .NET or Blazor client.

  `OnItem`/`OnBatch` now fail the stream with `RpcResourceLimitExceededException` when an incoming
  index would run past the window, and `OnBatch` rejects a batch longer than
  `RpcStream.MaxBatchSize`. The receive channel stays **unbounded** on purpose: the check is a
  comparison inside the lock `OnItem` already holds, so no write ever blocks or fails and the peer's
  inbound message path is untouched. Bounding the channel instead would have put a blocking write
  there and head-of-line blocked every call on that peer.

  The window is credited by *consumption*, never by the last acknowledgement sent. A reset ack
  re-bases to what has already been received, so crediting from it would let a peer ratchet its own
  limit upward by alternating "fill the window" with a deliberately out-of-order index. The bound is
  `2 * AckAdvance + AckPeriod` — `AckAdvance` in steady state, another because a reset legitimately
  re-bases the sender, plus `AckPeriod` for the lag of acks behind consumption. A conforming sender
  never reaches it, so no application-visible behavior changes.

  The TypeScript client enforced the window already, but had that same reset ratchet and no batch
  cap; both are fixed there too, now measuring from the consumption counter.

  One limit worth knowing: this bounds buffered *items*, not bytes. `RpcLimits.ObjectCountLimit`
  caps how many streams a peer may hold, so the product is bounded, but a byte budget would be the
  stronger lever if it ever matters.

## 14.3.13+4d9c859d5 | npm: 14.3.5

Release date: 2026-08-07

`RpcMethodAttribute.DelayAction` couldn't be set on the attribute it belongs to — a nullable enum
isn't a legal attribute argument type, so every `[RpcMethod(DelayAction = ...)]` failed to compile.
Take this one only if you want to configure delayed-call handling per method; nothing else changes.
NuGet-only release; the npm packages are unchanged and stay at `14.3.5`.

### Breaking Changes

- **`RpcMethodAttribute.DelayAction` is now `RpcDelayedCallAction`, not `RpcDelayedCallAction?`.**
  Only code that *reads* the property could compile against the old type — a custom
  `RpcOutboundCallOptions.DelayHandler`, in practice. Replace
  `methodDef.Attribute?.DelayAction ?? fallback` with
  `(methodDef.Attribute?.DelayAction ?? RpcDelayedCallAction.Default).Or(fallback)`.

### Added

- **`RpcDelayedCallAction.Default` and `RpcDelayedCallActionExt.Or(...)`** — the "use the default"
  sentinel and its resolver. A custom `DelayHandler` can use `Or` to fold the sentinel into whatever
  action it considers the default for that method.

### Fixed

- **`[RpcMethod(DelayAction = ...)]` compiles.** The property was declared `RpcDelayedCallAction?`,
  and C# rejects a nullable enum as an attribute argument: *"'DelayAction' is not a valid named
  attribute argument because it is not a valid attribute parameter type"* (CS0655). So the only
  way to reach the value was to read it from a custom `DelayHandler` — which is why the property
  shipped unusable and stayed that way. It's non-nullable now, defaulting to the
  `RpcDelayedCallAction.Default` sentinel and resolved through `Or(...)`, mirroring how
  `RpcLocalExecutionMode.Default` already works. The sentinel gets its own bit rather than reusing
  `None`, which keeps its meaning: no log, no abort, no resend.

## 14.3.11+3fd57618f | npm: 14.3.5

Release date: 2026-08-06

Every idle HTTP/2 RPC connection was dropped by Kestrel about five seconds into each quiet period,
and on HTTP/2 that abort takes the whole connection with it — including other peers' RPC streams a
reverse proxy multiplexed onto the same backend connection. Take this one if you use the HTTP
transport (`AddHttpServer()` / `AddHttpClient()`); the WebSocket transport was never affected.
NuGet-only release; the npm packages are unchanged and stay at `14.3.5`.

### Fixed

- **An idle HTTP/2 RPC connection is no longer aborted by Kestrel's `MinRequestBodyDataRate`.**
  An RPC connection holds its request body open for the connection's whole lifetime and writes into
  it only when there are outbound messages, so an idle peer sends a ~40-byte keep-alive every 10
  seconds — roughly 4 B/s. Kestrel's slowloris guard defaults to 240 B/s past a 5-second grace
  period, so the request was aborted a few seconds into every quiet period with *"Reading the
  request body timed out due to data arriving too slowly"*. The client saw only the far end of it:
  `HttpProtocolException: net_http_http2_stream_error, INTERNAL_ERROR, 2`, delivered seconds later
  by whatever proxy sat in between.

  Light traffic is the trigger rather than an innocent detail, which makes the failure look
  unrelated to load: a busy connection stays up, and the same connection dies once the app goes
  quiet. On HTTP/2 the abort is connection-level, so a single idle peer also disconnects every
  other RPC stream sharing that backend connection — the visible symptom is unrelated clients
  dropping within a second of each other. `RpcHttpServer.Invoke` now clears
  `IHttpMinRequestBodyDataRateFeature` per request, the same way it already clears
  `MaxRequestBodySize`; the per-request opt-out is enough on HTTP/2, so no host-wide
  `KestrelServerLimits` change is needed.

## 14.3.8+f51cf2ebd | npm: 14.3.5

Release date: 2026-08-06

A pooled `DbContext` could return to EF's pool in a state that makes it unusable for writes, and
every command that later rented that pool entry failed until the pool dropped it. Anyone running
Fusion on EF Core with pooled contexts — the default — should take this one. NuGet-only release;
the npm packages are unchanged and stay at `14.3.5`.

### Fixed

- **A `DbContext` returned to EF's pool with a stale connection open count no longer breaks the
  commands that later rent it.** EF's pool-return path — `RelationalConnection.ResetStateAsync`
  with `disposeDbConnection: false` — closes the connection but never resets its open count, and
  EF 11 dropped that reset from the synchronous twin as well. A context returned while its
  connection was still counted as open, which is what a query cancelled mid-flight leaves behind,
  re-enters the pool permanently "in use": `SetDbConnection` rejects it with *"The instance of
  DbConnection is currently in use"*, so every command that later rents it as its operation-scope
  context fails until the pool drops it.

  The symptom reads as unrelated to whatever failed: a burst of cancellations poisons a few pool
  entries, and those entries then break arbitrary commands on that host, in pairs, minutes apart.
  Reads are unaffected — only the enrollment `SetDbConnection` performs trips the check.
  `DbOperationScope.InitializeDbContext` now disposes the rented context's own connection before
  adopting the scope's one. That costs nothing: `SetDbConnection` already ran the same disposal,
  just after the check that rejects the context.
- **A `DbContext` rented for an operation scope is disposed if enrolling it into the scope throws.**
  A cancellation between renting and enrolling used to leak the context along with its pool slot.

## 14.3.4+3d2bbffed | npm: 14.3.5

Release date: 2026-08-05

LZ4 frame compression arrives as a set of serialization format variants. Every binary format
gains a `-lz4` variant (compresses server &rarr; client) and a `-lz4f` one (both directions),
so `msgpack6c-lz4`, `mempack6-lz4f` and — once `RpcNerdbankSerializationFormat.Register()` runs
— `nmsgpack6c-lz4` and friends. Compression is chosen by the format key rather than negotiated,
so the handshake is untouched and the two peers cannot disagree. Nothing changes unless you opt
in: the default format is still what it was, and an uncompressed direction writes exactly the
frames it wrote before. Both targets were published; the npm packages carry no runtime changes
this release.

### Added

- **LZ4 frame compression for the frame-based RPC transports** (WebSocket, pipe, stream). A frame
  is one batch of messages, so a batch compresses as a unit and the LZ4 dictionary carries across
  frames. A client's outbound traffic is mostly small call headers, where compression costs more
  than it saves — which is why the one-directional `-lz4` is the variant to reach for first.
  Text formats get no compressed variants: a compressed frame is binary, and a text peer reads
  text frames.
- **`ActualLab.Compression` in `ActualLab.Core`** — `ByteCompressor` / `ByteDecompressor` and their
  `LZ4ByteCompressor` / `LZ4ByteDecompressor` implementations, plus the `K4os.Compression.LZ4`
  dependency. The codecs are RPC-agnostic and usable on their own.
- **`RpcCompressionFormat`, `RpcCompressionOptions` and `RpcCompressionMode`** in `ActualLab.Rpc`.
  The format names the codec pair and carries the policy its compressor follows: the minimum frame
  size worth compressing, and how many frames or bytes a compression context may span before reset.
  Register your own format to compress with different settings.
- **`ByteCompressor.GetMaxCompressedLength` / `GetMaxSourceLength`** are part of the codec contract,
  the latter inverting the former by binary search. The sender's payload budget shrinks by the
  worst-case expansion the codec reports, so an encoded frame still fits the limit the peer
  enforces. `LZ4ByteCompressor` computes that bound from its own block count in long arithmetic,
  since a small block over a 1 GB frame overflows `int`.

**Block geometry.** The default block size is 16 KiB, picked by measurement. Block size does not
bound the match window — that's LZ4's own 64 KiB one, and it spans blocks — so a smaller block
costs flush points rather than dictionary reach; with 1 KiB blocks a repeated 40 KB payload still
compresses ~67&times;. What it does change is how often a frame splits, and since a frame is a batch
capped at `FrameSize` (12,000 by default), the ratio plateaus at 16 KiB: 16K, 32K and 64.5K produce
byte-identical output there. Only oversized frames improve past it, and slightly (0.47% &rarr; 0.42%
on the sample). `MaxBlockSize` is 64512 — the largest block K4os will actually use whose worst case
still fits the `ushort` length prefix — and caps anyone wanting a bigger block via a custom
`RpcCompressionFormat`.

**Frame header.** The two flags ride in the top bits of the frame's existing int32 length word
rather than in a byte of their own, so a stored frame costs nothing and copies nothing. This caps a
frame at `RpcFrameCodec.MaxFrameSize` (~1 GB), now enforced by `RpcFrameBasedTransport` on
construction — far above the 16 MiB default. Over WebSocket, where the message length already
supplies the frame length, only the header's most significant byte goes on the wire.

Resetting the compression context periodically bounds both the memory a connection pins and how
far a BREACH-style probe can correlate across frames. It does **not** make compressing a secret
alongside attacker-controlled data within one frame safe.

### Changed

- **The TodoApp sample's client now defaults to `msgpack6c-lz4`** instead of `json5np`. This is the
  sample's own setting — the library's default format is unchanged.

### Documentation

- **`docs/PartR-Serialization.md` documents the compressed variants** — the full format tables, how
  direction selection works without negotiation, and how to register a format with custom
  compression settings.

### Infrastructure

- **The build script names the solution explicitly** for `restore`, `build` and `pack`. The
  repository root holds both `ActualLab.Fusion.sln` and `ActualLab.Fusion.CI.slnf`; with no project
  argument `dotnet` resolved the target itself and ignored `-p:UseMultitargeting=true`, so `restore`
  wrote single-TFM assets while `pack` built all nine against them, failing the publish with
  `NETSDK1005`.
- **TypeScript lints with `noImplicitAny` off, matching ActualChat.** That flag disables TS's
  evolving-any analysis, so a bare `let x;` assigned inside a `try` stays `any` and trips the
  `no-unsafe-*` rules there. The ESLint rule sets were already identical between the two repos; only
  the tsconfig differed, letting code pass lint here and fail after a sync.


## 14.2.50+657b54d72 | npm: 14.2.23

Release date: 2026-07-31

A crash fix for .NET 11 on Apple platforms. `MemberInfoExt.GetGetter` and `GetSetter` handed
out open-instance delegates bound straight to a property accessor; when that accessor is
virtual or comes from an interface, the CoreCLR interpreter mis-locates the receiver and
faults. Apple targets have no JIT, so the interpreter is the only fallback there &mdash; and
the fault presents as a `0x8BADF00D` watchdog kill with the UI already painted and touches
dead, because the main thread ends up stuck in CoreCLR's own crash logger. Upgrade if you
ship .NET 11 on iOS, tvOS, or Mac Catalyst with the interpreter enabled. NuGet-only release
(npm stays at `14.2.23`).

### Fixed

- **`MemberInfoExt.GetGetter` / `GetSetter` no longer bind a delegate directly to a virtual or
  interface accessor on the affected .NET 11 Apple configurations.** They now fall through to
  the emitted-codegen path that was already sitting right below, which yields a delegate over
  a `DynamicMethod` and takes a different, unaffected interpreter path. Works around
  [dotnet/runtime#130840](https://github.com/dotnet/runtime/issues/130840). Every other target
  keeps the direct-delegate fast path untouched, and below .NET 11 the check compiles away
  entirely.

### Added

- **`MemberInfoExt.MustAvoidOpenVirtualDelegates` controls that workaround.** It defaults to
  `true` only where the bug actually bites &mdash; .NET 11 exactly, with dynamic code supported
  (a proxy for "the interpreter is enabled"), on iOS, tvOS, or Mac Catalyst &mdash; and
  self-disables on .NET 12, where the runtime-side fix is expected. It's settable so the
  behavior can be exercised on unaffected platforms; changing it doesn't invalidate
  already-cached delegates. net11.0+ only.

### Infrastructure

- **Runtime async stays off, deliberately.** .NET 11's `runtime-async` is now wired up behind a
  `UseRuntimeAsync` build property but disabled by default, so the shipped assemblies are
  unchanged. Fusion publishes a single `net11.0` asset that every consumer resolves, and Blazor
  WebAssembly is still Mono &mdash; which cannot execute runtime-async IL at all.


## 14.2.47+27e20cb61 | npm: 14.2.23

Release date: 2026-07-30

A startup-cost release aimed at mobile. Runtime codegen shows up on mobile startup
traces: every `ActivatorExt` cache miss emits a `DynamicMethod` on Android, and on iOS
&mdash; where dynamic code isn't available at all &mdash; builds an interpreted expression
tree instead. This release lets an app pre-register those constructor delegates, and
removes one codegen path outright. Nothing changes for apps that don't opt in; existing
APIs behave as before. NuGet-only release (npm stays at `14.2.23`).

### Added

- **`ActivatorExt.RegisterConstructorDelegate` (arities 0&ndash;5) seeds the constructor
  delegate caches ahead of time.** A registered constructor then costs one dictionary
  lookup and no reflection or codegen. The overloads are generic with
  `where TResult : class`, so the compiler enforces the exact-declaring-type requirement
  that callers' covariant casts depend on &mdash; `TResult` has to be the constructor's own
  declaring type, not a base of it.
- **`RuntimeCodegen.OnCreateDelegate` reports what still isn't registered.** It fires on
  every `ActivatorExt` and `MemberInfoExt` delegate cache miss &mdash; exactly the places a
  pre-registered delegate would have avoided codegen &mdash; so you can run the app with it
  set and use the callback to build the registration list.

### Performance

- **The non-generic `ArgumentListType` path no longer generates code.** It now builds its
  factory from `ArgumentList.SimpleFactories` instead of a generated constructor delegate.
  The generic path is unchanged.


## 14.2.45+5e14b57f3 | npm: 14.2.23

Release date: 2026-07-30

Two trimming fixes, both of which matter only if you publish a fully trimmed app
&mdash; a Blazor WebAssembly client with `PublishTrimmed`, or NativeAOT. The first one
unblocks the publish itself; the second fixes a crash that was hiding behind it.
Untrimmed apps are unaffected. NuGet-only release (npm stays at `14.2.23`).

### Fixed

- **ILLink overflowed its stack on `Requirement<T>`, so trimmed publishes couldn't
  finish.** `Requirement<T>` and its subclasses annotated `T` with
  `[DynamicallyAccessedMembers(All)]`, and requirement targets are routinely
  self-referential &mdash; `class Account { public static Requirement<Account> MustExist; }`.
  Walking `Account`'s own fields re-required the annotation on `Account`, and on .NET 11
  the linker recursed until it died: `"dotnet.exe" exited with code -1073741571`
  (`0xC00000FD`, stack overflow), surfacing as `NETSDK1144: Optimizing assemblies for
  size failed`. The annotation is gone from `Requirement<T>`; `RequireExt.Require<T>`
  still carries it, so `T`'s members are preserved on the path that actually needs them.
  If you resolve `Requirement<T>.MustExist` without going through `Require<T>`, root
  that type yourself.
- **Blazor components with a custom parameter comparer threw at render time under full
  trimming.** `ParameterComparerProvider` creates comparers reflectively, but comparer
  types are named only inside `typeof()` &mdash; in `[ParameterComparer(...)]` or in
  `KnownComparerTypes`. Trimming kept the types and dropped their unused parameterless
  constructors, so `ActivatorExt.CreateInstance` got a null constructor delegate and
  threw `NullReferenceException` from `FusionComponentBase.SetParametersAsync`.
  `ParameterComparerAttribute.ComparerType` is now annotated, which roots user-declared
  comparers at their usage sites, and a new module initializer keeps the built-in
  non-generic ones. Generic comparers closed over your own types &mdash;
  `ByIdParameterComparer<TId>` and friends &mdash; are still rooted by the attribute that
  names them. This one was only reachable once the fix above let a trimmed publish
  complete at all.


## 14.2.41+82146381f | npm: 14.2.23

Release date: 2026-07-30

A single RPC fix, and only for the **text** serialization formats (`json5`,
`json5np`). If you're on a binary format &mdash; `mempack6c` is the default &mdash; nothing
here affects you. NuGet-only release (npm stays at `14.2.23`).

### Fixed

- **Every text-format frame carried a phantom empty message.** The frame-based
  transport reserves 4 bytes for its length prefix before the first message is
  written, so the write buffer never starts at offset 0 &mdash; and the text serializer
  used exactly that ("is the buffer empty?") to decide whether a `LF`+`RS` delimiter
  was still needed. It always thought one was, so every frame went out with a
  delimiter in front of its first message. The receiver dutifully treated the leading
  delimiter as a message, handed a lone `"\n"` to `Utf8JsonReader` and logged
  `ExpectedJsonTokens LineNumber: 1 | BytePositionInLine: 0` &mdash; once per frame, on
  both peers. It then recovered and parsed the real message, so nothing was lost;
  the cost was a stream of spurious errors in the log and 2 wasted bytes per frame.
  A reader on this version also tolerates a writer on an older one, so a mixed-version
  pair is quiet in both directions.
- **`ArgumentData` picked up a stray newline.** The reader treated the position of
  `RS` as the message's end, which includes the `LF` the delimiter itself starts
  with, so every message but the last in a frame got a `"\n"` appended to its
  argument data. Harmless with JSON arguments &mdash; it's trailing whitespace there &mdash;
  but the payload wasn't byte-exact.


## 14.2.39+3b5885367 | npm: 14.2.23

Release date: 2026-07-30

**.NET 11 support.** Every package gains a `net11.0` asset, and nothing else moves:
no target framework was dropped and no third-party dependency range changed on any
existing one, verified by diffing the packed `.nuspec` files against `14.2.34`. If you
stay on your current .NET, upgrading to this release is a no-op &mdash; the only new
thing is a target framework you aren't using yet. NuGet-only release (npm stays at
`14.2.23`).

### Added

- **`net11.0` target framework across the board**, alongside `net10.0` down to
  `netstandard2.0`. Its assets depend on the .NET 11 preview packages
  (`11.0.0-preview.6.26359.118` for ASP.NET Core, `Microsoft.Extensions.*` and
  EF Core where applicable), so treat `net11.0` as preview-grade until .NET 11 ships.
  `Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0-preview.6` backs
  `ActualLab.Fusion.EntityFramework.Npgsql` there.
- **`EnableDotNet11` build switch** (`TargetFrameworks.props` in the repository root).
  It's `true` by default, which makes `net11.0` the primary target for the whole
  repository; `-p:EnableDotNet11=false` puts everything back on `net10.0`. Relevant
  only when building Fusion from source, not to package consumers.

### Changed

- **`ActualLab.Fusion.EntityFramework` no longer pins EF Core on `net10.0`/`net11.0`** &mdash;
  it declares an open `[10.0.0,)` range, so the app picks EF Core 10 or 11. The package
  is provider-agnostic, so it has no reason to decide for you. Provider packages can't
  offer the same freedom: `Npgsql`, `Sqlite`, `SqlServer` and `Pomelo` each cap EF Core
  to a single major version, so whichever provider you reference decides your EF Core
  version.

### Infrastructure

- Fixed the `pack` build target consuming a `project.assets.json` left behind by a
  separate `restore` target. Inside the single-process publish chain that could be a
  single-target-framework restore, which failed every inner build with `NETSDK1005`
  ("Assets file doesn't have a target for 'net5.0'"). `pack` now runs its own restore,
  so the assets can't disagree with the target frameworks being built.


## 14.2.34+ae17db7ca | npm: 14.2.23

Release date: 2026-07-29

The outcome of a second full security and severe-bug review of the library: 120
findings, of which both CRITICALs and all 35 HIGHs are now closed. Almost
everything here is a fix on the path from a wire message to a resolved type, an
allocation, or an authorization decision &mdash; **treat this as a security
release and read the breaking changes before upgrading.** The TypeScript client
gets its own round of fixes and one breaking change, so npm moves to `14.2.23`
alongside NuGet.

### Breaking Changes

- **The backend-service / backend-command gate actually works now.** `RpcMethodDef`
  compared the command's interface against `"ActualLab.CommandR.IBackendCommand"`,
  but `IBackendCommand` lives in `ActualLab.CommandR.Commands` &mdash; so the
  ordinal comparison never matched and `IsBackend` collapsed to the service-level
  flag alone. The marker had been decorative in every release since v10.3. An app
  that was (unknowingly) invoking an `IBackendCommand` from a non-backend peer
  will now be rejected. *Migration: audit which of your commands carry
  `IBackendCommand` and route those calls through a backend peer &mdash; or drop
  the marker if the command was never meant to be backend-only.*
- **`IKeyValueStore` is an `IBackendService`.** It was registered as an ordinary
  frontend RPC service, so with the gate above dead its `Set`/`Remove` were
  reachable from any peer &mdash; a shipped cross-user data read and write.
  *Migration: client-side code must use `ISandboxedKeyValueStore`, which is what
  the session- and user-scoped key constraints exist for.*
- **`njson5` and `njson5np` are denied to clients by default.** The server had no
  format allow-list at all &mdash; its only gate was "is this key registered" &mdash; so
  a client could pin `?f=njson5` and run Json.NET with `TypeNameHandling.Auto` and
  no binder. Client-selectable formats are now gated on all three endpoints.
  *Migration: `RpcSerializationFormatResolver.DefaultClientDeniedFormatKeys =
  ImmutableHashSet<string>.Empty;` at startup restores the old behavior.*
- **Session options moved from `ImmutableOptionSet` to `PropertyBag`.**
  `ImmutableOptionSet` stores its values as `NewtonsoftJsonSerialized<object>`, so
  deserializing one runs Json.NET with `TypeNameHandling.Auto` on wire data &mdash;
  reproduced through the *default* `mempack6` and `msgpack6` round-trips, because
  the binary formatter only ever sees strings and Newtonsoft runs inside the type's
  own property. `SessionInfo.Options`, `AuthBackend_SetSessionOptions.Options`,
  `AuthBackend_SetupSession.Options` and `DbSessionInfo.Options` are now
  `PropertyBag`, which carries the type out of band. Member ordinals are unchanged,
  but the payload at the slot is not: `mempack6` tolerates empty options in both
  directions, `msgpack6` does not even when empty, and populated options are
  incompatible in every format. Legacy `_Sessions.OptionsJson` rows read back as
  empty options &mdash; accepted, contained silent data loss. *Migration: change your
  `ImmutableOptionSet` variables to `PropertyBag`; its type-keyed `Set<T>(value)` /
  `Get<T>()` become `KeylessSet<T>(value)` / `KeylessGet<T>()`, and string-keyed access
  is `Set(key, value)` / `Get<T>(key)`. Upgrade clients and servers together if you
  use `msgpack6`.*
- **`OptionSet` and `ImmutableOptionSet` are `[Obsolete]`.** *Migration: use
  `MutablePropertyBag` and `PropertyBag`.*
- **Every RPC size ceiling is explicit, enforced both ways, and much lower.** A
  single pre-handshake WebSocket message could pin ~136 MB (allocated as 256 MiB)
  per connection, before any authentication; sizes previously fell out of whatever
  the buffer happened to grow to. Header and method-ref limits go 64 KiB &rarr;
  1 KiB, the frame limit 33,489,152 &rarr; 16,711,680, argument data 16 MiB &rarr;
  15.5 MiB, and the worst-case text envelope 12,261,961 &rarr; 244,297. An
  over-limit header, method reference or payload is rejected on read and the
  message is dropped **without an error reply**, so the remote sees the call as
  never answered. Nothing in Fusion comes near these limits &mdash; the longest real
  method reference measured anywhere is 59 bytes. *Migration: none expected; if you
  genuinely move payloads above 15.5 MiB, raise
  `RpcByteMessageSerializer.Defaults.MaxArgumentDataSize` and its text counterpart,
  and see [Size Limits](PartR-Serialization.md#size-limits) for what else must move
  with it.*
- **`ApiMap.Empty` and `ApiSet.Empty` are removed.** Both are mutable collections,
  so a shared static instance was a corruption hazard (`User.ToClientSideUser()`
  was writing into the process-global one); turning it into a fresh-instance
  property only made `Empty` lie in the other direction. *Migration: write `new()`.*
- **`Session.ToString()` is redacted** to `{4-char Id prefix}:{Hash}`. It used to
  return the raw Id &mdash; a bearer credential &mdash; so anything that formatted a
  `Session` leaked it. *Migration: use `session.Id` where the actual value is
  needed; nothing about the wire representation changed.*
- **TypeScript: `resolveStreamRefs` is replaced by `toRpcStream`,** and stream
  references nested in ordinary results are no longer converted automatically. The
  old inference replaced any string of 4&ndash;6 comma-separated parts whose first
  three parsed as integers with a live `RpcStream`, so `"1,2,3,4"`, a CSV row or a
  coordinate tuple all became streams. TypeScript has no typed method definitions,
  so the heuristic is unfixable in principle and the wire format can't change.
  *Migration: `toRpcStream(value, peer)` at the call site; it returns `null` when
  the value isn't a stream reference, and unlike the old inference it also handles
  the object shape the binary formats use.*
- **The plugin cache moved and changed format.** `FileSystemPluginFinder` cached
  discovered plugins under `Path.GetTempPath()` &mdash; a path any local user could
  pre-create &mdash; and deserialized it with `TypeNameHandling.Auto` and no binder,
  which is local code execution out of the box. The cache now lives in a per-user
  location (`Environment.SpecialFolder.LocalApplicationData` &rarr; `ActualLab/…`;
  a group- or other-writable directory is refused on Unix), round-trips through
  System.Text.Json with no `$type`, and re-validates every cached type against the
  exact predicate scanning applies. *Migration: none &mdash; the cache key version was
  bumped, so old entries are simply ignored. Override the location via
  `FileSystemPluginFinder.Options.CacheDir` if you relied on the old one.*

- **`INotLogged` is gone.** It suppressed a command's contents everywhere it could
  be logged, which cost four near-identical branches at the log sites and threw
  away the whole command even when one member was sensitive. A command that carries
  a credential now redacts itself instead, so the log still says which command
  failed and what else was in it. `CompletionProducer.Options.IgnoreNotLogged` goes
  with it &mdash; it existed only to opt back out of the suppression. *Migration:
  implement `ISanitized` and override `ToString()`/`PrintMembers` on the command,
  masking the members that need it &mdash; see `AuthBackend_SetupSession`. The
  interface is gone, so every declaration that named it stops compiling &mdash; but
  the obvious fix is to delete the marker, and that alone turns full logging back
  on for a command that was marked precisely because it carries something
  sensitive. Redact the command before you drop the marker, not after.*
- **`ApiMap<TKey, TValue>.Empty` and `ApiSet<T>.Empty` are gone.** Both were
  `static readonly` instances of types that derive from `Dictionary<,>` and
  `HashSet<>` &mdash; mutable, shared process-wide. `User.ToClientSideUser()` masked
  a user's identities by starting from `ApiMap<UserIdentity, string>.Empty` and
  calling `TryAdd` on it, so the one shared map accumulated every masked user's
  identity schemas and every masked `User` pointed at it: user A's client-side
  user listed user B's identity schemas, and those are serialized to the client.
  Concurrent request threads mutating that `Dictionary` unsynchronized could also
  corrupt its buckets, and it is enumerated on every `User` serialization.
  Returning a fresh instance from a property would have fixed the sharing while
  leaving the shape that invites it &mdash; and `Dictionary`/`HashSet` mutators are
  non-virtual, so a genuinely frozen shared instance can't be enforced through the
  base-class entry points on every target framework. The members were removed
  outright instead. `Empty` was a static member, not a wire member, so the
  serialized shape of both types is unchanged. *Migration:
  `ApiMap<TKey, TValue>.Empty` &rarr; `new ApiMap<TKey, TValue>()`, `ApiSet<T>.Empty`
  &rarr; `new ApiSet<T>()`. Every use site is a compile error, so nothing changes
  silently. `ApiArray`, `ApiOption`, `ApiNullable` and `PropertyBag` are immutable
  structs and `ApiList` has no `Empty`, so these two types were the only ones
  affected.*
- **`RedirectUrlChecker` is now `RedirectUrlHelper`.** The delegate could only
  accept or reject, so a rejected `returnUrl` was silently replaced with `"/"` &mdash;
  and since `IUrlHelper.IsLocalUrl` rejects every absolute URL, including a
  same-origin one addressing a page of this very app, that quietly broke the
  sign-in and sign-out popups and the render-mode switcher. The replacement is a
  DI-registered class whose `Normalize` reduces an accepted URL to a relative one
  rather than discarding it, with `AllowedHosts` and `MustStripHost` as init-only
  options. *Migration: replace a custom `RedirectUrlChecker` registration with a
  `RedirectUrlHelper` subclass overriding `Check`;
  `FusionWebServerBuilder.DefaultRedirectUrlCheckerFactory` is now
  `DefaultRedirectUrlHelperFactory`. An absolute `returnUrl` that used to end up at
  `"/"` now lands on its own path.*
- **`Session.ToString()` and `User.ToString()` no longer print their secrets.**
  `Session` renders a 4-char prefix plus a hash; `User` prints its claim *names*
  and identity *schemas* instead of their values &mdash; `User.Identities` maps an
  identity to that provider's secret, and a whole `User` travels inside
  `AuthBackend_SignIn`. Serialization is untouched, so nothing on the wire or in the
  database changes. *Migration: none, unless you parsed either `ToString()`. Wrap a
  diagnostic in `Sanitization.Suspend()` to get the full contents back.*

### Added

- **A sanitization framework** (`ActualLab.Compliance`), for keeping secrets out
  of logs without keeping them off the wire. `SanitizedString<TSanitizer>` is a
  drop-in for a `string` member that masks itself when rendered while serializing
  byte-identically, `ISanitized` marks a type whose `ToString()` does the same,
  and `Sanitizers` supplies the policies (`Hidden`, `LengthHint`,
  `PrefixAndLengthHint`, `Fingerprint`, `SessionString`, `UriQuery`,
  `RpcRequestQuery`). Masking is off until a scope turns it on, and
  `AddSanitizingLoggerFactory()` is what opens one around each log call &mdash; so
  secrets are masked in the log and nowhere else. See
  [Sanitization](PartSan.md).
- **RPC request queries are sanitized by an allow-list.** `RpcQuerySanitizer` is
  replaced by `Sanitizers.RpcRequestQuery`, which is deny-by-default: a parameter
  is readable only if listed, so one added later can't start leaking a credential
  because nobody remembered to mask it. Session parameters render as
  `Session.ToString()` does, everything else as a prefix and length bucket.
- **Reconnect proof of possession** (.NET and TypeScript). The connect URL's
  `clientId` used to be the whole peer-selection key, and the incumbent connection
  was disconnected before anything was verified &mdash; so anyone who read a
  `clientId` out of a proxy log, browser history or a `Referer` chain could keep
  the victim permanently offline, or inherit its server-side peer state. The
  server now mints a per-peer CSPRNG secret and ships it in a new `RpcHandshake.Secret`
  member, over the established connection; subsequent connects carry `c` (a
  monotonic counter) and `p` (`Base64Url_NoPad(HMAC_SHA256(secret, clientId + "\n" + c))`).
  Verification runs before the peer lookup, before the socket is accepted and before
  any disconnect, so a failed proof is a bare 403 with the incumbent untouched, and
  all three server endpoints share one policy function.
  `RpcWebSocketServerOptions.RequireReconnectProof` defaults to `false`, yet the gate
  still protects by default: a peer that has proven once may not downgrade to a
  no-proof reconnect. See [`RequireReconnectProof`](PartR-CO.md#requirereconnectproof).
- **`RpcWebSocketServerOptions.OriginValidator`** plus
  `RpcWebSocketServerOriginValidators.AllowAll` / `SameOrigin` / `Allow(origins)`.
  The WebSocket upgrade is exempt from CORS and from preflight, so a CORS policy
  never protected the RPC endpoint against cross-site WebSocket hijacking of a
  cookie-bound session. The default stays `AllowAll` so nothing breaks on upgrade;
  **`WarnOnUnvalidatedOrigin` (default `true`)** logs one startup warning when
  nothing validates the `Origin`, from both the ASP.NET Core and the OWIN server.
- **`RpcLimits.CallCountLimit` and `RpcLimits.ObjectCountLimit`** &mdash; per-peer
  backstops on inbound+outbound calls and on shared+remote objects, checked once
  per `ObjectReleasePeriod` and resetting the peer when exceeded. The call cap
  defaults to `int.MaxValue` on purpose (a Fusion server legitimately holds one
  inbound call per live subscription); the object cap defaults to 64K. `NoWait`
  calls are invisible to the cap.
- `Session.Sha256Hash` &mdash; a strong, collision-resistant digest of the session id,
  cached as 32 bytes. `Session.Hash` keeps its legacy XxHash3 value because it's on
  the wire via `SessionAuthInfo.SessionHash` and `Auth_SignOut.KickUserSessionHash`.
- `PruningCache<TKey, TValue>` &mdash; a capacity-bounded cache with lock-free reads
  that amortizes its size check through a `StochasticCounter`, so the hot path stays
  a plain `ConcurrentDictionary` read. It now bounds both `TypeRef` caches and the
  legacy method-resolver cache.
- `Symbol`, `Moment`, `ByteString`, `FilePath` and `TypeRef` can be used as
  System.Text.Json dictionary keys &mdash; STJ routes non-string keys through
  `ReadAsPropertyName`/`WriteAsPropertyName`, whose defaults throw.
- `VersionSet` filtering extensions, and clamped-capacity `GetMemory`/`GetSpan`/
  `EnsureCapacity` overloads on `RefArrayPoolBuffer<T>`, mirroring `ArrayPoolBuffer<T>`.
- TypeScript: `hub.systemCallSender.errorFilter` with a ready-made
  `genericErrorFilter`. Handler exception messages were forwarded to the remote peer
  verbatim, and Node error text routinely embeds absolute paths and connection
  strings. The default stays pass-through, so nothing changes unless you opt in.

### Fixed

- Sign-in, sign-out and the render-mode switch all redirected to the app's home
  page. `fusionAuth.js` built its `returnUrl` with
  `new URL(..., document.baseURI).href` and `RenderModeHelper` passed
  `NavigationManager.Uri`, both absolute &mdash; and the server's redirect check
  rejects absolute URLs, so all three silently fell back to `"/"`. The visible
  symptom differed per flow because `ServerAuthHelper` gates them differently:
  `AllowSignIn` is `AllowAnywhere`, so sign-in worked and only its popup failed to
  close, while `AllowChange` and `AllowSignOut` require the `/fusion/close` request
  that never arrived &mdash; so sign-out cleared the ASP.NET cookie while leaving the
  Fusion session authenticated, and "sign out everywhere" then churned sessions as
  `IsSignOutForced` invalidated each one `SessionMiddleware` minted. Both callers
  now send relative URLs, and `RedirectUrlHelper` recovers an absolute one anyway.
- Publication ordering on lock-free read paths. `Computed.TrySetOutput` stored the
  `Consistent` flag *before* `_output`, so a reader that saw `Consistent` could read
  a default output and return `null` from a compute method that had succeeded &mdash;
  a store-store ordering error x64 doesn't mask. `LazySlim` (all three arities),
  `DbHub`, `RedisTaskSub` and `RpcConfiguration.Freeze` had broken double-checked
  locking: a lock orders nothing on its own, because `Monitor.Exit` fences before it
  exits, leaving the constructor's writes and the reference store mutually
  unordered. `RandomInt32/64Generator` read their shared buffer after releasing the
  lock, so two concurrent callers could get the same value from a generator whose
  point is cryptographic randomness.
- `RpcPeer.SetConnectionState` released its lock twice. The "state is already final"
  early return sat inside the `try`, so it exited the lock and then ran the
  `finally`, which performed the whole transition &mdash; publishing the transport,
  marking states, cancelling the old reader token source &mdash; with no lock held on a
  path where nothing had transitioned, then exited the lock again.
- Wire-driven type resolution and its caches. Type markers were cached under a
  `ByteString` key that aliased the pooled transport buffer, so the next frame
  overwrote it &mdash; the entry became permanently unreachable and the correct marker
  permanently missed, growing under ordinary polymorphic traffic rather than only
  under attack. `TypeRef.ResolveCache` was unbounded and keyed by the raw wire
  spelling, which `Type.GetType` accepts in many variants, so one type could occupy
  many permanent entries; only the canonical spelling is cached now and failures
  never are. `ExceptionInfo` resolved the remote type *before* correlating
  `$sys.Error` with an outbound call, so an uncorrelated error still reached
  `Type.GetType`; the error is correlated first, and type names get structural
  pre-checks before any assembly probing.
- Polymorphic reading is no longer reachable through a widened slot type.
  `$sys.B` replaced the declared argument type `T[]` with `object` whenever `TItem`
  was polymorphic, purely to reach the polymorphic serializer &mdash; but the declared
  type is also the bound the wire-supplied type name is checked against, so widening
  it removed the check. `IsPolymorphic` now recurses into array element types, so the
  slot stays exactly `T[]`.
- The legacy method-resolver cache is bounded. It was a process-wide, unbounded
  `ConcurrentDictionary` keyed by `RpcHandshake.RemoteApiVersionSet` &mdash; taken
  verbatim from the first message a remote peer sends, pre-authentication. The key
  is normalized to the scopes the registry knows (so all garbage collapses to one
  entry), the handshake caps the set at 16 scopes and 512 chars, and the cache is
  bounded by `PruningCache`. `VersionSet.HashCode` also swaps its XOR fold for an
  additive one, since XOR is linear over GF(2)^32 and any 33+ hashes contain a
  subset that XORs to zero.
- Session ids and command payloads are no longer logged unredacted on every
  connection and every command failure, and `INotLogged` is honored.
- A duplicate inbound call id no longer leaks a linked `CancellationTokenSource`
  (plus its registration on the long-lived peer-change token). A duplicate id
  carrying a different method reference or call type is now rejected as a protocol
  violation instead of silently resolving to the registered call; the same leak on
  the sibling path, where `DeserializeArguments` returns null after registration, is
  fixed with it.
- `ApiArrayNerdbankConverter` and `PropertyBagNerdbankConverter` no longer
  preallocate from the wire-declared count. A 4 MB payload declaring 4M items went
  from 32 MB to ~40 KB (`ApiArray`) and 64 MB to ~73 KB (`PropertyBag`).
- `RetryPolicy.Apply` observes its `CancellationToken` and backs off on
  `SuperTransient` errors instead of retrying with no delay &mdash; together an
  uncancellable 100% CPU spin, reproduced at 1.9M iterations in 5 s.
- `Auth_SignOut` on an unknown session id no longer inserts a session row plus an
  operation-log row, and unregistered shard tags no longer become permanent
  per-shard cache keys &mdash; both let unauthenticated input create persistent state.
- `User.ToClientSideUser()` no longer mutates a process-global `ApiMap`, and
  `InMemoryAuthService`'s intermediate `GetUserSessions` overload is now a
  `[ComputeMethod]` &mdash; it is on no interface, so it was never intercepted and every
  invalidation of it did nothing, leaving `IAuth.GetUserSessions` subscribers with a
  stale session list indefinitely.
- The default invalid-session handler no longer loops. It signed out and redirected
  to the same URL without clearing the rejected Fusion cookie, so every redirected
  request presented the same cookie and got another redirect; the unconditional
  `SignOutAsync()` also threw when no default sign-out scheme was configured, turning
  the same cookie into a persistent 500. The cookie is now rewritten before the
  handler can short-circuit, and a `ReloadGuardCookieName` cookie breaks the loop
  after one attempt.
- RestEase no longer buffers an unbounded 500-response body before parsing it.
- `ActivatorExt.CreateInstance` works for value types &mdash; it threw for every struct,
  because the constructor delegate's return type was cast to `Func<..., object>`,
  a conversion delegate return types only allow for reference types.
- `ByteSpanExt.ToHexString` had a dead `#if NET5_0_OR_GREATER1`, which silently
  pinned every build to the fallback branch &mdash; which also emitted a different casing.

### Fixed (TypeScript)

- `Computed` lifetime, in both directions. An outbound compute call stayed in
  `peer.outboundCalls` after `$sys.Ok` and its reaction pinned the `Computed` and its
  result from a GC root, so a long-lived SPA retained one live call, computed and
  full result per distinct `(method, args)` tuple ever queried; 300 discarded calls
  went from `outboundCalls=300, collected=0` to `outboundCalls=1, collected=299`,
  and the server dropped its 300 retained computeds with them. Conversely, an
  inbound call now owns its `Computed` strongly for as long as it owes the caller an
  invalidation. A late `FinalizationRegistry` callback no longer deletes a live
  replacement computed, and dependency edges are pruned on dispose &mdash; 200
  mount/dispose cycles left 200 dependants, 199 of them dead; now 0.
- `$sys.Disconnect` looked ids up in `sharedObjects` as well as `remoteObjects`,
  which is the wrong namespace &mdash; and both counters start at 1, so collisions were
  the norm: a client that both consumed a server stream and uploaded one of its own
  had its outgoing stream aborted the moment the server tore down an unrelated
  incoming one.
- The remote stream receiver enforces the acknowledgement window it advertises
  (overrun fails the stream with `$sys.AckEnd`), `$sys.Ack` is coalesced at receipt
  instead of accumulating in an array drained with `shift()`, and a huge `nextIndex`
  can no longer stall a stream permanently. The `$sys.Reconnect` stale-generation
  check no longer skips a non-numeric handshake index.
- The binary receive path is hardened. `argDataLen` was read signed and used
  directly as `pos + argDataLen`, so a negative value moved the cursor backwards and
  a 7-byte envelope could report `bytesRead = 1` &mdash; the frame was then re-parsed at
  overlapping offsets, yielding more messages than it contained, each allocating an
  inbound call and emitting a `$sys.Error` reply. Lengths are read unsigned and
  validated as in-bounds safe integers before any slice.
- One bad message no longer discards every message already decoded from the same
  frame. `.NET` batches many RPC messages per frame, and the peer's `try` covered
  deserialization but not dispatch, the text branch had no `try`/`catch` at all, and
  the binary branch's `catch` sat outside the per-message loop &mdash; so `$sys.Ok`
  replies were dropped and, since per-call timeouts default to unbounded, those calls
  hung forever. Errors are now contained per message.
- Inbound compute arguments are truncated to the declared arity, which closes
  compute-cache poisoning.


## 14.1.78+f65f331ed | npm: 14.1.5

Release date: 2026-07-27

A NuGet-only release (npm stays at `14.1.5`) that repairs MessagePack code
generation for everyone who puts a `PropertyBag` in a MessagePack contract.
**If you're on 14.1.71 or 14.1.73, upgrade.**

### Fixed

- MessagePack's source generator no longer dies on the `PropertyBag` family.
  MessagePack 3.1.8 crashes its own generator and analyzer with an
  `IndexOutOfRangeException` whenever a `[MessagePackObject]` type has a member
  whose type is a **closed generic struct defined in a referenced assembly** —
  generic classes and non-generic structs are fine. `TypeSchema` gave
  `PropertyBag`, `PropertyBagItem` and `TypeDecoratingUniSerialized` exactly that
  shape in 14.1.71, so since then any assembly with a `PropertyBag` in a
  MessagePack contract silently lost its *entire* generated resolver — the
  generator "will not contribute to the output" — which breaks trimming and
  NativeAOT. The three types now carry `[MessagePackFormatter]` with hand-written
  formatters that reproduce the previously generated wire format byte for byte,
  the same thing `Option<T>`, `Result<T>`, `ApiArray<T>` and `Box<T>` already do.
  `MutablePropertyBag` needed nothing — it's a class, and only broke through its
  `PropertyBagItem[]` member.
- The NativeAOT roots added in 14.1.73 are now complete. `KeepSerializable<T>`
  keeps the type and its serializers but not its MessagePack formatter, so
  `TypeDecoratingUniSerialized`'s formatter was still missing, as was the
  `ArrayFormatter` both bags need for their `PropertyBagItem[]` contents.


## 14.1.73+02df3329a | npm: 14.1.5

Release date: 2026-07-27

A small NuGet-only release (npm stays at `14.1.5`) that fixes trimming /
NativeAOT retention for the types Fusion always serializes. Worth taking if you
publish trimmed or AOT-compiled apps.

### Fixed

- `Unit`, `PropertyBag`, `MutablePropertyBag` and their serializers are now
  retained by `ActualLab.Core` itself. `DefaultMessagePackResolver` builds its
  formatters via `CreateInstance` / `MakeGenericType`, so nothing referenced
  their constructors and full trimming dropped them — every app had to keep
  `UnitMessagePackFormatter` from its own startup code. Core has a module
  initializer of its own now, matching the RPC / CommandR / Fusion ones.
- The `PropertyBag` family's generated MessagePack formatters are rooted
  explicitly. They were non-generic before `TypeSchema`, so the generated
  resolver looked them up statically; since 14.1.71 they are closed via
  `MakeGenericType`, which ILC can't follow.


## 14.1.71+a733921f | npm: 14.1.5

Release date: 2026-07-27

A NuGet-only release (npm stays at `14.1.5`). It adds `TypeSchema` — a way to
constrain which types a `PropertyBag` is allowed to materialize, which matters
for bags filled from remote input — plus a per-method consolidation comparer,
and it turns a silently ignored `ConsolidationDelay` into a startup error.

### Breaking Changes

- `TypeDecoratingUniSerialized<T>` and the four single-format
  `TypeDecorating*Serialized<T>` wrappers now take `<TSchema, T>`. Open generics
  can't be aliased, so these call sites need updating —
  `TypeDecoratingUniSerialized<TypeSchema.Any, T>` preserves today's behavior.
  `PropertyBag`, `MutablePropertyBag` and `PropertyBagItem` are spelled as
  before via global using aliases.
- `ConsolidationDelay` on an RPC-exposed compute method of a
  `RpcServiceMode.Distributed` service now throws at registration time instead
  of being silently ignored. Such calls are served by
  `RemoteComputeMethodFunction`, which always produces a plain
  `ComputeMethodComputed` — so no consolidation ever happened, even when routing
  resolved to the local peer. Move the consolidation to a non-RPC-visible (e.g.
  `protected virtual`) compute method and have the public one derive from it.
  `Local`, `Server`, `Client` and `ServerAndClient` services are unaffected.

### Added

- `TypeSchema` (`ActualLab.Serialization`) — a phantom type parameter threaded
  through `PropertyBag`, `MutablePropertyBag`, `PropertyBagItem` and the
  type-decorating serialized wrappers. It supplies the type filter the
  type-decorating serializers already accept, so a disallowed type is rejected
  right after `TypeRef.Resolve()` and never materializes; `PropertyBagItem` also
  checks on write, so a bad value fails where it's added. `TypeSchema.Any` keeps
  today's behavior, `TypeSchema.PrimitiveOnly` allows the primitives plus
  `string`, `Guid`, the date/time types, `Moment` and `Symbol`. The wire format
  is unchanged — `PropertyBag<TypeSchema.Any>` serializes byte-identically to
  the previous `PropertyBag`.
- `ComputeMethodAttribute.ConsolidationComparer` — the `IEqualityComparer<T>`
  type used to compare two consecutive outputs while consolidating, where `T` is
  the method's unwrapped return type. Result types with referential equality
  (or collections whose `Equals` is referential) could never consolidate before,
  since the default comparer bottoms out in `Equals(x.Value, y.Value)`. The
  comparer is validated and instantiated once per type at startup, and errors
  keep the existing error-aware comparison.

### Fixed

- Consolidation sources no longer share a `FusionMonitor` category with the
  targets that absorb them. `ComputeMethodDef` builds both from the same type
  and `MethodInfo`, so a churning source was conflated with its quiet target;
  the source now reports `~<FullName>`, mirroring the `*` prefix
  `RemoteComputeMethodFunction` uses for remote replicas.


## 14.1.62+ab9673b6 | npm: 14.1.5

Release date: 2026-07-26

Another NuGet-only release (npm stays at `14.1.5`). Its centerpiece is a fix for
an HTTP RPC deadlock that could stall a client indefinitely: every connection
now gets its own `HttpClient`. It also folds in the unreleased `14.1.53`
packaging work, which makes each package render a README on nuget.org.

### Breaking Changes

- `RpcHttpClient`'s `protected HttpClient HttpClient` property is replaced by
  `protected virtual HttpClient CreateHttpClient()`, called once per connection.
  Subclasses that read or override the property should override the method
  instead.
- `Options.HttpClientFactory` is now invoked per connection rather than once per
  client. A custom factory that returns a shared or cached `HttpClient` will
  reintroduce the deadlock described below — return a fresh instance.

### Added

- `IHasRetryDelay` (`ActualLab.Resilience`) — an error implementing it extends
  its cached `Computed`'s auto-invalidation delay to at least `RetryDelay`, so a
  retry can't be issued sooner than the error asks for. Useful for errors caused
  by request volume, where retrying early makes the underlying condition worse.

### Fixed

- HTTP RPC connections no longer deadlock when two of them are open to the same
  host. An RPC connection holds its request open for its whole lifetime, and
  `SocketsHttpHandler` can't carry two such requests over one HTTP/2 connection —
  the second never receives its response headers. Since `RpcHttpClient` cached a
  single `HttpClient`, this hit every reconnect (the new connection overlaps the
  old one's teardown) and every client with both a client and a backend peer,
  leaving the peer retrying forever. Each connection now creates and disposes its
  own `HttpClient`, and closing a connection resets its HTTP/2 stream instead of
  leaving it half-open.

### Infrastructure

- Every NuGet package now ships a README rendered on nuget.org, along with a
  corrected project URL, an embedded icon, and cleaned-up descriptions.
- The test runner aborts a hung test group instead of letting it wedge the
  whole run.

### Documentation

- Reworked the docs-site home hero cards and the MCP page intro.
- Added `bool`/`Task` naming and member-ordering rules to `CODING_STYLE.md`.


## 14.1.47+493d3cc7 | npm: 14.1.5

Release date: 2026-07-21

This is a NuGet-only release (npm stays at `14.1.5`) that overhauls Fusion's
OpenTelemetry story: RPC call and connection metrics, database log pipeline
metrics, invalidation pass and persistent remote cache monitoring, plus a
set of distributed-tracing fixes — see the updated
[Part "OpenTelemetry"](https://fusion.actuallab.net/PartOtel) for the full
instrument reference.

### Breaking Changes

- Per-method RPC instruments (`rpc.server.{Service}/{Method}.*`) are gone;
  RPC call metrics are now a fixed set of instruments carrying the bounded
  `rpc.method` attribute, and `rpc.server.duration` is renamed to
  `rpc.server.call.duration`. Use metric views to drop `rpc.method` where
  per-method breakdown isn't needed.
- Live-count instruments (e.g. `rpc.{transport}.transport.count`) are
  `ObservableGauge`-s now instead of `ObservableCounter`-s — update
  dashboards that treated them as monotonic sums.

### Added

- RPC call instruments: `rpc.client.call.duration` (logical call duration
  including reroutes), `rpc.client.reroute.count`, open-call gauges
  `rpc.server.call.open` / `rpc.client.call.open` (by call stage), and
  `rpc.client.call.event.count` for delayed / resend / timeout observations.
- RPC connection instruments: `rpc.client.connection.attempt.count`,
  `rpc.client.connection.attempt.duration`, and client/server
  `rpc.*.connection.uptime` histograms, tagged with `rpc.connection.kind`
  and `outcome`.
- Database log pipeline instruments (`ActualLab.Fusion.EntityFramework`):
  `db.event_log.processing.delay`, `db.log.batch.size`, and
  `db.log.batch.duration`.
- Command and operation retry instruments (`operation.retry.*`) in CommandR /
  Fusion operations.
- Safe invalidation pass monitoring: `invalidation.pass.duration` and
  `invalidation.pass.command.count`; partial invalidation failures mark the
  enclosing span as an error.
- Persistent remote cache instruments: `remote_computed.cache.request.count`,
  `remote_computed.cache.lookup.duration`, and
  `remote_computed.cache.stale_value.count`.
- `RpcDiagnosticsOptions.MustPropagateAmbientActivityContext` — lets
  perf-sensitive hosts skip the `Activity.Current` lookup on the outbound
  call path.

### Fixed

- Distributed trace context is preserved across RPC calls, and call traces
  are renewed after rerouting.
- RPC spans are aligned with OpenTelemetry semantic conventions, and
  response serialization is traced.
- Entity Framework spans use the proper EF activity source.
- Blazor circuits suppress only connection-scoped activities, so deliberate
  ambient activities (e.g. .NET 10 Blazor circuit spans) are preserved; the
  suppression predicate is virtual for custom policies.
- Database log batch outcome distinguishes cancellation from error, and
  retry instruments skip tag construction when disabled.
- Inbound call trace completion tolerates incomplete result tasks.

### Performance

- Call-path diagnostics overhead is nearly eliminated when telemetry is off:
  no per-outbound-call trace allocation, and the inbound call lock is
  skipped when there is no trace to complete.
- Enabled-instrument checks and staged RPC call counts are cached.

### Infrastructure

- The test suite runs in parallel groups with an exclusive phase for
  time-sensitive tests: the full default run went from ~38 to ~14 minutes.


## 14.1.3+79939c2a | npm: 14.1.5

Release date: 2026-07-21

This release makes RPC peer refs **stable**: there is now one `RpcRef` per
logical target (shard, host, "default"), cached forever and safe to return
from routers with no factory ceremony. A topology change no longer mints a
new ref — the ref's **route** (a new per-generation `RpcRoute`) is reset
instead, while peers stay 1:1 with route generations, so the entire
battle-tested reroute pipeline is preserved.

npm `14.1.5` is the TS side of the same release (published from
[0abe15b7](https://github.com/ActualLab/Fusion/commit/0abe15b7)).

### Breaking Changes

- TS (`@actuallab/rpc`): `RpcPeerRefBuilder` is renamed to `RpcRefBuilder`.
  TS refs stay plain strings — there's no `RpcRoute` counterpart on the TS side.
- [`RpcPeerRef` is renamed to `RpcRef`, and `RpcRouteState` is replaced by `RpcRoute`](https://github.com/ActualLab/Fusion/commit/99468623)
  — see the ["RpcPeerRef: renamed to RpcRef in v14.1"](https://fusion.actuallab.net/PartR-CallRouting#rpcpeerref-renamed-to-rpcref-in-v14-1)
  migration note. Key points:
  - Custom refs override `CreateRoute()` to mint a route per generation
    instead of being re-created on topology changes; ref caches collapse to a
    plain `ConcurrentDictionary.GetOrAdd`. `RpcRef.Route` re-mints lazily
    when the current route is marked as changed; `RpcRoute.NewStatic()`
    denotes refs that never reroute.
  - `RpcRouteStateExt` is merged into `RpcRoute`; `IsChanged` / `WhenChanged`
    are properties now, and per-generation target data (host id, endpoint)
    belongs on `RpcRoute` subclasses.
  - `RpcPeer` is constructed from `RpcRoute` (`peer.Ref` == `peer.Route.Ref`);
    the pipeline reads `peer.Route` — the generation the peer is bound to.
  - `RpcHub.GetPeer(RpcRoute)` is the primary overload (uses the exact
    generation); `GetPeer(RpcRef)` resolves the current one; `RpcHub.Peers`
    is keyed by route.
  - Delegate signature changes: `RpcPeerOptions.PeerFactory` is
    `Func<RpcHub, RpcRoute, RpcPeer>`, `ConnectionKindDetector` is
    `Func<RpcRoute, RpcPeerConnectionKind>`; server-side delegate renames:
    `RpcWebSocketServerPeerRefFactory` → `RpcWebSocketServerRefFactory`,
    `RpcHttpServerPeerRefFactory` → `RpcHttpServerRefFactory`, `PeerRefFactory`
    properties → `RefFactory`.
  - `RpcPeerStateMonitor` is constructed from `(RpcHub, RpcRef?)` and
    transparently restarts across reroutes.
- [The operation log processing delay metric is renamed](https://github.com/ActualLab/Fusion/commit/4dc18e91)
  from `db.operation.log.processing.delay` to `db.operation_log.processing.delay`
  (OTel naming conventions: "operation log" is a single snake_case component).
  The Prometheus-flattened name is unchanged.

### Changed

- Rerouted peers are now removed from `RpcHub.Peers` with zero delay once
  drained — the 5-minute removal delay applies only to terminally-failed
  client peers.
- A burst of topology churn with no interleaved calls coalesces into a
  single route re-resolution — something the previous ref-per-version model
  couldn't do.
- Peer-bound logging now renders the route generation
  (`<address> [vN->target]`, cached), so overlapping generations are
  distinguishable in logs; `RpcRoute.GetTargetString()` supplies the target.
- `FusionEntityFrameworkInstruments` now follows the shared instruments
  pattern (adds `ActivitySource`); the TodoApp Aspire sample registers the
  `ActualLab.Fusion.EntityFramework` meter, so the operation log delay
  histogram reaches the dashboard.

### Tests

- New `RpcRefRouteTest` and `MeshStableRefTest` suites: route re-mint and
  churn coalescing, `Reset()`, `GetPeer` replacement and races, and
  local↔remote shard flips with computed invalidation on a stable ref.


## 14.0.37+1d67c8de | npm: 14.0.17

Release date: 2026-07-20

This release focuses on **cross-host invalidation latency**: the operation log
reader now reports its processing delays (metric + rate-limited warnings), the
out-of-order-commit path reacts to notifications instead of polling them out,
and both the Npgsql and Redis log watchers coalesce their change notifications.

### Breaking Changes

- [`RpcWebSocketServerOptions.ConfigureWebSocket` is now an `RpcWebSocketServerAcceptContextFactory`](https://github.com/ActualLab/Fusion/commit/8e140bea)
  receiving `(server, context, peerRef)` instead of a plain
  `Func<WebSocketAcceptContext>`, so the accept context can vary per connection
  (e.g. to enable WebSocket compression selectively based on the request or
  peer ref). The OWIN/.NET Framework server gains the same hook.

  **Migration:** if you assign a custom `ConfigureWebSocket` delegate, update
  it to the new signature; the default behavior is unchanged.

### Added

- [Operation log processing delay reporting](https://github.com/ActualLab/Fusion/commit/49b4b9a4):
  every remote operation applied by the log reader records a
  `db.operation.log.processing.delay` histogram (tagged with shard and the
  processing path: batch / gap / reprocess), and delays above
  `ProcessingDelayWarningThreshold` (1 s by default) produce rate-limited
  warnings naming that path — enough to tell out-of-order-commit gap polling
  from lost-notification check-period fallbacks.
- [`TaskCoalescer` in `ActualLab.Core`](https://github.com/ActualLab/Fusion/commit/eccd8dc4):
  coalesces concurrent runs of a task factory — at most one run in flight plus
  one queued behind it, so any burst of requests is served by at most two runs.

### Performance

- [Out-of-order commits now invalidate near-instantly](https://github.com/ActualLab/Fusion/commit/95e51c11):
  a notification-triggered wake-up of the operation log reader forces young
  pending gaps to be re-checked immediately, collapsing the former up-to-~1 s
  gap-poll delay to one notification round-trip plus one query.
- [Npgsql and Redis log watchers coalesce change notifications](https://github.com/ActualLab/Fusion/commit/c3787c58)
  via `TaskCoalescer`: a burst of N commits costs at most two NOTIFY/PUBLISH
  round-trips instead of N, and the Npgsql watcher no longer serializes sends
  behind a per-shard lock.

### Tests

- PostgreSql-backed tests randomly split between the Redis and Npgsql
  operation log watchers, so both notification transports get coverage.

### Documentation

- Performance doc refresh: benchmark numbers updated to 14.0.17, external
  grpc_bench cross-check, layout cleanups.


## 14.0.17+ddd1df1b | npm: 14.0.17

Release date: 2026-07-16

Major release. Three things land together: a **proxy/interception overhaul**
that replaces the per-interceptor dispatch path with compile-time method slots
(breaking — see below), a **hot-path performance campaign** across the proxy,
compute, locking, and RPC layers, and a **systematic correctness audit** of the
entire .NET codebase (Core, Fusion, RPC, Interception + generators, CommandR,
Blazor, and the persistence/EF/Redis/Npgsql supporting libraries) that fixed a
large batch of edge-case and boundary defects.

### Breaking Changes

- [**Proxy method slots + array-based interceptor dispatch.**](https://github.com/ActualLab/Fusion/commit/2780de31)
  Generated proxies now assign a compile-time integer slot to every intercepted
  method and cache the resolved handler per proxy instance, per slot — a warm
  call is a field load + delegate invoke, with no dictionary probe and no
  virtual `SelectHandler` dispatch. This changes several `ActualLab.Interception`
  contracts:
  - `IProxy.Interceptor` is replaced by `IProxy.MethodTable` (static
    `ProxyMethodTable`) + `IProxy.Binding` (`InterceptorBinding`).
  - `Invocation` now carries `(MethodTable, MethodIndex)`; `Method` resolves via
    the table. The legacy `MethodInfo`-based `Invocation` constructor is removed.
  - New public types `ProxyMethodTable`, `ProxyMethodRef`, and
    `InterceptorBinding`; `InterceptorExt`/`InvocationExt` surfaces changed.

  **Migration:** rebuild — the source generator emits the new proxy shape, so a
  clean rebuild regenerates all proxies. Only code that constructs `Invocation`
  by hand or reads `IProxy.Interceptor` directly needs source changes.

### Performance

- [Compute method leaf invalidation, empty-computed invalidation, and registry-slot carry-through](https://github.com/ActualLab/Fusion/commit/19f89bf3)
- [Cached compute-input lookup, initial computed registration, and completed-task result adaptation](https://github.com/ActualLab/Fusion/commit/12d6c660)
- [`AsyncLockSet`: atomic entry lifecycle, uncontended-release fast path, and fewer redundant locks during invalidation cascades](https://github.com/ActualLab/Fusion/commit/5fe003c1)
- [Inlining hints on proxy dispatch, compute lookup, and the RPC/Fusion hot paths](https://github.com/ActualLab/Fusion/commit/2bc21f0c)
- [`VarUInt` encode/decode fast paths (VarUInt32/VarUInt64)](https://github.com/ActualLab/Fusion/commit/d8993893)
- [WebSocket receive transfers use tuple-assigned metadata](https://github.com/ActualLab/Fusion/commit/311a4e94)
- [Skip inactive RPC inbound/outbound traces, redundant simple-channel disposal, and redundant envelope-encoding scans](https://github.com/ActualLab/Fusion/commit/82b596ce)

### Added

- [Invalidation handler logging helper exposed, kept in its handler set](https://github.com/ActualLab/Fusion/commit/c65058e4)
- [Typed delegate invocation-list helper added to Core](https://github.com/ActualLab/Fusion/commit/90320f01)
- [Fusion redirect-checker defaults are now factory-based](https://github.com/ActualLab/Fusion/commit/3ae18bb5)

### Changed

- [Use `127.0.0.1` instead of `localhost` in service connection strings](https://github.com/ActualLab/Fusion/commit/7111fb5b)
- [Complete builder wiring for pre-registered implementations](https://github.com/ActualLab/Fusion/commit/12f0c88b)
- [Read JSON property names case-insensitively in `SystemJsonSerializer`](https://github.com/ActualLab/Fusion/commit/cfcc7354)

### Fixed

**RPC**
- [Frame buffer corruption on transport send failures](https://github.com/ActualLab/Fusion/commit/e3a8c37e)
- [Always notify the client when a response send fails](https://github.com/ActualLab/Fusion/commit/63d1df85)
- [Enqueue completion and stream flow-control correctness](https://github.com/ActualLab/Fusion/commit/29772fba); [handshake/WebSocket boundary hardening](https://github.com/ActualLab/Fusion/commit/d467da61) and [clearer handshake-mismatch errors](https://github.com/ActualLab/Fusion/commit/dc00589c)
- [Backend validation and NetFx WebSocket ownership](https://github.com/ActualLab/Fusion/commit/65d6af0d)
- [Keep the TS stream reset flag across drained ack batches](https://github.com/ActualLab/Fusion/commit/e152a571)

**Interception + generators**
- [Proxy generator identity, nesting, and incremental retention](https://github.com/ActualLab/Fusion/commit/9f97421c)
- [Reject unsupported proxy signatures and deduplicate diamond methods](https://github.com/ActualLab/Fusion/commit/70edbb7c)
- [Prevent `ArgumentList` struct invokers from crashing the process](https://github.com/ActualLab/Fusion/commit/18b58d73)

**Fusion**
- [State, synchronization, and invalidation contracts](https://github.com/ActualLab/Fusion/commit/b6562e8c); [state notifications, dependency snapshots, and Blazor metadata](https://github.com/ActualLab/Fusion/commit/d4a4e5be); [Blazor lifecycle and render-point contracts](https://github.com/ActualLab/Fusion/commit/b9a4fc79)
- [Secure redirects and session-binding boundaries](https://github.com/ActualLab/Fusion/commit/f70abf56); [web and key-value service boundary defects](https://github.com/ActualLab/Fusion/commit/8ae0a9a0)
- [Lifecycle, monitoring, and session edge cases](https://github.com/ActualLab/Fusion/commit/eca3cec7); [cache, pruner, comparer, and session-tag defects](https://github.com/ActualLab/Fusion/commit/847b6c7e)

**Core**
- [Encoding, reflection, framing, and sampling bugs](https://github.com/ActualLab/Fusion/commit/69d57147); [sharding, numeric, random, and conversion boundaries](https://github.com/ActualLab/Fusion/commit/86eacdaf)
- [Collection, timer, and convenience API defects](https://github.com/ActualLab/Fusion/commit/8e1865b1); [file, activation, collection, and hash-ring edge cases](https://github.com/ActualLab/Fusion/commit/75e5cd0c); [disposal, channel, and pooled-buffer boundaries](https://github.com/ActualLab/Fusion/commit/3b016058)

**CommandR**
- [RPC filter evaluation and parameter-count diagnostics](https://github.com/ActualLab/Fusion/commit/8579fb25)

**Persistence + supporting libraries**
- [Persistence boundaries, watcher, and shard-factory lifecycles](https://github.com/ActualLab/Fusion/commit/27cf340f); [Nerdbank alignment and plugin lifecycle correctness](https://github.com/ActualLab/Fusion/commit/f1d6bd1f)
- [EF save guards and Npgsql SQL generation](https://github.com/ActualLab/Fusion/commit/b6383609); [Redis isolation and atomic sequence resets](https://github.com/ActualLab/Fusion/commit/da25cf35)
- [Honor REST query formats and preserve plugin cleanup failures](https://github.com/ActualLab/Fusion/commit/97b8172e)

### Infrastructure

- [BenchmarkDotNet performance runner](https://github.com/ActualLab/Fusion/commit/abcf94b4) with RPC argument-codec, WebSocket-transfer, and VarUInt benchmarks
- Test deflaking and faster test hosts: [cut web-host shutdown grace from 3s to 50ms](https://github.com/ActualLab/Fusion/commit/bf6e8294), [deflake Redis streamer](https://github.com/ActualLab/Fusion/commit/038f22ae) and [just-disconnected peer state](https://github.com/ActualLab/Fusion/commit/7eb86799) tests


## 13.0.163+7e1e746a | npm: 13.0.167

Release date: 2026-07-15

TypeScript-only follow-up to the 13.0.163 hardening release. Promotes two
primitives that until now lived only in ActualChat's synced copy into the
shared Fusion TS packages so both repos stay in lockstep, and fixes the TS
typecheck script to read current source instead of a stale build.

**npm-only release.** There are no .NET framework source changes, so the NuGet
packages were not republished — the latest on nuget.org remains **13.0.163**.
The `13.0.167` version reflects the npm package and the Nerdbank git-height
version of this commit.

### Added (TypeScript)
- [`AsyncSignal` (`actuallab-core`) — auto-reset, edge-triggered async wakeup](https://github.com/ActualLab/Fusion/commit/3ada9207)
- [`RpcStreamSender.minRttMs` (`actuallab-rpc`) — windowed minimum of send→ack round-trip times](https://github.com/ActualLab/Fusion/commit/3ada9207)

### Fixed (Tooling)
- [Typecheck against source, not stale `dist` — a dedicated src-only `tsconfig.typecheck.json` clears 14 phantom `tsc -b` errors](https://github.com/ActualLab/Fusion/commit/7e1e746a)
- [Make `decorators.ts` type-safe under strict no-unsafe-* lint (`fn.toString()`)](https://github.com/ActualLab/Fusion/commit/3ada9207)


## 13.0.163+ab89147d | npm: 13.0.163

Release date: 2026-07-15

TypeScript-port hardening release. This is the payload of a full audit of the
TS port against C# Fusion (contracts + robustness): 70+ findings across Core,
RPC, the compute/state kernel, and the React bindings were triaged and fixed,
bringing the TS runtime to behavioral parity with .NET on invalidation,
cancellation, reconnect, and error propagation. The npm package advances to
**13.0.163** to match NuGet. No .NET framework source changes.

### Fixed (TypeScript)

**Core (`actuallab-core`)**
- [Abortable `delayAsync`, `retry`, `RetryDelayer.getDelay`, and `AsyncLock` waiters](https://github.com/ActualLab/Fusion/commit/7267af92)
- [Robustness fixes for TS-port audit items C1, C2, C4, C7, C9](https://github.com/ActualLab/Fusion/commit/0f4c4cc1)

**RPC (`actuallab-rpc`)**
- [`addClient` extends the shared proxy instead of dropping methods (F8)](https://github.com/ActualLab/Fusion/commit/ab89147d)
- [RPC lifecycle hardening — R10, R11, R12, R17, D4](https://github.com/ActualLab/Fusion/commit/ab121bb3)
- [Harden `RpcPeer` handshake/reconnect/dedup (R5, R8, R9, R13, R16)](https://github.com/ActualLab/Fusion/commit/c11c7e19)
- [Align the RPC wire layer with .NET V5/`ExceptionInfo` contracts](https://github.com/ActualLab/Fusion/commit/636ef089)
- [Stream lifecycle + tracker identity invariants (R3, R4, R21, R22)](https://github.com/ActualLab/Fusion/commit/8adf5579)
- [Correct dispatch receiver, decorator metadata isolation, and wire arity](https://github.com/ActualLab/Fusion/commit/a389c015)

**Fusion compute/state kernel (`actuallab-fusion`)**
- [`ComputedState.value` rethrows the stored error instead of masking it (S2)](https://github.com/ActualLab/Fusion/commit/fb665799)
- [Reconnect reporting, client-proxy dedup, server-peer auto-dispose (F6, F8, F11)](https://github.com/ActualLab/Fusion/commit/5576fcf8)
- [Settle/retry pre-result invalidations, propagate cancellation (F2, F3, F4, F5)](https://github.com/ActualLab/Fusion/commit/3634f6b0)
- [State + UI robustness parity (S8, S9, S10, S17, S18)](https://github.com/ActualLab/Fusion/commit/af9be82a)
- [Thread compute `AsyncContext` + ALS backing, capture rework, reentrancy guard (K3, K11, K14)](https://github.com/ActualLab/Fusion/commit/4b3072f8)
- [Server-side invalidation parity (F1, F9, F7, F10)](https://github.com/ActualLab/Fusion/commit/05244f28)
- [Versioned `whenUpdated` + prompt dispose + abort-safe delayers (S11, S5, S14, S4)](https://github.com/ActualLab/Fusion/commit/1addf4bf)
- [`ComputedOptions` + cancellation caching, keying, renewer (K5, K6, K13, K15)](https://github.com/ActualLab/Fusion/commit/c6c1d307)
- [State-layer C# parity for `MutableState`/`ComputedState` (S1, S13, S3, S16, S15)](https://github.com/ActualLab/Fusion/commit/0a3e1530)
- [Kernel invalidation-path robustness (K4, K17, K12, K10, K9)](https://github.com/ActualLab/Fusion/commit/ba2be741)
- [Kernel graph/registration parity (K1, K2, K7, K8, K16)](https://github.com/ActualLab/Fusion/commit/877178f8)

**React bindings (`actuallab-fusion-react`)**
- [Rebuild hooks on `useSyncExternalStore`; last-non-error computed (S6, S7, S12)](https://github.com/ActualLab/Fusion/commit/ab8410c9)

### Fixed (Samples & tooling)
- [Update the TodoApp TS UI for the current Fusion TS-port APIs](https://github.com/ActualLab/Fusion/commit/8a8c5ed9)
- [Make ESLint deterministic from a clean checkout; fix tooling globs](https://github.com/ActualLab/Fusion/commit/1da36a8d)

### Documentation
- [Updated TS-port docs for the fix-campaign behavior/API changes](https://github.com/ActualLab/Fusion/commit/fcff8c3c)
- [Fixed the Server-Side Usage sample — compose compute methods via a `@computeMethod` class](https://github.com/ActualLab/Fusion/commit/d9f6acdb)
- Added the TypeScript port gap audit (contracts & robustness vs C# Fusion) and its
  per-item decisions under `docs/plans`.

## 13.0.126+c30df2eb | npm: 13.0.25

Release date: 2026-07-14

Maintenance release: dependency floor bumps and build fixes; no framework source
changes. The npm package is unchanged at v13.0.25.

### Changed
- Bumped crucial dependency floors: **MessagePack** `[3.1.8,)` (was 3.1.6) and
  **StackExchange.Redis** `[3.0.17,)` (was 2.9.32 — a major-version bump that
  affects `ActualLab.Redis` consumers).
- Pinned Roslyn (`Microsoft.CodeAnalysis.CSharp`) to the `[4.3.0,)` lower
  boundary and decoupled it from the C# runtime-binder version. A source
  generator only loads in a Roslyn host at least as new as the one it was
  compiled against, so this keeps `ActualLab.Generators` loadable under Unity's
  older build stack. `Microsoft.CodeAnalysis.Analyzers` held at 3.3.4 to match.
- Pinned the test SDK/runner (`Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`)
  to their low floors — used only by Fusion's own tests; newer majors caused
  issues.

### Fixed
- Repaired the `-p:UseMultitargeting=true` build. `System.Memory` was pinned to
  4.6.0, but the `Microsoft.Extensions.Logging.Abstractions` floor now resolves
  to 10.0.5 (via `ILogger.Moq`), which requires `System.Memory >= 4.6.3` →
  NU1605 downgrade error on the netstandard2.0/net472/net48 target frameworks.
  Bumped to 4.6.3. Also guarded a test's fake `WebSocket` `Memory<byte>`
  overrides for those older TFMs.

## 13.0.101+4292afe9 | npm: 13.0.25

Release date: 2026-07-14

.NET-focused release; the npm package is unchanged at v13.0.25. The bulk of this
release is a distributed-invalidation audit and the correctness wave it produced:
Fusion's compute-call sharing, `IState.Invalidated` semantics, the operation-log
reader, and operation-completion listeners were all hardened against races,
duplicate delivery, and silent loss under load and reconnects.

### Breaking Changes
- Compute services that also expose command handlers must now be registered as
  **singletons**. `AddComputeService` rejects a scoped/transient registration of
  such a service at DI-build time instead of silently breaking invalidation
  replay (the handler was resolved from the root provider, faulting every
  completion). Migration: register these services as singletons. Scoped/transient
  compute services **without** command handlers (e.g. UI-scoped services) are
  unaffected.
- `DatabaseFacadeExt.DisableAutoTransactionsAndSavepoints()` (in the
  `...Internal` namespace) was renamed to
  `DisableAutoTransactions(bool allowSavepoints = true)`. Call
  `DisableAutoTransactions(allowSavepoints: false)` for the old behavior.

### Added
- `NonTransientErrorInvalidationDelay` is now a settable `[ComputeMethod]` option,
  letting you tune how long a non-transient error result is cached before
  auto-invalidation on a per-method basis (documented alongside the other compute
  method options).

### Changed
- Error auto-invalidation is now routed by error transiency: **Terminal** errors
  use `AutoInvalidationDelay`, while **NonTransient** errors use the minimum of
  the relevant delays. A throwing `TransiencyResolver` is treated as transient.
- Reworked the operation-log gap-set cadence: due-gated queries, no reader
  starvation, and horizon expiry applied to all pending entries.
- `MutableState` is documented as an exception to
  `NonTransientErrorInvalidationDelay`.

### Fixed
- `IState.Invalidated` now fires **exactly once per generation** (no duplicate or
  skipped invalidation events across generations).
- Serve-stale no longer leaves a predecessor's `SynchronizedSource` uncompleted,
  and the cache-update path no longer double-binds the shared RPC call; the
  hand-off marker was fixed so successor invalidation still cleans up the shared
  RPC call.
- Fixed a `KeyConflictStrategy` race on `_events` inserts (actual-chat#4049), and
  restored flush-and-retry recovery for version-checked event updates while
  avoiding unnecessary event-conflict flushes.
- Hardened the operation-log reader: gap pending-set tracking, bounded retry with
  a corrected failed-entry retry cadence, and a coverage-loss sweep so entries
  can't be silently dropped.
- Operation-completion listeners are now reliable under failure: synchronous
  listener throws are routed through the external-terminal path, an external
  completion-command failure is terminal (propagated and unmarked), and
  at-least-once delivery is documented and asserted.
- Fixed a misleading discard log on the operations-log reprocess path and
  enriched `OperationCompletionNotifier` assertion-failure logs with context.
- Fixed the multitargeted build by disambiguating `FirstOrDefaultAsync` in
  `DbOperationScope`.

### Documentation
- Added a distributed-invalidation audit report and course-of-action plan.
- Docs site moved to Cloudflare Pages with extensionless canonical URLs and
  IndexNow submission on deploy; improved documentation search indexing;
  fixed homepage hydration mismatches and compressed GIF assets.
- Linked the live sample demos (incl. Board Games, TownHall) from the docs and
  README.

### Tests
- Added a must-not-throw test harness for operation-completion listeners, plus
  operation-log reader gap/budget tests and reprocessor tests (Uuid preservation
  across retries, no-retry-after-commit).

### Infrastructure
- Dependency bumps: ActualLab.Core → 13.0.12, MessagePack → 3.1.6,
  AwesomeAssertions → 9.4.0, and several dev/CI tool updates.


## 13.0.28+5c8f5ae1 | npm: 13.0.25

Release date: 2026-07-06

.NET-only release; the npm package is unchanged at v13.0.25. Fixes MessagePack
serialization code being trimmed away in Native AOT / fully trimmed apps, and
introduces feature switches to control which serializers `CodeKeeper` preserves.

### Added
- Serialization feature switches (both on by default), mirroring
  `ArgumentList.AllowGenerics`:
  - `MemoryPackByteSerializer.IsEnabled`
  - `MessagePackByteSerializer.IsEnabled`

  An app that uses only one serializer can disable the other via a trimmed
  `RuntimeHostConfigurationOption` to drop its keep-code from the published
  binary. See the new "Feature Switches" section in the
  [Native AOT and Trimming](./PartAOT.md#feature-switches) doc.

### Fixed
- `CodeKeeper.KeepSerializable<T>()` now preserves **MessagePack** serialization
  code in addition to MemoryPack. Previously, apps whose RPC uses MessagePack
  formats (e.g. `msgpack6c`) had that code trimmed under full trimming, so types
  with runtime-resolved formatters (`ApiMap<,>`, `ImmutableArray<T>`, ...)
  failed to deserialize with `"Cannot deserialize inbound call arguments"`.

### Tests
- New RPC **keep-alive** test suites in both .NET (`RpcKeepAliveTest`) and TS
  (`rpc-keep-alive.test.ts`): connections stay up while keep-alives flow and
  are dropped when they stop, including half-open link and reconnect scenarios.


## 13.0.12+ed8b32fc | npm: 13.0.25

Release date: 2026-05-27

TypeScript-only release. .NET package unchanged from v13.0.12. Fixes the
TS RPC client's handshake parsing on the text (`json5np`) transport when
talking to a .NET server, and adds cross-casing E2E coverage for `$sys.*`
payloads.

### Fixed
- TS RPC: the client now reads **camelCase** `$sys.Handshake` fields, not
  just PascalCase. A .NET server serializes `RpcHandshake` through
  `System.Text.Json` with `JsonSerializerDefaults.Web`, so over the text
  transport the wire keys are `index` / `remoteHubId` — which previously
  parsed as `undefined`. The fallout (text transport only):
  `_remoteHandshakeIndex` defaulted to `0`, so every `$sys.Reconnect` was
  rejected by the server (`"own handshake index N != 0"`) and forced a
  resend-all; and peer-change detection (keyed off `RemoteHubId`) never
  fired across server restarts. The MessagePack transport was unaffected
  (positional array). The parse now accepts the array, PascalCase, and
  camelCase shapes.

### Tests
- New **JSON casing** E2E suite (`rpc-handshake-casing.test.ts`): drives
  the real client `run()` loop against a mock .NET-style server that emits
  `$sys.*` payloads in camelCase or PascalCase, asserting the client parses
  the handshake `Index` (echoed back in `$sys.Reconnect`), `RemoteHubId`
  (peer-change detection), and `$sys.Error` info identically in both
  casings. Confirms the audit finding that `$sys.Handshake` was the only
  affected type — `$sys.Error` / `$sys.End` already read both casings, and
  all other `$sys.*` arguments are positional or stage-keyed.


## 13.0.12+63e3d65b | npm: 13.0.20

Release date: 2026-05-27

TypeScript-only follow-up. .NET package unchanged from v13.0.12 — fixes
a Fusion-on-TS race exposed by the new reconnection-matrix tests, and
ports those tests across all three layers (.NET unit, TS unit, TS↔.NET
E2E).

### Fixed
- TS Fusion: invalidating a still-computing `Computed` no longer throws
  `"Cannot set output on a non-computing Computed."` It now mirrors
  .NET semantics — `invalidate()` called in `Computing` state sets a
  `_invalidatePending` flag, and `setOutput` applies the deferred
  invalidation immediately after transitioning to `Consistent`. This
  surfaced on reconnect when the server delivered result + invalidation
  back-to-back: the `fusion-rpc` client's
  `outboundCall.whenInvalidated.then(...)` microtask fired before
  `compute-function.ts`'s `setOutput`. Covered by the new
  invalidate-during-Computing unit test in `computed.test.ts`.

### Tests
- New **reconnect lifecycle matrix** covering every
  (disconnect-stage × reconnect-stage) cell for both regular RPC and
  Fusion compute calls, in three layers:
  - .NET pure: `RpcReconnectionMatrixTest`,
    `FusionRpcReconnectionMatrixTest`.
  - TS unit: `computed.test.ts` invalidate-during-Computing cases.
  - TS-client ↔ .NET-server E2E: `TypeScriptRpcE2ETest.ReconnectMatrix`
    (driven by `ts/e2e/ts-dotnet-e2e.ts`).
  The F4 cell (disconnect mid-exec, server invalidates during outage,
  reconnect) is exactly the scenario that surfaced the bug above.


## 13.0.12+f471d693 | npm: 13.0.15

Release date: 2026-05-26

Follow-up release to v13.0 focused on connection-loss recovery and
TypeScript catching up to .NET. New HTTP/2 transport guide,
shorter keep-alive defaults, WebSocket leak / hang fixes on both .NET
and TS sides, and `RpcLimits` ported to TypeScript.

### Changed
- RPC: keep-alive defaults tightened from 15 s / 55 s to **10 s / 25 s**
  (`RpcLimits.KeepAlivePeriod` / `KeepAliveTimeout`). The new timeout
  still tolerates a full ~15 s server stall on top of one keep-alive
  cycle while cutting dead-connection detection from ~55 s to ~25 s.
  Reconnects are cheap; the old budget paid for nothing. Override per
  process via `RpcLimits.Default` or per peer if your environment needs
  the old values.
- RPC: `RpcPeer.SetConnectionState` is now `private` and must be
  called only from `OnRun`. External callers (rare) should drive state
  through the transport / connection layer instead.

### Added
- TS RPC: **`RpcLimits`** class mirroring the .NET shape, plumbed
  through `RpcHub.limits` (defaults to a process-wide
  `RpcLimits.Default`). Replaces the loose `CONNECT_TIMEOUT_MS` /
  `HANDSHAKE_TIMEOUT_MS` / `KEEP_ALIVE_*_MS` consts. Three override
  paths now match .NET: mutate `RpcLimits.Default`, assign
  `hub.limits = new RpcLimits({ ... })`, or set the matching `*Ms`
  field on a peer. Peers snapshot values from `hub.limits` at
  construction.
- TS core: ported the remaining `promises.ts` utilities from
  ActualChat so `@actuallab/core` is self-sufficient — `delayAsync` /
  `delayAsyncWith`, `PromiseSourceWithTimeout`, `throttle` / `debounce`
  / `ResettableFunc`, `serialize` (fixes a latent queue-poisoning bug
  from the original), `retry` + `catchErrors`, `abortPromise`,
  `ResolvedPromise.Void/True/False`, `TimedOut` sentinel, and a
  per-package `getLogs` factory. 48 new tests.
- TS core: `PromiseSource<T>` again `implements Promise<T>` — exposes
  `then`/`catch`/`finally` delegators and
  `[Symbol.toStringTag] = 'Promise'`, so it can be awaited or passed
  anywhere a `Promise<T>` is expected. The initial port had dropped
  this surface and forced callers through `.promise`; that's reverted.
  `.promise`, boolean-returning `resolve()`/`reject()`, and
  `isCompleted` semantics are unchanged; `PromiseSourceWithTimeout<T>`
  inherits the restored surface. `.promise` is retained at the RPC
  client proxy (`rpc-client.ts`), which hands the value to user code
  where exposing the `PromiseSource` would risk accidental
  `.resolve()`/`.reject()` calls.
- TS core: `TimeoutError` + `withTimeout(promise, ms, message)`
  helpers, used by the new `connectTimeoutMs` path and the existing
  handshake-timeout block (replaces a string compare on `e.message`).

### Fixed
- RPC: `RpcWebSocketClient` no longer leaks `ClientWebSocket`
  instances when `ConnectAsync` hangs or doesn't honor cancellation —
  the socket is now disposed on the cancellation path. Covered by
  `RpcWebSocketClientConnectLeakTest`.
- RPC: `RpcWebSocketTransport` aborts the underlying WebSocket on
  `ReadAll` cancellation instead of relying on transport disposal,
  preventing hangs in `ReceiveAsync`. New `AbortWebSocket` helper;
  covered by `RpcWebSocketTransportCancellationTest`.
- TS RPC: hung WebSocket connect (mobile after network change /
  device sleep, half-open TCP) no longer blocks the reconnect loop
  for the browser's ~2 min internal timeout. New
  `connectTimeoutMs` (default 10 s) force-closes the socket so the
  loop iterates to the retry-delay branch. Mirrors .NET's
  `RpcLimits.ConnectTimeout`. Covered by
  `rpc-connect-timeout.test.ts`.

### Documentation
- New [HTTP/2 transport guide](PartR-HttpTransport.md) — setup,
  use cases, performance comparison, and configuration options.
  Linked from the RPC sidebar and homepage.
- Videos and Slides page: improved layout, split-button quick-access
  to local decks.


## 13.0.3+26a8a3bd | npm: 13.0.4

Release date: 2026-05-23

This is a **major release** introducing new HTTP/2 transport for ActualLab.Rpc,
`Stream`-based and `PipeReader + PipeWriter`-based transports, and
`RpcAlternatingClient` capable of switching between transports on failures. 

### Breaking Changes
- RPC: `RpcPeer.IsConnected()`, `IsConnected(out handshake, out  transport)`, 
  and `IsConnectedOrHandshaking()` are gone from `RpcPeer`. 
  Equivalent checks now live on `RpcPeer.ConnectionState`:
  - `peer.IsConnected()` &rarr; `peer.ConnectionState.Value.IsConnected()`
  - `peer.IsConnected(out h, out t)` &rarr; `peer.ConnectionState.Value.IsConnected(out h, out t)`
  - `peer.IsConnectedOrHandshaking()` &rarr; `peer.ConnectionState.Value.IsConnectingOrConnected()`
- RPC: `RpcPeerConnectionState.IsHandshaking()` renamed to
  `IsConnecting()`; `IsConnectedOrHandshaking()` renamed to
  `IsConnectingOrConnected()`. Two new helpers: `IsDisconnected()`
  and `IsTerminal()`. State is now also exposed via the new
  `Kind` property (`RpcPeerConnectionStateKind`: `Disconnected`,
  `Connecting`, `Connected`, `Terminal`).

### Added
- RPC: full-duplex **HTTP/2 transport** similar to gRPC's &mdash;
  `RpcHttpClient` / `RpcHttpClientOptions` on the client and
  `RpcHttpServer` / `RpcHttpServerBuilder` / `RpcHttpServerOptions`
  on the server. The client streams requests via `DuplexHttpContent`;
  the server is wired through `EndpointRouteBuilderExt` with default
  delegates in `RpcHttpServerDefaultDelegates`. Protocol negotiation
  in `RpcWebHost` defaults to HTTP/2 when `UseHttpClient` is used.
- RPC: **`RpcAlternatingClient`** &mdash; a composite client that
  alternates connection attempts across multiple inner `RpcClient`s,
  tracking failed endpoints and rotating through them on reconnect.
  Useful for primary/secondary deployments and multi-region failover.
- RPC: **`RpcFrameBasedTransport`** &mdash; new base class for
  batched, frame-oriented transports. `RpcPipeTransport` (PipeReader/
  PipeWriter), `RpcStreamTransport` (Stream-based framing), and the
  existing `RpcWebSocketTransport` all derive from it, sharing frame
  composition, metrics, and buffer renewal logic.
- RPC: `RpcPeer.Extensions` (`MutablePropertyBag`) &mdash; an
  extension-point property bag for attaching ad-hoc state to a peer.

### Changed
- RPC: WebSocket transport updated to share frame composition with
  the new HTTP/2 / pipe / stream transports via
  new `RpcFrameBasedTransport` and `RpcFrameCodec`. 
  The public `RpcWebSocketTransport` surface is preserved, 
  but the internals are now shared.
- RPC: connection-state machine reshaped around a single `Kind`
  discriminator (`Disconnected` / `Connecting` / `Connected` / `Terminal`) 
  instead of inferring state from `Handshake` / `Connection` fields. 
  The `RpcClientPeer` path now fires `RpcClient.OnConnectionStateChange` 
  on every transition to enable error history-based transport changes.

### Documentation
- Homepage / SEO refresh: per-page meta descriptions, OG/Twitter
  cards, JSON-LD, self-referencing canonical URLs, refreshed copy,
  social card, and a sun hero background image.
- Added [Fusion intro slide deck](https://fusion.actuallab.net/slides/fusion-intro/) 
- Linked "Videos and Slides" to the local slide decks.
- Clarified the comment and documentation style guidelines in `CODING_STYLE.md`.

### Tests
- `RpcAlternatingClientTest` covering the alternating logic and
  reconnection behaviour.
- `RpcHttpBasicTest` and `RpcHttpPerformanceTest` for the new
  HTTP/2 transport; obsolete HTTP/2 window-size configuration was
  removed from the test harness.


## 12.5.2+080e9963 | npm: 12.5.2

Release date: 2026-05-09

### Breaking Changes
- RPC: `RpcStream.BufferSize` is split into `RpcStream.AckAdvance` (the
  wire-level flow-control window, formerly named `BufferSize`) and a
  new local-only `RpcStream.BufferSize` (sender ring buffer capacity
  hint, default `0` = inherit `AckAdvance`). The MessagePack wire key
  changes from `BufferSize` to `AckAdvance`; the comma-separated text
  format keeps the same field position. Update any code that sets
  `RpcStream.BufferSize` &mdash; rename to `AckAdvance` if you meant
  the in-flight window, or leave it for the new local-buffering hint
  (and add `AckAdvance = ...` if you want a non-default window).
- TypeScript RPC: `RpcStreamRef.bufferSize`, `RpcStream.bufferSize`,
  and the `bufferSize` option in `RpcStreamOptions<T>` &rarr;
  `ackAdvance`. New optional `bufferSize` controls the local sender
  ring buffer (resolved at `RpcStreamSender` construction time and
  exposed as `sender.bufferSize`).

### Added
- RPC: `RpcStream.BufferSize` (local-only, .NET) /
  `RpcStream.bufferSize` (TypeScript, optional) lets real-time senders
  pre-buffer items past the in-flight ACK window so a freshly arrived
  ACK is served from RAM rather than waiting on the source. Values
  smaller than `AckAdvance` are clamped up to `AckAdvance` and log a
  warning.
- TypeScript RPC: `RpcStreamSender.onBuffered(count)` callback fires
  after every push onto the local ring buffer. Combined with the
  existing `onAckProcessed` (drain side), this gives controllers a
  complete picture of buffer utilisation &mdash; the source pull is
  paused when `bufferedCount === sender.bufferSize`.
- TypeScript RPC: new `RpcConnectionState.Handshaking` state between
  `Connecting` and `Connected`, mirroring .NET's
  `RpcPeerConnectionState` phases. The run loop transitions to it on
  WS open; `RpcServerPeer.accept()` transitions to it immediately.

### Changed
- TypeScript RPC: outbound calls now self-manage their connection
  wait, mirroring .NET `RpcOutboundCall.SendAsync`. Each call
  registers up front and either sends immediately (if `_isConnected`)
  or attaches a one-shot `connectionStateChanged` listener that fires
  on the next `Connected` transition. Removes the peer-level
  `_pendingSends` queue, the `_flushPendingSends` pump, and the
  `_reconnectFlushInProgress` flag. As a side effect, the
  `$sys.Reconnect` mid-reconcile deadlock is gone &mdash; the inner
  reconcile call no longer competes with a peer-level flush gate.

### Documentation
- Updated `PartR-RpcStream.md`, `PartR-D.md`, and `PartTS-Rpc.md` to
  describe `AckAdvance` vs `BufferSize` (and when each applies).

### Tests
- `.NET`: 3 new end-to-end cases in `RpcStreamRealTimeTest`
  (`BufferSizeAboveAckAdvance_PreBuffersBeyondAckWindow`,
  `BufferSizeUnset_FallsBackToAckAdvance`,
  `BufferSizeBelowAckAdvance_ClampsUpToAckAdvance`) backed by a
  burst-tracked source.
- `RpcStreamBasicTest`: defaults, independent property setters,
  `BufferSize` not in wire format.
- TypeScript: 3 new `onBuffered` cases plus refreshed wire-format
  tests asserting `AckAdvance` is now the binary key.


## 12.4.8+77552387 | npm: 12.4.10

Release date: 2026-05-04

### Added
- TypeScript RPC: `RpcStreamSender` observability surface &mdash;
  `nextIndex`, `lastAckIndex`, and `skipCount` getters plus an
  `onAckProcessed` callback that fires once per ACK drain (coalesced
  when multiple ACKs are processed together; listener errors are
  swallowed so they can't break the pump). `RpcStream.sender` accessor
  exposes the local `RpcStreamSender` for callers that need to read
  these metrics &mdash; intended for quality controllers that watch a
  real-time stream's backpressure / skip behaviour without reaching
  into private state.

### Tests
- `rpc-stream-realtime.test.ts`: 7 new cases covering the new metrics
  &mdash; `nextIndex` / `lastAckIndex` accounting, drain coalescing,
  throwing-listener resilience, and a deterministic `skipCount` during
  real-time compaction.


## 12.3.79+2fc189f6 | npm: 12.4.6

Release date: 2026-05-01

### Breaking Changes
- RPC: `RpcStream.AckAdvance` is renamed to `RpcStream.BufferSize` (both
  .NET and TypeScript). Wire format is unchanged &mdash; only the property
  name and the corresponding TypeScript option (`ackAdvance` &rarr;
  `bufferSize`) differ. Update any code that explicitly sets the
  buffer-ahead limit on `RpcStream<T>`.

### Changed
- RPC: `RpcStream.IsRealTime` skipping is now reactive instead of
  speculative. Previously, on hitting the buffer-ahead ceiling the
  sender drained the source itself looking for the next `CanSkipTo`
  item; now the sender waits for an ACK and, when one arrives,
  compacts the already-buffered unsent suffix down to the latest
  skippable item. The sender no longer pulls ahead from the source
  just to hunt for a skip target. Reconnect-time skip-ahead also runs
  only when `IsRealTime` is set; non-realtime streams keep
  back-pressure semantics unchanged. `RpcSharedStream` is consolidated
  to a single `OnRun` path covering both modes.

### Documentation
- Expanded `CODING_STYLE.md` with rules for flow-control spacing,
  class member ordering, primary constructors, sealed classes,
  preferred types like `FilePath`, and TypeScript-side conventions
  mirroring the .NET ones.

### Infrastructure
- Updated Fusion / OAuth / CliWrap package pins in
  `Directory.Packages.props`. `CommunityToolkit.HighPerformance`
  briefly moved to 8.4.2 and was reverted to 8.4.0 (a regression in
  8.4.x is in flight upstream).

### Tests
- `NerdbankCrossCompatTest` is now guarded by `NET8_0_OR_GREATER`,
  and `ShardMapTest` constructs its `HashSet` in a way that compiles
  on .NET Framework targets.


## 12.3.79+d2bf83a0 | npm: 12.3.85

Release date: 2026-04-30

### Added
- TypeScript RPC: `RpcConnectionUrlResolver` may now return `string |
  Promise<string>`, and the connect path `await`s it. This unblocks
  resolvers that need to fetch a per-connection token (e.g. a session
  token) before forming the WebSocket URL.
- TypeScript RPC: `sanitizeUrl(url)` utility exported from
  `@actuallab/rpc` &mdash; redacts `?session=...` (URL-parsed when
  possible, regex fallback otherwise) so the connect-attempt log line no
  longer leaks bearer-style query parameters. Declared as `export let`
  so library users can swap in a different sanitizer (e.g. one that
  redacts additional query keys).


## 12.3.79+a7608a16 | npm: 12.3.83

Release date: 2026-04-30

### Fixed
- TypeScript RPC: proper backpressure in `RpcStream` &mdash; acknowledgements
  are now consumer-driven instead of producer-driven. Previously the
  receiver sent an ACK as soon as an item landed in the buffer, which
  signalled false capacity to the producer and effectively disabled flow
  control. The stream now tracks `_nextConsumedIndex` and only acks up to
  what the iterator has actually yielded; duplicate-frame fast paths cap
  their ack at the consumed index as well, and the iterator loop emits a
  fresh `_maybeSendAck` after each batch is drained. Adds
  `rpc-stream.test.ts` cases covering the consumer-driven ACK behavior.


## 12.3.79+ef249695 | npm: 12.3.81

Release date: 2026-04-29

### Added
- TypeScript RPC: `RpcError` class &mdash; failed remote calls now reject with
  an `RpcError` (instead of a plain `Error`) that carries the remote
  exception's `typeName` when available. The handler parses `.NET`'s
  assembly-qualified `TypeRef` string (e.g. `"System.InvalidOperationException,
  System.Private.CoreLib"`) and exposes the type name only, so TypeScript
  callers can branch on remote exception types. The internal
  `RpcRerouteException` log path now matches against the fully-qualified
  `ActualLab.Rpc.RpcRerouteException`. Exported from
  `@actuallab/rpc`.
- `error-propagation` E2E scenario in `TypeScriptRpcE2ETest` /
  `ts-dotnet-e2e.ts` validating .NET → TS exception propagation.


## 12.3.79+a4fdbdd9 | npm: 12.3.79

Release date: 2026-04-28

### Fixed
- RPC: prevent connection stacking during a mid-handshake state. Connection
  state checks now use `IsConnectedOrHandshaking` instead of `IsConnected`,
  so new connections no longer pile up against peers stuck in transient
  handshake states. Adds teardown safeguards and tightens disconnect
  resolution in edge cases. Affects `RpcPeer`, `RpcServerPeer`,
  `RpcPeerConnectionState`, `RpcWebSocketServer`, and the TypeScript
  `RpcPeer`.


## 12.3.76+d67c674e | npm: 12.3.76

Release date: 2026-04-25

### Added
- RPC: compute methods can now serve a Regular call type (compute-to-regular
  downgrade). When an inbound message targets a `[ComputeMethod]` but its
  `CallTypeId` is `Regular`, the server returns the result immediately and
  skips invalidation tracking &mdash; no entry is retained in the inbound call
  registry past completion. Useful for callers that want a one-shot value
  from a compute method without subscribing to invalidations. Implemented in
  `RpcInboundContext` (accepts the alternate call type) and
  `RpcInboundComputeCall` (new `IsRegularCall` path that unregisters after
  `SendResult`).


## 12.3.74+279ac90c | npm: 12.3.70

Release date: 2026-04-23

### Added
- Nerdbank MessagePack converters for a core set of RPC and serialization
  types: `Result<T>`, `ExceptionInfo`, `VersionSet`, `RpcCacheKey`,
  `RpcCacheValue`, `RpcHandshake`, `RpcHeader`, `RpcHeaderKey`,
  `RpcMethodRef`, and `RpcObjectId`. All converters emit the same
  array-based wire shape used by MessagePack-CSharp, so `msgpackX`
  and `nmsgpackX` RPC formats are now fully byte-compatible across
  runtimes &mdash; clients and servers can mix Nerdbank.MessagePack
  and MessagePack-CSharp without re-serialization. Registered in the
  default `NerdbankMessagePackByteSerializer` configuration.
- `NerdbankCrossCompatTest` cases covering the new RPC converters.


## 12.3.72+94144fd7 | npm: 12.3.70

Release date: 2026-04-23

### Fixed
- Nerdbank `ApiMapNerdbankConverter<TKey, TValue>` and
  `ImmutableOptionSetNerdbankConverter` now also accept the legacy
  array-of-kv-pairs wire shape (`[[k, v], [k, v], ...]`) in addition to
  the standard map shape (`{k: v, k: v, ...}`). Keeps DB blobs written
  by the MessagePack-CSharp source-generated collection formatter
  readable after the v12.3.70 migration to Nerdbank, so no migration
  step is required for existing stored payloads.


## 12.3.70+04d6f22d | npm: 12.3.70

Release date: 2026-04-22

### Added
- Nerdbank MessagePack converters for `PropertyBag`, `ImmutableOptionSet`,
  `ApiMap<TKey, TValue>`, and `TypeDecoratingUniSerialized<T>` &mdash;
  closes the wire-compat gap where Nerdbank's default reflection shape
  couldn't express the legacy `[Key(N)]` index-based layouts used by
  MessagePack-CSharp. Stored blobs written by the legacy serializer
  remain readable. Registered in the default
  `NerdbankMessagePackByteSerializer` configuration.
- `TextSerializedNerdbankConverter<T, TSerialized>` (and closed-over
  `NewtonsoftJsonSerializedNerdbankConverter<T>`) &mdash; fixes a cross-
  serializer wire gap where MessagePack-CSharp wrote
  `NewtonsoftJsonSerialized<T>` as `[Data]` while Nerdbank emitted
  `{Data: ...}`, breaking every composite embedding such a value
  (notably a populated `ImmutableOptionSet`).
- `NerdbankCrossCompatTest` suite &mdash; drives bytes directly between
  MessagePack-CSharp and Nerdbank readers/writers to catch wire-format
  divergence that self-round-trip tests miss.
- TypeScript: `useBigInt64: true` in the default `msgpack` encoder &mdash;
  `bigint` values now serialize as msgpack int64/uint64, required for
  .NET `long` field compatibility when the value exceeds
  `Number.MAX_SAFE_INTEGER`.

### Changed
- `TypeDecoratingUniSerialized<T>` wire format aligned with
  MessagePack-CSharp's `[Key(0)] MessagePackData` layout &mdash; a
  1-element array with type-decorated inner bytes &mdash; so the same
  payload now cross-reads between Nerdbank and MessagePack-CSharp.
- TypeScript: upgraded `@msgpack/msgpack` to v3.1.3; `Encoder`
  initialization refactored to the new object-based configuration API.

### Fixed
- TypeScript RPC: `Dictionary<int, byte[]>` arguments now serialize
  correctly over msgpack (unblocking the `$sys.Reconnect` method
  argument) via a new `msgpack-map-patch.ts` alongside the v3.1.3
  upgrade.


## 12.3.63+373bb905 | npm: 12.3.64

Release date: 2026-04-21

### Added
- TypeScript: `RpcPeer.disconnect()` &mdash; closes the current
  WebSocket connection without disposing the peer. For `RpcClientPeer`,
  the run loop detects the disconnect and reopens the connection; the
  peer stays in the hub and all client proxies bound to it remain valid.

### Changed
- `RpcStream.Disconnect()` is now public (previously an explicit
  `IRpcObject.Disconnect()` implementation forwarding to a protected
  abstract). Callers holding an `RpcStream` reference can now end it
  directly without casting to `IRpcObject`.

### Fixed
- `RpcStream`: reordered the disconnect path so the `$sys.AckEnd`
  close message is always sent before `_isDisconnected` flips. This
  closes a race where a stream disconnecting during the "cannot
  reconnect" branch of `Reconnect` would skip its close notification,
  leaving the remote side waiting.


## 12.3.60+21bf6f76 | npm: 12.3.60

Release date: 2026-04-20

### Added
- Custom MessagePack formatters for core serialization types &mdash;
  `ImmutableBimapMessagePackFormatter`, `ResultMessagePackFormatter`,
  `BoxMessagePackFormatter`, and `MutableBoxMessagePackFormatter`,
  registered in `DefaultMessagePackResolver` and wired up via
  `[MessagePackFormatter]` attributes on `ImmutableBimap`, `Result`,
  `Box`, `MutableBox`, and `ApiArray`. Works around a MessagePack
  source-generator bug that emits incorrect code for struct fields
  relying on default formatters.

### Fixed
- TypeScript: `RpcPeer` could enter a zombie state on reconnect when a
  disconnect happened mid-handshake. Connection tracking now uses a
  dedicated `_isConnected` flag (independent of WebSocket state), which
  tightens state transitions, outbound call gating, and `close()`
  behavior so silent no-ops and lingering zombie peers no longer occur.


## 12.3.56+9d28308c | npm: 12.3.50

Release date: 2026-04-19

### Added
- Fusion: `RemoteComputeMethodFunction` races `SendRpcCall` against peer
  disconnect events &mdash; remote compute calls no longer hang
  indefinitely when the peer drops mid-call; a stale cached value is
  served instead when one is available.
- `RpcPeer.WhenDisconnected` and `MarkDisconnected` &mdash;
  disconnection is now a first-class, awaitable state.
- `RpcPeer.WhenConnectedOrReroute` &mdash; waits for a live connection
  and surfaces reroute exceptions so callers can re-resolve the peer
  instead of blocking on a dead one.
- `RpcRouteState` gained a reroute-aware hook used by the above.

### Changed
- `RpcPeerConnectionStateExt` removed; the `WhenConnected` extension
  methods are gone - use the identical regular method directly, or
  the new `RpcPeer.WhenConnectedOrReroute` helper. State transitions
  (`MarkConnected` / `MarkDisconnected` / `MarkTerminated`) now live on
  `RpcPeerConnectionState` itself.
- RPC peer connection-state handling simplified: state transitions
  consolidated into `RpcPeerConnectionState`, and the disconnection /
  connection-timeout flow in `RpcPeer` tightened. `RpcTestConnection`
  updated to match.

### Fixed
- Additional safeguards around serving stale cache on disconnect so
  reroute exceptions and terminal errors propagate correctly, closing
  race windows that could produce spurious failures right after a peer
  dropped.


## 12.3.50+c3a95b95 | npm: 12.3.50

Release date: 2026-04-18

### Breaking Changes
- TypeScript: `RpcClientPeer` API reshaped &mdash; `peer.run(factory)` is
  replaced by the `webSocketFactory` field plus `peer.start()` (ctor also
  gained a `mustStart = true` parameter); `peer.connected` /
  `peer.disconnected` events are gone &mdash; subscribe to
  `peer.connectionStateChanged` (emits `RpcConnectionState`) or await
  `peer.whenConnected()`; `peer.connectionKind` renamed to
  `peer.connectionState`; and `peer.reconnectDelayer` moved up to
  `RpcHub.reconnectDelayer` so every client peer on a hub shares the
  delayer. Migration: drop `void peer.run()` (auto-starts by default) or
  set `webSocketFactory` + call `peer.start()` when you need
  `mustStart = false`; replace event-based checks with
  `connectionStateChanged` or `whenConnected()`; route
  `cancelDelays()` / `delays = ...` through `hub.reconnectDelayer`.

### Added
- Fusion: remote compute methods now serve the last cached value when
  the peer is disconnected (instead of failing), and auto-invalidate via
  the new `InvalidateWhenReconnected` path once the peer reconnects
  &mdash; improves UI resiliency across brief disconnects.
- TypeScript: `RpcPeerRefBuilder` helper for composing peer refs.
  `RpcPeerRefBuilder.forClient(url, format)` bakes the serialization
  format into the URL via `?f=...`; `RpcPeerRefBuilder.forServer(id)`
  returns `server://{id}`.
- TypeScript: `RpcClientPeer.webSocketFactory` field for injecting a
  custom WebSocket constructor (Node.js / tests).

### Changed
- TypeScript: `RpcClientPeerReconnectDelayer` is now a single instance
  shared via `RpcHub.reconnectDelayer` and centralized there &mdash;
  swap in an app-level subclass (e.g. signal-gated) on the hub before
  peers start.

### Fixed
- TypeScript: reconnection edge cases in `RpcClientPeer` &mdash;
  handshake timeouts now close the connection and retry after the
  configured delay; resolved deadlock scenarios during `$sys.Reconnect`
  calls; addressed lost-close race conditions during `run()` iterations.

### Documentation
- Rewrote `PartTS-Rpc.md`, `PartTS.md`, `PartTS-FusionRpc.md`, and
  `PartTS-React.md` examples against the new `RpcClientPeer` API
  (`start()` / `whenConnected()` / `connectionStateChanged` /
  `hub.reconnectDelayer`).

### Tests
- Added regression coverage for the reconnect edge cases above
  (`rpc-reconnect-edge-cases.test.ts`) and migrated
  `fusion-rpc-run-reconnection.test.ts` to the new API.
- Added `ComputeMethodResultStashTest` (11 cases covering roundtrip,
  disposal cleanup, stash-twice / after-dispose errors, per-key
  serialization, and shared-lock-set ctor) plus a `StashComputeService`
  integration test.


## 12.3.42+3661472f | npm: 12.3.33

Release date: 2026-04-18

### Performance
- Replaced unnecessary `Interlocked.Exchange` calls with `Volatile.Write` /
  `Volatile.Read` across Core, Fusion, and RPC hot paths (`BatchProcessor`,
  `SafeAsyncDisposableBase`, `ArrayPoolBuffer`, `Connector`, `Computed`,
  `ComputedRegistry`, `ComputedSynchronizer`, `ComputedGraphPruner`,
  `RpcObjectTrackers`, `RpcSharedStream`, `RpcWebSocketTransport`).
  Added `InterlockedExt.VolatileRead` / `InterlockedExt.VolatileWrite`
  helpers for cases where a full interlocked operation isn't needed.


## 12.3.39+4e55ed7e | npm: 12.3.33

Release date: 2026-04-17

### Breaking Changes
- `RpcRouteState.LocalExecutionAwaiter` signature changed from
  `Func<CancellationToken, ValueTask>` to
  `Func<bool, CancellationToken, ValueTask>`, and
  `RpcRouteStateExt.PrepareLocalExecution` gained a required `addDependency`
  parameter before `cancellationToken`. Custom awaiters and any direct
  `PrepareLocalExecution` callers must accept and forward the new
  `bool addDependency` argument. `addDependency` is `true` for compute
  method calls - you can use it to actually add a dependency for such
  call on, e.g., the current routing state.

### Documentation
- Reworked all code snippets so every block in the docs is consumed directly
  from a compiled snippet source (no drifted hand-written duplicates).
- Fixed placement of `MustStore(false)` in the operation-context setup
  example and clarified its usage.
- Miscellaneous prose and formatting cleanup across the docs set.


## npm: 12.3.33+59552c71

Release date: 2026-04-16

### Added
- TypeScript: scoped logging API in `@actuallab/core` — `Log`, `LogLevel`,
  and `createLogProvider(prefix, defaults)` factory for per-package, typed
  `getLogs(scope)` helpers. Each `Log.get(scope)` returns a bag of optional
  loggers (`debugLog`, `infoLog`, `warnLog`, `errorLog`) that are `null`
  when below the scope's minimum level — call sites use
  `debugLog?.log(...)` so disabled logs cost a single nullish check.
- TypeScript: `initLogging()` persists user-set minimum levels to
  `sessionStorage` (3-day TTL) and installs a `globalThis.logLevels`
  controller exposing `override(scope, level)`, `overrideAll(prefix, level)`,
  `dump()` (prints every known scope as a `console.table`), `reset()`, and
  `clear()` for runtime tweaking from the browser dev console.
- TypeScript: per-package `getLogs` helpers in `@actuallab/rpc` and
  `@actuallab/fusion` with package-prefixed scopes (e.g. `'rpc.RpcPeer'`,
  `'fusion.ComputedState'`) and explicit per-scope `LogLevel` defaults.
  Global baseline is `Warn`; `rpc.RpcPeer` is `Info` so connection-lifecycle
  events surface out of the box. All other scopes are `Warn` — quiet by
  default; users opt in via `logLevels.override(...)`.

### Changed
- TypeScript: replaced ad-hoc `console.warn` calls across `rpc-peer`,
  `rpc-stream`, `rpc-stream-sender`, `rpc-system-call-handler`,
  `rpc-system-call-sender`, `rpc-hub`, `rpc-service-host`, `rpc-connection`,
  `rpc-peer-state-monitor`, `computed-state`, and `ui-action-tracker` with
  the new scoped logger, mirroring the corresponding .NET log calls.


## 12.3.25+0a851ea7 | npm: 12.3.29

Release date: 2026-04-16

### Breaking Changes
- Removed the `RpcWebSocketServerOptions.ChangeConnectionDelay` option (both
  ASP.NET Core and OWIN/NetFx variants). Stale-connection teardown now
  happens synchronously *before* the WebSocket upgrade, so the dedicated
  delay is no longer meaningful. Drop any code that sets this option.

### Added
- TypeScript: `RpcStream` source factories of the form
  `(abortSignal: AbortSignal) => AsyncIterable<T>` now get a grace
  period (`RpcStream.disconnectGracePeriodMs`, default 100ms) on
  `disconnect()` to honor the AbortSignal and exit cooperatively
  before the sender force-closes via `iterator.return()`. Plain
  `AsyncIterable<T>` sources (which can't observe the signal) are
  force-closed immediately as before.
- TypeScript: `RpcCallStage` constants (`ResultReady`, `Invalidated`,
  `Unregistered`) and `completedStage` tracking on `RpcOutboundCall`,
  both ported from .NET.
- TypeScript: `IncreasingSeqCompressor` in `@actuallab/rpc` — LEB128-based
  sorted-integer-sequence compression, wire-compatible with .NET. Shared
  fixtures between the TS test suite and a new .NET `Theory` confirm
  byte-for-byte wire compatibility for the `$sys.Reconnect` protocol.
- TypeScript: `RingBuffer<T>` in `@actuallab/core` — fixed-capacity
  circular buffer matching .NET `ActualLab.Collections.RingBuffer<T>`.
- TypeScript: `RpcPeer.format` is now a mutable property
  (getter/setter); `RpcServerPeer` accepts an explicit format override,
  letting the test harness align both peers on any supported wire
  format.

### Fixed
- RPC server: stale connections are now disconnected *before* the new
  WebSocket upgrade rather than after. Previously the old-connection
  teardown could consume the client's `HandshakeTimeout` budget on a
  dead socket; performing it before the upgrade consumes `ConnectTimeout`
  instead, which is the correct budget for "waiting for server to be
  ready to talk".
- RPC WebSockets: reduced the default `RpcWebSocketTransport.CloseTimeout`
  from its previous value to **1 second** to limit effective
  `ConnectTimeout` shrinkage and lower the abrupt/graceful-close ratio
  impact on connection handling.
- TypeScript: `RpcClientPeer._reconnect` now runs the `$sys.Reconnect:3`
  protocol on same-peer reconnects to ask the server which call IDs it
  no longer recognizes, and only resends those. Previously the client
  blindly re-sent every in-flight outbound call on every reconnect,
  causing the server to spawn a second handler for streaming calls
  (e.g. ActualChat's `PushAudio`) and double-process the stream. Matches
  .NET `RpcOutboundCallTracker.Reconnect`. TS also now handles incoming
  `$sys.Reconnect` calls: when a peer acts as server, the inbound-call
  tracker is consulted to produce the set of unknown call IDs, wrapped
  in `$sys.Ok` exactly as .NET does.
- TypeScript: `RpcClientPeer._reconnect` now disposes client-owned shared
  objects (e.g. `RpcStreamSender` instances) on peer change, matching
  .NET `RpcPeer.Reset()`. Previously these senders lingered indefinitely
  after a reconnect to a server with a different `hubId`, causing an
  unbounded leak of stream-sender state and source iterators.
- TypeScript: `RpcStreamSender.writeFrom` is now ACK-driven (mirroring
  .NET `RpcSharedStream<T>`): the main loop blocks waiting for a client
  ACK, so while the peer is disconnected no source items are pulled.
  Previously `sendItem` was a no-op when disconnected but the pump kept
  pulling from the source, silently discarding up to thousands of items
  per disconnect window. A bounded replay buffer holds unacknowledged
  items so they can be resent on reconnect.

### Documentation
- Documented `RpcRemoteExecutionMode` in the Call Routing reference page.

### Tests
- New `.NET` `TypeScriptRpcE2ETest.ReconnectNoDuplicate` cross-language
  E2E theory exercises `$sys.Reconnect:3` end-to-end (Node-hosted TS
  client ↔ ASP.NET Core .NET server) for `json5`, `msgpack6`, and
  `msgpack6c`. Verifies the server invokes a long-running `SlowEcho`
  handler exactly once across a same-peer reconnect — the regression
  guard for the audio-double-processing bug.
- New `rpc-reconnect-wire-format.test.ts` locks in byte-level wire
  fixtures for both the JSON and MessagePack shapes of the
  `completedStages` argument.
- New `.NET` `IncreasingSeqCompressorTest.CrossPlatformWireFormatFixtures`
  theory locks in the exact byte output of 10 representative inputs. The
  same fixtures are asserted by the TypeScript
  `increasing-seq-compressor.test.ts` suite, giving us a bidirectional
  wire-compatibility contract for `$sys.Reconnect`.

### Infrastructure
- TypeScript: `Run-Tests.cmd` now sets `CI=1` and `NO_COLOR=1` and uses
  Vitest's `basic` reporter for consistent, silent CI output.


## 12.3.16+47f5b5a0 | npm: 12.3.14

Release date: 2026-04-16

### Added
- New `RpcRemoteExecutionMode` `[Flags]` enum (`AwaitForConnection`, `AllowReconnect`, `AllowResend`)
  giving per-method control over outbound RPC connection waiting, reconnection, and resending behavior
- `RpcMethodAttribute.RemoteExecutionMode` property for overriding the default (`AwaitForConnection | AllowResend`)
  on a per-interface or per-method basis; `NoWait` methods use `0`, compute methods must use `Default`
- TypeScript: matching `RpcRemoteExecutionMode` support in `rpc-service-def`, `rpc-client`, and decorators
- `ShardMapBuilder.Maglev` — Google's 
  [Maglev consistent hashing](https://static.googleusercontent.com/media/research.google.com/en//pubs/archive/44824.pdf)
  algorithm as a new shard map builder with perfect balance (max-min ≤ 1) and lower disruption than
  Rendezvous at higher node counts
- TypeScript: `AbortSignal`-based cancellation for local `RpcStream` sources — `RpcStreamSource<T>`
  now also accepts a factory `(abortSignal: AbortSignal) => AsyncIterable<T>`, letting sources
  release resources (camera, microphone, etc.) promptly on disconnect
- TypeScript: `RpcServerPeer.accept()` now disconnects shared objects on connection close,
  and `onAckEnd()` delegates to `disconnect()` for proper iterator cleanup

### Tests
- Expanded `ShardMapTest.BuilderComparisonTest` with additional `InlineData` scenarios,
  winner/tie tracking, and detailed comparison metrics across builder strategies
- New `RpcRemoteExecutionModeTest` (.NET) and `rpc-remote-execution-mode.test.ts` covering
  connection waiting, reconnection, in-flight calls, and method-definition validation
- New `rpc-stream-cancellation.test.ts` and `NoReconnectStreamSourceCancellationTest` verifying
  source enumerator finalization on client disconnect with `AllowReconnect=false`

### Infrastructure
- TypeScript: ESLint warning cleanup across all packages


## npm: 12.3.6+872c4869

Release date: 2026-04-15

### Changed
- TypeScript: tightened ESLint rules — removed overly permissive overrides for `@typescript-eslint/no-unsafe-*` rules
- TypeScript: cleaned up code, fix ESLint warnings, and removed redundant ESLint disable directives across all packages
- TypeScript: removed `noUncheckedIndexedAccess` from tsconfig and cleaned up all non-null assertion operators (`!`) that were only needed for it


## 12.3.2+f23f4ac2 | npm: 12.3.2

Release date: 2026-04-15

### Added
- .NET and TypeScript: Real-time stream mode with skip-to-keyframe support in `RpcStream`: 
  - New `IsRealTime` / `isRealTime` property
  - New `CanSendTo` / `canSkipTo` property
  - When `IsRealTime` and `AllowReconnect` are both true, reconnection clears the stale buffer and skips to the next `CanSkipTo` item
- TypeScript: `RpcStream` is now dual-mode (local + remote), matching the .NET design — service methods can return 
  `new RpcStream(source, { isRealTime: true, ... })` with full configuration
- TypeScript: `RpcStream.toRef(peer)` method creates and registers an `RpcStreamSender`, starts pumping items, and returns 
  the serialized stream reference (text or binary format)
- TypeScript: `RpcStream.whenSent` property — a `Promise` that resolves when the sender finishes pumping all items
- TypeScript: `RpcStreamOptions<T>` interface for configuring local streams
- TypeScript: `RpcSerializationFormat` and `RpcSerializationFormatResolver` types similar to the .NET ones
- TypeScript: MessagePack format support (`msgpack6` and `msgpack6c`)
- TypeScript: "Compact" call format support (name hash-based method resolution)
- TypeScript: bundled XXH3-64 hash implementation for method name hashing

### Changed
- TypeScript: `rpc-peer.ts` stream dispatch now wraps raw `AsyncIterable` results in `RpcStream` and delegates to `toRef()` instead of creating `RpcStreamSender` directly
- TypeScript: adopted Voxt.ai TypeScript coding style (4-space indent, single quotes, prettier)
- Consolidated C# E2E tests into single class with `[Theory]`

### Documentation
- Documented `IsRealTime`, `CanSkipTo`, and real-time reconnection behavior in `PartR-RpcStream.md`
- Added TypeScript dual-mode `RpcStream` API documentation with `toRef()` and `whenSent` examples

### Tests
- .NET: Comprehensive tests for `RpcStream.IsRealTime` feature 
- .NET: New tests verifying that after disconnect/reconnect, the first item is a keyframe (multiple of `keyFrameInterval`)
- TypeScript: E2E tests for all 3 serialization formats and `isRealTime` stream feature
- TypeScript: Added local-mode `RpcStream` tests (construction, config, iteration, `toRef`, `whenSent`, E2E config propagation)
- TypeScript: Added real-time, reconnect tests, and tests verifying `canSkipTo` filtering on reset ACK
- TypeScript: XXH3-64 implementation tests

### Infrastructure
- TypeScript: added `Run-Lint.cmd` build script, renamed `Install-Packages.cmd` to `Npm-Install.cmd`


## 12.2.4+09f1dc55 | npm: 12.1.115

Release date: 2026-04-04

### Fixed
- Fixed NativeAOT downcast bug in additional places (`MethodDef`, `RpcMiddlewareContext`) 
  with conditional `Unsafe.As` workaround


## 12.2.1+41e24193 | npm: 12.1.115

Release date: 2026-04-03

### Breaking Changes
- `CodeKeeper` API overhauled:
  - New and simpler `XxxCodeKeeper.IExtension` extension points.
  - Removed instance-based `Get<T>()`/`Set<T, TImpl>()`, `AddAction()`, `RunActions()`, `KeepUnconstructable()`, 
    `CallSilently()`, and `FakeCallSilently()` methods 
  - `CodeKeeper` is now a static utility with simplified `Keep<T>()`, `Keep(Type)`, `KeepSerializable<T>()` methods
  - Removed `TypeCodeKeeper`, `SerializableTypeCodeKeeper`, `RpcMethodDefCodeKeeper`
  - `RpcProxyCodeKeeper`, `CommanderProxyCodeKeeper`, `FusionProxyCodeKeeper` are replaced by 
    `ProxyCodeKeeper.IExtension` implementations (`RpcProxyCodeKeeperExtension`, `CommanderProxyCodeKeeperExtension`, 
    `FusionProxyCodeKeeperExtension`)
- `RpcCallTimeouts.LogTimeout` renamed to `DelayTimeout`; `RpcCallTimeouts.DefaultLogTimeout`
  renamed to `DefaultDelayTimeout` — update any code referencing these properties
- `RpcMethodAttribute.LogTimeout` renamed to `DelayTimeout` — update attribute usages in service interfaces
- `RpcOutboundCallOptions.ReroutingDelayer` signature changed — now takes `(RpcMethodDef, int, CancellationToken)`
  instead of `(int, CancellationToken)`

### Added
- `CodeKeeper.IExtension` interface for pluggable trimming/NativeAOT code retention
- `RpcDelayedCallAction` flags enum for configurable delayed call handling: 
   `None`, `Abort`, `Resend`, `Log`, `LogAndAbort`, `LogAndResend`
- `RpcMethodAttribute.DelayAction` property to control per-method delayed call behavior
- `RpcOutboundCallOptions.DelayHandler` for custom delayed call handling logic
- Delayed compute calls are now automatically re-sent by default (`LogAndResend`), improving reliability

### Changed
- NativeAOT sample restructured: all `CodeKeeper.Set`/`RunActions` calls are removed (they're unnecessary now)

### Fixed
- Fixed `RpcSharedStream` using `IsCompleted` instead of `IsCompletedSuccessfully` for task state checks, 
  preventing incorrect behavior when tasks are faulted or cancelled

### Documentation
- Updated benchmark data to v12.1.130 (.NET 10.0.5) with new latency tables


## 12.1.130+4189e1bf | npm: 12.1.115

Release date: 2026-04-01

### Added
- Added `AllowExecuteDeleteAsync` option to `DbLogTrimmerOptions` and `DbSessionInfoTrimmer.Options`, allowing control over whether `ExecuteDeleteAsync` (bulk SQL DELETE) is used in trimmer operations. Defaults to `true` on .NET 7+ and `false` on older targets
- When `AllowExecuteDeleteAsync` is `false` (or on pre-.NET 7), trimmers now fall through to the row-by-row deletion path even on .NET 7+, enabling compatibility with EF providers that don't support `ExecuteDeleteAsync`

### Changed
- `DbAuthServiceBuilder` now registers `DbSessionInfoTrimmer.Options.Default` via factory instead of direct `TryAddSingleton<Options>()`, allowing easier default customization


## 12.1.128+31a47345 | npm: 12.1.115

Release date: 2026-03-30

### Fixed
- Fixed `NullReferenceException` in `AsyncLockSet.Releaser.Dispose()` when the releaser is default-valued (uninitialized)


## 12.1.125+ba936b35 | npm: 12.1.115

Release date: 2026-03-26

### Fixed
- Fixed potential socket errors (SocketError 125 / ECANCELED) during WebSocket connection
  in `RpcWebSocketClient` — the connect timeout `CancellationTokenSource` could fire after
  a successful connect, aborting the already-established socket. Now disposed immediately
  after successful connection to prevent late cancellation from affecting the live socket


## 12.1.123+9dc3aaeb | npm: 12.1.115

Release date: 2026-03-24

### Fixed
- Prevented race condition in `RpcCallTrackers` on mobile app resume that caused
  misleading "delayed call" reports — added keep-alive timeout check to avoid
  premature call timeouts during app resume scenarios

### Changed
- `RpcCallStage` now outputs "None" for stage value 0 instead of a numeric representation


## 12.1.119+8e01cd91 | npm: 12.1.115

Release date: 2026-03-20

### Breaking Changes
- Removed `Arithmetics`, `ArithmeticsProvider`, `Range`, `Tile`, `TileLayer`, `TileStack`
  and all associated types/extensions from `ActualLab.Core` Mathematics namespace.
  These abstractions are no longer part of the library
- Removed `RangeModelBinder` and `RangeModelBinderProvider` from `ActualLab.Fusion.Server`

### Fixed
- `RpcSystemCallSender` and `RpcSharedStream.Batcher._isPolymorphic` now use
  `RpcArgumentSerializer.IsPolymorphic` for polymorphic type checks


## 12.1.114+a74e74b2 | npm: 12.1.115

Release date: 2026-03-18

### Added
- `RpcSerializableAttribute` (`[RpcSerializable]`) — marks abstract types as non-polymorphic 
  for RPC serialization, allowing the underlying serializer's union support 
  (`[JsonDerivedType]`, `[MemoryPackUnion]`, `[Union]`) to handle type discrimination 
  instead of RPC's `TypeRef` wrapping
- `RpcSerializationFormatException` and `RpcWebSocketCloseCode.UnsupportedFormat` — better 
  error handling when client requests a serialization format unknown to the server

### Documentation
- Added "Polymorphic Serialization" section to RPC Serialization docs covering `[RpcSerializable]` usage

### Tests
- Added tests for `[RpcSerializable]` with `NonPolymorphicBase` hierarchy, 
  including `RpcStream` scenarios
- Added tests for unsupported serialization format handling in `RpcWebSocketTest`


## 12.1.107+fe771590 | npm: 12.1.100

Release date: 2026-03-17

### Added
- `SharedFloatPool` and `SharedDoublePool` in `ArrayPools` (`ActualLab.Core`) — 
  shared array pools for `float` and `double` types

### Changed
- Removed `unmanaged` constraint from `NonPoolingArrayPool<T>`, allowing it to work with any type

### Tests
- Added unit tests for `NonPoolingArrayPool<T>` in `ActualLab.Tests`


## 12.1.102+00807c35 | npm: 12.1.100

Release date: 2026-03-17

### Fixed
- `AsyncTaskMethodBuilderExt.FromTask` didn't work — introduced `GenericAccessors<T>` to workaround
  unsafe accessors for generics due to runtime limitations; refactored both generic and untyped
  `FromTask` variant 

### Tests
- Added unit tests for `FromTask` and `GenericFromTask` to validate functionality and correctness


## 12.1.100+b7edfdd5 | npm: 12.1.100

Release date: 2026-03-16

### Breaking Changes (.NET)
- Removed `IsReconnectable` property from `IRpcSharedObject` — replaced by `AllowReconnect` on `IRpcObject`
- `RpcStream.New<T>()` factory method parameter renamed from `isReconnectable` to `allowReconnect`

### Added (.NET)
- `AllowReconnect` property on `IRpcObject` interface — controls whether an RPC object (stream)
  should reconnect or immediately disconnect when a peer connection drops
- `RpcStream<T>` now serializes `AllowReconnect` as a 5th field in the wire format
  (backward-compatible: old 4-field format defaults to `AllowReconnect = true`)
- Server-side `RpcSharedStream` rejects reconnect attempts for `AllowReconnect = false` streams
  and auto-disposes them on disconnect
- `RpcRemoteObjectTracker` disconnects non-reconnectable remote objects on peer disconnect

### Added (TypeScript)
- TypeScript RPC: `allowReconnect` support in `RpcStream`, `RpcStreamSender`, `parseStreamRef()`,
  and `RpcRemoteObjectTracker`

### Documentation
- Updated [RpcStream](PartR-RpcStream.md) docs to reflect `AllowReconnect` replacing `IsReconnectable`

### Tests
- Added `NoReconnectStreamTest` and `NoReconnectStreamDisconnectTest` (.NET)
- Added TypeScript unit tests for `allowReconnect` in `RpcStream`, `RpcStreamSender`, and `parseStreamRef`
- Added TypeScript end-to-end tests for `allowReconnect = false` disconnect behavior
- Cross-language E2E test (`StreamNoReconnect`) verifying `AllowReconnect = false` behavior
  between TypeScript client and .NET server


## 12.1.98+62afac4f | npm: 12.1.69

Release date: 2026-03-10

### Added
- `CpuTimestampBasedVersionGenerator` — a new `VersionGenerator<long>` based on `CpuTimestamp` ticks,
  useful for in-process only high-resolution monotonic versioning
- `IState.GetExistingComputed()` method (it was available via `ComputedInput`, but wasn't a part of `IState`)

### Changed
- Renamed `Versioning/Providers/` folder to `Versioning/Generators/` and moved
  `ClockBasedVersionGenerator` to `ActualLab.Versioning` namespace

### Fixed
- Stale state bug in `ComputedState` during `Recompute`: concurrent invalidation could target
  an already-replaced computed instance, causing the state to miss updates.
  `StateExt.Invalidate` and `Recompute` now use `GetExistingComputed()` instead of `Snapshot.Computed`
  to address that

### Documentation
- Added [Standalone Authentication](PartAA-X.md) guide — explains how to extract Fusion's auth
  system into your own project for full control and simpler code
  

## 12.1.89+ee8734c3 | npm: 12.1.69

Release date: 2026-03-04

### Breaking Changes
- `ShardMap<TNode>` constructor no longer accepts `Func<TNode, IEnumerable<int>>` 
  for custom hashing — use `ShardMapBuilder` parameter instead
- Default shard mapping algorithm changed from greedy to rendezvous hashing — 
  existing shard assignments will differ after upgrade
- `DbLogReader.ProcessBatch` return type changed from `Task<int>` to `Task<Moment>` — 
  subclasses must update their override signatures

### Added
- `ShardMapBuilder` abstraction with two built-in strategies: 
  `GreedyShardMapBuilder` (old behavior) and `RendezvousShardMapBuilder` (new default) 
   for optimal minimal reallocation when nodes change
- `DbEventLogReader.GetMinDelayUntil` for precise delayed event scheduling — 
  log reader now sleeps until the next delayed entry instead of polling on a fixed interval

### Changed
- Improved log processing queries in `DbEventLogReader`: it uses `== LogEntryState.New` filter 
  and `OrderBy(DelayUntil)` for more reliable index utilization

### Fixed
- Operation event processing now schedules precisely based on the earliest
  pending entry's `DelayUntil`, avoiding unnecessary polling
- `DbLogReader.ProcessNewEntries` reworked to support precise sleep-until
  scheduling based on `ProcessBatch` return value

### Documentation
- Replaced Mermaid diagrams with SVG images in architecture docs
- Added animated SVG diagrams for distributed scaling, dependency graphs, caching, and recomputation
- Added TypeScript port documentation section

### Tests
- Added `ShardMapBuilder` comparison tests (greedy vs rendezvous)
- Added delayed event processing test with precise scheduling verification


## 12.1.69+10006328 | npm: 12.1.69

Release date: 2026-02-22

### Added (TypeScript)
- `RpcStream` support in TypeScript RPC client — full streaming with batching,
  reconnection, and end-of-stream handling
- Stream performance test (`StreamInt32`) for benchmarking TypeScript RPC stream throughput
- `RpcType.stream` return type in TypeScript service definitions

### Changed (TypeScript)
- TypeScript RPC method definitions now use `returns: RpcType.noWait` instead of
  a `noWait` boolean flag, improving API consistency
- Simplified wire argument count calculations in TypeScript by assuming
  `CancellationToken` slot as default (removed `ctOffset` option)

### Tests (TypeScript)
- Added comprehensive `RpcStream` unit tests in TypeScript covering batching,
  reconnection, multiple enumeration, and disposal
- New stream performance benchmarks


## 12.1.61+045f13f0

Release date: 2026-02-18

### Added
- "No polymorphism" JSON serialization formats (`json5np`, `njson5np`) for strict
  non-polymorphic RPC serialization
- `RpcLimits.PrematureDisconnectTimeout` for improved connection backoff logic

### Changed
- Connection retry logic now uses `ConnectionAttemptIndex` instead of `TryIndex`
  with handling for premature connection closures
- Default serialization format for `RpcClientPeer` (TypeScript) changed to `json5np`

### Documentation
- `RpcLimits` class documentation

### Tests
- Added TypeScript RPC performance harness


## 12.1.51+8e1051d0

Release date: 2026-02-17

### Added
- `IsSynchronized` and `WhenSynchronized` methods on `State`, `ComputedState`,
  and `MutableState` for streamlined synchronization checks
- `IState.IsSynchronized()`, `IState.WhenSynchronized()`, and `IState.Synchronize()`
  extension methods in `StateExt`
- `KeepProcessedItems` and `KeepDiscardedItems` retention settings in `DbLogReaderOptions`
  for fine-grained control over log item lifecycle

### Tests
- Added TypeScript RPC reconnection scenario tests (both unit and E2E against .NET server)

## 12.1.41+718a0325

Release date: 2026-02-14

### Added
- **Work in progress: TypeScript Fusion client.** Core abstractions, compute methods, 
  `ComputedState`, `MutableState`, invalidation, and `fusion-react` package 
  with React bindings.
- React-based "Todo v3" page in the TodoApp sample showing how to use the client.

### Fixed
- Missing `HasName(...)` calls in `FusionBuilder` for `AddClient`, `AddServer`,
  and `AddDistributedService` methods
- Proper `ArgumentData` formatting in `RpcInboundCall` for improved readability

### Infrastructure
- Added TypeScript monorepo under `ts/` with `@actuallab/core`, `@actuallab/rpc`,
  `@actuallab/fusion`, and `@actuallab/fusion-rpc` packages
- Integrated TypeScript build pipeline into the Todo sample Host project via MSBuild targets


## 12.1.14+28a7e73e

Release date: 2026-02-11

### Fixed
- RPC WebSocket disconnect detection was delayed by ~50 seconds instead of being instant.
  When the server shut down, `RpcPeer.OnRun` awaited `maintainTasks` in a `finally` block
  before cancelling `readerTokenSource`, so `SharedObjects.Maintain()` kept running its
  keep-alive check loop for up to 55s (`KeepAliveTimeout`) before detecting the timeout.
  The fix moves the `readerTokenSource` cancellation before the `maintainTasks` await.


## 12.1.12+0475b1ca

Release date: 2026-02-11

### Breaking Changes
- `mempack6(c)` / `msgpack6(c)` binary protocols no longer persist message size, 
  fixing the compatibility issue with pre-v12 protocols. This seems to be the very
  first release issue attributed to Claude Code: it somehow concluded the size has 
  to be persisted while migrating `WebSocketChannel` to `RpcWebSocketTransport` API, 
  but in reality is wasn't (the code branch persisting the size was disabled via other logic).
  Sorry we caught this just now: the issue is there for two weeks already (from v12.0.9).

### Fixed
- `Option<T>` now always uses explicit `MessagePackFormatter` instead of conditional
  `MessagePackObject(true)` with `SuppressSourceGeneration` on .NET 8+, fixing serialization
  consistency across target frameworks

### Tests
- Added conditional flags (`UseSystemJsonSerializer`, `UseNewtonsoftJsonSerializer`,
  `UseMessagePackSerializer`, `UseMemoryPackSerializer`) in `SerializationTestExt`
  for selectively enabling/disabling specific serializers in tests
- Added serialization round-trip tests for `DbUser`, `DbChat`, `DbMessage`


## 12.1.4+7b59e831

Release date: 2026-02-07

### Added
- New `ActualLab.Serialization.NerdbankMessagePack` package &ndash; optional Nerdbank.MessagePack
  serialization support. You can also register new `nmsgpack6`/`nmsgpack6c`
  RPC formats by calling `RpcNerdbankSerializationFormat.Register()` at startup

### Fixed
- `ApiNullable<T>`, `ApiNullable8<T>`, `ApiOption<T>` now always use explicit
  `MessagePackFormatter` instead of conditionally using `MessagePackObject(true)` on .NET 8+

### Documentation
- Added [api-index.md](https://github.com/ActualLab/Fusion/blob/master/docs/api-index.md) &ndash; condensed type reference (~300 lines) alongside [api-index-full.md](api-index-full.md) (full API index)


## 12.0.85+53469221

Release date: 2026-02-06

### Breaking Changes
- `CpuTimestamp.PositiveInfinity` and `CpuTimestamp.NegativeInfinity` renamed to `MaxValue` and `MinValue`
- `CoarseCpuClock` removed as mostly useless, use `CpuClock` instead; 
- `MomentClockSet` no longer has a `CoarseCpuClock` property and its constructor no longer accepts a `coarseCpuClock` parameter

### Changed
- RPC keep-alive tracking now uses `Moment` (wall-clock time) instead of `CpuTimestamp`,
  fixing reliability issues on Unix systems where CPU sleep could stall timestamps

### Fixed
- `IRpcSharedObject.LastKeepAliveAt` changed from `CpuTimestamp` to `Moment` &ndash;
  `CpuTimestamp` could freeze during CPU sleep on Unix, causing incorrect keep-alive tracking
- `RpcHub.Clock` renamed to `RpcHub.SystemClock` (now uses `SystemClock` instead of `CpuClock`)
  by the same reason

### Documentation
- XML summary descriptions added (auto-generated with Claude Code) to all public types and members
- Added `Api-Index.md` &ndash; a comprehensive type catalog listing all public types
  across `ActualLab.Fusion` NuGet packages


## 12.0.76+7e668fb2

Release date: 2026-02-04

### Fixed
- `RpcRerouteException` handling code no longer attempts to reroute during disposal of `IServiceProvider`,
  preventing potential rerouting cycles during shutdown


## 12.0.70+1775d374

Release date: 2026-02-03

### Fixed
- `RpcStream` with `IsReconnectable == false` fails right on the first enumeration 
  rather than after the reconnection attempt


## 12.0.65+68251969

Release date: 2026-02-03

### Added
- `RpcStream.IsReconnectable` property &ndash; controls whether a stream can be reconnected after disconnection;
  `true` by default, set to `false` to make reconnection attempts fail with `RpcStreamNotFoundException`
- `RpcStreamNotFoundException` &ndash; new exception thrown when attempting to reconnect a non-reconnectable
  or expired stream

### Tests
- Added `FlakyTest.XUnit` dependency for marking time-dependent tests as flaky
- Marked timing-sensitive tests (`ConcurrentTimerSetTest`, `ConcurrentFixedTimerSetTest`) with `[FlakyFact]`
  attribute for improved test reliability


## 12.0.60+9bb19676

Release date: 2026-02-01

### Breaking Changes
- `IOperationEventSource.ToOperationEvent()` signature changed: now accepts `IServiceProvider` parameter
  instead of no parameters (intermediate version accepted `IOperationScope`)
- `MemoryBuffer<T>` replaced with `RefArrayPoolBuffer<T>` &ndash; migrate by updating type references
  and using `ArrayPool<T>` constructor parameter
- `ArrayPoolBuffer<T>`, `ArrayOwner<T>`, and `BufferWriterExt` moved from `ActualLab.IO` to
  `ActualLab.Collections` namespace

### Added
- `RefArrayPoolBuffer<T>` &ndash; a ref struct buffer backed by `ArrayPool<T>` with configurable pool
  and clearing behavior
- `TimeSpan?.ToShortString()` extension method with customizable null fallback value
- `ArrayPools` static class providing common array pool instances

### Changed
- `ArrayPoolBuffer<T>` enhanced with additional constructor overloads and `ToArrayOwner()` method

### Fixed
- `AsyncTaskMethodBuilder` extension methods now check task completion state before accessing
  `Task.Exception`, preventing potential inner exceptions

### Tests
- Improved ActualLab.Rpc test stability with positive `maxWaitTime` validation
- Better test database isolation in `FusionTestBase`

### Documentation
- Added `BatchSize` property documentation to RpcStream flow control section
- Added Docker benchmark results to performance documentation

### Infrastructure
- Added `Clean.cmd` script for cleaning build artifacts on Windows and Unix platforms


## 12.0.45+0ee956d2

Release date: 2026-01-29

### Performance
- Simplified `RpcOutboundMessage` by replacing `WhenSerialized` Task with synchronous `SendHandler` callback;
  dependencies like `RpcOutboundCall.SendXxx`, `RpcStream.OnItem`, `OnBatch`, and `OnEnd` transitioned from `Task` 
  to `void` return type reducing task allocations in the RPC send path, bringing ~20% performance improvement.

### Tests
- Added comprehensive unit tests for `TaskCompletionHandler` covering various task states
  (completed, faulted, cancelled) and all handler variants (1, 2, 3 state objects)

### Infrastructure
- Removed obsolete `docs.sln` file
- Removed JetBrains.Annotations package reference
- Updated package versions: Blazorise 1.8.9 (used only in samples), Bullseye 6.1.0, and CliWrap 3.10.0 (used in Build.csproj)
- Updated analyzer packages: Moq.Analyzers, xunit.analyzers, Roslynator.Analyzers, Meziantou.Analyzer.


## 12.0.34+842f172c

Release date: 2026-01-28

### Added
- Native little-endian serialization support in RPC serializers with optimized memory handling
- `TestServiceProviderTag` to tag test `ServiceProvider`s and allow services to detect whether
  they're running in test containers
- New `MemoryReader` and `SpanWriter` helpers in `ActualLab.Core.IO.Internal`

### Performance
- Improved RPC performance dedicated path for little endian serialization and delegate caching
- Eliminated `RpcPeer.Send` indirection layer - `RpcTransport.Send` now handles error handling directly,
  reducing call stack depth and improving RPC throughput
- Introduced `TaskCompletionHandler` - a pooled helper for attaching completion callbacks to tasks.
  Each instance caches its delegate, and instances are pooled using thread-static pools to minimize allocations
  in hot paths like RPC transport error handling
- Enabled `UseUnsafeAccessors` build configuration for .NET 8+ targets, improving internal reflection-based
  operations performance

### Fixed
- Big endian system support: serialization, RPC, and all dependent code now correctly use
  `BinaryPrimitives.WriteInt32LittleEndian` and similar methods to ensure consistent byte ordering
  across different CPU architectures

### Tests
- Added `ResetClientServices()` calls to all relevant Fusion and RPC tests
- Refactored RPC test organization for better separation of concerns.

### Documentation
- Added interactive BarChart component for performance benchmarks visualization
- Improved Mermaid flowchart styles and edge label rendering
- Updated Performance page with new benchmark visualizations
- Integrated CHANGELOG into the documentation website
- Updated coding style guide to clarify async method naming conventions


## 12.0.9+3e71b6ef

Release date: 2026-01-27

### Breaking Changes
- New `v6` serialization format: `mempack6`, `msgpack6` and their variants with `c` suffix
- All serialization formats below `v5` are gone, use `v11.5.1` if you still need them
- `WebSocketChannel` is replaced by `RpcWebSocketTransport`
- All authentication-related types from `ActualLab.Fusion.Server` are moved to `ActualLab.Fusion.Ext.*` 
  assemblies and changed namespace from `ActualLab.Fusion.Server.Authentication` to `ActualLab.Fusion.Authentication`,
  so referencing `ActualLab.Fusion.Server` assembly now doesn't "drag" the authentication-related types into your project
  (and that was the reason for this change).

### Added
- `mempack6` and `msgpack6` serialization format versions; they offer a tiny improvement (2 bytes per call) 
  over v5, and that's only because the zero-copy serialization in RPC transport layer made v5 a bit less efficient
  (it has to reserve 5 bytes for the message length, because it uses WriteVarUInt32 for length, so v6 changes
  length encoding to regular UInt32).
- `RpcStream.BatchSize` property for controlling stream batching behavior (default: 64, range: 1..1024)
- Real-time stock ticker demo added to `TodoApp` sample.

### Changed
- Consolidated buffer size properties in `RpcWebSocketTransport` (renamed `WriteFrameSize` to `FrameSize`)
- Very significant changes in `ActualLab.Rpc` internals. In particular, old `RpcMessage` is now represented
  by `RpcOutboundMessage` and `RpcInboundMessage` types, all serialization-related methods now accept 
  different arguments, etc.

### Performance
- Zero-copy serialization in RPC transport layer. Earlier an intermediate buffer (`ArgumentData`) was used 
  to serialize RPC call arguments and results. Later `RpcMessage` (envelope) serializer was combining 
  that data with other required pieces (method reference, call ID, etc.) in the final buffer.
  Now the intermediate buffer is eliminated, which significantly boosts RPC performance on large messages.
  `Stream10K` test shows almost 3x speed improvement on 10KB items.
- Switched `WriteChannelOptions` to `UnboundedChannelOptions`
- Buffer renewal and reuse logic was significantly improved as well.

### Documentation
- New documentation website: https://fusion.actuallab.net/


## 11.4.7+3045fd2c

Release date: 2025-01-05

### Added
- Updated EntityFrameworkCore and Npgsql versions to 10.0. 
  There is currently no MySql EF Core provider for EF10, so if you want to use Fusion with MySql,
  the latest version that targets EF9 is 11.4.3; you can also add binding redirects for EF9 manually
  in your project.
- `RpcMethodAttribute` for method-level RPC configuration
- `v5` serialization formats with proper polymorphic `null` value support, 
  including  `json5`, `njson5`, `msgpack5`, `msgpack5c`, `mempackc`, and `mempack5c`.
- New `IRpcMiddleware` stack replacing `IRpcInboundCallPreprocessor`
- `RpcLocalExecutionMode` enum and new `RpcLocalExecutionMode.Constrained`, `RpcLocalExecutionMode.ConstrainedEntry` modes
- `IOperationEventSource` interface with `Operation.AddEvent(...)` overload for event sourcing
- `IWorker.Run` overload with `CancellationToken`.
- Much more robust RPC (re)routing logic in `RpcInterceptor`, `RpcRoutingCommandHandler`, 
  and `RemoteComputeMethodFunction`.

### Changed
- Moved all `RpcXxx` delegates to `RpcXxxOptions` members for clarity.
  E.g., `RpcOutboundCallOptions.RouterFactory` replaces `RpcCallRouter` delegate.
- Renamed `RpcShardRoutingMode` to `RpcLocalExecutionMode`
- Renamed `RpcDefaultSessionInboundCallPreprocessor` to `RpcDefaultSessionReplacer`
- Simplified `RpcSerializationFormatResolver` (the legacy resolver for the "unspecified" format is gone)
- Improved `RpcServiceDef` and `RpcMethodDef` constructors
- Improved `ComputedOptions` caching
- Updated .NET SDK to version 10.0.101.

### Performance
- Multiple improvements in inbound call processing performance, such as
  handcrafted server invokers for most frequent RPC system calls like `$sys.Ok`
- `WebSocketChannel.Options` got `ReadMode`, which can be `Buffered` or `Unbuffered`.
  The new `Unbuffered` mode allows reading directly from `WebSocket` bypassing `ChannelReader`,
  it's used by default now.
- `GetUnsafe` in `GenericInstanceCache` to eliminate some unnecessary type casts
- Overall, v11.4.X is ~5-10% faster on RPC benchmarks.

### Documentation
- Migrated Parts 01-13 from the old tutorial, though only parts 01-03 are truly edited at this point
- Added TOCs to videos on Fusion and ActualLab.Rpc
- Added GitHub workflow for deploying documentation to GitHub Pages: https://fusion.actuallab.net/
- Documentation is a work in progress, and you're welcome to contribute!

### Fixed
- Multiple issues related to RPC rerouting
- `RpcCommandHandler` repeatedly sending commands to the server
- A new bug in `FrameDelayers.MustDelay` method (introduced in late v11.3.X), 
  which effectively disabled RPC frame delaying
- Use of incorrect Handshake index on some reconnection attempts – the issue was rare, but once it happened,
  it was blocking RPC reconnects for ~5 min.
- `Task.Result` usage is replaced with `.GetAwaiter().GetResult()` everywhere (it's faster and safer)
- `$csys.Invalidate` calls (remote invalidation notifications) now trigger 
  `Computed.Invalidate(immediately: true)` call rather than just `Computed.Invalidate()`,
  which eliminates double delay for RPC compute methods that use invalidation delay
- Various minor fixes.

### Tests
- `WebTestHelpers.GetUnusedLocalUri` helper method in `ActualLab.Testing`
- `CapturingLogger` and `CapturingLoggerProvider` in `ActualLab.Testing`
- Improved cancellation and timeout handling in RPC tests
- Added benchmark tests for `Task.Result` vs `Task.GetAwaiter().GetResult()`
- Added `CapturingLogger` unit test


## 11.0.15+ec823882

Release date: 2025-11-05

### Changed
- Returned back `IMutableState.Value` setters (they were removed in v11.0.8)
- Added "Must" prefix to `RpcDefaultCallTracer.TraceInbound` and `TraceOutbound` flags for consistency with bool field naming rules.

### Fixed
- Adjusted `RpcDefaultDelegates.CallTracerFactory` to enable full tracing for server (`RuntimeInfo.IsServer`), and no tracing for the client.

### Changed in Samples
- TodoApp: Updated Aspire SDK to version 9.5.2 and centralized its version configuration
- TodoApp: Temporarily disabled Microsoft Account authentication (the current credentials are expired).


## 11.0.8+1fd1d61afb

Release date: 2025-11-02

### Breaking Changes
- Revamped `RpcServiceBuilder` API. Its new `Inject` method "injects" a service described by `RpcServiceBuilder` into `IServiceCollection` 
- `RpcBuilder` and `FusionBuilder`'s `AddXxx` methods now rely on `RpcServiceBuilder.Inject`
- `IMutableState` and `MutableState` lost `Value` setter; use `Set(...)` methods to set it. Invalidation path tracking is the reason of this change: new `.Set(...)` overloads use `[CallerFilePath]`, `[CallerMemberName]`, and `[CallerLineNumber]` to propagate the origin of change to the invalidation logic, and there is no way to achieve the same with `.Value` property. I may end up returning it with `[Obsolete]` attribute though.
- Renamed `IHasIsDisposed` to `IHasDisposeStatus`
- Removed `RpcServiceMode.DistributedPair` mode and related logic (`Distributed` mode offers more anyway)
- Removed `RpcSwitchInterceptor`;

### Added
- Quite useful `ComputedOptions.ConsolidationDelay` and related APIs (see Releases chat on https://voxt.ai/chat/s-1KCdcYy9z2-uJVPKZsbEo for details) 
- Invalidation path tracking: `InvalidationSource`, `Invalidation.TrackingMode`, and other changes
- `Computed.ToString(InvalidationSourceFormat)` is `Computed.ToString()`, but with invalidation path info
- `FusionMonitor` is now capable of gathering invalidation path statistics. 

### Changed
- More readable output of `MethodInfo.ToShortString()` is now used to dump compute service methods

### Fixed
- Another issue in `RpcCallTracker.TryReconnect` that may block stateful reconnect
- A couple places in Fusion RPC stack where `Computed.Invalidate(immediately: false)` was used instead of `Computed.Invalidate(immediately: true)`  
- Incorrect use of `Sampler`-s in `FusionMonitor`: missing "not" was making it to sample where it had to skip, and vice versa :( That's why statistics was typically 7x exaggerated there (the probability of logging `EveryNth(8)` is 7/8, i.e. close to 1, but it was reporting it as 1/8).


## 10.6.38+254f4ef775

Release date: 2025-10-28

### Changed
- **Breaking**: Replaced `RpcCallRouteOverride` with `RpcCallOptions`, 
  expect more changes in this area
- Removed `RpcNonRoutingInterceptor` and related infrastructure;
  `RpcRoutingInterceptor` does a bit more and equally fast
- Updated CODING_STYLE.md

### Fixed
- `RpcCallTracker.TryReconnect` - `IncreasingSeqCompressor.Serialize` was getting 
  a potentially misordered sequence making fast (stateful) reconnect impossible,
  though stateless reconnect still worked in these cases  
- Renamed `CompleteAsync` class to `Completion` to correct a previous wrong rename
- `RpcRoutingInterceptor` now properly reroutes local calls as well

### Tests
- Added new MeshRpc tests; will be extending them in the near future
- Refactored `FusionTestBase` descendants to move DI of test-specific services to specific tests
- Reorganized DB model classes under `DbModel` namespace in tests


## 10.6.18+af2a52320f

### Fixed
- ActualLab.Generators now add #if-s suppressing [UnconditionalSuppressMessage] and [ModuleInitializer] for .NET Framework 4.7.2 and .NET Standard 2.0.

## 10.6.16+d0431715b7

Release date: 2025-10-27

### Changed
- Renamed `ChannelReadMode` to `WebSocketChannelReadMode`
- Removed `IChannelWithReadMode`, updated `WebSocketChannel` to implement `IAsyncEnumerable` directly.

### Performance
- Adjusted `BoundedChannelOptions` for `ReadChannel` (120→100) and `WriteChannel` (120→500)
  in `WebSocketChannel` to optimize buffering behavior

### Infrastructure
- Added `UnbufferedPushSequence<T>` for unbuffered async data streaming
- Added `[UnsafeAccessor]`-based helpers for `AsyncTaskMethodBuilder<T>` in `AsyncTaskMethodBuilderExt`.

### Documentation
- Replaced `.instructions.md` with updated `AGENTS.md` and `CODING_STYLE.md`


## 10.6.4

Release date: 2025-10-25

### Breaking Changes
- **Breaking**: Removed `FusionDefaults` and `FusionMode` types.
  Use `RuntimeInfo.IsServer`, `ComputedRegistry.Settings`, and `Timeouts.Settings` instead.
- **Breaking**: Removed `RpcMode` type. Use `RuntimeInfo.IsServer` instead.
- **Breaking**: `ComputedRegistry.Instance` is gone, the whole class is now static
- **Breaking**: `Timeouts` and `IGenericTimeoutHandler` are moved to
  `ActualLab.Time` namespace.
- **Breaking**: reworked `OperationEvent` API enabling events with quantized delay.
  Such events have Uuid, which includes its DelayUntil value, and have quantized DelayUntil.
  So you can use them to implement reliable throttling for such activities as post-change
  indexing or AI processing
- **Breaking**: `IHasDelayUntil` interface is removed, and thus its support in
  `OperationEvent` handling logic.
- **Breaking**: .NET Framework 4.7.1 target is replaced with .NET Framework 4.7.2

### Added
- .NET 10 RC2 support
- `allowInconsistent` flag in `Computed/AnyState/ComputedSource.Use()` and
  `.UseUntyped()` methods. Get the value even if it's inconsistent; when called
  inside a compute method, instantly invalidates the newly created computed
  if an inconsistent dependency gets captured.
- `bool Operation.MustStore` property allowing to disable the operation log entry creation;
  this is useful when you're sure you don't need distributed invalidation for the current
  operation - e.g., you know that only the local machine is responsible for exposing modified data.
  When `MustStore` is `false`, a `DbEvent` (in `Processed` state) is created instead of 
  an `DbOperation` entry to verify commit in case of commit failure.
- `OperationScope.CompletionHandlers` allowing to register operation completion handler
  right inside the command handler
- `RpcCallRouteOverride` type allowing to override outgoing RPC call routing 
  (e.g., set destination peer)
- `Moment.Floor`, `Moment.Ceiling`, `Moment.Round`, and `Moment.Convert` methods;
  `Moment.Ceiling` is used to quantize delayed events.  

### Changed
- Moved command routing logic to `RpcRoutingCommandHandler`
- Renamed `ComputeServiceCommandCompletionInvalidator` to `InvalidatingCommandCompletionHandler`
- Improvements in `RetryPolicy` / `IRetryPolicy`, including exception filters
- `ArgumentListG*<...>` is now IL/AOT-trimmable via `ArgumentList.AllowGenerics` feature switch

### Fixed
- Native AOT support in .NET 10
- A bug in `ComputeRegistry` that could cause `ComputedRegistry` 
  to expose a wrong `Computed` due to a race between `ComputedRegistry.Get` 
  and `ComputedRegistry.Register`. If `Get` gets paused between a moment it
  read a handle and resolved its `Target`, the handle with the same `IntPtr` value 
  might get re-allocated.
  This is extremely rare, but nevertheless, we saw this happening in production.
- The identical bug in `RpcObjectTracker` (it's used to track `RpcStream`-s).
- `IDelegatingCommand` now "implements" `IOutermostCommand` (it was supposed to, but didn't)
- `StatefulComponent.StateChanged` handler now suppresses `ExecutionContext` flow
- Bug in `RpcSystemCallSender.Ok` breaking `RpcStream` serialization in call results
- Bug in `RpcStream` enumerator
- Proper framework version check in `CpuTimestamp` for .NET 10 WASM
- Removed `Microsoft.Extensions.Http` reference from `ActualLab.Rpc`

### Performance
- `WebSocketChannel.ReadMode` and corresponding option enabling unbuffered reads
  without use of `Reader` (which is backed by its own `Channel`).
  This option alone improves RPC performance by 5%.
- Use `CancellationToken.None` in `WebSocket` operations in `WebSocketChannel`
  without sacrificing cancellation support 
  (`WebSocket` is properly disconnected on cancellation now)
- `RpcStream` now uses `Memory<byte>` instead of `byte[]` for its buffer.
- Use of `Unsafe.As<T>(x)` instead of `(T)x` in a few key places.
- Improvements in key Fusion components, including 
  `ComputedRegistry`, `Computed`, and `ComputedState`, 
- Improvements in Blazor components, including 
  `StatefulComponentBase` and `ComputedStateComponentBase` 
- Improvements in infrastructure components, including 
  `ArgumentList`, `FixedArray`, `AsyncLock`, and `AsyncLockSet`.

### Infrastructure
- Added `WeakReferenceSlim` (currently unused)
- Added `TaskExt.NeverEnding(CancellationToken)` helper
- Added `FixedTimerSet` and `ConcurrentFixedTimerSet`
- Improved `CancellationTokenSource`-based timeout handling code across the board
- Improved tests.

### Documentation
- Added `.instructions.md` (like AGENTS.md) for agent rules
- Finalized Part01, added examples for `Computed<T>.When()` and `Changes()` methods.


## Key Changes in 2025

- **Documentation website launch** &ndash; https://fusion.actuallab.net/ with VitePress,
  migrated Parts 01–13 from the old tutorial, video TOCs, GitHub Pages deployment workflow.
- **RPC routing and distributed services overhaul** &ndash; new `RpcLocalExecutionMode`,
  `IRpcMiddleware` stack (replacing `IRpcInboundCallPreprocessor`), `RpcRoutingCommandHandler`,
  `RpcCallOptions`, `RpcServiceBuilder.Inject`, and much more robust rerouting logic
  for shard-aware distributed services.
- **Invalidation path tracking and consolidation** &ndash; `InvalidationSource`,
  `Invalidation.TrackingMode`, `ComputedOptions.ConsolidationDelay` for grouping rapid
  invalidations, and `FusionMonitor` invalidation path statistics.
- **.NET 10 support**.


## Key Changes in 2024

- **RPC serialization formats revamp** &ndash; introduced `mempack2`/`msgpack2` binary formats with
  compact method name hashes (`mempack2c`/`msgpack2c`), serialization format negotiation,
  and zero-copy serialization in the transport layer. `RpcByteMessageSerializer` and
  `FastRpcMessageByteSerializer` brought significant throughput gains.
- **`OperationEvent` introduction** &ndash; event handling with `DbEventTestBase`,
- **.NET 9 support and Native AOT** &ndash; full .NET 9 support (RC1 → release), proxy generators
  updated with AOT-compatible code generation (`ProxyCodeKeeper`, `KeepCode`), and
  `[UnsafeAccessor]`-based helpers for internal reflection.
- **.NET 9 support**.


## Key Changes in 2023

- **`ActualLab.Rpc` &ndash; new RPC framework** &ndash; built from scratch starting April 2023,
  replacing the old `Replica`/`Publisher`/`Replicator` bridge with a modern WebSocket-based
  RPC system. Includes `RpcPeer`, `RpcStream`, `RpcHub`, call routing, reconnection,
  shared object tracking, and binary serialization.
- **Compute caching (client-side)** &ndash; `ClientComputeMethodFunction` improvements and
  `RpcCacheKey` for caching RPC compute method results on the client side.
- **Blazor improvements** &ndash; `ComputedState.Options.TryComputeSynchronously` for faster
  initial rendering, improved `ComputedStateComponent`, `BlazorCircuitContext` enhancements,
  and `RpcPeerStateMonitor` for connection state UI.
- **Rename from `Stl.*` to `ActualLab.*`** &ndash; all NuGet packages, namespaces, and project files
  renamed in December 2023 (e.g., `Stl.Fusion` → `ActualLab.Fusion`, `Stl.CommandR` →
  `ActualLab.CommandR`).
- **.NET 8 support** &ndash; full .NET 8 support including `[UnsafeAccessor]` usage,
  IL trimming markup, `[DynamicDependency]` annotations, and AOT-related preparations.


## Key Changes in 2022

- **Roslyn proxy generators** &ndash; `Stl.Generators` package with `ProxyGenerator` for
  compile-time proxy generation via Roslyn source generators, replacing runtime Castle
  DynamicProxy for `[ComputeMethod]` and command service interception.
- **.NET 7 support** &ndash; added .NET 7 targeting (RC2 → release), updated framework
  dependencies, and CI workflows.


## Key Changes in 2021

- **Binary serialization** &ndash; initial `MessagePack` serialization support,
  `IByteSerializer`/`ITextSerializer` abstractions, and `TypeDecoratingSerializer`
  for polymorphic serialization. Refactored text serializers from `ITextWriter`/`ITextReader`
  to simpler Read/Write overloads.
- **OpenTelemetry support** &ndash; initial `System.Diagnostics.DiagnosticSource` integration
  with `ActivitySource`-based tracing for compute methods and command handlers.
- **.NET 6 support**.


## Key Changes in 2020

Year of project inception.

- **Fusion core** &ndash; established the foundational `Computed<T>`, `ComputeMethod`,
  `State`/`MutableState`/`LiveState` abstractions, `ComputedRegistry`, automatic
  dependency tracking, and invalidation pipeline.
- **CQRS / CommandR** &ndash; `Stl.CommandR` command processing pipeline with
  `ICommand<T>`, `CommandContext`, `CommandHandler`, and middleware pipeline
  for orchestrating side-effect-producing operations alongside Fusion's read model.
- **Replica services and WebSocket bridge** &ndash; `ReplicaService`, `Publisher`/`Replicator`
  bridge over WebSockets, `SubscriptionProcessor` for managing live subscriptions.
- **Entity Framework integration** &ndash; `Stl.Fusion.EntityFramework` with `DbOperationScope`,
  `DbAuthService`, `DbSessionInfo`, early multi-tenancy support, and PostgreSQL/MySQL/SQL Server
  provider compatibility.
- **.NET 5 and multi-targeting** &ndash; migrated from .NET Core 3.1 to .NET 5 with
  multi-targeting.
