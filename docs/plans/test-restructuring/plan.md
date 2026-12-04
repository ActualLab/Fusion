# Test-suite restructuring plan (final, converged between navigator and driver)

## Executive summary

**What changes**

1. **Projects.** `ActualLab.Tests` splits into `ActualLab.Core.Tests`, `ActualLab.Interception.Tests`
   (with the generator tests), `ActualLab.Rpc.Tests` and a small `ActualLab.Redis.Tests`;
   `ActualLab.Fusion.Tests` stays and receives the Fusion/EF tests that sit in `ActualLab.Tests`
   today. A new non-test library `ActualLab.Tests.Common` holds bases, hosts, test services and the
   format policy. `ActualLab.Plugins` tests are deleted. Moved files keep their namespaces, so test
   names do not change.
2. **RPC formats.** The duplication is per transport, not per format: the same scenarios are written
   separately for in-memory, WebSocket, HTTP and loopback/local. They become one conformance suite
   with five thin transport classes. Fast mode runs it on `msgpack6`, `msgpack6c`, `json5`; full
   mode and CI on every format. Every other format gets a 4-scenario in-memory smoke subset in every
   mode. All other tests run on one default format, `msgpack6` (the library default and ActualChat's
   server default), switchable with `--test-rpc-format` / `ActualLab_Tests_RpcFormat`. A trial run
   with that default broke nothing.
3. **Backbone.** `RpcTestHost` (transport is an option) and `FusionTestHost` (DB, operations, auth,
   key-value store are opt-in). The four existing base classes become adapters over them, so
   existing test classes compile unchanged when the hosts land.
4. **Categories.** Typed markers: `Smoke`, `TimeSensitive`, `Slow`, `Stress` (probabilistic),
   `Performance`, `RequiresDb/Redis/Node`, `Regression`. Enforced by a guard test per project and a
   timing gate that lists unmarked slow tests. A new `quick` mode skips `Slow` and `Stress`.
5. **Coverage gaps.** About 210 smoke tests in folder-sized batches (`coverage-gaps.md`), for the
   public types of Core, Interception, Rpc, CommandR and Fusion that have zero or low coverage.
6. **Nothing is lost.** A committed manifest of every baseline test case; a mapping file in which
   each case is `same`, `moved`, `split`, `full-only` or `deleted: reason`; outcome parity; a
   covered-method parity gate (measured noise: 1 method of 5,504); an assertion-count gate for
   edited tests. Regression tests move verbatim and are never merged or edited.

**Phases** (suite green at every commit)

| # | Phase | Entry evidence |
|---|---|---|
| 0 | Baseline manifest, coverage, flake list | net48 test list (E6), case counts per mode (E7) |
| 1 | Categories, timing gate, `quick` mode, concurrent phase-B slices, port-allocation fix, `rpc` scope fix, zero-test guard | xunit trait spike (E8), analyzer excludes generated code (E15) |
| 2 | Extract `ActualLab.Tests.Common` | - |
| 3 | Project split, Plugins tests deleted | three-slice concurrency trial (E13) |
| 4 | Hosts; DB becomes opt-in; silent DB skips become reported skips | - |
| 5 | Default format `msgpack6` + switch | done: E5 green |
| 6 | RPC conformance suite replaces the per-transport copies | - |
| 7 | Coverage-gap smoke tests | - |
| 8 | Timing and flake triage | flake isolation data (E14) |
| 9 | Structure pass over existing tests (arrange/act/assert, host helpers) | owner decision D8 |
| 10 | Cleanup, final README | - |

**Targets**

| | Today | Target |
|---|---|---|
| `fast` wall time, excluding build | 761 s (12.7 min); 90% of it is the two sequential time-sensitive slices | <= 8.5 min after phase 1, <= 6 min after phase 3 |
| `quick` | - | <= 3 min |
| `full` | 17.5 min | no number committed until benchmarks run in their own phase |
| Line coverage | Core 66%, Interception 54% (80% of hand-written code), Rpc 81%, CommandR 79%, Fusion 76% | Core >= 75%, Interception >= 80% hand-written, Rpc and CommandR >= 80%, Fusion >= 78%; no zero-coverage public type outside an explicit allowlist |

**Decisions needed from the owner** (details in section 11)

| # | Decision | Recommendation |
|---|---|---|
| D1 | CommandR tests: all in Core.Tests, or operation/EF ones to Fusion.Tests | split |
| D2 | MemoryPack pass of RPC + Fusion tests after the default changes | manual pre-release step |
| D3 | Fast mode stops running non-core formats over real sockets (full mode and CI keep them) | accept |
| D4 | Reported skips for unavailable DBs: trait + runner filter, or `Xunit.SkippableFact` | trait + filter |
| D5 | Rename `ActualLab.Tests` to `ActualLab.Core.Tests` | yes |
| D6 | Separate `ActualLab.Redis.Tests` | yes |
| D7 | `quick` mode | yes |
| D8 | Structure pass over existing tests, although CODING_STYLE says not to sweep the suite | yes, as a declared exception, regression tests excluded |
| D9 | Time-sensitive slices of different projects run concurrently | yes |
| D10 | Default `msgpack6`; fast conformance set `msgpack6`, `msgpack6c`, `json5` | yes |
| D11 | bUnit for Blazor component base classes (Blazor is 25% covered) | no; test the renderer-free parts |
| D12 | 8 perf tests that are hard-skipped today: `FullRunOnly` or a `Manual` category | `FullRunOnly` |
| D13 | Full mode runs benchmarks in their own phase | yes |
| D14 | `RpcStreamRealTimeTest` (161 s): fast mode runs 2 of its 4 `ackPeriod` values | yes (-75 s) |

Companion file: `tmp/pair/fable/coverage-gaps.md`. Sections 1-11 are the design; 12-14 the data.

---

Sources of the facts below: my own reads of the base classes, csproj files, build target and
`RpcTestFormats`; three read-only Sonnet inventory scans (regex-based, so per-class counts are
approximate to within a few methods). Nothing was built or run.

---

## 1. Current state

### 1.1 Size

| Project | Test methods (attribute lines) | Notes |
|---|---|---|
| `tests/ActualLab.Tests` | ~1,215 | of which `Rpc/` 317, `Serialization/` 98, `Audit/` 86, `Time/` 76, `Compression/` 75, `Async/` 73, `Reflection/` 69, `Collections/` 73, `CommandR/` 62 |
| `tests/ActualLab.Fusion.Tests` | ~497 | root 292, `Rpc/` 50, `Authentication/` 27 (66 runs through 6 derived classes), `TypeScriptRpc/` 21 |

Suite-wide: 1,565 `[Fact]`, 108 `[Theory]`, 34 `[FullRunOnly*]`, 8 `[FlakyFact]` (all in `Time/`),
9 `[SkipOnGitHubFact]` (Redis), 6 hard `Skip=` (4 perf, 1 manual Redis, 1 manual serialization).

### 1.2 Source dependency order (matters for the project split)

`Core <- Interception <- Rpc <- CommandR <- Fusion <- {Fusion.EntityFramework, Serialization.MemoryPack, Serialization.NewtonsoftJson, Serialization.NerdbankMessagePack}`.

Two consequences:

- **CommandR depends on Rpc**, and the three serializer packages **depend on Fusion**. A "Core tests"
  project that covers CommandR and the serializer packages references Fusion transitively. The
  split is therefore by subject, not by a clean reference graph.
- `ActualLab.Testing` (in `src/`, a published package) references only Core. RPC or Fusion hosts
  cannot move there without making the package depend on Rpc.Server, Fusion, EF.

### 1.3 Inventory by folder: `tests/ActualLab.Tests`

Base: `TB` = `TestBase`. `TS` = member of the exclusive `TimeSensitiveTests` collection.

| Folder | Methods | Tests which assembly | Bases / fixtures | Notes |
|---|---|---|---|---|
| (root files) | 25 | Core (Option, Result, LazySlim, RetryPolicy, Transiency), 1 helper test | TB | `CoreRemainingAuditRegressionTest` (14, own non-parallel collection) is a regression bundle |
| Api | 19 | Core | TB | |
| Async | 73 | Core | TB, `AsyncLockTestBase` | 9 classes TS |
| Audit | 86 | **mixed**: Core 28, Rpc 17, Fusion 9, Fusion.EF 22, Testing+RestEase 10 | none, `CommandRTestBase` | all regression bundles; 5 of the 10 files test Fusion/EF, not Core |
| Benchmarks | 1 (skipped) | Fusion | TB | `PerformanceTests` collection |
| Caching | 3 | Core | `BenchmarkTestBase` | 1 FullRunOnly |
| Channels | 8 | Core | TB | all TS |
| Collections (+Legacy) | 73 | Core, Core.Legacy | TB / none | 1 FullRunOnly benchmark |
| CommandR | 62 | CommandR; **Fusion operations + Fusion.EF** in `DbOperationTest`, `Operation*Test` | `CommandRTestBase` (calls `AddFusion()`, optional Sqlite) | `CommandRExecutionAuditTest` is a regression bundle |
| Comparison, Conversion, DependencyInjection, IO, Mathematics, Net, OS, Platform, Scalability, Security, Text, Versioning, Concurrency, Pooling | ~95 | Core | TB / none | scattered TS; 9 FullRunOnly benchmarks in Text/Pooling/Scalability |
| Compliance | 31 | Core | none | |
| Compression | 75 | Core codecs (56) + **Rpc** frame codec / compression mode (11) | `ByteEncoderTestBase` | |
| Diagnostics | 6 | Core 3, **Fusion.EF 1, Fusion+Rpc metrics 2** | | |
| Generators | 29 | ActualLab.Generators (proxy 10, serialization roots 15), Core id generator 3, 1 FullRunOnly | none | 3 files compiled out on net4x |
| Interception | 35 | Interception | none | 7 FullRunOnly benchmarks; 1 regression bundle |
| Plugins | 16 | ActualLab.Plugins | | **to be deleted** |
| Redis | 9 (+1 manual) | ActualLab.Redis | `RedisTestBase` | needs Redis at 127.0.0.1; `SkipOnGitHubFact` |
| Reflection | 69 | Core | TB | 3 small non-default collections |
| RestEase | 15 | RestEase | `RpcTestBase` (for the web host), none | legacy |
| Rpc | 317 | Rpc, Rpc.Server | `RpcLocalTestBase` 31 classes, `RpcTestBase` 16, TB/none 19 | see 1.5 |
| Serialization | 98 | Core serialization + the 3 serializer packages | TB, `GoldenSerializationTestBase` | `ExceptionInfoTest` references an EF type |
| Testing | 4 | ActualLab.Testing | | 1 regression bundle |
| Time | 76 | Core | TB | 10 of 14 classes TS; all 8 `FlakyFact`s |

