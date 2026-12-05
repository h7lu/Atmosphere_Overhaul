# Duct pressure coupling — development roadmap

Status snapshot: 2026-12-05. Repository `FennexFox/Atmosphere_Overhaul`, branch
`fix/duct-pressure-coupling`; original upstream baseline
`ecb798d3f7ac27d50995355416da2c1593107e8f`. Last verified remote revision at
this snapshot: `5cbb3bf862dacf0360c3fd25c2811749ecedda4c` (roadmap commit 09).
Phase 2 commits 01–08 and roadmap commit 09 are present on the remote feature
branch. The developer's local Release C# verification passed all five test
groups (see Phase 2 implementation). Phase 2 implementation and its verification
gate are complete; integration into `develop` is proposed, not confirmed.

## Goal and sequence

Fix the inconsistent native duct/atmosphere pressure coupling, preserve AO's
physical models and no-duct behavior, restore compatible convergence acceleration,
and deliver a measured, reviewable upstream change. Numerical correctness and
compatibility precede production optimization.

| Phase | Scope | Status / exit gate |
|---|---|---|
| [0 — Development environment](phase0-development-environment/00-master-plan.md) | Reproducible isolated build/deploy | Established on 1.7; 1.6 unverified |
| [1 — Native performance instrumentation](phase1-native-performance/00-master-plan.md) | Original solver instrumentation and benchmark protocol | Implemented; controlled legacy comparison remains to be run |
| [2 — Native duct pressure solver](phase2-native-duct-pressure/00-master-plan.md) | Port v4 reference numerical behavior, diagnostics, tests | 01–08 pushed; native C# harness 5/5 passed; Phase 2 gate complete |
| [3 — Runtime regression](phase3-runtime-regression/00-master-plan.md) | Verify reference path, quantify compatibility/convergence regressions | Planned; controlled scenario matrix not completed |
| [3.5 — Compatible deflation](phase3.5-compatible-deflation/00-master-plan.md) | Restore consistent coarse acceleration in mixed maps | Planned; architecture decision pending Phase 3 |
| [4 — Performance optimization](phase4-performance-optimization/00-master-plan.md) | Reduce allocations and CPU cost without numerical regressions | Planned; profile-driven |
| [5 — Final verification and upstream review](phase5-upstream-review/00-master-plan.md) | Candidate validation, documentation, proposed PR | Planned; explicit review required |

## Document ownership

- Existing Phase 1 master and implementation documents are historical records;
  [later validation status](phase1-native-performance/02-validation-status.md)
  distinguishes instrumentation smoke evidence from a controlled baseline.
- Phase 2 master/implementation and [experiment record](phase2-native-duct-pressure/03-experiment-history.md)
  describe completed work and limits. The Phase 2 documents and regression matrix
  from commit 08 are now present in the remote feature branch.
- The detailed R01–R14 matrix is retained at
  [phase2-native-duct-pressure/02-regression.md](phase2-native-duct-pressure/02-regression.md)
  as the canonical procedure for Phase 3 and later repeated regressions.
- Future phase master plans specify goals, non-goals, dependencies, acceptance
  criteria, and expected deliverables. Update their progress only with evidence.

## Shared working rules

Use small, reviewable commits. Record source revision (including dirty diff),
loaded DLL identity, game version, mod list, solver configuration, save/scenario
and test result. Keep a clean legacy/reference path available for comparison.
Keep local tools, saves, logs, binaries, generated objects and machine-specific
paths outside upstream changes. Do not mutate Workshop files or activate both
AO copies sharing the same package ID. Use disposable saves.

Preserve shared 1.6/1.7 sources and existing runtime layout. No new save fields
or physical-model changes without explicit design review. Keep numerical
and performance diagnostics separate and off by default; distinguish a
projected residual from full-cell convergence and both from physical mass/energy
conservation. Do not silently change old metric definitions. Record PASS, FAIL,
NOT RUN, or BLOCKED per scenario; lack of an error log is not proof of success.

Proceed to the next phase only after review of the previous phase's gates;
Phase 3.5 and Phase 4 require separate design/implementation review. No automatic
upstream submission, production default switch, or release is authorized by this
roadmap. Future decisions below are proposed, not completed work.
