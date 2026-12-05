# Phase 3 — Controlled runtime regression

Status: planned. No new runtime tests or solver changes are claimed here.

## Goal and dependencies

Establish whether the native reference solver fixes the original instability and
preserves appropriate pressure/flow/temperature response under controlled
conditions; identify the effect of bypassing existing coarse acceleration on
unrelated regions. Complete Phase 2 linked C# tests and build/deploy before entry.
Use the frozen native reference revision as a comparison path for later phases.

## Plan

1. Run the standalone native-linked harness and Python checks, record exact
   source and build/deploy identity. Freeze disposable starting saves, settings,
   mods and scripted/manual event sequence. Reuse a matched initial save per run.
2. Execute R01–R14 from the canonical
   [regression procedure](../phase2-native-duct-pressure/02-regression.md).
   Prioritize original large overpressure, fan shutdown, grille closure,
   disconnection/reconnection, no-duct/inactive control, mixed unducted large
   rooms/narrow passages, open/sky regions, nozzle and temporal patch paths,
   and Jacobi/nonmultiple-of-eight iteration budget. Repeat smoke scenarios in
   controlled runs; existing samples are evidence, not completed R01–R14 tests.
3. Compare Legacy, RhsOnly, CoupledCoarse and (where safe and available) Harmony
   v4. Stop destructive legacy runs early; do not mix those with steady-state
   performance comparisons. Observe pressure/flow/temperature trajectories,
   local residuals, projected residual and recorded exact flow. Compare regions
   by stable coordinates, not regenerated component IDs. Explicitly check
   pressure recovery time and local spatial gradients, not only final residual.
4. Record any gaps in instrumentation. For mixed maps, measure nonselected
   regions with the same equation scope; add narrowly scoped diagnostics if
   required, separately reviewed. Nozzle-excluded residuals are not the full
   equation; primary-engine diagnostics do not cover every temporal engine.
5. Run matched warm-up and fixed-window Summary/Detailed performance sessions
   with numerical diagnostics disabled; report separately by mode and workload.
   Use median/mean/tails, allocation and path counts; repeat to quantify noise.

## Gates and deliverables

Use the canonical matrix's gates, including bounded physical response, no
nonfinite values/errors, correct final recordings, and expected legacy dispatch
for inactive ducts. The projected threshold 1e-6 is an empirical reference,
not a universal criterion; document valid caps/rejections rather than conceal
them. Compare cell-level residuals and recovery against a matched legacy or
high-iteration reference when feasible, with explicit tolerances chosen before
judging results. Do not claim full conservation from pressure diagnostics.

Deliver a per-scenario PASS/FAIL/NOT RUN/BLOCKED report with revision, evidence,
settings and caveats; matched performance baseline; prioritized regression
list and Phase 3.5 requirements. Investigate any unexplained instability before
advancing. Known nonselected-region convergence regression may be carried
explicitly into Phase 3.5 with reproducible evidence and review; not silently
waived. Do not start performance tuning or change default solver here.
