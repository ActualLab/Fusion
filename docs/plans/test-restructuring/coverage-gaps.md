# Coverage-gap work list (phase 7)

Source: `tmp/testplan/cov1/report/{public_types,types,methods}.tsv` (fast mode, Redis + PostgreSQL
up, MariaDB/SqlServer down). Class C = 0 lines covered; B- = under 50%. `x/y` = covered/total lines.
Noise between the two coverage runs: 1 method of 5,504 (`Computed.PruneDependants`).

Two caveats that apply to every row:

- **The coverage runs were fast mode.** A type covered only by a `FullRunOnly` test shows up here as
  a gap (suspects: `GreedyShardMapBuilder`, `RendezvousShardMapBuilder`, which `ShardMapTest.BuilderComparisonTest`
  exercises). Before writing a smoke test, grep the tests for the type; if a full-only test covers it,
  the action is a small always-on test, and the row stays.
- "Named in tests" is a word match, so a B- type marked `n` below is named somewhere but mostly unexercised.

Size of the job (C + B- only): Core 119 types / 4,027 lines; Rpc 18 / 865; Fusion 30 / 676;
CommandR 6 / 129; Interception 17 / 6,336, of which 6,133 lines are generated (see the Interception section).

Each batch = one commit, one test file per type unless noted, in the project named in the heading.
Estimated tests are smoke-level (2-5 facts per type).

---

## ActualLab.Core -> `ActualLab.Core.Tests`

Folder coverage, lowest first (lines covered / total): Pooling 0/29, UnitOptions 0/18, Channels 95/349 (27%),
Concurrency 42/104 (40%), Compression 1326/2861 (46%), Resilience 134/267 (50%), root 290/565 (51%),
Caching 53/100, Scalability 111/201, IO 284/510, Async 1464/2188 (67%). Everything else is 69% or higher.

