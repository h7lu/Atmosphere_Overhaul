# Phase 0 — Isolated development and deployment environment

## Goal and scope

Establish a repeatable Windows build/deploy loop for AO 1.7 without modifying
Workshop files, upstream project defaults, shared source layout, package ID,
or tracked generated artifacts. Retain upstream in-place development workflow.

## Implementation and evidence

Sibling `AO_DevTools` contains `Build.ps1`, `Deploy.ps1`, `BuildAndDeploy.ps1`,
`DEVELOPMENT.md`, `BENCHMARKING.md` and `Extract-AtmosphereProfile.ps1`.
The 1.7 projects compile shared `1.6/Source` with `RW17`; supply installed game
and .NET reference paths at build time. Build in `artifacts/build/1.7/source`
outside the repository. Capture build log and successful-build marker (source
revision, game/SDK/ref versions, warnings/errors, SHA-256 and MVID). Record
uncommitted changes separately: a source commit alone does not identify a dirty
staged build. Deploy only verified outputs to `RimWorld/Mods/Atmosphere_Overhaul_Dev`,
including the existing runtime payload and compatibility assemblies; exclude
Source, generated intermediates and Workshop publishing identity.

The supplied AO_DevTools DEVELOPMENT.md records baseline upstream
`ecb798d3f7ac27d50995355416da2c1593107e8f`, RimWorld 1.7.5028 rev893,
SDK 10.0.301/ref 10.0.9, five existing warnings and zero errors. A later supplied
build-success.json records SDK 10.0.404/ref 10.0.15, Release, five warnings,
zero errors, and source marker `8cf4e0a51135a073114ad859d6751949a60caac5`;
this is an archived marker, not evidence of the latest branch build. Rebuilt
hashes and MVIDs differ from Workshop binaries and can vary with build inputs;
use them to identify actual artifacts, not as proof of source equivalence.

## Operational procedure

From repository root, with game closed:

```powershell
& ..\AO_DevTools\BuildAndDeploy.ps1
```

Inspect the success marker and verify the actually loaded local assembly. Both
AO copies use `acutus.AtmosphereOverhaul.release`; enable exactly one and restart.
Roll back by disabling the local copy and enabling Workshop, never deleting
Workshop assets. Keep disposable save copies outside the source tree.

## Later maintenance during Phase 2

- Windows PowerShell/MSBuild argument quoting failed with space-containing paths
  and a trailing backslash. Local Build.ps1 revision normalizes game/ref paths
  to forward slashes before invoking dotnet. Unblock the trusted downloaded
  script if required, rather than lowering execution policy globally.
- Repeated same-session builds hit AccessDenied on both output DLLs. The old
  MVID inspection used Assembly.LoadFrom in the parent PowerShell process.
  The replacement `Build_no_dll_lock.ps1` runs that inspection in a short-lived
  PowerShell child process; close the old parent session once to release locks.
  Subsequent user-supplied native runtime logs show the build/deploy workflow
  continued; a dedicated repeated-build timing/lock regression was not recorded.
- These fixes are local tooling maintenance, not AO source changes. The older
  supplied AO_DevTools ZIP does not contain the later replacement script.

## Status and limits

Established for 1.7. Full 1.6 game reference/build and optional compatibility
module rebuilds remain unverified; do not claim compatibility merely because
sources are shared. Preserve Native/WebGpu layout, assembly names and game
project defaults. Optional modules with missing dependency assemblies are not
implicitly rebuilt. Phase 1 instrumentation and later solver changes use this
same workflow.