### 1.4 Inventory by theme: `tests/ActualLab.Fusion.Tests`

`FTB` = `FusionTestBase` (36 classes), `SFTB` = `SimpleFusionTestBase` (36 classes).

| Theme | Classes | Base | Needs |
|---|---|---|---|
| Computed core, state, invalidation, consolidation | ~35 | mostly SFTB; several TB/plain with hand-built `ServiceCollection` | in-memory RPC only; 13 classes TS |
| Fusion over RPC (`Rpc/`) | 10 | SFTB | in-memory RPC; 9 TS; reconnection ones use a random connection disruptor |
| Client/cache/UI models (`KeyValue*`, `Screenshot*`, `*TimeModel*`, `ComputedSynchronizerTest`) | ~10 | FTB | Kestrel host; DB created but unused |
| Operations / EF (`Db*`, `Operation*`, `OperationEvents/`, `Extensions/`) | ~17 | FTB with per-DB derived classes | Sqlite, optionally PostgreSQL/MariaDB/SqlServer, Redis or Npgsql log watcher |
| Auth / session | ~11 | FTB (6 per-DB derived classes x 11 tests), TB, plain | DB, Kestrel |
| MeshRpc | 4 | FTB (unused; they build their own `MeshHostSet` of `WebApplication`s) | Kestrel x N; net6+ only |
| TypeScriptRpc | 3 | `RpcTestBase` / plain | Node + npm; net10+ for the generator test |
| Blazor, Server, Serialization, Internal, Audit, Testing | ~17 | mostly plain | `Server/` uses AutoFixture + Moq |

Regression bundles here: `Audit/FusionStateContractAuditTest`, `Blazor/FusionBlazorCoreAuditRegressionTest`,
`Extensions/Fusion{Extensions,ServiceBoundary}AuditRegressionTest`, `Internal/PersistenceProviderAuditRegressionTest`,
`Server/Fusion{SessionBoundary,Web}AuditRegressionTest`, plus single-issue classes
(`PreciseInvalidationDeadlockTest`, `InvalidationWhileComputingTest`, `OperationLogReaderGapTest`,
`DistributedInvalidationRecoveryDbTest`, `OperationCompletionPollingDbTest`).

### 1.5 Traits and collections in use

| Marker | Where | Meaning today |
|---|---|---|
| `Collection(TimeSensitiveTests)` + `Trait(Category, TimeSensitiveTests)` | 72 classes (45 in ActualLab.Tests, 27 in Fusion.Tests) | exclusive, sequential (phase B of the build target) |
| `Trait(Category, Rpc)` | on `RpcTestBase`, `RpcLocalTestBase` (inherited, so it also tags every FTB/SFTB Fusion test and `RestEaseTest`) + 8 classes | defines the `rpc` group inside ActualLab.Tests |
| `Trait(Category, Smoke)` | 3 methods | pre-publish smoke run |
| `Collection/Trait PerformanceTests` | 2 classes | excluded from phase A |
| `FullRunOnlyFact/Theory` | 34 methods | skipped unless `ActualLab_FullTestRun=1` |
| small private collections | `RuntimeCodegen`, `TypeRefCollection`, `TypeSerializerCollection`, `CommanderActivityTests`, `CoreRemainingAuditCollection` | mutual exclusion around process-global state |

Nothing marks: slow-but-deterministic tests, probabilistic/stress tests, external-service needs
(DB tests pass silently through `if (MustSkip()) return;` in ~37 places), or regression tests.

---

## 2. What is wrong with the current backbone

Verified by reading `TestBase.cs`, `RpcTestBase.cs`, `RpcWebHost.cs`, `RpcLocalTestBase.cs`,
`FusionTestBase.cs`, `SimpleFusionTestBase.cs`, `CommandRTestBase.cs`, `RedisTestBase.cs`.

1. **Two parallel hierarchies with different contracts.** `RpcTestBase` (Kestrel, separate server
   and client containers, hook `ConfigureServices(IServiceCollection, bool isClient)`) and
   `RpcLocalTestBase` (in-memory `RpcTestClient`, one container, hook
   `ConfigureServices(ServiceCollection)` + `CreateServices(configure)`). A test cannot change
   transport without being rewritten, which is why transport variation exists only as
   `RpcHttpBasicTest : RpcWebSocketTest`.
2. **Names mislead.** "Local" in `RpcLocalTestBase` means in-memory transport; "Local" in
   `RpcLocalConnectionTest` means `RpcPeerConnectionKind.Local`. "Simple" in `SimpleFusionTestBase`
   means "in-memory RPC, no DB".
3. **`FusionTestBase` always builds the whole EF + auth + key-value + operation-log stack and
   drops/creates a database for every test method**, under a process-wide static `AsyncLock`.
   About 16 of its 36 classes never touch the DB (`ComputedInterceptorTest`, `SimplestProviderTest`,
   `ComputedTestTest`, `FusionTimeTest`, `TimerTest`, the 4 MeshRpc classes, the time/screenshot/
   key-value client tests, `ComputedSynchronizerTest`).
4. **Silent skips.** DB tests on an unavailable DB return early and are reported as passed.
5. **A random pick decides what a test covers.** On PostgreSQL, `FusionTestBase` chooses the Redis
   or the Npgsql operation-log watcher by `RandomShared.Next() % 2`.
6. **The same logging block is copied four times** (`RpcTestBase`, `RpcLocalTestBase`,
   `CommandRTestBase`, `RedisTestBase`), with slightly different filters.
7. **Per-test boilerplate** (counts from the scan of `Rpc/`): `await using var services = CreateServices();` 117x;
   `GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend)` 70x;
   `await ResetClientServices(); await using var _ = await WebHost.Serve();` 33x; the
   `if (isClient) AddClient<I>() else AddServer<I, Impl>()` branch copied in 12 classes;
   `AssertNoCalls(peer, Out)` 56x.
8. **Option flags are mutable properties set in constructors**, so they are per class; a test that
   needs a different format mutates `WireFormat` and calls `ResetClientServices()`.
9. **Default wire format is `mempack6c`** (`msgpack6c` on .NET Framework), while the library default
   is `msgpack6` and the owner wants MessagePack as the main test format.
