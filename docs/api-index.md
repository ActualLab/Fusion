# API Index (Condensed)

A condensed reference (~300 lines) of the most important types in ActualLab.Fusion.
Use this to find existing abstractions before writing new code.
See also: [Full API Index](api-index-full.md) (~1000 lines).


## Core (`ActualLab.Core`) — [PartCore.md](PartCore.md)

### Result, Option, Requirement
- `Result<T>` (struct) — computation result holding value or error
- `Option<T>` (struct) — optional value (Some/None)
- `Requirement<T>` (record) — validates values and produces errors on failure

### Time — [PartCore-Time.md](PartCore-Time.md)
- `Moment` (struct) — UTC timestamp (wraps `DateTime`)
- `MomentClock` — abstract clock producing `Moment` timestamps
- `CpuClock` — monotonic high-resolution clock that counts device sleep
- `CpuClockSource` — replaceable tick source of `CpuClock`
- `ServerClock` — clock with offset from base clock (for client-side server time)
- `SystemClock` — real UTC clock via `DateTime.UtcNow`
- `MomentClockSet` — set of related clocks (system, CPU, server)
- `TimerSet<T>` — priority-based timer set backed by radix heap
- `ConcurrentTimerSet<T>` — sharded concurrent version of `TimerSet`
- `TickSource` — shared coalesced timer tick for multiple consumers
- `RetryDelaySeq` (record) — retry delay sequence (fixed/exponential backoff with jitter)

### Collections — [PartCore-PropertyBag.md](PartCore-PropertyBag.md)
- `PropertyBag` (struct) — immutable typed property bag
- `MutablePropertyBag` — thread-safe mutable property bag with change notifications
- `OptionSet`, `ImmutableOptionSet` — **obsolete**, use `MutablePropertyBag` (in `ActualLab.Core.Legacy` since v16)
- `RingBuffer<T>` (struct) — fixed-capacity circular buffer (power-of-2 capacity)
- `ArrayBuffer<T>` (struct) — `ArrayPool`-backed list-like buffer (zero alloc)
- `ArrayOwner<T>` — pooled array as `IMemoryOwner<T>`
- `FixedArray0..16<T>` (struct) — fixed-size inline stack arrays
- `HashSetSlim1..4<T>` (struct) — compact hash sets, inline before fallback to `HashSet`
- `BinaryHeap<TPriority, TValue>` — min-heap
- `FenwickTree<T>` — binary indexed tree for prefix sums
- `ApiList<T>`, `ApiMap<TKey,TValue>`, `ApiSet<T>` — serializable API contract collections
- `PruningCache<TKey,TValue>` — capacity-bounded cache, lock-free reads, background prune to half capacity
- `VersionSetExt` — `Where` / `IntersectScopes` for `VersionSet`

### Compliance — [PartSan.md](PartSan.md)
- `Sanitizer` — maps a raw string to its renderable form; non-virtual `Apply` / `MaybeApply` pass `null` through, custom policies override `protected Sanitize(string)`, one cached instance per type
- `Sanitizers` — built-in policies: `Hidden`, `LengthHint`, `PrefixAndLengthHint`, `Fingerprint`, `SessionString`, `UriQuery`, `RpcRequestQuery`
- `SanitizedString<TSanitizer>` (struct) — string member that masks when rendered or serialized inside a `Sanitization` scope, raw otherwise
- `ISanitized` / `ISanitizedString` — tags a type whose `ToString()` honors the ambient scope
- `Sanitization` — ambient switch; `IsActive` is **`false` by default**, `Begin()` / `Suspend()` return a `Scope` (thread-static, not `await`-flowing)
- `SanitizingLogger`, `SanitizingLoggerFactory`, `AddSanitizingLoggerFactory()` / `Sanitizing()` — mask `ISanitized` values in the log and nowhere else

