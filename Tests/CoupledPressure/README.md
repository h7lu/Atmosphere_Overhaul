# Coupled pressure tests (Phase 2)

Run from repository root. The standalone console harness links the **actual**
five native files (`CoupledCoarse`, `CoupledCoarseSolve`, `CoupledDucts`,
`CoupledDiagnostics`, `LocalAtmosphereProfiler`)
without editing or copying them. It uses test doubles for topology, affine duct
evaluation, pressure buffers, local sweeps and native recording. Numerical
diagnostics and profiling now use the real native implementations. No RimWorld
installation, Harmony or NuGet test framework required.
.NET 10 SDK is needed. A nonzero exit code signals failure.

```powershell
 dotnet run --project Tests/CoupledPressure/CoupledPressure.Tests.csproj -c Release
```

Seven groups exercise the real linked methods: single and coupled rooms,
independent dense projection, duplicate/same-group ports, exterior fixed,
closed/disconnected ports and multiple duct blocks, nozzle exclusion, empty
network, pivot/singular/nonfinite checks, collective shift cap, forced
backtracking/rejection/exception rollback, RHS preservation and final-flow
orchestration with SOR/Jacobi test seams (including refreshed RHS), diagnostic
ordinal recovery after failed solves, pressure mean rounding, concurrent
profiler recording/export with ring wraparound, and reset generation isolation.
Fault injection deliberately makes mock flow response inconsistent to exercise defensive code. These tests do
**not** run the real atmospheric sweeps, native duct response construction,
connectivity rebuild, native recording internals, transport or full engine.
The original five C# groups passed on the developer machine; the review
follow-up adds two groups and must be re-run locally (no .NET SDK in the
patch preparation environment).

The original v4 NumPy reference checks are preserved, independent of C#:

```powershell
python -m pip install numpy
python Tests/CoupledPressure/coarse_reference.py
```

The following checks use only Python 3.9+ standard library and accept UTF-8 BOM
exports. The first tests the checker with positive and mutated fixtures; the
second validates a real exported log. Use the actual path to your JSON.

```powershell
python Tests/CoupledPressure/test_check_diagnostics.py
python Tests/CoupledPressure/check_diagnostics.py "C:\path\to\coupled_export.json" --sweeps 24
```

Use `--mode RhsOnly` for a required RHS-only control, or `--mode CoupledCoarse`
for a required coupled-coarse run. `--allow-no-coarse` permits a session with
no accepted correction; by itself it does not identify the mode. `--projected-limit`
changes the empirical absolute residual gate for a documented scenario. A pass
checks consistency and selected numerical criteria, not all physical behavior.
The checker may warn about rejected/skipped attempts or nozzle-excluded terms.

Observed at review patch preparation: NumPy 3/3 reference cases passed; checker
self-tests 11/11 passed; Commit 07 JSON 554 solves / 56 retained samples passed
with no failed checks. No game assets or user logs are committed.

See `dev-docs/plan/phase2-native-duct-pressure/02-regression.md` for game tests.