10. **Port allocation is bind-to-0, release, rebind** (`WebTestHelpers.GetUnusedTcpPort`). The fast-mode
    run produced a clash (`RestEaseTest.PostFromPath`: "Failed to bind to address
    http://127.0.0.1:63309: address already in use"). Fix in section 13.2.
11. **`RpcWebHost` copies the server `IServiceCollection` into a second container**, so singletons
    exist twice (app container and web-host container). Tests reach for `Services` or `WebServices`
    depending on which copy they need. Not changing this in the restructuring (too risky), but the
    new host API should name the two explicitly.
12. Sonnet-reported, not verified by me: `SimpleFusionTestBase` tests never dispose the providers
    they create; `FusionTestBase.InitializeAsync` does not call the base one; on a build agent,
    classes pinned to Sqlite without a `MustSkip` guard run with no DB and no started hosted services.

---

## 3. RPC format matrix

### 3.1 How it works today

- `RpcTestFormats` (in `tests/ActualLab.Tests/Rpc/`) has `CoreMatrix` (7 keys: `json5`, `njson5`,
  `json5np`, `msgpack6c`, `msgpack6ck`, `mempack6c`, `nmsgpack6c`) and `FullMatrix` (18 keys). The
  full one is used when `ActualLab_FullTestRun=1` **or on a build agent**. `Catalog` (32 formats on
  net8+, including LZ4 variants) is registered in every test container regardless of mode.
- Only 7 theories use the matrix: `RpcBasicTest.{BasicTest, StreamTest}` (`All`),
  `RpcBasicTest.PolymorphTest` (`NoNP`), `RpcWebSocketTest.{BasicTest, PolymorphTest, StreamInputTest}`
  (`NoNP`), `RpcWebSocketTest.StreamTest` (`NoNPWithReconnectFlag`). `RpcHttpBasicTest` inherits the
  four WebSocket ones.
- Further format lists are hard-coded as `InlineData`: 5 theories in `RpcBasicTest`,
  `RpcStreamBatchTypeTest`, `Rpc/RpcFrameCodecTest`, `TypeScriptRpcE2ETest` (9 theories x
  `json5`/`msgpack6`/`msgpack6c`), `RpcWebSocketPerformanceTest`.
- Three classes loop over `Catalog` inside the test body (size-limit tests).
- There are no per-format derived classes. So the duplication the owner describes is not
  "classes copied per format". It is (a) the **same scenarios copied per transport**, each with
  its own format theory, and (b) a 7-format default matrix where 2 would do.

Case counts (scan-derived): `RpcBasicTest` 50 default / 82 full; `RpcWebSocketTest` 37 / 77;
`RpcHttpBasicTest` 37 / 77. The matrix accounts for roughly 100 of the ~465 default RPC cases.

### 3.2 The duplicated scenarios

| Scenario | In-memory (`RpcBasicTest`) | WebSocket (`RpcWebSocketTest`) | HTTP/2 (`RpcHttpBasicTest`) | Loopback / Local (`RpcLocalConnectionTestBase` x2) |
|---|---|---|---|---|
| Basic call (`Div`, null arg, error) | theory `All` | theory `NoNP` + `BasicTest_Json5` fact | inherited | fact |
| Polymorphic args/results | theory `NoNP` | theory `NoNP` | inherited | fact |
| Stream out | theory `All` | theory `NoNPWithReconnectFlag` + `StreamTest_Json5` fact | inherited | - |
| Stream in | - | theory `NoNP` | inherited | - |
| Command | fact | fact | inherited | - |
| NoWait | fact | fact | inherited | - |
| Delay / cancellation | fact | fact | inherited | - |
| Perf (`FullRunOnly`) | 2 theories | separate class | separate class (inherits) | 3 theories |

### 3.3 Target design

**One conformance suite, one place for the format policy, one switch for the default format.**

`RpcTestFormats` (moves to the shared test library, section 5):

```csharp
public static class RpcTestFormats
{
    // ActualLab_Tests_RpcFormat, else "msgpack6". The format of every test that isn't a format test.
    public static string Default { get; }
    // fast: msgpack6 + msgpack6c + json5. full / build agent: every key of Extra as well.
    public static TheoryData<string> Conformance { get; }
    // Every catalog key that isn't one of those three - never empty, same in every mode.
    public static TheoryData<string> Extra { get; }
    public static ImmutableList<RpcWireFormat> Catalog { get; }   // unchanged
}
```

Suite layout (in `ActualLab.Rpc.Tests/Conformance/`):

```
RpcConformanceTestBase(RpcTestTransport transport)         abstract; all scenarios, each
                                                          [Theory, MemberData(Conformance)]
  RpcInMemoryConformanceTest      (RpcTestClient channel pair)
  RpcWebSocketConformanceTest     (Kestrel + WebSocket)
  RpcHttpConformanceTest          (Kestrel + HTTP/2; net5+)
  RpcLoopbackConformanceTest      (ConnectionKind.Loopback)
  RpcLocalConformanceTest         (ConnectionKind.Local)
RpcFormatSmokeTest                in-memory only; [Theory, MemberData(Extra)]:
                                  BasicCall, Polymorph (or the expected NP failure), Stream, StreamInput
```

Scenarios of the base (each written once, AAA, against the host abstraction of section 4):
`BasicCall`, `Multicall`, `Command`, `NoWait`, `Delay`, `Cancellation`, `Polymorph` (asserts the
documented failure for `*np` keys instead of excluding them), `NonPolymorph`, `Stream`,
`StreamWithoutReconnect`, `StreamInput`, `StreamItemSerializationFailure`, `EndpointNotFound`.
Scenarios that only make sense on one transport (`StreamLagTest`, `StreamDebugTest`,
`UnsupportedFormatTest*`, tracing/metrics facts of `RpcBasicTest`) stay as ordinary single-format
tests in their current classes.

Why these three formats (evidence, not preference):

- `msgpack6` is the library default (`RpcDefaultWireFormats.DefaultFormat => MessagePackV6`) and
  what ActualChat servers and all DEBUG builds use
  (`ActualChat/src/dotnet/Core/Module/CoreModuleInitializer.cs`: `f.DefaultFormat = f["msgpack6"]`).
  So `Default` is `msgpack6`, not the compact one I proposed in draft 1.
- `msgpack6c` is what ActualChat release clients use (`msgpack6c-lz4f`, `msgpack6c-lz4` in WASM).
  It differs from `msgpack6` in the **message** serializer (`RpcByteMessageSerializerV5Compact` vs
  `RpcByteMessageSerializerV5`), not in the argument serializer. So "binary formats differ only by
  serializer" holds across MessagePack/MemoryPack/Nerdbank, but compact vs non-compact is a second
  axis, and both ends of it are production paths.
- `json5` is the text path with polymorphism; `json5np` (what ActualChat also registers, for
  TypeScript clients) differs only in rejecting polymorphic values, which `RpcFormatSmokeTest`
  asserts, and `TypeScriptRpcE2ETest` already runs `json5`, `msgpack6`, `msgpack6c` end to end.
- The two LZ4 variants ActualChat ships stay covered by `RpcCompressionTest` and the smoke subset.

Resulting matrix:

| Mode | Conformance suite | Smoke subset |
|---|---|---|
| fast | 5 transports x 3 formats x ~13 scenarios = ~195 cases | ~15 other formats x 4 scenarios, in-memory = ~60 cases |
| full / build agent | 5 transports x all formats x ~13 scenarios | same |

Why the smoke subset runs in every mode: it is in-memory, so it costs milliseconds per case, and it
keeps MemoryPack, Newtonsoft, Nerdbank, v5, non-compact and keyed formats exercised on every run.
It also avoids an empty theory (xunit 2 fails a theory that has no data rows).

Everything else:

- `RpcTestBase` / `RpcLocalTestBase` (and so every Fusion test) initialize `WireFormat` from
  `RpcTestFormats.Default`. The `#if NETFRAMEWORK` default goes away: `msgpack6` runs on net4x.
- **Hosts stay per test.** The timing data shows host startup is not the cost: `RpcWebSocketTest.BasicTest`
  takes 187 ms per case including Kestrel start, `PolymorphTest` 100 ms. The cost is
  `StreamInputTest`: 6.6 s per case (100 calls, each frame delayed by `Task.Delay(1)`, which is
  ~15 ms on Windows), 16 formats x 2 transports = 221 of the 261 summed seconds of
  `RpcWebSocketTest` + `RpcHttpBasicTest`. The conformance `StreamInput` scenario uses lengths
  `0, 1, 2, 10, 99` instead of `0..99`; the old loop stays as one `[Slow]` single-format test.
- The build target gets `--test-rpc-format <key>`, which sets `ActualLab_Tests_RpcFormat` for the
  child `dotnet test` processes. `Run-Tests.cmd rpc fast --test-rpc-format mempack6c` re-runs the
  whole RPC project on MemoryPack.
- Tests that are about a specific format (size limits, NP behavior, golden files, the Newtonsoft
  backend-only gate, compression, `TypeScriptRpcE2ETest`) keep pinning their formats explicitly and
  ignore the switch.

### 3.4 What changes in coverage, stated plainly

- Fast mode stops running `njson5`, `json5np`, `mempack6c`, `msgpack6ck`, `nmsgpack6c` **over real
  WebSocket and HTTP/2**; it runs them in-memory instead. Full mode and CI keep the whole cross
  product. This is a reduction of the fast mode, not of the suite.
- ~330 non-matrix RPC tests and all Fusion client tests move from `mempack6c` to `msgpack6`. The
  MemoryPack stream/argument serializers are then exercised only by the conformance and smoke
  suites, plus whatever is run with `--test-rpc-format mempack6c`.
- Changing the default may break tests whose types are MemoryPack-annotated but not
  MessagePack-annotated. That is a discovery step (evidence request E5), not a guess.

---

## 4. Backbone: standard hosts

Design rule: **hosts are objects, base classes are thin**. A host owns containers and lifetime and
is usable from a test class, a perf runner, or a benchmark. The existing base classes become
adapters over the hosts, so the ~120 existing test classes compile unchanged in the step that
introduces the hosts.

### 4.1 `RpcTestHost`

```csharp
public enum RpcTestTransport { InMemory, WebSocket, Http, Loopback, Local }

public sealed record RpcTestHostOptions {
    public RpcTestTransport Transport { get; init; } = RpcTestTransport.InMemory;
    public string WireFormat { get; init; } = RpcTestFormats.Default;
    public bool ExposeBackend { get; init; }
    public bool RequireReconnectProof { get; init; }
    public bool UseHttps { get; init; }
    public bool UseTestClock { get; init; }
    public Func<RpcFrameDelayer?>? FrameDelayerFactory { get; init; }
    public ImmutableHashSet<string> BackendOnlyFormatKeys { get; init; } = [];
    public TestLogOptions Log { get; init; } = TestLogOptions.Default;
}

public class RpcTestHost : IAsyncDisposable
{
    public RpcTestHost(ITestOutputHelper @out, RpcTestHostOptions? options = null);

    // Registration - replaces the copied if (isClient) ... else ... blocks
    public RpcTestHost AddService<TService, TImpl>(bool isBackend = false, bool withCommands = true);
    public RpcTestHost Configure(Action<IServiceCollection> configure);               // both sides
    public RpcTestHost ConfigureServer(Action<IServiceCollection> configure);
    public RpcTestHost ConfigureClient(Action<IServiceCollection> configure);

    public Task Start();                           // builds containers, starts hosted services, serves, connects
    public IServiceProvider ServerServices { get; }
    public IServiceProvider ClientServices { get; }   // same instance as ServerServices for InMemory/Loopback/Local
    public T Client<T>() where T : class;
    public RpcPeer ClientPeer { get; }
    public RpcPeer BackendClientPeer { get; }
    public RpcTestConnection Connection { get; }      // InMemory only: connect / disconnect / disrupt
    public Uri ServerUri { get; }                     // WebSocket / Http only
    public Task NewClient();                          // replaces ResetClientServices()
    public Task AssertNoCalls();                      // wraps TestHelpers.AssertNoCalls for both peers
}
```

Transport is a property of the host, so a test body is transport-independent unless it asks for
`Connection` or `ServerUri`. That is what makes the conformance suite one class.

### 4.2 `FusionTestHost`

```csharp
[Flags] public enum FusionTestFeatures { None = 0, Db = 1, Operations = 2 | Db, Auth = 4, KeyValueStore = 8, RemoteComputedCache = 16 }

public sealed record FusionTestHostOptions {
    public RpcTestHostOptions Rpc { get; init; } = new();
    public FusionTestFeatures Features { get; init; } = FusionTestFeatures.None;
    public FusionTestDbType DbType { get; init; } = FusionTestDbType.Sqlite;      // InMemory on build agents
    public OperationLogWatcherKind LogWatcher { get; init; } = OperationLogWatcherKind.Auto;  // FileSystem | Redis | Npgsql | None
    public DataFormat LogEntryFormat { get; init; }
}

public class FusionTestHost : RpcTestHost
{
    public FusionTestHost AddComputeService<TService, TImpl>(RpcServiceMode mode = RpcServiceMode.Default);
    public ValueTask<TestDbContext> CreateDbContext();
    public ICommander Commander { get; }
}
```

- The DB, auth, key-value and operation-log services are registered **only when the feature flag
  asks for them**, and the database is dropped/created only then. The static init lock stays, but
  covers only DB creation.
- `LogWatcher = Auto` resolves deterministically (Npgsql for PostgreSQL, Redis when the Redis
  feature is requested, FileSystem otherwise). Tests that need both watchers become two derived
  classes or a two-row theory instead of a coin flip.
- `MeshHostSet` stays as it is (it is a different topology), but the Mesh tests stop deriving from
  `FusionTestBase`.

### 4.3 Base classes after the change

| Base | Becomes | Kept for |
|---|---|---|
| `TestBase` | unchanged; gains `TestLog` helper that replaces the four logging blocks | everything |
| `RpcLocalTestBase` | adapter: `CreateServices(configure)` builds an in-memory `RpcTestHost` and returns its provider | 31 + 36 existing classes, unchanged source |
| `RpcTestBase` | adapter: `Services` / `ClientServices` / `WebHost` delegate to a WebSocket/Http `RpcTestHost` | 16 + 36 existing classes, unchanged source |
| `SimpleFusionTestBase`, `FusionTestBase` | adapters over `FusionTestHost`; `FusionTestBase` gets `protected virtual FusionTestFeatures Features => All` so existing classes behave as today, and DB-free classes override it to `None` in a later, per-class step | existing classes |
| new `RpcTestBase<THost>`-free style | new tests take `await using var host = await NewRpcHost(...)` / `NewFusionHost(...)` from `TestBase` extension helpers; no hook overrides | new tests and rewritten ones |

New-test shape (this is the boilerplate target):

```csharp
[Fact]
public async Task CounterShouldInvalidateOnIncrement()
{
    // arrange
    await using var host = await NewFusionHost(h => h.AddComputeService<ICounterService, CounterService>());
    var counters = host.Client<ICounterService>();

    // act
    var computed = await Computed.Capture(() => counters.Get("a"));
    await counters.Increment("a");

    // assert
    await computed.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(1));
}
```

### 4.4 Skips that are reported as skips

Replace `if (MustSkip()) return;` with a discovery-time skip so the TRX says "skipped": the DB-typed
derived classes get a class-level marker (`[RequiresDb(FusionTestDbType.PostgreSql)]`, section 6)
and the build target excludes unavailable ones by filter; inside the host, starting against an
unavailable DB throws with a clear message instead of returning. **[decision D4]**: alternatively
add `Xunit.SkippableFact` and call `Skip.IfNot(...)` in `InitializeAsync`, which also reports
skips in IDE runs; it adds a package and changes ~60 attributes.

---

## 5. Target layout

### 5.1 Projects

```
tests/
  ActualLab.Tests.Common/          NEW library (IsTestProject=false, not packable)
  ActualLab.Core.Tests/            was ActualLab.Tests, minus what moves out
  ActualLab.Interception.Tests/    NEW
  ActualLab.Rpc.Tests/             NEW
  ActualLab.Redis.Tests/           NEW (small)
  ActualLab.Fusion.Tests/          stays; receives the Fusion/EF tests now sitting in ActualLab.Tests
  ActualLab.Fusion.Tests.{BenchmarkRunner,PerformanceTestRunner,RpcPerformanceTestRunner}   stay
```

Reference graph: every test project references `ActualLab.Tests.Common` (and `src/ActualLab.Testing`
through it). No test project references another test project, except the two perf runners, which
reference `ActualLab.Fusion.Tests` (today) and `ActualLab.Rpc.Tests` (`RpcPerformanceTestRunner`
subclasses `RpcWebSocketPerformanceTest`).

Namespaces: **moved files keep their current namespaces** (`ActualLab.Tests.Rpc`, ...), with
`<RootNamespace>ActualLab.Tests</RootNamespace>` in the new projects. Reason: fully-qualified test
names stay identical, which turns the "nothing lost" gate for the move phases into a set-equality
check (section 7). A namespace rename can be a separate mechanical commit later, or never.

### 5.2 Where each current folder goes

| Current location | Target project |
|---|---|
| `ActualLab.Tests`: Api, Async, Caching, Channels, Collections(+Legacy), Comparison, Compliance, Concurrency, Conversion, DependencyInjection, IO, Mathematics, Net, OS, Platform, Pooling, Reflection, Scalability, Security, Text, Time, Versioning, Testing, root files | Core.Tests |
| Serialization (incl. Golden) | Core.Tests |
| Compression: `ByteEncoder*`, `LZ4*`, `Zstd*`, `SelectingByteCodec*` | Core.Tests |
| Compression: `RpcCompressionModeTest`, `RpcFrameCodecTest` | Rpc.Tests |
| CommandR: pure commander tests (`BasicTest`, `HandlerFilterTest`, `LocalCommandTest`, `ServiceCallTest`, `ServiceTypeResolverTest`, `CommanderWithoutRpcTest`, `BackendCommandGateTest`, `Command{ActivityPayload,LogRedaction,Metrics}Test`, `CommandRExecutionAuditTest`) | Core.Tests **[decision D1]** |
| CommandR: `DbOperationTest`, `Operation{Completion,EventDelay,InvalidationCalls}Test` | Fusion.Tests (`Operations/`) **[decision D1]** |
| RestEase | Core.Tests (uses `RpcTestBase` from Common only for its web host) |
| Generators: `UlidUuidGeneratorTest` | Core.Tests |
| Generators: `Proxy*`, `SerializationRootsGeneratorTest`; Interception | Interception.Tests |
| Rpc | Rpc.Tests |
| Redis | Redis.Tests |
| Plugins | **deleted** (explicit entry in the deletion list) |
| Benchmarks (`BenchmarkTest`, a Fusion perf test) | Fusion.Tests |
| Audit: `CoreAuditRegressionTest`, `ConvenienceOverloadContracts`, `SupportingProjectsAuditRegressionTest` | Core.Tests |
| Audit: `RpcHandshakeAuditTest`, `RpcWebSocketServerNetFxAuditTest` | Rpc.Tests |
| Audit: `Fusion{,Services}AuditRegressionTest`, `Persistence{,Lifecycle}AuditRegressionTest`, `ShardCacheGrowthAuditRegressionTest` | Fusion.Tests |
| Diagnostics: `FusionEntityFrameworkInstrumentsTest`, `MetricInstrumentContractTest` | Fusion.Tests |
| Diagnostics: `AssemblyExtTest`, `SamplerTest` | Core.Tests |
| Helpers: `TestBase`, `TestHelpers`, `RpcTestBase`, `RpcWebHost`, `RpcLocalTestBase`, `RpcTestFormats`, `Rpc/Services/*`, `SwitchableRpcTestClient`, `ParkingReconnectDelayer`, `BenchmarkTestBase`, `SkipOnGitHubFact`, `TypeScriptRunner`, `SerializationTestInitializer`, `GoldenSerializationTestBase`, `Compatibility/MemoryPack.Attributes.cs` | Tests.Common |
| `ActualLab.Fusion.Tests`: everything | stays; Fusion-specific infrastructure (`FusionTestBase`, `FusionTestHost`, `DbModel/`, `Services/`) stays in the project |

Three classes with the same name `EnumerableExtTest` and two named `RpcFrameCodecTest` exist in
different namespaces; they keep their namespaces, so no clash.

### 5.3 .NET Framework

- Every test project keeps the multitargeting list from `tests/Directory.Build.props`; the per-TFM
  `Compile Remove` items move with their files (generator tests to Interception.Tests; `Authentication`,
  `Blazor`, `MeshRpc`, `TypeScriptRpc` stay in Fusion.Tests).
- `ActualLab.Tests.Common` carries the OWIN branch of `RpcWebHost` and the `Rpc.Server.NetFx` /
  `Fusion.Server.NetFx` references that `ActualLab.Tests` has today.
- CI builds only the latest TFM, so the net48 safety net is manual: a `--list-tests` diff on
  `net48` before/after every move phase (evidence request E6). No new NetFx tests, no NetFx
  rewrites; the conformance suite must compile on net48 (HTTP transport class is `#if NET5_0_OR_GREATER`,
  as `RpcHttpBasicTest` is today).

### 5.4 Things that break mechanically on the split (checklist)

- `tests/Directory.Build.props` line 157: `<Using Include="MemoryPack" Condition="'$(MSBuildProjectName)' == 'ActualLab.Tests' or ...">` is keyed on project names.
- `<Using Include="ActualLab.Tests.TestHelpers" Static="True" />` requires every test project to reference Common.
- `RpcWebHost` gets `GetType().Assembly` as the controller assembly: `RestEaseController` must be in the same assembly as `RestEaseTest`.
- `[ModuleInitializer]` in `SerializationTestInitializer` runs when its module is first used; once it lives in Common, every test project needs a one-line module initializer that calls it (Fusion.Tests already has this shim).
- `ActualLab.Fusion.sln`, the `.CI.slnf` if one is added, `build/Run-SmokeTests.ps1` (hard-coded two project paths), `build/Program.cs` (`test` and `coverage` targets), `Run-Tests.cmd`, `tests/README.md`, `.claude/skills/test`, `codecov.yml` (ignores `tests`; no change), `RpcPerformanceTestRunner.csproj`.
- `xunit.runner.json` and `Startup.cs` (Xunit.DependencyInjection) must exist in every test project.
- Source generators: Common needs the `ActualLab.Generators` analyzer reference and `MemoryPack.Generator` for the shared test services.

---

## 6. Categorization

### 6.1 Scheme

One trait key, `Category`, multiple values per test allowed. Typed attributes (in
`src/ActualLab.Testing`, implemented with one xunit `ITraitAttribute` discoverer) instead of string
literals:

| Attribute | Trait value | Meaning | Default handling |
|---|---|---|---|
| (none) | - | fast, deterministic, in-process | always runs |
| `[Smoke]` | `Smoke` | curated pre-publish subset | always |
| `[TimeSensitive]` + `[Collection(nameof(TimeSensitiveTests))]` | `TimeSensitiveTests` (value kept) | asserts wall-clock timing or reads process-global meters | exclusive phase B |
| `[Slow]` | `Slow` | deterministic but long: >= 5 s measured in a fast-mode run (section 12.3 lists the classes) | runs in fast and full; skipped in `quick` |
| `[Stress]` | `Stress` | probabilistic: random schedules, connection disruptors, `Parallel.For` races, retry-until loops | runs in fast and full; skipped in `quick` |
| `[Performance]` (implied by `FullRunOnlyFact/Theory`) | `Performance` | benchmark-style, asserts nothing or only throughput | full mode only |
| `[RequiresDb(type)]` | `RequiresDb`, `RequiresDb.PostgreSql`, ... | needs an external DB server (Sqlite and InMemory need nothing) | excluded by the build target when the probe fails |
| `[RequiresRedis]` | `RequiresRedis` | needs Redis | same |
| `[RequiresNode]` | `RequiresNode` | needs Node + `npm ci` in `ts/` | same |
| `[Regression]` | `Regression` | pins a specific past defect | always; never merged or deleted by this project |

`TimeSensitive` cannot fold the `[Collection]` into the attribute (xunit 2 discovers collections
by the sealed `CollectionAttribute`), so the pair stays; a guard test enforces that they always
appear together.

`FullRunOnlyFact/Theory` stay as the mechanism (skip at discovery) and additionally implement the
trait, so `Category=Performance` filters work. **[needs a 10-minute spike]**: confirm xunit 2.9
picks up `ITraitAttribute` on a `FactAttribute` subclass; otherwise add `[Performance]` next to
each of the 34 uses.

### 6.2 "Every test is categorized" - how it is enforced

The absence of a marker is itself a category (fast and deterministic), so the rule to enforce is
"nothing heavy, timing-dependent, probabilistic or externally dependent is unmarked":

1. **Guard test per project** (`TestCategorizationTest`, reflection over the test assembly):
   `TimeSensitiveTests` collection <=> trait; `FullRunOnly*` => `Performance`; a class deriving from
   a DB-typed base with a server DB type => `RequiresDb`; class name matching
   `*Regression*|*Audit*` => `Regression`; `[Fact(Skip=...)]` with "Performance"/"Benchmark" is
   rejected (must be `FullRunOnly*`).
2. **Timing gate in the build target**: after a run, parse the TRX files and list every test above
   the `Slow` threshold that carries neither `Slow`, `Stress`, `Performance` nor `TimeSensitiveTests`.
   Printed as a warning in fast mode; a failure in a dedicated `test-audit` target.
3. **Stress marking is manual**, seeded from the inventory (classes using `ConnectionDisruptor`,
   `Random`, `Parallel.For`, `Task.Run` fan-out) and from the flake list of evidence request E3.

### 6.3 Build target and README

Groups become projects: `core`, `interception`, `rpc`, `redis`, `fusion`, `all`.

- Phase A (parallel processes): each project with `Category!=TimeSensitiveTests&Category!=Performance`.
- Phase B: each project's `Category=TimeSensitiveTests` slice. Sequential inside a project (the
  collection disables parallelization); **the project slices run concurrently with each other**
  once evidence request E10 shows that is stable (section 12.2).
