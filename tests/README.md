# Test suite: structure, groups, and run modes

## Test projects

| Project | Tests | Run-Tests scope |
|---|---|---|
| `ActualLab.Core.Tests` | `ActualLab.Core`, `CommandR`, `Core.Legacy`, the serializer packages, `RestEase`, `Testing`, id generators | `core` |
| `ActualLab.Interception.Tests` | `ActualLab.Interception` and the source generators (`ActualLab.Generators`) | `interception` |
| `ActualLab.Rpc.Tests` | `ActualLab.Rpc`, `ActualLab.Rpc.Server` | `rpc` |
| `ActualLab.Redis.Tests` | `ActualLab.Redis` (needs Redis at 127.0.0.1) | `redis` |
| `ActualLab.Fusion.Tests` | Fusion, Fusion.EntityFramework (+ providers), Fusion.Server, Fusion.Blazor, Ext, operations framework | `fusion` |
| `ActualLab.Fusion.Mesh.Tests` | `ActualLab.Fusion.Mesh`: mesh membership, sharding, RPC routing and rerouting scenarios | `mesh` |
| `ActualLab.Tests.Common` | not a test project: shared infrastructure (`TestBase`, `RpcTestBase`, `RpcLocalTestBase`, `RpcWebHost`, test RPC services, `CommanderTestBase`, `RpcTestFormats`, ...) referenced by every test project | - |
| `*.PerformanceTestRunner` / `*.BenchmarkRunner` | console runners, not part of `dotnet test` runs | - |

Test projects never reference each other; shared code goes to `ActualLab.Tests.Common`. Moved test files keep
their original `ActualLab.Tests.*` namespaces, so test names didn't change when `ActualLab.Tests` was split.

## Categories

Every test carries zero or more values of the `Category` trait. Use the typed attributes from
`ActualLab.Testing` (`TestCategories.cs`); no marker means "fast, deterministic, in-process":

| Attribute | `Category` value | Use it for | Effect |
|---|---|---|---|
| `[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]` | `TimeSensitiveTests` | real-time assertions (clocks, timers, reconnection, keep-alive), process-global meters | runs in phase B, sequentially within its project |
| `[Slow]` | `Slow` | deterministic, but >= 5 s | skipped in `quick` mode |
| `[Stress]` | `Stress` | probabilistic: random schedules, connection disruptors, races | skipped in `quick` mode |
| `[FullRunOnlyFact]` / `[FullRunOnlyTheory]` / `[Performance]` | `PerformanceTests` | benchmarks and performance tests | phase C; `FullRunOnly*` run only in `full` mode |
| `[Regression]` | `Regression` | pins a specific past defect | never merged, parameterized or rewritten |
| `[RequiresDb("PostgreSql")]`, `[RequiresRedis]`, `[RequiresNode]` | `RequiresDb` (+ `RequiresDb.<Kind>`), `RequiresRedis`, `RequiresNode` | needs an external service | lets you exclude them with `--test-filter` |
| `[Smoke]` | `Smoke` | the pre-publish smoke subset | |

Rules, enforced by `TestCategorizationTest` in each test project:
- the `TimeSensitiveTests` collection and trait always go together;
- a class named `*Regression*Test` / `*Audit*Test` is marked `[Regression]`;
- a performance test uses `FullRunOnly*`, never `[Fact(Skip = "Performance")]`.
- a test that calls `ComputedRegistry.InvalidateEverything()`, directly or through
  `DbOperationLogReader.ResolveFrontGap`, lives in a class in `[Collection(nameof(InvalidateEverythingTests))]`, and
  no other test does. The call invalidates every computed value in the process, so these tests run exclusively;
  keep them in dedicated classes (see `ActualLab.Fusion.Tests/InvalidateEverything`) so the rest of their area runs
  in parallel.

The `quick` mode also lists every test that took >= 5 s, i.e. a candidate for `[Slow]` or `[Stress]`.

## Run modes and environment variables

| Variable | Effect |
|---|---|
| `ActualLab_FullTestRun=1` | Runs `FullRunOnly*` tests (benchmarks, perf) and runs the RPC conformance suite on all formats (set by the `full` mode) |
| `ActualLab_Tests_DbTypes=Sqlite,PostgreSql,...` | Explicit list of enabled `FusionTestDbType` values; disables port probing |

### RPC wire format matrix

The RPC conformance suite (`ActualLab.Rpc.Tests/Conformance`) writes each RPC scenario once and runs it over
five transports (in-memory, WebSocket, HTTP/2, loopback, local) and `RpcTestFormats.Conformance`: `msgpack6`,
`msgpack6c`, `json5` and their v7 counterparts by default, every format of `RpcTestFormats.Catalog` on build agents and when
`ActualLab_FullTestRun=1`. `RpcFormatSmokeTest` runs six of its scenarios in-memory over every other format
(`RpcTestFormats.Extra`) in every mode. **Skipping the other formats over real transports in local runs is an
accepted trade-off** — full coverage is provided by CI and pre-release full runs.

### Databases and other services

