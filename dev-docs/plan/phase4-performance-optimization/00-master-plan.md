# Phase 4 — Measured solver optimization

Status: planned. No optimization is implemented by this document.

## Goal and entry conditions

Reduce pressure-solver allocation/GC and execution time while retaining the
reviewed Phase 3.5 numerical behavior and no-duct paths. Freeze matched reference
workloads and numerical/performance baselines from Phases 3–3.5. Do not change
physics, pressure iteration budget or convergence policy merely to gain speed.

## Prioritized plan

1. Reuse the `groupOf` workspace per engine. Preserve initialization/sentinel
   invariants; resizing, early returns, exceptions, and topology changes must not
   leak stale assignments. Begin with simple reuse, not a cache of the operator.
   Historical Detailed run estimates 415.74 MB of 417.07 MB assembly allocation
   from this array alone (984 corrections on 325x325). A ~90.8% pressure allocation
   reduction was predicted for that workload, not measured. Re-baseline if the
   Phase 3.5 design changes the workspace structure.
2. Profile the unpacked SOR hot path (historically 78.7% pressure time) and
   repeated worker/closure allocations; measure worker and caller costs separately.
   Integrate Packed SOR only after checking packed indexing, coefficients and
   changing effective RHS for every full sweep. Both colors must see the same
   lagged duct RHS; no stale packed entries or duplicated duct corrections.
3. Evaluate topology/basis and operator caching only with explicit validity keys
   or invalidation for connectivity, grille/duct/fan state, timestep/pressure
   scaling, coefficient/sky/choke changes, nozzle exclusion and buffer ownership.
   Do not cache exact flow or residual across pressure changes. Prefer reuse over
   speculative caching. Test cache hits and invalidation against uncached reference.
4. Reuse remaining small buffers if measured useful. Assess larger group counts,
   port counts and maps; dense solve was only ~0.003 ms per solve in the historical
   small-group sample, so optimize it only if scaling measurements warrant it.
5. Adaptive sweeps and iterative choke scheduling require separate numerical
   validation and review. If proposed, measure residual and physical response
   at equivalent accuracy, not just reduced sweep count. No automatic feature
   parity claims; defer if the accuracy tradeoff is unresolved.

## Measurement and gates

One logical optimization per commit; keep comparison path and rollback simple.
Build Release, run linked C# tests and independent checks, then repeat selected
Phase 3 scenarios plus any affected topology/invalidation tests. Record actual
solver path, sweeps, median/mean/P95 and allocation bytes per solve, whole-step
cost and GC context in repeated matched fixed windows. Numerical diagnostics off
for performance, on for separate correctness runs. Do not equate allocation
reduction to speedup or process-wide GC to AO alone. Include stable legacy,
isolated reference and integrated candidate comparisons as applicable.

Deliver measured per-change before/after results, source rationale, regression
status, scaling curves/tables and remaining limitations. Establish performance
acceptance thresholds using controlled Phase 3/3.5 measurements; no fabricated
fixed speedup target. Reject or revert changes with unexplained numerical or
performance regression. Phase 5 begins only after reviewed results.