- Modes: `quick` (new: also excludes `Slow` and `Stress`), `fast` (default, as today), `full`
  (as today: `ActualLab_FullTestRun=1`).
- New options: `--test-rpc-format <key>`; `--test-filter <expr>` (ANDed with the group filter).
- External services: the target probes Redis/PostgreSQL/MariaDB/SqlServer/Node once and adds
  `Category!=RequiresX` for the missing ones, printing what it excluded.
- The `Category=Rpc` trait is removed from the base classes once the `rpc` group is a project.
- `coverage` target: run per project with a merged cobertura output (today it runs `dotnet test`
  on the solution).
- `tests/README.md` is rewritten around: projects, categories table, modes, format switch, DB and
  Redis expectations, "how to write a test" (host snippets from 4.3), and the conformance suite.

---

## 7. Migration strategy

### 7.1 Gates

**G1. Test-case manifest.** From the baseline TRX files: one row per test case =
`project, fully-qualified name including theory arguments, outcome, duration`. Kept in
`docs/plans/test-restructuring/baseline-manifest.tsv` (committed, so the proof is reviewable).

**G2. Mapping file** `docs/plans/test-restructuring/mapping.tsv`. Every baseline row must resolve to
exactly one of:

- `same` - a case with the identical fully-qualified name exists in the new suite (any project);
- `moved -> <new FQN>` - renamed or consolidated; the target must exist in the new manifest;
- `full-only -> <new FQN>` - still exists, but only in full mode (the format-matrix reduction);
- `deleted: <reason>` - only for `ActualLab.Plugins` tests and benchmark facts replaced by nothing
  (none planned).

