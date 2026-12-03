# Test restructuring: execution progress

Plan: `plan.md` (approved by Alex 2026-12-03 with all recommended decisions D1-D14).
Coverage work list: `coverage-gaps.md`. Agent rules: `coverage-agent-brief.md`.
Baseline data (gitignored): `tmp/testplan/` (full/, fast/, cov1/, cov2/, ev/), TRX runs
`artifacts/tests/runs/261203-140727` (full) and `261203-144926` (fast).
Navigator: Fable pair agent (see `tmp/pair/session.md`).

Commit policy: local commits on master per phase/batch, never push (announced to Alex).

## Status

| Phase | State |
|---|---|
| 0 Baseline manifest | in progress |
| 1 Categories / runner | pending |
| 2 Tests.Common | pending |
| 3 Project split | pending |
| 4 Hosts | pending |
| 5 Format switch | pending |
| 6 Conformance suite | pending |
| 7 Coverage gaps | agents a-f running in worktrees `..\ActualLab.Fusion-cov-{a..f}`, branches `wt/cov-*` |
| 8 Timing/flake triage | pending |
| 9 Structure pass | pending |
| 10 Cleanup | pending |

Coverage agents: a = C10,C1,C6,C7; b = C2,C3; c = C4,C5,C8; d = C9,C11,I1,I2; e = R1-R3,M1; f = F1-F4.
Each lands as one commit on its branch; Fable verifies; then cherry-pick to master (files may need
relocation if the project split has happened by then).