### Async Primitives — [PartCore-AsyncLock.md](PartCore-AsyncLock.md), [PartCore-Worker.md](PartCore-Worker.md)
- `AsyncLock` — semaphore-based async lock with optional reentry detection
- `AsyncLockSet<TKey>` — keyed async lock set
- `AsyncChain` (record struct) — composable named async operation (retry, log, cancel)
- `WorkerBase` / `IWorker` — long-running background worker (start/stop)
- `BatchProcessor<T, TResult>` — dynamic-scale batched processing
- `AsyncState<T>` — linked-list async state transitions

### Networking & Resilience — [PartCore-Transiency.md](PartCore-Transiency.md)
- `Transiency` (enum) — error transiency classification
- `TransiencyResolver` — classifies exceptions as transient/terminal/non-transient
- `Connector<T>` — persistent connection with auto-reconnect
- `RetryDelayer` — configurable retry delay with limits
- `RetryPolicy` (record) — retry with try count, per-try timeout, delay sequence
- `ChaosMaker` (record) — chaos engineering fault injection

### Serialization — [PartS.md](PartS.md)
- `IByteSerializer<T>` / `ITextSerializer<T>` — core serialization interfaces
- `ByteSerializer.Default` (MessagePack) / `TextSerializer.Default` (System.Text.Json) — default serializers
- `SerializerKind` (enum) — serializer selector; `MemoryPack` / `NewtonsoftJson` resolve only once their package registers them
- `ByteSerialized<T>`, `TextSerialized<T>` — auto-serializing wrappers
- `TypeDecoratingSerializer` (byte & text) — prefixes data with type info for polymorphism
- `ExceptionInfo` — serializable exception snapshot

### Specific serializers
- `MessagePackByteSerializer` — MessagePack binary serializer
- `SystemJsonSerializer` — `System.Text.Json` implementation
- `MemoryPackByteSerializer` — MemoryPack binary serializer (in `ActualLab.Serialization.MemoryPack`)
- `NewtonsoftJsonSerializer` — JSON.NET implementation (in `ActualLab.Serialization.NewtonsoftJson`)
- `NerdbankMessagePackByteSerializer` — Nerdbank.MessagePack binary serializer (in `ActualLab.Serialization.NerdbankMessagePack`)

### Serialization packages — [PartS.md](PartS.md#serializer-packages)
- `ActualLab.Serialization.MemoryPack` — `MemoryPackByteSerializer`, `MemoryPackSerialized<T>`, formatters for ActualLab types; `ApiOption<T>`, `ApiNullable<T>`, `ApiNullable8<T>` (`Option<T>` / `T?` replacements for MemoryPack contracts that add no padding of their own); `MemoryPackSerialization.Register()` / `Register<T>()`; `RpcMemoryPackWireFormats`, `AddMemoryPack()`
- `ActualLab.Serialization.NewtonsoftJson` — `NewtonsoftJsonSerializer`, `NewtonsoftJsonContractResolver`, `NewtonsoftJsonSerialized<T>`; `NewtonsoftJsonSerialization.Register()`; `RpcNewtonsoftJsonWireFormats`, `AddNewtonsoftJson()`
- `ActualLab.Serialization.NerdbankMessagePack` — `NerdbankMessagePackByteSerializer`; `RpcNerdbankWireFormats`, `AddNerdbankMessagePack()`

### DI Helpers
- `ServiceResolver` — encapsulates service type + optional custom resolver
- `HostedServiceSet` — manages group of `IHostedService` as a whole
- `ServiceCollectionExt` / `ServiceProviderExt` — various DI extension methods

### Text & IO — [PartCore-Symbol.md](PartCore-Symbol.md)
- `Symbol` (struct) — interned string with fast equality
- `FilePath` (struct) — cross-platform file path abstraction
- `ListFormat` (struct) — delimiter-based list serialization/parsing
- `Base64UrlEncoder` — URL-safe Base64 encoding (RFC 4648)
- `JsonString` — raw JSON value wrapper