Locally, DB-backed Fusion tests expect **SQLite + InMemory + PostgreSQL** (`docker-compose up -d`
provides PostgreSQL and Redis); build agents use InMemory only. A test class pinned to a DB carries
`[RequiresDb("<Kind>")]`, and its host throws in `InitializeAsync` when that DB isn't available
(`FusionTestDbTypeExt.IsAvailable`: a TCP probe of `127.0.0.1:5432` / `:3306` / `:1433`, or the
`ActualLab_Tests_DbTypes` list). The `test` and `coverage` targets run the same probe (plus one for Redis)
and exclude `RequiresDb.<Kind>` / `RequiresRedis` for every unavailable service, printing what they excluded;
a plain `dotnet test` doesn't, so add e.g. `--filter "Category!=RequiresDb.MariaDb&Category!=RequiresDb.SqlServer"`.

DB, Sqlite-file and Redis-key names derive from `TestBase.LongTestNameHash` (test class + .NET version + checkout),
so runs from different worktrees don't drop each other's databases.

## Writing a test

- **Plain tests** derive from nothing or from `TestBase` (`ActualLab.Tests.Common`) when they need `Out` (test output).
- **RPC tests**: `await using var host = await NewRpcHost(h => h.AddService<IMyService, MyService>(), options)`
  from `TestBase`. `RpcTestHostOptions.Transport` picks in-memory (default), WebSocket, HTTP, loopback or local;
  `host.Client<IMyService>()` gives the client, `host.ServerServices` / `host.ClientServices` the containers,
  `host.Connection` the in-memory connection (to disconnect / reconnect). See `RpcTestHostTest`.
- **Fusion tests**: `await using var host = await this.NewFusionHost(h => h.AddComputeService<IMyService, MyService>(),
  new() { Features = FusionTestFeatures.Db | ... })`. A DB, auth, the key-value store and the operations framework
  are opt-in features; `FusionTestHost` creates the DB only when `Db` is requested. See `FusionTestHostTest`.
- **Older base classes** (`RpcLocalTestBase`, `RpcTestBase`, `SimpleFusionTestBase`, `FusionTestBase`, `CommanderTestBase`)
  are adapters over the hosts; existing tests use them, new ones should prefer the hosts.
- **Structure**: arrange / act / assert with lowercase `// arrange`, `// act`, `// assert` comments, names that say
  what should happen (`...Should...`), AwesomeAssertions. See `CODING_STYLE.md` → Test Conventions.
- **Categories**: mark anything slow, probabilistic, timing-dependent, external-service-dependent or pinning a past
  defect (see the table above); `TestCategorizationTest` and the `quick` mode's slow-test report enforce it.
- **RPC scenarios** that should hold for every transport and format go to the conformance suite
  (`RpcConformanceTestBase`), not to a transport-specific class.

## Keeping the suite whole

The restructuring of December 2026 (`docs/plans/test-restructuring/`) recorded every test case of the old suite in
`baseline-manifest.tsv`; `mapping.tsv` explains each case that was moved, split, made full-run-only, excluded
or deleted. `build/Compare-TestManifest.ps1 -RunPath artifacts/tests/runs/<run>` checks that a run still has every
baseline case (or its mapped replacement) with the same outcome. Defects the new tests found are in
`defects-found.md`.

## Running the suite

Use the build app's `test` target - from the repository root:

```
Run-Tests.cmd [core|interception|rpc|redis|fusion|mesh|all] [quick|fast|full] [--test-filter <expr>]   # default: all fast
Build.cmd test --test-scope <scope> --test-mode <mode> [--test-filter <expr>]
dotnet run --project build -c Release --no-launch-profile -- test --test-scope <scope> --test-mode <mode>
```

| Mode | Runs |
|---|---|
| `quick` | everything except `Slow`, `Stress` and `PerformanceTests` |
| `fast` (default) | everything except `FullRunOnly*` tests (they're reported as skipped) |
| `full` | everything, with `ActualLab_FullTestRun=1` |

`--test-filter` is ANDed with each group's filter, e.g. `--test-filter "Category!=RequiresDb"`.

`--test-rpc-format <key>` (or `ActualLab_Tests_RpcFormat=<key>`) changes the RPC wire format every test uses
by default. Without it, each test process randomly picks `msgpack7c` or `msgpack7cp`, either uncompressed or with
two-way compression (`-lz4f` or `-df`). A test's output shows its
format ("RPC wire format: ..."), so set this option to reproduce a failure. The conformance suite,
`RpcFormatSmokeTest` and tests that pin a format ignore it. Before a release, run the RPC and Fusion tests once
more with `--test-rpc-format` set to `msgpack7` (the library default), `msgpack6`, `msgpack6c` and `mempack6c`.

The target:

1. Kills stale `testhost` processes of this repo/worktree (they hold DLL locks that fail builds).
2. Builds the in-scope test projects, then runs every group with `--no-build`.
3. Phase A - one parallel process per test project, each excluding `TimeSensitiveTests` and
   `PerformanceTests`.
4. Phase B - the `TimeSensitiveTests` slice of each project; the slices of different projects run
   concurrently, each one sequentially inside its process.
5. Phase C (not in `quick` mode) - `PerformanceTests`, sequentially and exclusively.
6. Prints a per-group summary, the slowest tests and the failed test list; a group that ran no tests
   fails the run. Logs and TRX files go to `artifacts/tests/runs/<timestamp>/`.
