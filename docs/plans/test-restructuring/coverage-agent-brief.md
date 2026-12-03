# Brief for coverage-gap agents (phase 7 of the test restructuring)

You add **smoke tests** for public API that the current suite leaves uncovered or covers only
implicitly. The work list is `docs/plans/test-restructuring/coverage-gaps.md`; your batches are
named in your prompt. The overall plan is in `docs/plans/test-restructuring/plan.md` (sections 8 and 9).

## Rules

1. **Read `CODING_STYLE.md` before writing any C#**, including the test section and the comments
   section. Key points: no `Async` suffix; AwesomeAssertions (`.Should()`); method names describe
   behavior; no XML docs; comments only where the code can't say it. New tests use
   the AAA pattern exactly as CODING_STYLE.md shows it: lowercase `// arrange` (may be omitted when
   trivial), `// act` and `// assert` comments, always present for act and assert.
2. **Work only in your own git worktree**, created from `master`:
   `git worktree add -b wt/cov-<name> ..\ActualLab.Fusion-cov-<name> master`.
   Never edit the main checkout `D:\Projects\ActualLab.Fusion`.
3. **Add new test files only.** Don't edit or move existing tests, don't touch `src/`, and don't
   change build files. One test class per type (or one theory per family where the work list says
   so). Put each file in the folder of the current layout that matches the type's namespace:
   - Core/CommandR/Interception/Rpc tests go in `tests/ActualLab.Tests/<Folder>/`.
   - Fusion tests go in `tests/ActualLab.Fusion.Tests/<Folder>/`.
   - Use namespace `ActualLab.Tests.<Folder>` or `ActualLab.Fusion.Tests.<Folder>`, matching
     neighboring files.
4. **Before writing a test, grep `tests/`** for the type. If it is already exercised (for example only
   by a `FullRunOnly` test), write the small always-on test anyway, but don't duplicate what an
   always-on test already does.
5. **Every test asserts behavior**: a return value, a state change, or an exception. Calling the
   member is not enough. Keep each test fast (<50 ms typical, no real-time sleeps; use `TestClock`
   or gates instead of `Task.Delay` where timing matters). Use base classes only when needed:
   - `TestBase` for output;
   - `SimpleFusionTestBase` / `RpcLocalTestBase` for Fusion/RPC hosts.
   - Mark anything inherently timing-dependent with
     `[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]`,
     and avoid that where you can.
6. **Reuse existing helpers.** See `docs/api-index.md` and `src/ActualLab.Testing`: `TestClock`,
   `CapturingLogger`, `SerializationTestExt.AssertPassesThroughAllSerializers`, `TestChannelPair`,
   `ComputedTest.When`, `TestHelpers`. Don't write a helper that already exists.
7. **If a test exposes a real defect in `src/`**, don't fix `src/`. Leave the test in, marked
   `[Fact(Skip = "Defect: <one line>")]`, and append an entry to
   `docs/plans/test-restructuring/defects-found.md` in your worktree. The entry gives the type and
   member, the expected and actual behavior, and the test name.
8. **Build and test only what you touch**, in your worktree:
   `dotnet build tests/ActualLab.Tests/ActualLab.Tests.csproj -f net11.0` (or the Fusion test project),
   then `dotnet test <proj> -f net11.0 --no-build --filter "FullyQualifiedName~<YourNamespace.YourClass>"`.
   **Never run the full suite.** Another session uses the machine for timing-sensitive baselines.
   Before building, kill `testhost` processes whose path is under *your* worktree, if any linger.
9. Run each new test class **3 times**. All must pass every time (no flakes).
10. **One commit on your worktree branch** when done. Message:
    `test: smoke tests for <batches> (coverage phase 7)`, with a short body listing the types covered,
    and the attribution lines from your instructions, if any. Don't push. Don't merge into master.
11. Final report (your reply): worktree path, branch, commit hash, then a table of
    batch, type, test class, test count and notes. List skipped types with the reason (allowlist
    candidate, already covered, not public, and so on) and any defects found.