A script (`build/Compare-TestManifest.ps1`, removed at the end) checks this after every phase and
fails on any unresolved baseline row. For the pure-move phases the mapping file is empty and the
check is plain set equality.

**G3. Outcome parity.** Same pass/fail/skip outcome per case as the baseline, in fast and full
mode, except rows listed as known-flaky from evidence request E3.

**G4. Coverage parity** (only after the phases that change test bodies: 4, 5, 6, 9): per-assembly line
rate must not drop by more than 0.01 (measured noise between the two baseline runs is <= 0.006),
and the set of covered methods must not lose a method that was covered in **both** baseline runs
(the two runs differ by one method of 5,504, `Computed.PruneDependants`, which is exempt). Lost
methods are reviewed one by one; each gets a test or an explanation in the mapping file.

**G5. net48 list parity** for the move phases (E6).

**G6. Assertion parity** (phase 9 and phase 6): a script counts assertion calls per test method
(`.Should()`, `Assert.*`, `AssertNoCalls`, `ComputedTest.When`) before and after. For an edited
test the count must be equal; for a split, the old count must equal the sum over the new tests.
A lower count fails the gate; a higher one is listed for review. It is a syntactic check: it
catches a dropped assertion, not a weakened one, so the diff of every phase-9 commit is still
reviewed by a second model with the instruction to compare assertion arguments.

### 7.2 Phases (each phase is one or more commits; the suite is green at every commit)

| # | Phase | What changes | Gates |
|---|---|---|---|
| 0 | Baseline | manifest, coverage x2, flake runs, net48 list, timing table. No repo change except the two files under `docs/plans/test-restructuring/` | - |
| 1 | Categories, timing gate, `quick` mode | add the attributes and the discoverer to `src/ActualLab.Testing`; mark classes (Regression, Requires*, Performance, and Slow/Stress from section 12.3); guard tests; TRX timing gate, `quick` mode, `--test-filter`, concurrent phase-B slices in the build target. Touches no test body and moves no file | G1 equality + the new guard tests, G3 |
| 2 | Extract `ActualLab.Tests.Common` | helper files move (git mv, namespaces unchanged); `ActualLab.Fusion.Tests` and the perf runners reference Common instead of `ActualLab.Tests` | G1 equality, G3, G5 |
| 3 | Project split | one commit per new project: Interception.Tests, Rpc.Tests, Redis.Tests; then misplaced Fusion/EF tests to Fusion.Tests; then delete Plugins tests; then rename `ActualLab.Tests` -> `ActualLab.Core.Tests`. Build target groups, sln, smoke script, README updated in the same commits | G1 equality (minus the Plugins deletion list), G3, G5 |
| 4 | Hosts | add `RpcTestHost`, `FusionTestHost`, `TestLog`; re-base the four base classes on them without touching test classes; then per-class commits: DB-free `FusionTestBase` classes opt out of the DB, Mesh tests drop the base, the random watcher pick becomes explicit, silent skips become reported skips | G1 equality, G3, G4, timing diff |
| 5 | Default format switch | `RpcTestFormats.Default` + env switch + `--test-rpc-format`; default becomes `msgpack6`; fix or pin the tests that break (list from E5) | G1 equality, G3, G4; one extra full run with `--test-rpc-format mempack6c` to show the old default still passes |
| 6 | RPC conformance suite | add the suite and `RpcFormatSmokeTest`; delete the duplicated methods from `RpcBasicTest`, `RpcWebSocketTest`, `RpcHttpBasicTest`, `RpcLocalConnectionTestBase` with one mapping row per removed case | G2, G3, G4 (ActualLab.Rpc and the three serializer assemblies) |
| 7 | Coverage gaps | smoke tests for uncovered public API, by namespace folder (section 8) | new tests only; coverage must rise |
| 8 | Timing triage | the per-class actions of section 12.3; a class leaves the exclusive collection only with 20 consecutive green parallel runs as evidence | G1, G3 x repeated runs |
| 9 | Structure pass (recommended option of D8) | explicit, one commit per folder, every non-`Regression` class: (a) setup moves to host helpers; (b) bodies get `// arrange / act / assert` sections where that is a pure reordering; (c) a test that asserts several unrelated things is split only when the split is mechanical (no shared mutable state between the parts). Tests that interleave act and assert by design (state-machine walks such as `SimplestProviderTest.BasicTest`) get section comments per step and are not split | G1 with `split -> FQN1; FQN2; ...` rows, G3, G4, **G6** |
| 10 | Cleanup | remove `Category=Rpc`, the manifest script, dead helpers (`Compatibility/ActionContextExt`, `ControllerExt`, `DbModel/IHasKey` if confirmed unused); final README | G1, G3 |

Ordering rationale: phase 1 is the cheapest visible win (a `quick` mode, a shorter phase B and a
list of unmarked slow tests) and risks nothing, so it goes first. Phases 2-3 are file moves with
an exact equality gate and remove the cross-project coupling. Phases 4-6 change behavior and each has the
coverage gate. Phase 7 comes after the hosts exist, so new tests are written once in the target
style.

### 7.3 Rules that protect regression tests

- A class or method marked `[Regression]` is moved verbatim. It is never merged into another test,
  never parameterized, and its assertions are not edited in phases 1-10.
- Consolidation (phase 6) touches only the four classes listed there. Any other deletion needs a
  mapping row and a reviewer.
- The structure pass (phase 9) skips `[Regression]` classes entirely.
- Per-line coverage parity for the targets of regression tests is **not** added. Reason: a
  regression test moved verbatim, with unchanged outcome (G3) and the method-level coverage gate
  (G4), cannot lose lines unless its fixture changed; phase 4 is the only phase that changes
  fixtures under regression tests, and there the right check is narrower and cheaper: for each
  `[Regression]` class, the set of covered lines **in the methods it covered at baseline** when
  the class is run alone, before and after phase 4. That is one extra coverage run per regression
  class (about 25 classes, seconds each), done once.
- `InterceptionAuditRegressionTest.ArgumentListInvokerMustSupportValueTypeTargets` re-launches its
  own test assembly through `dotnet vstest <assembly> --Tests:<name>` about 25 times (62 s). It
  depends on the assembly path and its own test name, so it must be re-verified by hand after the
  move to Interception.Tests.

---

## 8. Coverage-gap phase

### 8.1 Inputs

1. Cobertura from the baseline (merged across projects), per assembly / class / method.
2. The public surface: `docs/api-index-full.md` lists public types per namespace; a Roslyn pass
   (`roslynk` if connected, else the regex list already in `tmp/pair/fable/types_*.txt`) gives
   public types and public methods per source file.
3. A static "never named in any test" list, already produced: `tmp/pair/fable/unref_<assembly>.txt`.
   Preliminary numbers (top-level public types whose name does not occur anywhere under `tests/`):

| Assembly | Public types | Never named in tests |
|---|---|---|
| ActualLab.Core | 502 | 271 |
| ActualLab.Rpc | 177 | 62 |
| ActualLab.Fusion | 179 | 98 |
| ActualLab.CommandR | 62 | 33 |
| ActualLab.Interception | 70 | 44 (36 are generated `ArgumentList*` variants) |
| ActualLab.Fusion.EntityFramework | 86 | 56 |

   This over-reports: extension classes (`*Ext`) are used without being named, and interfaces are
   exercised through implementations. It is a candidate list, to be intersected with coverage.

### 8.2 Classification (per public type)

| Class | Definition | Action |
|---|---|---|
| A | named in a test and line rate >= 50% | none |
| B | line rate > 0 but never named in a test ("implicit only") | smoke test if in a priority assembly and line rate < 50%; otherwise list only |
| C | line rate = 0 | smoke test, or an entry in the allowlist with a reason |

For `*Ext` classes the unit is the public method, not the type: methods with zero hits.

### 8.3 Priorities

1. `ActualLab.Core` (the stated focus): by namespace folder. Largest candidate groups from the
   static list: Serialization (41), Collections (36), Async (23), Resilience (19), Time (17),
   Text (14), Compatibility (14, deprioritized - `codecov.yml` already ignores it), Conversion (12),
   DependencyInjection (11), Caching (10).
