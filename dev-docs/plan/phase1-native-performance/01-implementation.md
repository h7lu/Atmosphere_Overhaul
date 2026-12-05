# Phase 01: Native performance instrumentation and baseline

## Goal

- Deliver opt-in native instrumentation and local repeatable benchmark instructions without changing pressure algorithms or model parameters.

## Scope

- Instrument engine and map simulation scopes, temporal patches, compressible solver paths, duct coupling/coarse correction, and duct gas transport.
- Export bounded timing/allocation summaries and contextual settings as one machine-readable JSON log record.
- Update local AO_DevTools development/benchmark documentation and add a Player.log extraction helper.

## Non-goals

- Integrating the v4 duct pressure correction algorithm.
- Changing pressure solver branches, solver settings, physical models, or simulation parameters.
- Running a long in-game A/B benchmark or saving over an existing test save.
- Changing MSBuild defaults, output paths, tracked intermediate policies, or pushing to a remote.

## Affected files

- 1.6/Source/AtmosphereOverhaul/Simulation/LocalAtmosphereProfiler.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/LocalAtmosphereEngine.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/LocalAtmosphereEngine.Compressible.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/LocalAtmosphereEngine.PackedSor.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/LocalAtmosphereEngine.Ducts.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/LocalAtmosphereEngine.Enclosures.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/LocalAtmosphereEngine.Choke.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/LocalAtmosphereEngine.Nozzles.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/DuctNetwork.cs
- 1.6/Source/AtmosphereOverhaul/Simulation/Patches/TemporalPatchManager.cs
- 1.6/Source/AtmosphereOverhaul/RimWorld/AtmosphereMapComponent.cs
- 1.6/Source/AtmosphereOverhaul/RimWorld/AtmosphereMapComponent.Ducts.cs
- 1.6/Source/AtmosphereOverhaul/Gases/AtmosphereGasManager.Ducts.cs
- 1.6/Source/AtmosphereOverhaul/Debugging/AtmosphereDebugActions.cs
- AO_DevTools/DEVELOPMENT.md, AO_DevTools/BENCHMARKING.md, AO_DevTools/Extract-AtmosphereProfile.ps1 (sibling, outside the Git worktree)

## Implementation steps

- Inspect existing diagnostics, consumers, temporal-patch execution, parallel solver passes, and AO_DevTools build/deploy behavior.
- Add a reusable profiler with fixed sample rings, same-thread nested timing accounting, session memory/GC counters, and a JSON export.
- Wrap existing operations with scopes and record the actual solver path and sweep count.
- Add runtime developer actions for mode selection, reset, and export.
- Document the baseline limitations, workload controls, fixed windows, repetitions, and stable/unstable duct scenario separation.
- Review the diff for algorithm changes, run the staged build/deploy, and report in-game validation that remains outstanding.

## Acceptance criteria

- Profiling is Off on startup and exposes runtime Off/Summary/Detailed modes.
- Timers do not operate per cell; detailed scopes are bounded and make no per-invocation heap allocations in the profiler.
- Inclusive and exclusive timing are named separately; current-thread allocation is not called total solver allocation.
- Export includes finite/null-safe timing and solver statistics, context, GC deltas, and the documented residual scope.
- Existing Packed SOR and solver selection statements remain intact; no pressure algorithm or model parameter changes.
- AO_DevTools documents an exact warm-up and fixed-window procedure, repeated runs, save-copy rules, and separate unstable-duct correctness checks.
- Successful 1.7 staged build/deployment is recorded; generated artifacts remain outside the upstream checkout.

## Validation commands

- PowerShell 7: ..\AO_DevTools\BuildAndDeploy.ps1

## Manual smoke tests

- In RimWorld Developer mode, select Summary and Detailed, warm up, reset, run a short window, and export one Player.log record per mode.
- Parse the exported JSON using Extract-AtmosphereProfile.ps1 and check event counts, finite durations, context, solver path, and GC values.
- Use only a disposable copy of the stable duct save; keep the unstable duct case to the documented short correctness check.
- These in-game checks are not run in the code-only build workflow and must be performed by the user if no game/save is available.

## Rollback risks

- The native source instrumentation can be reverted as a phase-sized file set; it adds no persisted save fields or solver state.
- Build/deploy uses the documented isolated AO_DevTools staging and development mod directory; the Workshop mod remains untouched.
- Do not revert, stage, or commit the pre-existing tracked obj changes.

## Progress

- Source instrumentation, developer actions, and AO_DevTools benchmark docs are implemented.
- Final review, JSON extraction smoke, netstandard2.1 profiler compile, and 1.7 Release build/deployment passed.
- In-game mode comparison and duct scenario checks remain manual because no benchmark save was supplied.

## Decision log

- Keep the residual diagnostic unchanged; label it in JSON and docs as excluding duct/nozzle coupling.
- Count map simulation cycles separately from engine calls and temporal patch advances; record game ticks only as context.
- Capture dimensions, active cells, topology counts, and solver settings at reset, outside measured simulation loops.
- Use current-thread allocation deltas per scope; report process-wide allocated bytes only on RW17, and include heap-size snapshots/GC deltas on both versions.
- The original baseline already has duct coarse correction in DeflateEnclosures; time DuctsCoarseBegin/Block/Enclosures/End without adding a correction.

## Outcomes / Retrospective

- `BuildAndDeploy.ps1` succeeded for RimWorld 1.7.5028 rev893 with .NET SDK 10.0.404 and reference pack 10.0.15: 5 existing warnings, 0 errors. The deployed main assemblies matched the successful-build marker hashes.
- A temporary smoke harness parsed `ao.native-profile.v1`, finite timing fields, nested scopes, Packed SOR path metadata, and the extracted `Player.log` record. The profiler also compiled against the netstandard2.1 reference pack without `RW17`.
- The full RimWorld 1.6 integration build was unavailable because this environment has only the 1.7 game assemblies. The in-game Off/Summary/Detailed benchmark and stable/unstable duct scenario checks were not run; follow `AO_DevTools/BENCHMARKING.md` using disposable save copies.
- Deployment reported the expected shared package ID with the Workshop copy. Enable only one AO copy at a time.
- Pre-existing tracked `obj` changes and generated build artifacts were excluded from the phase commit. The AO_DevTools documentation and extraction helper remain in the sibling local tools directory.