| Batch | Types (class, covered/lines) | Smoke test content | Est. tests |
|---|---|---|---|
| C1 Channels | `UnbufferedPushSequence` (C 0/66), `NullChannel` (C 0/25), `EmptyChannel` (C 0/11), `CustomChannelWithId` (C 0/12), `ChannelExt` (B- 79/187: `WithByteSerializer`, `WithTextSerializer`, `WithLogger` are zero), `ChannelPair` (B- 11/38: `Create` is zero) | push/enumerate/complete; null channel drops writes and never yields; serializer-wrapped channel round-trips an item; twisted pair delivers both ways | 14 |
| C2 Resilience | `DelayChaosMaker`, `FilteringChaosMaker`, `GatingChaosMaker`, `JoinChaosMaker`, `SamplingChaosMaker` (all C), `ChaosMaker`, `ErrorChaosMaker`, `NoneChaosMaker` (B-), `RetryLogger` (C 0/29), `RetryPolicyExt` (B- 8/30), `RetryLimitExceededException`, `RetryPolicyTimeoutException` (B-), `ExceptionExt` (B- 28/57) | each maker: `Act` does what its name says, with `TestClock` for delay; operators (`|`, filter, gate, sample with p=0 and p=1); retry policy extension overloads; logger writes one entry per retry via `CapturingLogger` | 16 |
| C3 Async | `AsyncChain` + `AsyncChainExt.Retry` (B- 14/37), `AsyncState` (B- 39/84), `TaskCompletionSourceExt` (B- 27/159: `SetFromTask`, `SetFromResult` zero), `ValueTaskExt` (B- 29/59), `CancellationTokenExt` (B- 31/80), `AsyncDisposableBase` (C 0/9), `AsyncEnumerableExt.WithBuffer` (zero) | chain: append/prepend/retry/log-error run in order; `AsyncState` linked-list walk and `When`; TCS set-from for success, error, cancellation; token helpers | 18 |
| C4 Collections | `MutableDictionary` (C 0/65), `MutableList` (C 0/60), `ImmutableDictionaryExt` (C 0/5), `ConcurrentDictionaryExt` (B- 10/61), `PropertyBagExt` (B- 35/90), `SpanLikeExt` (B- 1/8), `FixedArray1/4/5/7/8/9/11..16` (C, 549 lines) | mutable collections: update raises `Changed`, snapshot is immutable; dictionary ext: `Increment`/`Decrement`/`TryRemove` overloads; **one reflection-driven theory over all `FixedArrayN`** (indexer, `AsSpan` length, `Equals`/`GetHashCode`), replacing per-type tests | 12 |
| C5 Caching, Pooling, Concurrency | `MemoizingCache` (C 0/12), `CacheExt` (C 0/10), `AsyncKeyResolverExt` (C 0/8), `EmptyCache` (C 0/2); `Owned` (C 0/14), `ResourceLease` (C 0/15); `ConcurrentPool` (C 0/20), `DedicatedThreadScheduler` (C 0/24) | memoization hits the source once; lease returns the resource on dispose; pool rent/return bounds; scheduler runs tasks on its own thread | 12 |
| C6 Root and UnitOptions | `ResultExt` (B- 11/109: `ToTask`, `ToValueTask`, `IsValueUntyped` zero), `CanBeNoneExt` (C), `KeyValuePairExt` (C), `StaticLog` (B- 8/18), `AssumeValid`, `ParseOrNone`, `Generate` (C 0/6 each), `HasIdEqualityComparer` (C 0/9), `KeyConflictResolver` (C 0/13) | value and error results convert to completed/faulted tasks; unit-option singletons compare equal and serialize; comparer and conflict-resolver rules | 12 |
| C7 Generators (ids) | `ConcurrentFuncBasedGenerator` (C 0/16), `ConcurrentInt32Generator` (0/11), `ConcurrentInt64Generator` (0/10), `RandomInt32Generator` (0/8), `GuidUuidGenerator` (0/2), `ConcurrentGenerator` (0/1) | uniqueness over N calls from M threads; monotonic where promised | 5 |
| C8 Conversion, DI, Diagnostics | `BiConverter` (C), `InterfaceConverter` (C), `IConverter` default members (C); `ServiceResolverExt` (B- 11/26), `HasWhenDisposedExt` (C), `ServiceDescriptorExt` (C), `ServiceCollectionExt.ReplaceFactory` (zero); `RetryDelayLogger` (B- 6/21) | converter round-trips; resolver from type and from factory; replace-factory keeps lifetime | 9 |
| C9 IO and Text | `ConsoleExt` (C 0/15), `FileExt` (B- 2/12), `FilePathExt` (B- 9/42), `Utf8TextWriter` (B- 26/86: async writes zero), `FileLock` (C 0/47, named); `ReflectionFormatProvider` (C 0/19), `Symbol` (B- 18/39, named), `TypeNameHelpers` (B- 26/60) | read/write text helpers against a temp dir; `FileLock` excludes a second locker and releases; format provider formats by member path; assembly-qualified name split | 12 |
| C10 Serialization surface | `SymbolTypeConverter`, `ByteStringTypeConverter`, `FilePathTypeConverter`, `TypeRefTypeConverter`, `MomentTypeConverter`, `JsonStringTypeConverter`, `SanitizedStringTypeConverter` (all C, 9-11 lines each); `NoneByteSerializer`, `NoneTextSerializer`, `NullByteSerializer`, `NullTextSerializer` (B-), `TextSerializerBase` (B- 8/27), `JsonString` (B- 9/22), `RemoteException` (B-) | **one theory** `TypeConverterShouldRoundTripThroughString` over a sample value of each type via `TypeDescriptor.GetConverter`; none/null serializers throw or return default as documented | 6 |
| C11 Time and Scalability | `UnusableClock` (C 0/8), `Intervals` (B- 3/10), `DateTimeOffsetExt` (B- 1/3), `MomentClock` base members (B-); `GreedyShardMapBuilder` (C 0/25), `RendezvousShardMapBuilder` (B- 1/61) | unusable clock throws on every member; interval sequences; both builders produce a balanced, complete map on a small fixed input (always-on, unlike `BuilderComparisonTest`) | 8 |

Core total: about 124 smoke tests, covering roughly 1,900 of the 4,027 gap lines directly.

### Core allowlist candidates

| Type / area | Lines | Reason |
|---|---|---|
| `Compression.Internal.LZ4.Engine.LL32.*` | 853, all zero | 32-bit code path; not executed by a 64-bit test host. This alone explains Compression's 46% |
| `Compatibility/*` (`AsyncDisposableAdapter`, ...) | 17 | polyfills for old TFMs; `codecov.yml` already ignores the folder |
| `Trimming/CodeKeeper` and every `*CodeKeeper*` (Core 6/44; Interception 0/198; Rpc 0/48; Fusion 0/26; CommandR 0/19; MemoryPack 0/23) | 358 | written to be seen by the trimmer, not to run. **Verify with the owner**; if there is a way to invoke them safely, one test per assembly would cover all of it |
| `Errors` classes (Core 41/121, Rpc 43/94, CommandR 3/33, Interception 8/23) | - | exception factories; each is covered when its throwing path is. Not a target on their own |
| `IgnoreJsonCoverageAttribute`, `SerializationFeatures`, `MessagePackData`, `ByteDecoder`, `ComputeServiceExt`, `WebSocketExt`, `NullValue`, `InterceptionInstruments`, `ProxyMethodRef` | 1-2 each | one-line members; noise |
| `Reflection.*ET` (`CreateConstructorDelegateET`, `CreateGetterET`, `CreateSetterET`) | 53 | expression-tree fallbacks used when IL emit is unavailable; decide with the owner whether a forced-fallback test is wanted |
| `ExpressionExt` (C 0/33) | 33 | candidate for a test rather than the allowlist if it is public API in use; check usages first |