### Identifiers & Versioning
- `HostId` (record) — unique host identifier
- `VersionGenerator<T>` — abstract version generator
- `ClockBasedVersionGenerator` — monotonic `long` versions from clock ticks
- `CpuTimestampBasedVersionGenerator` — monotonic `long` versions from CPU timestamp ticks

### Reflection & Codegen
- `DelegateExt` — converts delegates into typed invocation-list arrays
- `MemberwiseCopier` — reflection-based property/field copier

### Hashing & Sharding Helpers
- `ShardMap<TNode>` — maps shards to nodes using a configurable builder
- `ShardMapBuilder` — selects the strategy used to build shard-to-node maps
- `HashRing<T>` — consistent hash ring


## RPC (`ActualLab.Rpc`) — [PartR.md](PartR.md)

- `IRpcService` — marker for RPC-invocable services
- `RpcStream<T>` — typed RPC stream with batched delivery
- `RpcHub` — central hub managing peers, services, configuration
- `RpcPeer` — one side of an RPC channel (connection, serialization, call tracking)
- `RpcClientPeer` / `RpcServerPeer` — client/server peer specializations
- `RpcConnection` — wraps transport + properties for a single connection
- `RpcClient` — establishes RPC connections to remote peers
- `RpcAlternatingClient` — alternates connection attempts between multiple RPC clients
- `RpcHttpClient` — client establishing full-duplex HTTP/2 connections
- `RpcWebSocketClient` — client establishing connections via WebSocket

### Service & Method Descriptors
- `RpcServiceRegistry` — registry of all RPC service definitions
- `RpcServiceDef` — describes a registered RPC service (type, mode, methods)
- `RpcMethodDef` — describes an RPC method (name, kind, serialization, timeouts)

### Attributes
- `RpcMethodAttribute` — configures RPC method properties (name, timeouts, delayed calls, execution modes)
- `RpcSerializableAttribute` — controls RPC-specific polymorphic serialization behavior
- `LegacyNameAttribute` — backward-compatible RPC name mapping with max version

### Configuration
- `RpcBuilder` (struct) — fluent builder for registering RPC services in DI
- `RpcConfiguration` — registered service builders + default service mode
- `RpcLimits` (record) — timeout/periodic limits for connections and keep-alive, plus the per-peer `CallCountLimit` / `ObjectCountLimit` backstops
- `RpcCallTimeouts` (record) — connect/run/delay timeouts and the cache fallback delay for outbound calls
- `RpcServiceMode` (enum) — local, server, client, or distributed
- `RpcWireFormat` — named argument + message serializer pair (`msgpack6`, `json5`, ...); `WithCompression(suffix, codec)` makes a compressed variant; `RpcDefaultWireFormats.All` is the built-in catalog and `RpcDefaultWireFormats.DefaultFormat` the default one — [PartR-Serialization.md](PartR-Serialization.md)
- `RpcWireFormatConfiguration` — per-container format set, default format and backend-only formats (`RpcConfiguration.WireFormats`); configure it via `RpcBuilder.ConfigureWireFormats(...)`
- `RpcWireFormatResolver` — the format registry a container uses, built from `RpcConfiguration.WireFormats`

### Transports
- `RpcFrameBasedTransport` — batches outbound RPC messages into frames; owns `DefaultMaxFrameSize` / `DefaultMaxPreHandshakeFrameSize`
- `RpcPipeTransport` / `RpcStreamTransport` — length-prefixed framed transports over pipes or streams
- `RpcPeerConnectionStateKind` (enum) — disconnected, connecting, connected, or terminal peer state
- `RpcResourceLimitExceededException` — an inbound message, frame, header or count exceeded its ceiling (transient)
- `RpcTimeoutException` — thrown when any RPC timeout expires; `TimeoutKind` says which one (connect, run, delay, handshake, keep-alive); transient

