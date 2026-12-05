# Phase 2 — Native coupled duct pressure solver

## Scope and reference

Phase 1 baseline: `dc2a06885070c3f7660ffc26fd9c17dff2605b83`.
Original upstream baseline: `ecb798d3f7ac27d50995355416da2c1593107e8f`.
Reference: AO Duct Diagnostics v4, `no_deflation_rhs_coarse`, fixed SOR,
24 sweeps in the tested runtime, RHS relaxation 0.2, coarse relaxation 1,
maximum collective shift 20,000 Pa. This is a port of the numerical algorithm,
not a new atmosphere/transport model or a port of the Harmony architecture.

Use the native units: `Ap + SF(p) = b`, `F(p) = F0 + Ys S^T p`.
For each complete local sweep use the same lagged `b - SF` in both red/black
passes (or in Jacobi). Reevaluate and relax flow after the sweep. For eligible
closed air-mover components use indicator basis Z, assemble
`C = Z^T (A + S Ys S^T) Z`, solve `C delta = Z^T(b - Ap - SF(p))`,
and apply a guarded uniform shift per component. Check the projected residual
using exact flows. Reject singular/nonfinite systems; restore all modified
pressures and do not commit flows on failed correction. Record exact flow at
final pressure. Preserve the original 24-sweep budget in reference tests.

## Commit map

| Commit | Change |
|---|---|
| `12f5152` | Isolate the legacy iteration path |
| `8e4ad5a` | Experimental RHS coupling and exact final flow |
| `c8e1de3` | Coarse matrix assembly |
| `aff6d65` | Guarded dense solve, shift and rollback |
| `bfdf8d4` | Integrate correction and mode selection |
| `6ccd8ae` | Detailed profiler instrumentation |
| `f8da24e` | Opt-in numerical diagnostics |
| This change | Test harness, log checker, implementation and regression documentation |

## Exit conditions and later phases

- Phase 2: native reference path, reproducible tests, build/deploy and smoke
  evidence, documented known limitations. Run the linked C# test harness on the
  developer's machine before declaring the automated tests complete.
- Phase 3: controlled runtime regressions, including non-duct regions on a
  duct-enabled engine; compare legacy, RHS-only, native coarse and (when
  available) Harmony v4 using disposable equivalent initial saves. See 02.
- Phase 3.5: evaluate integration with the existing enclosure/aggregate hierarchy
  as a numerical compatibility task, not merely a CPU optimization. Reuse
  existing data structures where justified; evaluate whether the final enclosure
  shift is redundant after a sufficiently converged coupled aggregate solve.
  Every retained level must use the same coupled operator and a fresh residual.
  Do not add duplicate duct terms or record transport flow prematurely.
- Phase 4: optimize after regression baselines; buffer reuse, packed SOR,
  allocation reduction, validated caching and profiling. Do not combine changes
  that obscure which numerical change caused a regression.
- Phase 5: final regression, comparison and upstream PR review.

Default remains Legacy. No persisted save format or physics changes are intended.
No upstream PR, automatic rollout or Phase 4 work is authorized by this change.