---

## ActualLab.Interception -> `ActualLab.Interception.Tests`

Spot-check result: **yes, the generated file is the cause.** Assembly rate 0.535 splits as

| Part | Covered / lines | Rate |
|---|---|---|
| `ArgumentList-Generated.cs` (T4 output: `ArgumentListG1..G10`, `ArgumentListS1..S10`) | 4,508 / 8,976 | 50.2% |
| `Trimming/` code keepers | 0 / 198 | 0% |
| everything else | 1,213 / 1,525 | **79.5%** |

`codecov.yml` already ignores `ArgumentList-Generated.cs`; the local analyzer should do the same,
and the Interception target is set on the 1,525 hand-written lines.

| Batch | Types | Content | Est. tests |
|---|---|---|---|
| I1 | `ArgumentListG7..G10`, `ArgumentListS4..S10` (B-, generated) | **no per-type tests.** Extend the existing `ArgumentListTest` theory so it runs every arity 0..10 in both the generic and the simple form (get/set by index, `Equals`, `GetHashCode`, `Read`/`Write` through `ArgumentListReader`/`Writer`). One data source, about 22 rows | 1 theory |
| I2 | `TypedFactoryInterceptor`, `TextArgumentListSerializer`, `TextArgumentListSerializerNP` (unnamed, check rate), remaining hand-written gaps from `methods.tsv` | to be listed from `methods.tsv` once the generated file is excluded | ~6 |

Allowlist: `ArgumentListCodeKeeper`, `ProxyCodeKeeper` (see the code-keeper row above).

---

## ActualLab.Rpc -> `ActualLab.Rpc.Tests`

Already 81%. Gaps are small and mostly internal plumbing.

| Batch | Types (class, covered/lines) | Content | Est. tests |
|---|---|---|---|
| R1 | `RpcStreamTransport` (B- 6/95, named) | a stream-as-transport round trip over the in-memory host; the largest real Rpc gap | 3 |
| R2 | `RpcHeadersExt` (B- 31/115), `RpcRefAddress` (B- 16/63), `LegacyName` (B- 7/18), `RpcPeerConnectionKindExt` (B- 5/20), `RpcPeerStopModeExt` (C 0/6), `RpcFrameDelayerFactories` (B- 4/9), `RpcNoWait` (B- 2/19) | pure functions: header add/replace/find; address parse/format; legacy-name version matching; enum helpers; `RpcNoWait` serializes through the matrix | 12 |
| R3 | `RpcInboundInvalidCallTypeCall` (B- 1/9), `RpcCallHandler` (C 0/5), `RpcCallLogger` (B- 3/11) | inbound call with an unknown call type id is rejected with the documented error; logger emits at the configured level | 3 |
| R4 | `RpcByteMessageSerializerV5Compact`, `...V4Compact` (B- 81/171 each) | **not a new test**: expected to rise once the conformance suite runs `msgpack6c` on every scenario and the smoke subset runs `msgpack5c`. Re-measure after phase 6, then list what is left | 0 |

Allowlist: `RpcProxyCodeKeeperExtension`, `Errors`, `RpcServiceBuilderSettings` (3 lines),
`RpcPeerInternalServices` (internal accessor bag).

---

## ActualLab.CommandR -> `ActualLab.Core.Tests/CommandR`

Already 79%.

| Batch | Types | Content | Est. tests |
|---|---|---|---|
| M1 | `OperationEvent` (B- 24/54), `CommanderExt` (B- 4/12), `CommandHandler` (B- 3/7), `PreparedCommandHandler` (C 0/4) | event construction, uuid/delay rules, serialization; `Run`/`Call`/`Start` overloads agree; an `IPreparedCommand` has `Prepare` called before its handler | 7 |

Allowlist: `CommanderProxyCodeKeeperExtension`, `Errors`.

---

## ActualLab.Fusion -> `ActualLab.Fusion.Tests`