## RPC Server — [`ActualLab.Rpc.Server`]
- `RpcHttpServer` — accepts full-duplex HTTP/2 connections for ASP.NET Core
- `RpcWebSocketServer` — accepts WebSocket connections for ASP.NET Core
- `RpcWebSocketServerOriginValidators` — `AllowAll` / `SameOrigin` / `Allow(origins)` gates for the WebSocket upgrade

## TypeScript Contracts — [`ActualLab.Rpc.TypeScript`] — [PartTS-Contracts.md](PartTS-Contracts.md)
- `RpcTypeScriptGenerator` — generates TS interfaces, DTOs and `defineRpcService` definitions from `RpcServiceDef`-s
- `TypeScriptTypeMapper` — maps .NET types to TS types via System.Text.Json metadata, collecting DTO declarations
- `RpcTypeScriptServiceFilter` — selects services by comma-separated type name patterns with `*` wildcards
- `ActualLab.Rpc.TypeScript.Generator` package — MSBuild target running the generator after each build of a contracts project


## CommandR (`ActualLab.CommandR`) — [PartC.md](PartC.md)

- `ICommand<T>` — command producing result `T`
- `ICommander` — main entry point for executing commands through handler pipeline
- `CommandContext` / `CommandContext<T>` — tracks execution state within pipeline
- `CommandHandler` (record) — handler descriptor in execution pipeline

### Attributes
- `CommandHandlerAttribute` — marks method as command handler
- `CommandFilterAttribute` — marks method as command filter

### Pipeline
- `CommandHandlerChain` — ordered chain of filters + final handler
- `CommandHandlerFilter` — filters which handlers are used
- `CommandHandlerRegistry` — registry of all handlers, resolved from DI

### Operations (used in Operations Framework)
- `Operation` — recorded operation (completed command execution)
- `Operation.InvalidationCalls` (`ImmutableList<ServiceCall>`) — the calls an operation carries; maintained by `AddInvalidationCall` / `AddInvalidationCalls` / `RemoveInvalidationCall` / `RemoveInvalidationCalls`, plus `AddEvent` / `RemoveEvent` / `RemoveEvents` for `Events`
- `ServiceCall` (record) — a recorded service-method call, applicable on any host that has the service
- `OperationEvent` — event recorded during an operation (for eventual consistency)
- `OperationStoreMode` (enum) — what an operation's committed row is: `None` / `Operation` / `Event`
- `OperationCompletion` (record) — command carrying an operation's `ServiceCall`s to the host applying them
- `OperationCompletionHandler` — applies those calls; registered via `CommanderBuilder.AddOperationCompletionHandler`
- `IOperationCompletionListener` — notified when an operation completes
- `IOperationScope` — manages operation lifecycle within command pipeline
- `ServiceTypeResolver` — maps implementation type to registered service type and back (`TryResolveServiceType` / `TryResolveImplementationType`)

### Configuration
- `CommanderBuilder` (struct) — fluent builder for commander registration
- `ICommandService` — tagging interface for command service proxies
- `IEventCommand` — event dispatched to multiple handler chains


## Fusion (`ActualLab.Fusion`) — [PartF.md](PartF.md)

- `IComputeService` — tagging interface for compute service proxies
- `IComputed` / `Computed<T>` — cached computation result with dependency tracking and invalidation support
- `ComputedOptions` (record) — configuration for compute method behavior
- `ComputedRegistry` — global registry of all `Computed` instances (weak refs, auto-prune)
- `ComputeContext` — tracks current compute call context

### Attributes
- `ComputeMethodAttribute` — marks method as compute method (auto-cache + invalidation)
- `RemoteComputeMethodAttribute` — extends `ComputeMethodAttribute` with remote computed caching config

### States — [PartF-ST.md](PartF-ST.md)
- `IState<T>` / `State` — reactive state with computed value
- `IComputedState<T>` / `ComputedState<T>` — state backed by a computation and automatic update loop
- `IMutableState<T>` / `MutableState<T>` — manually settable reactive state
- `StateFactory` — creates state instances
- `StateSnapshot` — immutable snapshot of state lifecycle

