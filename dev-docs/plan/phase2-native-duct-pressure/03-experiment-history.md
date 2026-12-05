# Phase 2 — experiment history and completion record

Status as of 2026-12-05. This supplements the [master plan](00-master-plan.md),
[implementation](01-implementation.md) and [regression procedure](02-regression.md).
The historical Harmony investigations are prerequisite evidence, not native
implementation results. The supplied Phase 2 request and v4 source archive define
reference numerical behavior; not all diagnostic features were required to be ported.

## Problem and reference experiments

Original symptom: even a simple duct joining enclosed rooms and the exterior
could produce rapidly reversing, extreme airflow, wall damage and temperature
collapse. Fan-off behavior was also unstable in affected configurations.
The old operator-split post-sweep duct update and the enclosure-wide scalar
correction that lacks the duct derivative in its denominator are suspected
contributors; disabling only enclosure deflation does not remove the fallback
region-mean correction. The latter also omits explicit duct flow in its residual.
These observations do not establish a formal proof of the sole cause.

The v3 RHS experiment disabled both native coarse paths, applied lagged duct
flow to the same RHS for each complete sweep and relaxed reevaluation by 0.2.
It stabilized the tested room but converged slowly at 24 sweeps. v4 added a
coupled Galerkin correction at 8-sweep boundaries and exact final recording;
keep the reference 24 sweeps, not an artificially enlarged iteration budget.
The reference configuration is in the master plan. The supplied v4 archive is
`AO_DuctDiagnostics.zip` (source, reference tests, config and README); do not
ship the Harmony/Reflection interception architecture as the native solution.
The last topology log `solver_20261205_061924_956_no_deflation_rhs_coarse.log`
was the reference experiment (125 detailed solves, 375 accepted corrections,
post-correction projected residual around 2.85e-7; previously analyzed). The
associated air-budget log explicitly estimates pressure-equivalent volume and
is not a proof of conserved mass or energy.

## Native implementation history

| Step | Verified remote commit | Change / verification |
|---|---|---|
| 01 | `12f51520dfd3545680328db9f497e8441efcf7e6` | Isolate original compressible iterations; no algorithm change |
| 02 | `8e4ad5a7dc960233c4b58c412519c3dacad92359` | Separate base/effective RHS, same lag for red/black, Jacobi, flow relaxation, final exact recording, opt-in comparison path |
| 03 | `c8e1de322c715e2983c505b6f630c4c96e249dd6` | Assemble Galerkin basis, operator and projected residual; not called yet |
| 04 | `aff6d65ed8471a1df17f38058308e1453d13ee61` | Double partial-pivot solve, collective cap, backtracking and rollback; not called yet |
| 05 | `bfdf8d42723a31828ef4a5118563b90f235b42e0` | Integrate every eighth and final sweep, outcome counters; Summary smoke passed |
| 06 | `6ccd8aeff2d3594823d4cf729ba346e86d71c8bd` | Detailed timings and allocations; Detailed smoke passed |
| 07 | `f8da24e3d02c2449dbda2905a82c40ab0fc2ab4f` | Opt-in numerical diagnostics; runtime JSON validated |
| 08 | `f64ae8bbdf1abe6b53ea85a11fbf0e237f7d5b6f` | Standalone linked-source C# harness, NumPy reference, JSON checker and docs; pushed, local C# harness 5/5 groups passed |

The experimental fixed-sweep solver deliberately bypasses legacy deflation,
packed/adaptive sweeps and iterative choke updates when an active duct is
present; it retains shared setup/finalization and nozzle-edge processing.
No-duct/inactive paths should remain legacy. Default Legacy, no persisted mode.
Current source uses a process-local selection switch, sampled at the solve
boundary; diagnostic capture is per engine. Do not claim independent saved or
per-engine solver settings. Tests with active nozzles and temporal engines remain
outstanding. Native diagnostics are not a complete port of the Harmony air-budget
or temperature traces; physical transport was not changed.

