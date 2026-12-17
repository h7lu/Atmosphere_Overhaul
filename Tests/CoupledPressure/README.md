# Coupled pressure tests (Phase 2)

Run from repository root. The standalone console harness links the **actual**
two native files (`CoupledCoarse`, `CoupledDucts`)
without editing or copying them. It uses test doubles for topology, affine duct
evaluation and pressure buffers. No RimWorld
installation, Harmony or NuGet test framework required.
.NET 10 SDK is needed. A nonzero exit code signals failure.

```powershell
 dotnet run --project Tests/CoupledPressure/CoupledPressure.Tests.csproj -c Release
```

Three groups exercise the real linked basis builder: single and coupled rooms
(checked against an independent dense full-cell operator and explicit projection,
including duplicate and same-group ports), exterior fixed, closed/disconnected
ports and multiple duct blocks, nozzle exclusion, and multiple aggregates sharing
one component basis. These tests do **not** run the real atmospheric sweeps, native
duct response construction, connectivity rebuild, native recording internals,
transport or full engine.
Historical Phase 2 review: the then-seven groups passed (the coarse-correction groups were removed with their dead code) on the developer machine
(see [roadmap](../../dev-docs/plan/README.md)). Re-run this harness on current
source when changing the linked methods; the Phase 3.5-B04 acceptance tests
are separate and do not substitute for this suite.

The original v4 NumPy reference checks are preserved, independent of C#:

```powershell
python -m pip install numpy
python Tests/CoupledPressure/coarse_reference.py
```

Observed at review patch preparation: NumPy 3/3 reference cases passed. The
coupled diagnostics exporter and its JSON checker were removed with the
development diagnostics. No game assets or user logs are committed.

See `dev-docs/plan/phase2-native-duct-pressure/02-regression.md` for game tests.