### Invalidation
- `Invalidation` — static helpers to check/begin invalidation scopes, and to defer invalidation
- `Consolidation` — `Bypass()` makes calls of consolidating compute methods act on their consolidation sources
- `InvalidationSource` (struct) — describes source of invalidation
- `DeferredInvalidationMode` (enum) — `Local` / `Replicated` / `Distributed` per command handler
- `DeferredInvalidationModeAttribute` — declares the mode on a handler method, its declaring/implementation type, or the service interface
- `DeferredInvalidationModeResolver` — resolves a handler's mode (method → implementation type → declaring type; undeclared throws)
- `DeferredInvalidationContext` — collects `Invalidation.Defer(...)` blocks of one operation
- `DeferredInvalidationContext.Scope` (struct) — the ambient context's disposable scope
- `DeferredInvalidationContextExt` — runs a closed context's blocks, or captures their calls
- `InvalidationGuard` — command filter that rejects a command started during an invalidation pass
- `InvalidationTrackingMode` (enum) — `None` / `OriginOnly` / `WholeChain` invalidation source tracking
- `UpdateDelayer` (record) — integrates with `UIActionTracker` for instant UI updates
- `FixedDelayer` (record) — fixed update delay with configurable retry delays

### Sessions
- `Session` — authenticated user session (unique string Id)
- `SessionFactory` (delegate) — creates session instances
- `SessionResolver` — resolves current session
- `ISessionCommand<T>` — command scoped to a session

### Remote/Client
- `IRemoteComputed` / `RemoteComputed<T>` — computed value populated by a remote RPC call
- `RemoteComputedCache` — abstract base for remote computed caches

### Builder
- `FusionBuilder` (struct) — registers Fusion services in DI


## Blazor (`ActualLab.Fusion.Blazor`) — [PartB.md](PartB.md)

### Components
- `ComputedStateComponent<T>` — Blazor component backed by `ComputedState<T>`
- `MixedStateComponent<T, TMutableState>` — computed + mutable state component
- `FusionComponentBase` — base component with custom parameter comparison
- `StatefulComponentBase<T>` — component owning a typed `IState<T>`
- `CircuitHubComponentBase` — base component accessing `CircuitHub` services

### Attributes
- `FusionComponentAttribute` — enables custom parameter comparison and event handling on a component
- `ParameterComparerAttribute` — assigns a custom `ParameterComparer` to a component parameter

### UI Services — [PartB-UICommander.md](PartB-UICommander.md)
- `UICommander` — executes commands wrapped in tracked `UIAction`
- `UIActionTracker` — tracks running/completed `UIAction` instances
- `UIAction<T>` — strongly-typed tracked UI action
- `CircuitHub` — scoped service caching Blazor & Fusion services (dispatcher, session, etc.)

### Server-Side Services & Helpers
- `SessionMiddleware` — resolves/creates `Session` from cookies
- `FusionWebServerBuilder` (struct) — configures RPC, session middleware, render mode
- `RedirectUrlHelper` — `Check` / `Normalize` for `returnUrl` and `redirectTo`; `AllowedHosts`, `MustStripHost`
- `ServerAuthHelper` — syncs ASP.NET Core auth state with Fusion `IAuth`


## Entity Framework (`ActualLab.Fusion.EntityFramework`) — [PartEF.md](PartEF.md)

- `DbHub<TDbContext>` — creates `DbContext` with execution strategy and operation scope
- `DbServiceBase<TDbContext>` — base for DB services with `DbHub` access
- `DbContextBase` — `DbContext` base solving EF Core pooled disposal issues
- `DbEntityResolver<TDbContext, TKey, TDbEntity>` — batched entity resolution via `BatchProcessor`
- `DbEntityConverter<TDbContext, TDbEntity, TModel>` — entity-to-model conversion

