# Test restructuring: execution progress

Plan: `plan.md` (approved by Alex 2026-12-03 with all recommended decisions D1-D14).
Coverage work list: `coverage-gaps.md`. Agent rules: `coverage-agent-brief.md`.
Baseline data (gitignored): `tmp/testplan/` (full/, fast/, cov1/, cov2/, ev/), TRX runs
`artifacts/tests/runs/261203-140727` (full) and `261203-144926` (fast).
Navigator: Fable pair agent (see `tmp/pair/session.md`).

Branch: all work goes to the `test-restructuring` branch (Alex, 2026-12-03), based on master; local commits per
phase/batch, never push. Only the phase 0 commit (d5f5a985d) is on master: another session pushed it.

## Status

| Phase | State |
|---|---|
| 0 Baseline manifest | done (d5f5a985d) |
| 1 Categories / runner | done (4d1e1ffad); fast 761 s -> 513 s |
| 2 Tests.Common | done (360e54629) |
| 3 Project split | done (93098b4e6); fast 358 s |
| 4 Hosts | done (f8904069c..8a6ce8d5c + runner probing 3a4877e90); Fable-reviewed; fast 370 s |
| 5 Format switch | done (426b9ac31) |
| 6 Conformance suite | done (e4742d434, c6eb9ffa8, 3692c6c81); Fable-reviewed; 217 mapping rows |
| 7 Coverage gaps | wave 1 (C1-C11, I1-I2, R1-R3, M1, F1-F4) landed: 6 commits, +445 cases, Fable-verified; defects in defects-found.md. Wave 2 (Server/Blazor/EF) landed (9372aceab). R4 (compact serializer non-native paths) + 13 G4 methods: wt/g4 |
| 8 Timing/flake triage | done: D14 (f6ba48834); flake fixes incl. 2 src bugs (DuplexHttpContent HTTP/2 flush, RedisQueue cancellation/dispose), Fable-reviewed |
| 9 Structure pass | done for all 5 projects (G6: 0 drops, 0 rises) |
| 10 Cleanup | done: dead helpers (8a95663f8), README (4c3d144fd), Category=Rpc removed (5caf672b6) |

Coverage agents: a = C10,C1,C6,C7; b = C2,C3; c = C4,C5,C8; d = C9,C11,I1,I2; e = R1-R3,M1; f = F1-F4.
Each lands as one commit on its branch; Fable verifies; then cherry-pick to master (files may need
relocation if the project split has happened by then).

Flake fixes (port band 15000-31999 + first-start retry; MultiChainCommandTest gates): c6ebe686e.
Gate after wave 1: run 261203-160530, fast 516 s, manifest OK (2,363 baseline + 445 new).

src defect fixes (Alex's decisions): 24c6ab46b..2493e6c79, 5d664c4a8 (RetryLogger at Error), b45acc984
(UnbufferedPushSequence removed). Changelog notes: defects-found.md.
Flake list additions for phase 8: RpcHttpReconnectTest.ConcurrentDuplexPostsNeedSeparateHttpClientsTest (HTTP cancel
under load), ReconnectMatrix F3/F5, RedisQueueTest.DistributionTest.
Tools (gitignored): tmp/tools/Run-Throttled.ps1 (2-slot build gate for agents), tmp/tools/assertion_parity.py (G6).

Review policy (Alex): Fable reviews only crucial / broad-impact changes (infra, src fixes, conformance suite);
routine batches rely on the gates (manifest, assertion_parity, targeted runs).

## Final verification (2026-12-03, run 261203-194407 + tmp/testplan/final/)

- Full mode: 1047 s, 4,672 cases; manifest gate OK (2,533 baseline cases, 271 resolved by mapping). Outcome changes:
  5 hard-skipped perf tests now run and pass (D12); one-off failures under full-run load that pass alone:
  DistributedInvalidationModeDbTest.DeferredInvalidationEvent_ReplaysTheRecordedCalls (5/5 alone),
  PerformanceTest_PostgreSql.ComputedPerformanceTest (Npgsql pool exhausted; newly running per D12),
  TypeScriptRpcPerfTest.StreamPerformance(32 workers).
- Fast mode: 761 s -> ~340-370 s.
- Coverage (lines): 69.4% -> 81.5%. Core 66.3 -> 78.8, Interception 53.5 -> 89.1, Rpc 81.4 -> 85.4,
  CommandR 79.2 -> 83.0, Fusion 75.9 -> 84.9, Fusion.Server 66.8 -> 82.6, Fusion.Blazor 25.2 -> 56.6, EF 74.1 -> 77.0.
- G4: 75 methods covered in both baseline runs aren't covered now: 62 ActualLab.Plugins (tests deleted), 13 others
  -> being restored (wt/g4).
- G5 (net48): all five projects build; every baseline net48 name is present or mapped.
- G4 closed: the 13 methods + the R4 compact-serializer paths got direct tests (f59ca8730); no exceptions needed.
- Final fast run 261203-203654: all groups green, 328 s, 3,082 cases; manifest gate OK with no outcome changes.

**Status: complete.** All phases done on the `test-restructuring` branch (not pushed).