2. `ActualLab.Rpc`, `ActualLab.CommandR`, `ActualLab.Interception`.
3. `ActualLab.Fusion`, `ActualLab.Fusion.EntityFramework`, `ActualLab.Fusion.Server`, `ActualLab.Fusion.Blazor`.

Deprioritized (listed in the report, no tests written unless trivial): `ActualLab.Plugins`
(being deleted), `ActualLab.RestEase`, `ActualLab.Fusion.Ext.*`, `*.NetFx`, `Compatibility/`
folders, generated `ArgumentList*` variants, `ActualLab.Rpc.TypeScript.Generator`.

### 8.4 Cheap wins to do first

- **Serialization surface theory**: one `[Theory]` over a sample value of every public
  serializable Core type (`Symbol`, `ByteString`, `FilePath`, `TypeRef`, `CpuTimestamp`, `HostId`,
  `Box<T>`, `SanitizedString`, `Session`, ...) through `AssertPassesThroughAllSerializers`. That
  covers most of the ~30 `*MessagePackFormatter` / `*JsonConverter` / `*TypeConverter` candidates
  with one file.
- **Chaos makers, requirements, converters, id generators**: small pure types with no tests at
  all; one test class per folder.
- **Extension-method sweeps**: one `XxxExtTest` per `*Ext` class with zero-hit methods.

### 8.5 Process and exit criteria

- Work in batches of one namespace folder; one commit per batch; new tests follow
  CODING_STYLE (AAA, `Should` naming, AwesomeAssertions), unmarked category, no hosts unless the
  type needs one, each under ~50 ms.
- A test must assert behavior (a return value, a state change, an exception), not only call the
  member.
- If a smoke test exposes a defect, the test is committed with `Skip = "Defect: <one line>"` and
  the defect goes into `docs/plans/test-restructuring/defects-found.md` (type, member, repro,
  expected vs actual), which is handed to the owner at the end of every batch. Nothing is skipped
  without an entry there. Fixing `src/` is out of scope unless the owner says otherwise.
- Exit: every public type of Core, Interception, Rpc, CommandR, Fusion is class A, or class B with
  line rate >= 50%, or on `docs/plans/test-restructuring/coverage-allowlist.md` with a reason.
  Per-assembly numeric targets are set after the baseline numbers arrive **[needs data]**.

---

## 9. Reuse

### 9.1 Existing abstractions to reuse (not to duplicate)

| Need | Existing type | Location |
|---|---|---|
| In-memory RPC transport with connect/disconnect | `RpcTestClient`, `RpcTestConnection`, `RpcTestClientOptions`, `RpcBuilderExt.AddTestClient` | `src/ActualLab.Rpc/Testing` |
| Kestrel / OWIN test host, free port, self-signed cert | `TestWebHostBase`, `ITestWebHost`, `WebTestHelpers` | `src/ActualLab.Testing/Web` |
| RPC web host | `RpcWebHost` | tests (moves to Common; `RpcTestHost` wraps it, does not replace it) |
| Format registration | `RpcWireFormatConfiguration`, `RpcWireFormatResolver`, `RpcDefaultWireFormats`, `Rpc{MemoryPack,NewtonsoftJson,Nerdbank}WireFormats`, `RpcWireFormat.WithCompression` | `src/ActualLab.Rpc`, serializer packages |
| Serializer round-trip matrix | `SerializationTestExt.AssertPassesThroughAllSerializers`, `TestSerializer` | `src/ActualLab.Testing` |
| Run-mode and environment detection | `TestRunnerInfo` (`IsFullRun`, `IsBuildAgent`), `FullRunOnlyFact/Theory` | `src/ActualLab.Testing` |
| Exclusive collections | `TimeSensitiveTests`, `PerformanceTests` | `src/ActualLab.Testing/Collections` |
| Waiting for a reactive condition | `ComputedTest.When` | `src/ActualLab.Fusion/Testing` |
| Test clock | `TestClock`, `MomentClockSet` | `ActualLab.Time.Testing` |
| Log capture | `CapturingLogger`, `CapturingLoggerProvider` | `src/ActualLab.Testing/Logging` |
| Channel pairs | `TestChannelPair`, `ChannelTestExt` | `src/ActualLab.Testing/Channels` |
| Call/object leak assertions, delays | `TestHelpers.AssertNoCalls`, `AssertNoObjects`, `Delay` | tests (moves to Common) |
| Mesh topology | `MeshHostSet`, `MeshHost`, `MeshMap` | `tests/ActualLab.Fusion.Tests/MeshRpc/Infrastructure` |
| Async locks, disposables in hosts | `AsyncLock`, `AsyncDisposable.New`, `LazySlim<T>` | `ActualLab.Core` |
| Fault injection for stress tests | `ChaosMaker` family | `ActualLab.Core/Resilience` (currently untested itself) |

No existing fit was found for: a transport-independent RPC test host (the two base classes are the
closest and are what the host is extracted from); typed category attributes; a TRX manifest
comparer.

### 9.2 Placement of new components

| New component | Useful elsewhere? | Options | Recommendation |
|---|---|---|---|
| Category attributes (`[Slow]`, `[Stress]`, `[Regression]`, `[RequiresDb]`, ...), their discoverer, `TestCategories` constants | Yes - ActualChat and the samples categorize tests too | (a) `src/ActualLab.Testing` (b) `tests/ActualLab.Tests.Common` | **(a) shared.** No new dependencies; sits next to `FullRunOnly` and the collections |
| `TestLog` (the logging setup now copied four times) | Yes | (a) `src/ActualLab.Testing` (already references `Xunit.DependencyInjection.Logging`) (b) Common | **(a) shared** |
| `RpcTestHost`, `RpcTestHostOptions`, `RpcTestTransport` | Possibly - a user testing RPC services wants exactly this | (a) `src/ActualLab.Testing`: would add references to Rpc, Rpc.Server, Rpc.Server.NetFx to a published package that references only Core today (b) a new published package `ActualLab.Rpc.Testing` (c) `tests/ActualLab.Tests.Common` | **(c) local now**, shaped so that promotion to (b) is a file move: no dependency on `RpcTestFormats` or on test services inside the host; formats are passed in. Promoting is a packaging decision for the owner |
| `FusionTestHost` | Less - it is bound to `TestDbContext`, the test KV store copy, five DB providers | (a) shared package (b) `tests/ActualLab.Fusion.Tests` | **(b) local** |
| `RpcTestFormats` (format sets, default switch) | No - repo-specific policy | Common | **Common** |
| Conformance scenarios | No | `ActualLab.Rpc.Tests` | local |
| Manifest comparer script | No, temporary | `build/` | local, deleted in phase 10 |
| Discovery-time DB/Redis probing (`FusionTestDbTypeExt.IsAvailable`, generalized to Redis and Node) | Yes, small | (a) `src/ActualLab.Testing` as `TestServiceProbe` (b) Common | **(a) shared** if kept dependency-free (TCP connect only); else (b) |

---

## 10. Evidence requests

All evidence is now either received or attached to a phase as an entry gate (see the phase table
in the executive summary): E6, E7 -> phase 0; E8, E15 -> phase 1; E13 -> phase 3; E14 -> phase 8.
E5 is done: with `DefaultWireFormat = "msgpack6"`, `rpc` fast ran 347 passed / 0 failed and `fusion`
fast failed only on the known `ReconnectMatrix(F3)` flake, so the switch needs no test fixes.
Original list, in short: E1 per-test durations, E2 per-class/collection wall time and
phase totals, E3 failures and flakes over repeated runs, E4 coverage twice (noise floor) in a
per-method shape, E5 a trial run with the default format switched to `msgpack6`, E6 net48
`--list-tests`, E7 theory-case counts per class in both modes, E8 two xunit spikes, E10 concurrent
phase-B trial, E11 a fast-mode timing TSV.

---

## 11. Open decisions for the owner

| # | Decision | Recommendation |
|---|---|---|
| D1 | CommandR tests: all in Core.Tests (as briefed), or split so that the operation/EF ones go to Fusion.Tests | split; `CommandRTestBase` calls `AddFusion()` and 4 of its classes test Fusion operations |
| D2 | After the default switches to `msgpack6`: is a MemoryPack pass of the RPC + Fusion projects part of full mode, a manual pre-release step, or dropped | manual pre-release step via `--test-rpc-format mempack6c`, documented in the README |
| D3 | Fast mode drops non-core formats over real WebSocket/HTTP (kept in full mode and CI) | accept; this is the reduction the brief asks for |
| D4 | Reported skips: trait + build-target filter, or `Xunit.SkippableFact` | trait + filter first; add SkippableFact only if IDE runs matter |
| D5 | Rename `ActualLab.Tests` to `ActualLab.Core.Tests` | yes, as the last commit of phase 3 |
| D6 | Separate `ActualLab.Redis.Tests` project | yes (9 tests, own external dependency) |
| D7 | New `quick` mode that skips `Slow` and `Stress` | yes |
| D8 | Structure of existing tests: (a) explicit per-folder structure pass with assertion-parity gate (phase 9), excluding regression tests; (b) only new and consolidated tests follow AAA | (a). It contradicts the letter of CODING_STYLE ("don't sweep through the suite"), so the owner has to say that this project is the exception |
| D9 | Phase-B slices of different projects run concurrently | yes, if E10 is green |
| D11 | bUnit for `ActualLab.Fusion.Blazor` component base classes (25% covered, "tested via apps" per `codecov.yml`) | no; test the renderer-free parts (`ComponentInfo`, `ParameterComparerProvider`, comparers), allowlist the rest |
| D12 | Skipped perf facts (`Fact(Skip="Performance")`, 8 tests that no mode runs): convert to `FullRunOnly` so full mode runs them, or a `Manual` category | `FullRunOnly` |
| D13 | Full mode: benchmarks (`Performance`) run in their own phase after phase A instead of beside it | yes; it removes the starvation that failed `MultiChainCommandTest` and makes benchmark numbers meaningful |
| D14 | `RpcStreamRealTimeTest` runs `ackPeriod` 1 and 3 in fast mode, all four in full mode | yes; saves ~75 s of the longest slice |
| D10 | Default single-format is `msgpack6` (library and ActualChat server default) and the fast conformance set is `msgpack6`, `msgpack6c`, `json5` | yes |

---

## 12. Timing findings (full-mode run 261203-140727, 17m28s wall)

Source: `tmp/testplan/full/tests.tsv`, `classes.tsv`. Durations in the parallel groups are
inflated by contention (benchmarks ran alongside), so they rank tests; they are not serial costs.