### Operations — [PartO.md](PartO.md)
- `DbOperationScope` / `DbOperationScope<TDbContext>` — manages transaction, operation/event persistence, commit
- `DbOperation` — persisted operation entity for cross-host replication
- `DbEvent` — persisted operation event entity with delayed processing
- `DbLogEntrySerializer` (record) — how `_Operations` and `_Events` serialize their payloads; DI-registered, with a static `Default` fallback
- `DbLogEntrySerializer.UseSanitization` — masks sanitized values in stored commands (`true` by default)
- `DbLogEntrySerializer.Format` — `DataFormat.Bytes` (MessagePack, the default) / `DataFormat.Text`
- `DbLogEntryModelBuilderExt.IgnoreUnusedOperationsFrameworkColumns()` — maps away the unused payload columns

### Sharding
- `DbShard` — identifies a database shard
- `DbShardResolver<TDbContext>` — resolves shards from `Session`, `IHasShard`, `ISessionCommand`
- `DbShardRegistry<TContext>` — maintains shard sets, tracks used shards
- `ShardDbContextFactory<TDbContext>` — per-shard `DbContext` factory

### Log Processing
- `DbLogReader<TDbContext, TKey, TDbEntry, TOptions>` — shard-aware batched log reader
- `DbLogWatcher<TDbContext, TDbEntry>` — detects log changes per shard
- `DbLogTrimmer` — trims old log entries by age
- `DbOperationLogReader<TDbContext>` — reads operation logs for cache invalidation
- `DbEventLogReader<TDbContext>` — reads event logs for command dispatch

### Log Watcher Implementations
- `NpgsqlDbLogWatcher` — PostgreSQL LISTEN/NOTIFY
- `RedisDbLogWatcher` — Redis pub/sub
- `FileSystemDbLogWatcher` — file system watchers
- `LocalDbLogWatcher` — in-process notifications


## Authentication — [PartAA.md](PartAA.md)

### Contracts
- `IAuth` — primary auth service (sign-out, edit user, presence, session/user queries)
- `IAuthBackend` — backend auth (sign-in, session setup, options management); in `ActualLab.Fusion.Ext.Backend.Contracts`
- `User` (record) — authenticated/guest user with claims, identities, version
- `SessionInfo` (record) — session details (version, timestamps, IP, user agent)
- `SessionAuthInfo` (record) — auth info for session (identity, user ID, forced sign-out)

### Commands
- `AuthBackend_SignIn` (record) — sign in with identity
- `Auth_SignOut` (record) — sign out session
- `Auth_EditUser` (record) — edit user profile

### Blazor Auth
- `AuthStateProvider` — Fusion-aware `AuthenticationStateProvider`
- `ClientAuthHelper` — client-side sign-in/out via JS interop


## Interceptors & Proxies (`ActualLab.Interception`) — [PartAP.md](PartAP.md)

- `IProxy` — proxy object with assignable `Interceptor`
- `Interceptor` — base class for method interceptors
- `MethodDef` — describes an intercepted method (return type, params, async detection)
- `Invocation` (struct) — single intercepted method invocation (proxy, method, args, delegate)
- `ArgumentList` (record) — immutable argument list for intercepted calls (0..10 args)
- `Proxies` — factory for creating proxy instances
- `TypedFactoryInterceptor` — resolves instances via DI (`ActivatorUtilities`)
- `ScopedServiceInterceptor` — resolves scoped service per call
- `SchedulingInterceptor` — schedules async invocations via `TaskFactory`


## Redis Helpers (`ActualLab.Redis`)

- `RedisConnector` — shared Redis connection, retries until the first connect succeeds
- `RedisDb<T>` — typed Redis DB scoped by context
- `RedisPub<T>` — typed pub/sub publisher
- `RedisQueue<T>` — Redis-backed FIFO queue
- `RedisStreamer<T>` — streaming read/write over Redis Streams
- `RedisHash` — Redis hash operations (get, set, remove, increment)
- `RedisSubBase` — abstract Redis pub/sub subscriber base
