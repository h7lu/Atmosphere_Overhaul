# Phase 2 implementation and evidence

## Architecture and data ownership

`LocalAtmosphereEngine.Compressible.cs` performs shared setup (storage/sky RHS,
vent conductance, initial choke, initial duct evaluation), dispatches either
`SolveLegacyCompressibleIterations` or `SolveCoupledCompressibleIterations`,
then retains common residual diagnostic and finalization. Selection is a
process-local development switch sampled at the solve boundary, default Legacy.
An engine without active prepared duct ports takes the legacy path regardless
of the experimental switch. The legacy solver and profiler meanings are retained.

`CoupledDucts.cs` holds a per-engine effective RHS and unique-cell port mapping;
refresh uses the unchanged base RHS and sums Fs in native units. Both SOR colors
see identical effective RHS for each sweep. The original post-sweep duct pressure
adjustment does not run. The explicit nozzle-edge stage remains; iterative choke,
legacy deflation, adaptive and packed sweeps are bypassed only on this path.
Jacobi swaps before coarse evaluation. `RhsOnly` is a control with exact final
recording (not a bit-identical recreation of v3's relaxed recording).

`CoupledCoarse.cs` constructs the basis from air-mover connectivity, excludes
map-edge-connected components and nozzle-touched components (including inlet
footprints even at zero pump rate). Closed/disconnected grilles may still
identify a candidate component when another active coupling enables the path.
Sky coupling is represented by beta. Fixed nonselected cells contribute to the
residual; all crossing faces and component-local row-major Ys blocks contribute
to the matrix. No additional conversion of Ys is used. Maximum 128 groups.

`CoupledCoarseSolve.cs` uses double partial-pivot elimination with relative pivot
threshold 1e-12, no regularization, absolute projected norm threshold 1e-10,
collective shift cap 20,000 Pa and up to eight halved trials. Float pressure
arrays are restored from snapshots when rejected, including validation errors.
Accepted corrections commit the exact evaluated flow. Every eighth and the
final completed sweep is corrected (no duplicate final correction). Final
`RefreshCoupledDuctFlows(..., 1.0)` clears the coarse flag before native
`DuctsEndSolve`; existing recording/transport and storage are retained.

`LocalAtmosphereProfiler` maintains Summary/Detailed distinction. Detailed
stages include RHS, flow refresh, coarse assembly/residual/solve/backtracking,
rollback and final recording. Timings are nested; exclusive values are for
non-overlapping same-thread accounting. Current-thread allocation misses worker
allocations; process-wide allocation is not AO-specific.

`CoupledDiagnostics.cs` is independent, off by default, per-engine, bounded
(first and every 10th solve, most recent 64 samples, at most 32 ports). It
records all completed correction outcomes plus sample residuals and actual
recorded/lagged/exact flows. The base+duct residual is pre-storage and excludes
nozzle response. The legacy cell-equation residual is a separate metric.
Neither residual constitutes physical mass or energy conservation evidence.

PR #1 review follow-up: profiler writers, reset and snapshot capture share a
short statistics gate; sorting/JSON formatting use detached copies. Off-mode
scopes remain lock-free. The added synchronization cost must be measured in
Phase 3 before comparing with the earlier profiles. The map context records
the last successfully synchronized step interval at session capture (zero
before a completed step). Diagnostic sample ordinals follow completed solves;
`failedCoupledSolves` separately records exceptions before completion and the
validator rejects a session with failures. This does not roll back failed
pressure solves.

## Existing deflation and deferred work

The legacy enclosure/aggregate method includes duct response in aggregate
blocks but its later enclosure-wide scalar correction does not include the
corresponding duct response in the denominator. The fallback region-mean
correction also omits duct flow from its residual. These are suspected sources
of inconsistency alongside the legacy post-sweep pressure adjustments, not a
formal proof of the spectrum of the original iteration. Preserve these methods
and structures for future controlled integration. The new basis is narrower:
nonselected rooms, narrow passages, open regions and nozzle regions can lose
coarse acceleration on a duct-enabled engine. This is a possible **numerical
regression**, not merely a performance problem. Existing deflation remains
unchanged in the legacy path. Phase 3.5 must test a consistent coupled hierarchy
or a simpler coupled aggregate solver before restoring it in production.

## Observed runtime evidence (developer-supplied logs, not new tests)

- Commit 05 Summary: 383 solves, 1,149 accepted, zero errors/rejections;
  24 sweeps. Pressure solve mean 4.653 ms, local simulation 15.333 ms.
- Commit 06 Detailed: 328 solves, 984 accepted, zero errors/rejections, 24 sweeps.
  Pressure solve mean 3.407 ms; SOR 2.681 ms, coarse 0.361 ms, assembly
  0.344 ms, dense solve 0.003 ms per solve. Allocated 457,973,040 bytes on
  the calling thread in pressure solving; assembly 417,067,840 bytes.
  Map 325x325, about 51k active cells, 108 duct nodes, 5 ports. Different
  sessions/modes are not a controlled before/after performance comparison.
- Commit 07 export `coupled_0_5369981_20261205_103132_425.json`: 554 completed
  solves, 56 retained and valid samples, 1,662 accepted, zero errors/rejections,
  max accepted projected residual 2.869602952208223e-7, max shift 52.026 Pa,
  min accepted relaxation 1; sampled exact/recorded flow and port pressure gaps
  both zero. Fan transitions and changes in eligible region count observed.
  This is smoke/accuracy evidence in one configuration, not a complete
  regression matrix. No nozzle pumps in this session.
- Reference Harmony v4 topology test: 125 detailed solves and 375 accepted
  corrections, max post-correction norm about 2.85e-7. Similar magnitude is
  encouraging; initial states differ, so not a bitwise comparison.

## Tests and build status

See `Tests/CoupledPressure/README.md`. Independent NumPy reference checks
(3/3), checker self-tests (8/8), and the checker on the Commit 07 in-game export
passed in the patch preparation environment.

On 2026-12-05, the developer ran the linked native C# verification harness locally:

```powershell
dotnet run --project Tests/CoupledPressure/CoupledPressure.Tests.csproj -c Release
```

All five test groups passed: `SingleAndMultiple`, `SelectionAndDisconnected`,
`DenseAndLimit`, `BacktrackingAndRollback`, and `RhsAndFinalFlow`.
The build emitted four CS0649 warnings for fields left at their defaults in
this standalone harness (`DiagnosticRun.Sampled`, `ExperimentalDuctMode`,
`coupledDiagnosticSession`, and `DiagnosticSession.Enabled`), with no errors.
The harness links native solver source and uses explicit test doubles for the
rest of AO; this result is not a full game integration test. The patch preparation
environment itself still has no .NET SDK.

The developer has built and deployed the RimWorld 1.7 native path through
Commit 07; runtime logs above demonstrate it executed. Commits 08 (verification
harness) and 09 (roadmap documentation) are confirmed on the remote feature
branch at `5cbb3bf862dacf0360c3fd25c2811749ecedda4c`. Neither adds production C#
changes. The Phase 2 implementation and verification gate is complete; the
controlled Phase 3 regression matrix, RimWorld 1.6 integration build and runtime,
and controlled legacy performance comparison remain outstanding. No merge into
`develop` or production default change is claimed.

Use sibling AO_DevTools; do not commit build outputs or change the workshop mod.
Keep only one AO with the original package ID active. Disable Harmony diagnostics
when testing native behavior; use disposable saves and record source SHA, actual
loaded assembly path/hash, mod list, settings, and scenario for each run.

## PR #1 review: stiff-port stability limitation

For a scalar fixed-neighbor Jacobi port, the fixed 0.2 flow relaxation gives
an error multiplier `0.8 - 0.2 Y/d`; `Y/d > 9` is unstable. This does not
establish the full coupled iteration's stability range. Preserve the v4
reference algorithm for controlled regression; investigate stiff SOR/Jacobi
cases in Phase 3, and address stability (implicit coupling or a justified
admissibility guard) before production activation in Phase 3.5. See R14.

## Performance backlog

`groupOf = new int[Size]` each coarse assembly accounts for an estimated
415,740,000 bytes over the 984 measured corrections (~99.7% of assembly
allocations). Reuse this workspace before complex caching. Expect allocation
reduction, not an identical time reduction. SOR dominates elapsed pressure time;
validate changing RHS in packed layout before enabling Packed SOR. Review SOR
worker/closure allocations. Cache only after verifying topology and coefficient
invalidation. Dense solve is negligible in the measured small-group case;
128-group limit and larger spaces need separate scalability checks. Do not
interpret these measurements as a controlled comparison against original AO.