### 12.1 Where the wall time goes

| Slice | Wall | Summed test time | Critical path |
|---|---|---|---|
| phase A: core / rpc / fusion in parallel | ~245 s (max of 245, 225, 89) | 1,770 / 927 / 222 s | full mode: the `FullRunOnly` benchmark classes (`SpanExtBenchmarkTest` 242 s, `RpcHttpPerformanceTest` 223 s, `ProxyBenchmarkTest` 205 s) |
| phase B: core-ts | 415 s | 416 s | serial: RPC classes 255 s, Core classes 153 s, Redis 8 s |
| phase B: fusion-ts | ~330 s | 310 s | serial; 79 s of it is `TypeScriptRpcPerfTest` (full mode only) |

Phase B is about 71% of the wall time of this run, and more than that in fast mode, where the
benchmarks drop out of phase A. Draft 1's H1 was half right: the format matrix is not the cost
(confirmed), but neither is `FusionTestBase` DB creation (the whole `fusion` group is 89 s wall,
0.48 s per test on average). Making the DB lazy stays in the plan as correctness and hygiene, not
as a speed-up.

Inside phase B the time is concentrated: 52 tests of >= 5 s account for 552 of 726 s. The ~25
classes at the bottom of the list (`ConsolidationTest`, `TestClockTest`, `MomentTest`,
`ChannelPairTest`, `SimpleAsyncLockTest`, ...) sum to under 5 s, so moving them out of the
collection is hygiene and buys no time.

### 12.2 Targets

