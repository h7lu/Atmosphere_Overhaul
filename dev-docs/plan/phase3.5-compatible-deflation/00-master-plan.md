# Phase 3.5 — Numerically consistent deflation integration

Status: planned; design choice contingent on Phase 3 evidence.

## Goal

Restore the useful convergence acceleration of the existing AO enclosure/
aggregate hierarchy on duct-enabled engines without reintroducing inconsistent
pressure/flow updates. Treat this as numerical compatibility, not merely a
runtime optimization. Preserve the validated isolated v4 path for A/B and rollback.

## Design and investigation

At fixed linearization, write `B = A + S Ys S^T`, `r = b - Ap - S F(p)`, with
`F(p) = F0 + Ys S^T p`. Each retained coarse level with basis Z must use
`Z^T B Z` and `Z^T r`, evaluated on the actual current pressure, including
boundary couplings and exact duct contributions. No extra unit conversion.

Inspect `DeflateEnclosures`, `DuctsCoarseBegin/Block/Enclosures/End`, and
`DeflateRegionMeans`. Reuse connectivity/aggregate arrays where valid; the
legacy first aggregate block already approximates the coupled operator, but
its later independent enclosure shift omits duct response in the denominator.
The fallback region-mean residual also omits ducts. Do not simply enable either
unchanged alongside the new correction or perform both legacy and native port
adjustments. Nozzle-touched groups and sky/open boundaries need explicit handling.

Compare candidate designs:

- A consistent coupled aggregate solve, including unducted aggregates; refresh
  residual after each correction and record final flow only once.
- A two-level hierarchy with coupled enclosure correction using the same
  operator and fresh residual after aggregate updates, if justified by measured
  finite-iteration convergence. An exact aggregate solve whose basis spans the
  enclosure basis makes an additional enclosure projection redundant in exact
  arithmetic; a limited approximate solve need not. Test, do not assume.
- A conservative hybrid acceleration for unrelated regions only, if coupling
  boundaries and exclusion rules can be proven consistent. Avoid independent
  scalar shifts that ignore cross-block response.

Choose the simplest design that meets the measured numerical gates. Review
fixed-linearization assumptions, topology changes, nozzle/choke interactions,
pressure-buffer ownership, and rollback/flow consistency before implementation.
Keep algorithm changes isolated from packed SOR, adaptive scheduling, broad
caching and physical model changes. Initial legacy fallback is not a general
safety fallback for the original unstable duct case.

## Acceptance and deliverables

Derive matrix/residual identities and verify against independent dense reference
or numerical derivative; test cross-level coupling, multiple networks, open
boundaries, singularity, cap and rollback. Re-run Phase 3 scenarios, especially
mixed maps, large rooms/narrow passages, nozzle/sky/temporal and topology changes.
Show restored nonselected-region convergence compared with the isolated reference
without loss of stability or exact final flow; no-duct dispatch stays unchanged.
Choose numerical tolerances and baselines from Phase 3 before implementation.
Deliver design decision record, isolated code/test commits, and controlled
comparison. Keep Legacy default until final review. Phase 4 entry requires
accepted numerical design and regression results, not merely faster timing.