## Measured native evidence

| Metric | Commit 05 Summary | Commit 06 Detailed |
|---|---:|---:|
| Completed solves | 383 | 328 |
| Accepted / scheduled | 1149 / 1149 | 984 / 984 |
| Error / rejected | 0 / 0 | 0 / 0 |
| Mean local step, ms | 15.333 | 10.144 |
| Mean pressure solve, ms | 4.653 | 3.407 |
| Caller-thread pressure bytes | 535469352 | 457973040 |

Detailed export: SOR 879.2278 ms total (78.7% pressure time), coarse correction
118.4773 ms (10.6%), assembly 112.8105 ms, LU 0.9906 ms. Assembly allocated
417067840 bytes; `new int[Size]` on the 325x325 map accounts for an estimated
415740000 bytes (984 corrections), excluding array headers. Estimated remaining
pressure allocation after removing that repeated allocation is about 128.8 KB
per solve versus 1396.3 KB; not an observed optimized result. Session timings
are not matched legacy A/B results and allocations omit parallel workers.

Commit 07 evidence `coupled_0_5369981_20261205_103132_425.json` (rechecked from
actual JSON during this documentation update): 554 completed solves; 56 valid
retained samples; 168 sampled corrections; all 1662 corrections accepted,
none rejected/skipped/errors; min relaxation 1; max shift 52.026 Pa;
max post-projected norm 2.869602952208223e-7. Sampled recorded flow, lagged flow
and port-pressure gaps all zero. Median sampled residual reduction 99.9982%,
minimum 98.5093%. Whole-map relative L2 median 0.04236%, max 4.50026% (base+duct,
no nozzle terms). Distinguish this from projected residual and absolute pressure
error. No nozzle pumps; 108 nodes, 5 ports, three duct components in the samples.

| Sample solve | Fan speeds | Eligible groups | Mean group gauge pressure, Pa |
|---:|---|---:|---:|
| 210 | 1,0 | 3 | +5.29 |
| 220 | 1,1 | 3 | -52.20 |
| 310 | 1,1 | 3 | -273.76 |
| 330 | 1,1 | 2 | -14.86 |
| 380 | 1,1 | 2 | +4.84 |
| 390 | 1,1 | 3 | -189.63 |
| 440 | 1,1 | 3 | -266.66 |
| 450 | 1,0 | 3 | -260.29 |
| 460 | 1,0 | 3 | -60.14 |
| 480 | 1,0 | 3 | +5.19 |
| 550 | 1,0 | 3 | +5.02 |

Gauge pressure is the mean of each sample's eligible-group means minus ambient;
not a fixed-room time series when eligibility changes. Fan transitions occurred
between sampled solves 210–220 and 440–450; exact event times unknown. Group
count changes are observed but the cause (door or another topology change) is
not established. Pressure recovery follows stopping the second fan; another fan
remains at speed 1. Samples every ten solves cannot exclude all brief transients.
No controlled temperature/velocity trace or mass/energy budget is available here.

## Verification and exit status

The Commit 08 patch's Python checker passes the actual Commit 07 JSON with
`--sweeps 24`, its eight self-tests pass, and the three NumPy synthetic cases pass
(re-run at this documentation update). The developer subsequently ran the linked-source C# harness in Release: all
five groups passed, with four CS0649 warnings and no compilation errors.
Commit 08 and roadmap/status updates 09–10 are present on the remote branch.
Local 1.7 runtime through step 07 is demonstrated by user exports; full 1.6
compilation/runtime and an actual loaded-DLL identity for each export are not
documented in these logs. The Phase 2 reference implementation gate is complete;
this is not a production stability or full-engine test claim.
The broader runtime matrix belongs to Phase 3; restoring mixed-map coarse
acceleration belongs to Phase 3.5; optimization belongs to Phase 4.