| Mode | Today | Target | How |
|---|---|---|---|
| `fast` (default) | ~14 min (owner's note; **fast-mode TSV requested, E11**) | **<= 7 min** wall excluding build | phase-B slices run concurrently per project: max(rpc-ts ~255 s, fusion-ts ~230 s, core-ts ~155 s) instead of their sum (~640 s); phase A unchanged (~100-120 s expected without benchmarks) |
| `quick` (new) | - | **<= 3 min** | as `fast`, minus `Slow` and `Stress`: removes ~550 s of the 726 s of phase-B test time and the long phase-A tests listed below |
| `full` | 17.5 min | <= 12 min | concurrent phase B; `StreamInput` fix (-200 s summed in rpc) |

These are estimates from one full-mode run. The concurrency assumption (three serial test
processes side by side on a 32-core machine do not disturb each other's wall-clock assertions) is
exactly what E10 tests; if it fails for a class, that class goes to a final, truly exclusive slice.

### 12.3 Per-class actions

Stay in the exclusive collection, additionally marked:

| Class (slice) | Time | Marker | Note |
|---|---|---|---|
| `Rpc.RpcStreamRealTimeTest` (core-ts) | 159 s | `Slow` | 4 theories x `ackPeriod` 1/2/3/5; `KeyFrameDetector` cases 16-25 s each. Candidate reduction for the owner: fast mode runs `ackPeriod` 1 and 3, full runs all four (mapping rows `full-only`); saves ~75 s |
| `ConcurrencyTest` (fusion-ts) | 75 s | `Stress` | three fixed-duration concurrency loops (41, 17, 17 s) |
| `Async.BatchProcessorTest` (core-ts) | 63 s | `Slow` | `EveryLoadBurstAfterIdleShouldScaleUpQuickly` 19 s |
| `Rpc.RpcKeepAliveTest` (core-ts) | 33 s | `Slow` | 4 tests x 7 s of real waiting |
| `Time.TimerSetTest` (core-ts) | 25 s | `Slow` | |
| `Rpc.RpcReconnectionTest` (core-ts) | 23 s | `Stress` | `ConcurrentTest` (known flaky), `ConcurrentStreamTest` use the random disruptor |
| `Rpc.FusionRpcReconnectionTest`, `FusionRpcCancellationTest.ConcurrentCancelTest` (fusion-ts) | 19 s, 7 s | `Stress` | |
| `OperationEvents.*EventTest.UpdateStrategyTest` (fusion-ts) | 3 x 9.3 s | `Slow` | |
| `Rpc.RpcHttpIdleTest`, `ScreenshotServiceTest.ReconnectTest`, `Rpc.RpcConnectTimeoutTest` | 12, 10, 12 s | `Slow` | |
| `Async.AsyncLock{,Set}Test.ConcurrentTest`, `Time.ConcurrentTimerSetTest.RandomTimerTest`, `Redis.RedisQueueTest.DistributionTest` | 6-8 s each | `Stress` | |
| `TypeScriptRpcPerfTest` (fusion-ts) | 79 s | already `FullRunOnly` | |

Phase A, unmarked today, to be marked:

| Test | Time (contended) | Marker |
|---|---|---|
| `Interception.InterceptionAuditRegressionTest.ArgumentListInvokerMustSupportValueTypeTargets` | 62 s | `Slow` + `Regression` (spawns ~25 `dotnet vstest` subprocesses) |
| `Collections.{RadixHeapSet,BinaryHeap}Test.RandomHeapTest`, `{Ref,}HashSetSlimTest.*CombinedTest`, `{Array,ArrayPool,RefArrayPool,Ring}BufferTest.CombinedTest` | 8-49 s each | `Stress` (randomized model tests) |
| `Scalability.ShardMapTest.BuilderComparisonTest` (4 cases) | 15-35 s each | `Slow` |
| `Time.RetryDelaySeqTest.RetryDelaySequenceCanBeUpTo1MLong`, `Text.ByteStringTest.Base64UrlEncodeDecodeTest`, `Compression.LZ4DictionaryTest` (2 tests), `Serialization.SerializationGoldenTest`, `Generators.ProxyGenerator*Test` (2 tests) | 10-23 s each | `Slow` |
| `Rpc.RpcBasicTest.CommandTest` | 16.6 s | `Slow` (waits for the 10 s run-timeout check) |
| `Rpc.RpcCompressionTest.ReconnectTest` (2 cases) | 11-12 s | `Slow` |
| `Rpc.Rpc{WebSocket,HttpBasic}Test.StreamInputTest` | 6.6 s x 32 cases | replaced in phase 6 (section 3.3) |
| `TypeScriptRpcE2ETest.StreamNoReconnect(json5)` | 26 s | `Slow` + `RequiresNode`; outlier against the other formats, worth a look |
| `MeshRpc.MeshInboundDisconnectTest.DroppedInboundCall...` | 10 s | `Slow` |

Whether the contended phase-A numbers stay above 5 s in a fast-mode run is unknown until E11; the
final marking uses that run.

Skips that are really perf tests and must become `FullRunOnly`/`Performance` (they are
`[Fact(Skip = ...)]` today, so they never run, not even in full mode): `Platform.TaskTest.GetResultBenchmark`,
`Benchmarks.BenchmarkTest.RunBenchmarks`, `Time.ConcurrentTimerSetTest.TimerPerformanceTest`,
`PerformanceTest_*.ComputedPerformanceTest` (5 classes). **[decision for the owner: these would
start running in full mode; the alternative is a `Manual` category that no mode runs.]**

### 12.4 The two failures

- `CommandR.BasicTest.MultiChainCommandTest` ("expected 3, found 2"): **timing-dependent, unmarked.**
  The command runs two handler chains concurrently; the test passes only if `Set` (no delay)
  finishes before `Inc` (500 ms `Task.Delay`) starts adding. It ran in phase A next to the
  benchmarks; `Set` was delayed by more than 500 ms (thread-pool starvation), so `Inc` ran first
  and `Set` overwrote its result. No shared state is involved (`CreateServices()` is per test).
  Classification: time-sensitive by construction. Phase-1 action: mark `TimeSensitive` (it then
  runs in the exclusive slice). Better fix, as a separate commit: replace the two delays with
  gates so the order is forced; that edits a test helper (`IncSetFailCommand` handlers in
  `MathService`), which is allowed because the test is not a regression test.
- `TypeScriptRpcE2ETest.ReconnectMatrix(cell: "F3")`: the known .NET 11 timing flake. Mark `Stress`
  + `RequiresNode`; goes on the G3 known-flaky list.


---

## 13. Draft 3: targets, flakes, port allocation

### 13.1 Targets, revised with E10 and E11 (supersedes 12.2)

Fast mode today: **761 s** = phase A ~75 s (core 38, rpc 64, fusion 75 in parallel) + phase B 686 s
(core-ts 416 + fusion-ts 270, sequential). Phase B is 90% of the run.

Phase-B content in the fast run, by target project: rpc-ts 256 s, fusion-ts 228 s, core-ts 153 s,
redis-ts 8 s.

| Step | Phase B wall | Total fast wall | Evidence |
|---|---|---|---|
| today | 686 s | 761 s | E11 |
| two existing slices run concurrently (build-target change only, phase 1) | 414 s | ~490 s | E10: 2 runs, 0 failures |
| after the project split: rpc-ts, fusion-ts, core-ts, redis-ts concurrently (phase 3) | ~256 s | ~335 s | needs E13 (three and four concurrent slices) |
| `RpcStreamRealTimeTest` runs `ackPeriod` 1 and 3 in fast mode (-75 s; owner decision) | ~228 s (fusion-ts becomes the longest) | ~305 s | arithmetic |

Targets: **`fast` <= 6 min** excluding build (<= 8.5 min already after phase 1); **`quick` <= 3 min**
(phase A ~75 s plus the phase-B remainder after removing `Slow`/`Stress`: the >= 5 s tests are 472 of
the 646 s of phase-B test time, so the longest remaining slice is under a minute).

`full`: no number committed. With D13 the benchmarks move to their own phase, which lengthens the run
but stops them from starving phase A; their uncontended duration is unknown until measured.

Fast-mode phase-A tests of >= 5 s (final `Slow`/`Stress` list for phase A; replaces the contended
numbers of 12.3): `InterceptionAuditRegressionTest.ArgumentListInvokerMustSupportValueTypeTargets` 34 s;
`RpcBasicTest.CommandTest` 16 s; `TypeScriptRpcE2ETest.StreamNoReconnect(json5)` 15 s;
`RpcCompressionTest.ReconnectTest` 12 s x 2 and `BothDirectionsTest` 5 s;
`MeshInboundDisconnectTest.DroppedInboundCall...` 10 s; `StreamInputTest` 6-7 s x 12 cases;
`ScreenshotServiceClientTest.BasicTest` 6 s; `RetryDelaySeqTest.RetryDelaySequenceCanBeUpTo1MLong` 6 s;
`RpcCallCancellationRaceTest` 6 s; `ComputedStaticTest.Test1` 5 s; `RunItemTasksTest.BasicTest` 5 s (all `Slow`);
`RadixHeapSetTest.RandomHeapTest` 11 s, `BinaryHeapTest.RandomHeapTest` 9 s, `RefHashSetSlimTest.CombinedTest` 8 s,
`HashSetSlimTest.*CombinedTest` 6-8 s (`Stress`). `ShardMapTest.BuilderComparisonTest` and the other
entries of 12.3 that are not in this list were slow only next to the benchmarks and stay unmarked.

### 13.2 Port allocation fix (restored)

Cause, as far as the code shows: `GetUnusedTcpPort` binds port 0, reads the port, releases it; the
host binds it later (on `Serve()`, and again after every restart, because `ServerUri` is fixed in
the constructor and reconnect tests rely on it staying the same). Port 0 hands out ports from the
OS dynamic range (63309 is in it), which is the same range the OS uses for outbound client sockets,
and several test processes run side by side.

Fix, in `src/ActualLab.Testing/Web/WebTestHelpers.cs` and `TestWebHostBase`:

1. Allocate from a band outside the dynamic range (for example 20000-45000), from a per-process
   starting offset derived from the process id plus an interlocked counter, verifying each candidate
   with a bind. Outbound sockets can no longer take the port in the window, and two test processes
   start from different offsets.
2. `TestWebHostBase.Serve()`: if the **first** start fails with address-in-use, pick a new port and
   retry (up to 3 times). `ServerUri` becomes settable until the first successful start; clients read
   it through lambdas, so they see the final value. Restarts keep the port, as today.

Phase: 1 (it is a flake fix independent of the restructuring). Gate: 20 consecutive fast-mode `rpc`
runs with no bind failure. A public-API note: `ITestWebHost.ServerUri` stays get-only.

### 13.3 Flake list

| # | Test | Seen | Cause | Action |
|---|---|---|---|---|
| 1 | `CommandR.BasicTest.MultiChainCommandTest` | full run, phase A | timing by construction: passes only if `Set` finishes inside `Inc`'s 500 ms delay. E12: 20/20 alone, 2/2 fast phase A; failed only beside benchmarks, so thread-pool starvation | replace the two delays with gates (order forced, no real time); until then mark `TimeSensitive`. Plus D13 |
| 2 | `TypeScriptRpcE2ETest.ReconnectMatrix(F3)`, `(F5)` | full run, cov1; 12 of 37 recorded F3 runs failed, F5 once | test bug (phase 8), not a product defect: the server invalidated the computed by a timer at 600 ms, and the TS cell captured it after a 50 ms delay + ~330 ms outage + reconnect + a fixed 200 ms sleep, i.e. with 20-70 ms to spare. A slower reconnect let the invalidation land first, so the capture legitimately recomputed (the .NET F4 cell documents exactly this). Every failed F3 run is ~0.6 s longer (one extra compute cycle); injecting 150 ms after the reconnect fails it 3/3 | `ReconnectMatrixTester.Invalidate(callKey)` added, `invalidationDelay` -1 disables the timer, and F3/F5 invalidate explicitly after their checks; passes with 500 ms injected; 20/20 |
| 3 | `TypeScriptRpcE2ETest.AutoReconnection(msgpack6c)` | cov1 (instrumented): 1 failure in 117 recorded runs of the theory | most likely the cause of item 12 (not confirmed for this run, its timing isn't recorded): the output (E14) shows the first captured `GetCounter` computed already inconsistent (value 100 was right) before any disconnect, with a single handshake and nothing in the scenario invalidating that key - which is what a concurrent `ComputedRegistry.InvalidateEverything()` does | fixed by item 12's fix; `[Stress]` (the reconnect family) stays |
| 4 | `BypassConsolidationTest.NestedCallsDontUseSource` | cov2 (instrumented, whole project at once) | test bug (phase 8): message was "expected ConsolidatingComputed<int>, but found <null>". Server computeds are weakly referenced (`MinCacheDuration` 0) and nothing held the ones `GetViaC0` created, so any GC before the `GetExisting` lookup collected them; instrumentation makes that GC likely. A forced GC reproduces it 3/3 | the test captures `GetViaC0`'s computed (`Capture(bypassConsolidation: true)`, the flag `Bypass()` sets) and forces a GC before the lookup; 20/20 |
| 5 | `Time.ConcurrentTimerSetTest.RandomTimerTest` | cov2 (instrumented) | randomized timer test with real-time tolerances; its class already uses `FlakyFact` retries on other methods | `Stress`; exempt under coverage instrumentation (coverage runs use `Category!=Stress` for pass/fail, still collecting coverage) |
| 6 | `RestEase.RestEaseTest.PostFromPath` | fast run | port clash | 13.2 |
| 7 | `Rpc.RpcHttpBasicTest.UnsupportedFormatTest_PeerStateMonitor` | fast run: `TimeoutException` after 10.1 s (48 ms normally) | product bug (phase 8): the first `RpcHttpClient` connect timed out because SocketsHttpHandler never flushed the HTTP/2 request headers (all 3 recorded failures); see defects-found.md | fixed in `fix: DuplexHttpContent flushes the HTTP/2 request headers`; 20/20 isolated passes |
| 8 | `Rpc.RpcReconnectionTest.ConcurrentTest` | not this session; owner's notes: ~1 in 3 even when exclusive | random disruptor against fixed timeouts | `Stress`; known-flaky list; candidate for a seeded disruptor so failures reproduce |
| 9 | testhost crash after all tests completed | not this session; owner's notes | teardown instability, unresolved | out of scope; the manifest gate treats a truncated TRX as a failed run, never as "tests removed" |
| 10 | `Rpc.RpcHttpReconnectTest.ConcurrentDuplexPostsNeedSeparateHttpClientsTest` | fast run 261203-164910: `TaskCanceledException` after 20 s waiting for response headers | product bug (phase 8): SocketsHttpHandler never flushes HTTP/2 headers of a request with content; `DuplexHttpContent` relied on an unrelated flush. Deterministic repro on an idle connection | fixed in `fix: DuplexHttpContent flushes the HTTP/2 request headers` + regression test; 20/20 |
| 11 | `Redis.RedisQueueTest.DistributionTest` | redis-ts / core-ts runs: 9992 of 10000 items (twice), or "writeTask.IsCompleted" false | test bug (phase 8): readers abandoned an in-flight `Dequeue` after 1 s of real time, so a process stall > 1 s either failed the "writers done" assertion or lost the item each abandoned call had popped (one per reader = 8). Rewriting it exposed a product bug: `Dequeue` ignored cancellation | test stops readers by cancellation after counting every item, 1 min deadline, per-run queue name; `fix: RedisQueue.Dequeue honors cancellation`; 20/20 |
| 12 | `TypeScriptRpcE2ETest.ReconnectMatrixBinary(F5, msgpack6c)` | fast run 261203-221558, phase A: `F5 computed should stay consistent across the reconnect`; 0 failures in ~350 runs alone, beside CPU burners, Rpc.Tests, other Fusion tests, frequent node GC and thread-pool hogs | test isolation bug (phase 8), not a product defect: `OperationLogReaderGapTest.ResolveFrontGapTest` finished 0.5 s into the cell's 1.1 s run, in the same process, and `DbOperationLogReader.ResolveFrontGap` calls `ComputedRegistry.InvalidateEverything()`, which is process-wide. It invalidated the e2e server's computed, the server dropped the call, and `$sys.Reconnect` reported it unknown - so the client invalidated it, as the .NET client would. `KeyValueStoreTest` calls `InvalidateEverything()` directly too. Reproduced 1/1 with an in-process `InvalidateEverything()` loop (0/1 without) | the tests that call it moved to dedicated classes in the exclusive `InvalidateEverythingTests` collection (`ActualLab.Fusion.Tests/InvalidateEverything`), and `TestCategorizationTest` finds such tests by IL and enforces the placement both ways; failed TS e2e scenarios print a client RPC trace, and the e2e server logs every call |

Rule for the migration gates: a test on this list may differ from the baseline outcome only in the
direction fail <-> pass, and a phase is re-run once before a failure of a listed test is investigated.
No test is added to the list without an entry here.

### 13.4 `rpc` scope runs no time-sensitive tests (existing defect, fix in phase 1)

Observed in the E5 run: `Run-Tests.cmd rpc` reports `rpc-ts: passed 0, skipped 0` in 1 s. The
phase-B filter for that scope is `Category=TimeSensitiveTests&Category=Rpc`, and it matches
nothing, although `Category=Rpc&Category!=TimeSensitiveTests` matches 365 tests, so the `Rpc`
trait itself is discovered. The cause is not established (the likely one is how the filter
evaluates two equality terms on the same multi-valued trait). Scope `all` is unaffected: it uses the
`core-ts` filter without the `Rpc` term. So today a developer running only the `rpc` scope skips
16 classes / ~256 s of RPC tests and sees a green result.

Fixes:

1. Phase 1: the `rpc` phase-B filter becomes
   `Category=TimeSensitiveTests&FullyQualifiedName~ActualLab.Tests.Rpc`, and the `core` one gets the
   negated term. Phase 3 replaces both with per-project slices, which removes the problem.
2. Phase 1: **a group that executes zero tests fails the run** (`TestGroupResult` with
   passed + failed + skipped = 0), unless the group is listed as allowed-empty (none are).
3. The manifest gate G1 is computed per scope as well as for `all`, so a scope that silently loses
   tests is caught.

## 14. Coverage summary (two fast-mode runs)

Total 69.4% (39,272 / 56,591 lines). Run-to-run noise: 1 covered method of 5,504; per-assembly rate
delta <= 0.006. So the method-set gate G4 is usable as designed.

- Core 66.3%: 853 of its 6,031 uncovered lines are the 32-bit LZ4 engine (`LL32`), unreachable on a
  64-bit host; without it 69.6%. Lowest folders: Pooling, UnitOptions (0%), Channels 27%, Concurrency 40%.
- Interception 53.5%: the T4-generated `ArgumentList-Generated.cs` is 8,976 of 10,699 lines at 50.2%;
  hand-written code is at 79.5%; code keepers 0/198. Targets exclude the generated file.
- Rpc 81.4%, CommandR 79.2%, Fusion 75.9% (largest untested area: `UI/`, 4 types at zero).
- Fusion.Blazor 25.2%, Blazor.Authentication 0.6%, Fusion.Server 66.8%: decision D11.
- All `*CodeKeeper*` classes are at or near zero in every assembly (358 lines): allowlist candidate, to confirm with the owner.

The work list, batches, allowlist and targets are in `coverage-gaps.md` (about 210 smoke tests).
