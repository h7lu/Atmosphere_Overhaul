# Native performance instrumentation and baseline

## Issue Target And Scope Summary

- Issue target: User-provided Phase 1 request
- Title: Native performance instrumentation and baseline
- Source plan: None
- Scope: Add opt-in native performance instrumentation to the original AO solver at baseline commit ecb798d3f7ac27d50995355416da2c1593107e8f, document and provide a repeatable in-game benchmark, then build and deploy through the sibling AO_DevTools workflow.

## Strategy

- Reuse existing projection timing and solve diagnostics; retain their semantics.
- Add Off, Summary, and Detailed modes with bounded in-memory timing samples and on-demand JSON export.
- Instrument the map simulation cycle, temporal patch path, solver stages, existing duct coarse correction, and duct transport/advection without changing numerical work.
- Keep profiling entry points in the developer action menu and keep benchmark scripts/configuration in AO_DevTools.
- Verify source-only changes, build the shared source in RimWorld 1.7, deploy through BuildAndDeploy.ps1, and document in-game steps that cannot be run in this session.

## Phase Order

1. [Native performance instrumentation and baseline](01-implementation.md)

## Phase Dependencies

- Phase 1 has no phase dependency beyond resolved issue context.

## Source Of Truth Decisions

- `00-master-plan.md` is the phased implementation plan source of truth.
- Phase files in this directory define phase-local scope and validation.
- Earlier monolithic plans are input material only unless explicitly retained.

## Global Validation Expectations

- PowerShell 7: ..\AO_DevTools\BuildAndDeploy.ps1

## Known Risks And Assumptions

- Instrumentation adds a mode read at timed method boundaries while Off; Detailed mode adds timestamp/allocation reads and atomic aggregation.
- Per-event allocation data is current-thread only and does not include parallel worker allocations. The process-wide allocation counter is compiled for RW17; 1.6 reports it as unavailable.
- Percentiles use the most recent 512 samples per event; the maximum and means cover the full reset interval.
- A local in-game save and stable duct-network workload are not supplied as a task artifact; benchmark runs remain a documented manual follow-up.
- Existing generated obj files were already dirty before this phase and must remain outside the phase commit.