| Batch | Types (class, covered/lines) | Content | Est. tests |
|---|---|---|---|
| F1 UI | `UICommander` (C 0/47), `UIAction` (C 0/17), `UIActionResult` (C 0/20), `UIActionFailureTracker` (C 0/59), `UIActionTracker` (B- 23/60) | run a command through `UICommander` on the in-memory Fusion host: result recorded, tracker's `LastAction`/`LastResult` update, failure tracker collects and clears errors. The largest untested public area of Fusion | 8 |
| F2 Parameter comparers (`Blazor/` folder of ActualLab.Fusion) | `ByIdParameterComparer`, `ByIdAndVersion...`, `ByUuid...`, `ByUuidAndVersion...`, `ByVersion...`, `ByNone...`, `ByRef...` (all C, 2-16 lines), `ParameterComparerAttribute`, `ParameterComparisonModeExt` | one theory: (comparer, old, new, expected equal). Pure logic, no renderer. Note the memory entry about these being constructed reflectively under trimming | 1 theory, ~20 rows |
| F3 Session and state helpers | `SessionCommandExt` (C 0/12), `SessionExt` (B- 5/12), `ConsistencyStateExt` (C 0/12), `ComputedSourceExt` (B- 7/15), `StateFactoryExt` (B- 35/100), `StateOptions` (B-), `ComputedStateImpl` (B-) | default-session replacement in commands; each `NewMutable`/`NewComputed` overload produces a working state; consistency-state predicates | 10 |
| F4 Diagnostics and client | `FusionMonitor` (B- 36/152, named), `RpcPeerState` (B- 1/16), `SharedRemoteComputedCache` (C 0/7), `RpcDisabledException` (C), `ComputedRef` (C 0/11), `SkipComputedRegistration` (B-) | monitor counts accesses/registrations over one reporting period with `TestClock`; peer-state `ToString`/`IsConnected` mapping | 6 |

Allowlist: `FusionProxyCodeKeeperExtension`, `FusionComponentAttribute` (1 line), `ComputeServiceExt` (1 line).

---

## Lower priority (listed, not scheduled)

| Assembly | Rate | Zero-coverage public types | Position |
|---|---|---|---|
| ActualLab.Fusion.Blazor | 25% | 19: `CircuitHub`, `ComponentInfo`, `ParameterComparerProvider`, `FusionComponentBase`, `ComputedStateComponent*`, `RenderModeHelper`, `JSRuntimeInfo`, `FusionBlazorBuilder`, ... | Cheap, no renderer needed: `ComponentInfo` + `ParameterComparerProvider` (reflection over a sample component type, 101 lines), `FusionBlazorBuilder` registration. The component base classes need a renderer; the repo has no bUnit reference, so they go to the allowlist unless the owner wants bUnit added (**decision D11**) |
| ActualLab.Fusion.Blazor.Authentication | 0.6% | all | same decision |
| ActualLab.Fusion.Server | 67% | 10: `SymbolModelBinder`, `MomentModelBinder`, `TypeRefModelBinder`, `SimpleModelBinderProvider`, `HttpRequestExt`, `EndpointRouteBuilderExt`, `RenderModeController`, `ControllerFilter` | One batch of ~8 tests with `DefaultHttpContext` (binders, `HttpRequestExt`), in the style `Server/*AuditRegressionTest` already uses |
| ActualLab.Fusion.EntityFramework | 74% | 5 C, 11 B- | list from `public_types.tsv` when the batch starts; MariaDB/SqlServer paths were down during the run, so part of the gap is environment |
| ActualLab.Core.Legacy | 57% | - | maintenance; nothing planned |
| ActualLab.Redis | 71% | - | nothing planned beyond the existing tests |
| ActualLab.Plugins, ActualLab.RestEase, `*.Ext.*`, `*.NetFx` | - | - | deprioritized by the brief |

---

## Order and totals

1. C10 (one theory, 7 type converters) and I1 (one theory, 11 generated types) and F2 (one theory, 9 comparers): three files remove 27 types from the list.
2. C2, C1, C3 (largest real Core gaps), then F1.
3. C4-C9, C11, R1-R3, M1, F3, F4.
4. Re-run coverage, then decide the lower-priority table with the owner.

About 210 smoke tests in total. Targets after the pass (hand-written code, allowlist excluded):
Core >= 75% (66.3% today; 69.6% once the 853 LL32 lines are excluded), Interception >= 80% on hand-written
lines, Rpc and CommandR hold >= 80%, Fusion >= 78%, and **no class-C public type outside the allowlist**
in these five assemblies.

Defects found while writing these go to `docs/plans/test-restructuring/defects-found.md` (plan section 8.5).
