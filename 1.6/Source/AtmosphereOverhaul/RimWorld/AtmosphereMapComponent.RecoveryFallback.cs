#if RW17
using System;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    // External events that GeneralDuct Recovery
    // cannot carry yet (explosions, tornadoes, orbital beams, other mods' air
    // movers or step listeners, gravship hull air) no longer quarantine the
    // map. Recovery holds the event, keeps paying its own queue and, at the
    // first settled boundary (queue empty, no worker, no lag), hands the map to
    // Legacy, which applies the held event. After a calm period the map asks
    // for Recovery again; the usual boundary wait, entry envelope and warm-up
    // apply. Other maps keep the strict refusal.
    public sealed partial class AtmosphereMapComponent
    {
        internal const int RecoveryHandoffTicks = 600;     // 10 s at 1x to find a settled boundary
        internal const int RecoveryReentryQuietTicks = 2500; // one in-game hour without a cause

        private string recoveryFallback;       // cause while Recovery still owns the map
        private int recoveryFallbackTick = -1;
        private bool heldExplosion;            // explosion inputs held for Legacy
        private string recoveryReentry;        // cause after the handoff, until Recovery runs again
        private int recoveryQuietSince = -1;
        // The hold may take longer than 600 ticks when Recovery
        // drains slowly (fell behind, or faster game speed); only a hold
        // without progress fails.
        private int recoveryFallbackCommitted = -1, recoveryFallbackProgressTick = -1;
        // Repeated "fell behind" handoffs in a session double the calm wait.
        private int recoveryBehindHandoffs;

        private bool RecoveryFallbackEligible =>
            recovery != null && boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct;

        // Held external forcings are tolerated only while a handoff is pending.
        private bool RecoveryForcingsHeld => recovery != null && recoveryFallback != null;

        // Recovery is 1x only. A faster game
        // speed hands the map to Legacy; re-entry waits for 1x and calm.
        internal const string RecoverySpeedCause = "game speed above 1x";
        internal const string RecoveryBehindCause = "Recovery fell behind the game";
        internal const string RecoveryDisabledCause = "Duct Recovery setting is off";
        private static bool RecoverySpeedAbove1x =>
            Find.TickManager != null && Find.TickManager.CurTimeSpeed > TimeSpeed.Normal;

        private string RecoveryForcingCause()
        {
            if (!AtmosphereOverhaulSettings.DuctRecovery) return RecoveryDisabledCause;
            if (RecoverySpeedAbove1x) return RecoverySpeedCause;
            if (AtmosphereInterface.RecoveryListeners) return "atmosphere step listeners from another mod";
            if (vortexSources.Count != 0) return "tornado";
            if (beamSources.Count != 0) return "orbital beam";
            if (airMovers.Count != 0 || pendingAirMovers.Count != 0 || completedAirMoverTransfers.Count != 0)
                return "air movers from another mod";
            if (pendingShipAir.Count != 0) return "gravship hull air";
            return null;
        }

        private void NoteRecoveryFallback(string cause)
        {
            if (!RecoveryFallbackEligible || recoveryFallback != null) return;
            recoveryFallback = cause;
            recoveryFallbackTick = CurrentGameTick;
            recoveryFallbackCommitted = recovery.Committed;
            recoveryFallbackProgressTick = CurrentGameTick;
            Log.Message($"[AtmosphereOverhaul] Recovery handoff to Legacy requested on map {map.uniqueID} at {CurrentGameTick}: {cause}; " +
                $"queue {recovery.Inputs.Count}, committed {recovery.Committed}.");
        }

        // Main thread, before the Recovery tick work. Explosion inputs stay
        // in the live buffers; Recovery neither captures nor applies them.
        private void HoldRecoveryExplosion()
        {
            if (!explosionSimulationRequested || !RecoveryFallbackEligible) return;
            NoteRecoveryFallback("explosion");
            heldExplosion = true;
            explosionSimulationRequested = false;
        }

        // Settled exit boundary: Recovery stopped observing new intervals at
        // the request; every observed interval is paid, nothing is claimed or
        // running. The next Legacy launch pays the span since the last
        // committed tick from the live inputs, as after a speed change.
        // Returns true when Legacy owns the map.
        private bool TryReleaseRecovery(int tick)
        {
            if (recovery == null || recoveryFallback == null) return false;
            var r = recovery;
            bool settled = !r.Active && r.Inputs.Count == 0 && r.Environment.Count == 0 && admittingSample == null &&
                simulationTask == null && patchSimulationTask == null && gasManager.PendingGasTask == null &&
                !gasManager.HasPendingDuctGas && !boundedLaunchActive && boundedWindInputs == null &&
                boundedDuctCycle == null && (boundedDeliveryLedger == null || boundedDeliveryLedger.CanPreviewGeneral) &&
                !ductTopologyDirty && !masksDirty && !recoveryConnectionDirty &&
                lastSynchronizedSimulationTick == lastSimulationLaunchTick &&
                lastCompletedSimulationElapsedGameTicks == PartialInterval && tick > r.Committed;
            if (r.Committed != recoveryFallbackCommitted || recoveryFallbackProgressTick < 0)
            {
                recoveryFallbackCommitted = r.Committed;
                recoveryFallbackProgressTick = tick;
            }
            if (!settled)
            {
                if (tick - recoveryFallbackProgressTick > RecoveryHandoffTicks)
                    throw new InvalidOperationException(
                        $"Recovery handoff to Legacy ({recoveryFallback}) made no progress for {RecoveryHandoffTicks} ticks (pending since {recoveryFallbackTick}): " +
                        $"queue {r.Inputs.Count}, active {r.Active}, committed {r.Committed}, sync {lastSynchronizedSimulationTick}, " +
                        $"launch {lastSimulationLaunchTick}, elapsed {lastCompletedSimulationElapsedGameTicks}, admitting {admittingSample != null}, " +
                        $"tasks {simulationTask != null}/{patchSimulationTask != null}/{gasManager.PendingGasTask != null}, " +
                        $"pendingGas {gasManager.HasPendingDuctGas}, launching {boundedLaunchActive}, wind {boundedWindInputs != null}, " +
                        $"cycle {boundedDuctCycle != null}, ledger {boundedDeliveryLedger != null}, graph {ductTopologyDirty}.");
                return false;
            }
            string cause = recoveryFallback;
            // The map's settled delivery debt (gas owed to cells after duct
            // edits) has no Legacy owner: it is deposited into its cells now.
            // What a cell cannot hold is logged and dropped.
            string debt = "none", dropped = "none";
            if (boundedDeliveryLedger != null)
            {
                debt = boundedDeliveryLedger.OwedSummary();
                gasManager.DepositHandoffDeliveries(boundedDeliveryLedger, engine.ObstacleMask);
                dropped = boundedDeliveryLedger.OwedSummary();
            }
            lock (engineLock)
            {
                recovery = null;
                // A lagging owner launched its last cut after the cut's end;
                // the field is synchronized at the committed tick, so Legacy's
                // first launch pays the whole span from there.
                lastSimulationLaunchTick = lastSynchronizedSimulationTick = r.Committed;
                // Edits after the last cut are in the live map; Legacy reads
                // it directly (masks rebuild if dirty, graph rebuild below).
                ventHistory = null;
                recoveryPipeCells.Clear();
                recoveryDeviceDirty = false;
                recoveryDirtyTick = -1;
                boundedMapGraph = null;
                boundedMapKind = AffineCycleAdmission.MapKind.Off;
                boundedCloseGrilleId = null;
                boundedGasGrid = null;
                boundedDeliveryLedger = null;
                // Legacy rebuilds its registered graph at the next launch and
                // transfers duct state by cell and grille, as after any edit.
                ductTopologyDirty = true;
                recoveryFallback = null;
                recoveryFallbackTick = -1;
                recoveryFallbackCommitted = recoveryFallbackProgressTick = -1;
                if (heldExplosion) explosionSimulationRequested = true;
                heldExplosion = false;
            }
            ApplyPendingShipAir();
            recoveryReentry = cause;
            recoveryQuietSince = tick;
            if (cause == RecoveryBehindCause) recoveryBehindHandoffs++;
            Log.Message($"[AtmosphereOverhaul] Recovery handed map {map.uniqueID} to Legacy at {tick} ({cause}); committed {r.Committed}, delivery debt {debt} deposited, left {dropped}.");
            Messages.Message("AO_RecoveryHandoff".Translate(cause.Named("CAUSE")).Resolve(), MessageTypeDefOf.NeutralEvent, historical: false);
            return true;
        }

        private int RecoveryReentryWait => recoveryBehindHandoffs <= 1 ? RecoveryReentryQuietTicks :
            RecoveryReentryQuietTicks << System.Math.Min(recoveryBehindHandoffs - 1, 4);

        private string RecoveryCalmCause() =>
            explosionSimulationRequested || acousticHandoffStarted ? "explosion" : RecoveryForcingCause();

        // Legacy simulation ticks after a handoff: ask again once calm.
        private void TickRecoveryReentry(int tick)
        {
            if (recoveryReentry == null || recovery != null || requestedRecovery.HasValue || recoveryLoadPending) return;

            if (RecoveryCalmCause() != null) { recoveryQuietSince = tick; return; }
            if (tick - recoveryQuietSince < RecoveryReentryWait) return;
            // Kept until Recovery runs: a refused request (for example after
            // the speed went up again) restarts the calm wait.
            string cause = recoveryReentry;
            recoveryQuietSince = tick;
            RequestMapRecovery(AffineCycleAdmission.MapKind.GeneralDuct);
            if (!requestedRecovery.HasValue) return;
            autoRecoveryIssued = $"re-entry after {cause} at {tick}";
            Messages.Message("AO_RecoveryReentry".Translate().Resolve(), MessageTypeDefOf.NeutralEvent, historical: false);
        }

        // Saved so a reload neither loses a pending handoff nor skips the
        // calm wait. Held explosion inputs live in the unsaved incoming
        // buffers and are lost on a reload during the hold.
        private void ExposeRecoveryFallback()
        {
            Scribe_Values.Look(ref recoveryFallback, "aoRecoveryFallback");
            Scribe_Values.Look(ref recoveryFallbackTick, "aoRecoveryFallbackTick", -1);
            Scribe_Values.Look(ref recoveryReentry, "aoRecoveryReentry");
            Scribe_Values.Look(ref recoveryQuietSince, "aoRecoveryQuietSince", -1);
            Scribe_Values.Look(ref recoveryFallbackCommitted, "aoRecoveryFallbackCommitted", -1);
            Scribe_Values.Look(ref recoveryFallbackProgressTick, "aoRecoveryFallbackProgressTick", -1);
        }
    }
}
#endif
