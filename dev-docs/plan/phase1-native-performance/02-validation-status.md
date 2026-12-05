# Phase 1 — validation status after native solver experiments

The original [implementation record](01-implementation.md) remains the historical
source for Phase 1. It records the successful 1.7 Release build/deployment, profiler
smoke harness, netstandard2.1 profiler compilation and JSON extraction check.
Phase 1 reference revision: `dc2a06885070c3f7660ffc26fd9c17dff2605b83`.

Subsequent in-game Phase 2 exports demonstrate that the Summary and Detailed
instrumentation operates on the experimental paths; detailed new events were
added in Phase 2 commit 06. This does not establish the original solver's
controlled performance baseline. The two sessions (383 Summary solves and
328 Detailed solves) have different conditions, GC states and measurement modes.
See the [Phase 2 record](../phase2-native-duct-pressure/01-implementation.md)
for their values. Do not treat the difference as speedup caused by instrumentation.

## Outstanding comparison

Use AO_DevTools/BENCHMARKING.md and Phase 3's scenario procedure. Measure matched
stable legacy/reference workloads separately from the destructive instability
case. Record warm-up, fixed solve windows, repeats, actual path and sweeps,
mean/median/P95, allocation semantics, and GC context. Off mode is default;
measure its overhead only by a controlled external timing comparison. Preserve
512-sample percentile semantics and the original residual diagnostic (duct and
nozzle terms excluded). No controlled legacy A/B or full 1.6 integration benchmark
has been verified at this snapshot.
