# Phase 3 — Controlled runtime regression procedure

## Preparation

Run the standalone tests in `Tests/CoupledPressure/README.md` first. Build and
deploy Release with sibling AO_DevTools. Record revision, loaded assembly hash,
map size, mod list, runtime settings (dt, sweeps, SOR/adaptive, choke/deflation),
fan settings and layout. Keep an unchanged backup of the save; use disposable
copies, never overwrite the permadeath original. Disable the old Harmony patch
for native tests, and do not enable both AO copies. Use a fresh reload of the same
starting save for each comparison. Record actions and approximate solve/tick
boundaries; prevent uncontrolled door opening where a sealed room is required.

For coupled-coarse numerical runs, select `Local: experimental duct RHS + coupled coarse (v4)`.
For RHS-only controls, select `Local: experimental duct RHS only (no coarse correction)`.
For either mode: profiler off; `Local: coupled diagnostics start/reset`; run the scenario;
`Local: coupled diagnostics stop`, then `Local: coupled diagnostics export JSON file`.
Export directory: `%LOCALAPPDATA%\AO-DuctDiagnostics\native\`. Export separate
sessions for each scenario or every ~500 solves to avoid losing early samples
in the 64-sample ring. A sample is a completed solve, not a game tick.
Use `check_diagnostics.py <file> --sweeps 24 --mode CoupledCoarse` for fixed
24-sweep reference cases; add `--allow-no-coarse` for no-eligible-region cases.
For RHS-only controls use `--sweeps 24 --mode RhsOnly`; require no coarse
outcomes and verify the profiler path separately (samples are not exhaustive).
Do not change solver mode within a diagnostic session. Do not infer
that a missing diagnostic session is a pass for legacy/no-duct controls; use
profiler path counts and baseline observations there.

For performance runs: disable numerical diagnostics; select mode, warm up,
reset native profiler, run 300–500 comparable solves and export JSON to
Player.log. Repeat in Summary and Detailed as separate runs, with a fresh
baseline and comparable GC/game conditions. Measure median, mean, P95, allocations,
path counts, actual sweeps; do not sum inclusive nested scopes. Legacy may be
unstable on the original problematic network; stop before destructive runaway
and use a stable control for steady-state timing, noting the limitation.

## Scenario matrix

| ID | Setup and procedure | Evidence / expected response |
|---|---|---|
| R01 | One closed 31-cell room and exterior grille on a common duct; reproduce original high overpressure save if available | Large positive pressure difference decays rather than growing; compare to v4 reference ~3,938 Pa initial. No artificial pressure reset mid-run. |
| R02 | Two then three closed rooms on same network, exterior open, fan off | Multiple eligible groups; bounded pressure differences; exact final flows; check individual room membership using port coordinates, not changing component IDs. |
| R03 | With three sealed rooms, fan 0%, 10%, 50%, 100%, each 50–100+ solves | Pressure responds in expected direction; near-sealed flow tends to decrease as pressure head builds. Verify fan index, direction and settings. |
| R04 | After maximum fan differential, switch off; observe 50–100+ solves | Recovery toward baseline, possible transient reverse flow; no sustained oscillation. |
| R05 | Open then close a room door (other rooms sealed) | Eligible group membership changes; no divergence; reclosure recovers. |
| R06 | Close then reopen indoor grille at fan max | Closed port zero flow; pressure recovery; reopening transient bounded. |
| R07 | Close then reopen exterior grille at fan max | Closed port zero flow; no sustained unsupported exhaust; bounded reopening. |
| R08 | Disconnect middle duct then reconnect | Duct component/port mapping changes and returns; no stale data; record temperatures as well as pressure. |
| R09 | No ducts, or all coupling inactive, legacy vs experimental switch | Original solver path, Packed/Adaptive if configured, no experimental solve count; matched initial conditions, verify existing behavior and performance. |
| R10 | Large unducted room and narrow passage on same duct-enabled engine | Compare local pressure/velocity response and cell residuals to legacy (separate scoped instrumentation if needed); check regression caused by absent legacy coarse acceleration. |
| R11 | Open duct-connected region and roof/sky coupling | Verify finite residual and plausible pressures, correct basis exclusion; do not require accepted corrections when none eligible. |
| R12 | Nozzle inlet/outlet/footprint overlaps closed duct rooms; include zero rate | Touched components excluded; exercise pressure response, compare baseline. Cell residual excludes nozzle terms: not a full equation metric. |
| R13 | Temporal patches enabled, with and without active duct coupling | Verify path dispatch and boundary conditions on all relevant engines; diagnostics only cover selected primary engine; additional instrumentation may be needed. |
| R14 | Repeat R02/R03 with Jacobi and iteration count not divisible by 8; include a controlled stiff-port case (see below) | Verify final sweep correction once, actual settings/path, numerical stability; no claim of performance parity with SOR. |

### Stiff duct response (PR #1 review follow-up)

Fixed 0.2 flow relaxation is not unconditionally stable. For a scalar Jacobi
port with fixed neighbors and atmospheric diagonal `d > 0`, duct derivative
`Y >= 0`, the lagged-flow error multiplier is `0.8 - 0.2 Y/d`; it exceeds
unit magnitude for `Y/d > 9`. This is a counterexample, not a full-map stability
criterion. Coarse correction every eight sweeps cannot guarantee stability in
between corrections or for excluded components; SOR also needs investigation.
Use disposable isolated cases, record response/diagonal ratios and stop on
unbounded/nonfinite flow. Keep the experimental path opt-in; do not promote it
or claim unconditional stability until a bounded/implicit coupling or a
justified admissibility guard has been designed and validated in Phase 3/3.5.
Do not silently switch solver paths in reference runs.

## Evaluation gates

- No gameplay-breaking wind/pressure/temperature runaway in the test interval;
  retain observed pressure, flow and temperature trajectories. Check direction of
  response, not just outcome counters. Large transients may be missed by sampling.
- All valid sampled final recordings; zero failed coupled solves, nonfinite cells
  and coarse errors.
  Default checker gates: projected residual after accepted correction <=1e-6
  (empirical from v4, not a universal mathematical tolerance), strictly reduced
  from its own before value, recorded flow gap <=1e-12 solver units, recorded
  pressure gap <=1e-6 Pa, max collective shift <=20,000 Pa. Report any exceptions
  explicitly; capped large perturbations may reduce residual substantially without
  meeting the reference absolute gate. Skip/reject may be legitimate but review
  reasons and verify rollback and actual pressure response. Do not change the
  numerical algorithm merely to satisfy a diagnostic gate.
- Report cell RMS/relative L2 and signed group sums separately. Near-zero
  projected residual does not imply local convergence. Use a comparable legacy
  residual only when the equation scope matches. Unrelated-space/nozzle/temporal
  behavior is a separate regression gate, not covered by the current smoke test.
- Actual final recorded flow matches final pressure evaluation; previous lagged
  flow is allowed to differ. Pressure and temperature are not verified solely by
  these data; no claim of physical mass/energy conservation.
- Keep the configured fixed-sweep reference budget; do not silently enable
  packed/adaptive or native deflation on the experimental branch.

Record PASS/FAIL/NOT RUN per scenario, with evidence file names and caveats.
Commit 07 already provided smoke evidence for multi-room/fan on/off and
changing eligibility, but do not mark all controlled scenarios complete.
