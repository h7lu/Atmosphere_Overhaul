# Phase 5 — Final verification and upstream review

Status: planned. No PR, release, default switch or Workshop update is authorized.

## Goal and entry conditions

Prepare a minimal, reproducible, maintainable upstream proposal for the duct
pressure bug fix. Require accepted Phase 3 regression evidence, Phase 3.5
numerical integration and Phase 4 performance results, or an explicit review
of any deferred item and its impact.

## Plan

- Rebase/merge against the intended upstream revision only after review; inspect
  intervening pressure, duct, topology, temporal and runtime changes. Preserve
  logical commits, shared 1.6/1.7 layout, Native/WebGpu, package/assembly names,
  original project defaults and tracked artifact policy. Resolve source changes
  without importing local tools, saves, logs or generated artifacts.
- Build/test Release for 1.7 and 1.6 when real references are available, document
  supported/unsupported combinations and optional module dependencies. Confirm
  loaded DLL identity and save compatibility on disposable copies. A shared
  source compile is not full integration/runtime verification.
- Repeat canonical R01–R14 plus Phase 3.5/4 targeted regressions, including large
  pressure transients, fan/door/grille/network changes, mixed regions, nozzles,
  temporal and packed/adaptive paths if supported. Check temperature and velocity
  as well as pressure; distinguish equation consistency from physical conservation.
  Run matched performance comparisons and longer stability sessions.
- Review failure behavior, diagnostics default-off, bounded storage, backward
  compatibility and selection/fallback policy. Decide with upstream maintainer
  whether to retain a developer comparison switch and when to make the candidate
  default; do not silently enable experimental paths. Avoid assuming legacy is
  a safe fallback for the known unstable scenario.
- Prepare PR title/body with root-cause evidence and uncertainty, numerical
  derivation, change rationale, concise reproduction, measured results, exact
  test status, compatibility limits, and rollback. Provide anonymized minimal
  evidence or reproducible instructions; obtain permission before publishing
  any user saves/logs or external reference material; check applicable licenses.

## Exit gate and deliverables

A reviewed candidate source revision, final regression matrix, build report,
controlled benchmark summary, known limitations, and proposed upstream PR
content. All claimed pass results must have evidence; explicitly list blocked
or untested cases. Resolve release/default-switch decisions separately with
maintainer approval. Open upstream PR or publish only on explicit instruction.
