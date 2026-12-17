#if RW17
using System;
using System.Linq;
using System.Security.Cryptography;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Simulation;
using Verse;
using MapKind = AtmosphereOverhaul.Simulation.AffineCycleAdmission.MapKind;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        private bool recoveryLoadPending;
        private DuctDeliveries boundedDeliveryLedger;
        private const string CheckpointTag = "aoDuctDelivery";
        private const string HistoryTag = "aoDuctHistory";
        private const string IntervalTag = "aoDuctInterval";
        private string checkpointLoaded, checkpointHistory, intervalSaved;
        private int checkpointRead;
        private byte[] restoredOxygenHash;

        // RecoverySave.Write owns the saving side of these tags.
        private void ExposeDeliveryCheckpoint()
        {
            if (Scribe.mode == LoadSaveMode.LoadingVars) ReadRecoverySave();
        }

        // Only the 1.7 build reads Recovery saves. Legacy maps have none of these tags.
        private void ReadRecoverySave()
        {
            Scribe_Values.Look(ref checkpointLoaded, CheckpointTag);
            Scribe_Values.Look(ref checkpointHistory, HistoryTag);
            Scribe_Values.Look(ref intervalSaved, IntervalTag);
            if (checkpointLoaded == null && checkpointHistory == null && intervalSaved == null) return;
            recoveryLoadPending = true;
            checkpointRead++;
        }

        // Early field access can arm new-map seeding before FinalizeInit restores
        // the saved map. Only a complete recovery save owns both fields.
        private bool BindSavedAirFields()
        {
            if (!recoveryLoadPending) return false;
            if (intervalSaved == null || !loadedFromSave || checkpointRead != 1)
                throw new InvalidOperationException("Missing recovery interval.");
            string saved = intervalSaved;
            int start = saved.IndexOf('|', 3) + 1;
            int end = saved.IndexOf('|', start);
            RequireSavedAir(saved.StartsWith("R2|", StringComparison.Ordinal) &&
                start > 4 && end > start && end - start < 1100000, "pending air window");
            saved = saved.Substring(start, end - start);
            RequireSavedAir(saved.Length<1100000,"interval length");
            byte[] bytes=Convert.FromBase64String(saved);
            if (bytes.Length<4 || BitConverter.ToInt32(bytes,0)!=ResidualMagic)
                throw new InvalidOperationException("Invalid recovery air window.");
            RequireSavedAir(bytes.Length>=80 && bytes.Length<=750113 && !vacuumSeedPending &&
                savedTemperatureBytes?.Length==engine.Size*2 && savedOxygenBytes?.Length==engine.Size &&
                SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length-32)),
                "incomplete paused air fields");
            int length=BitConverter.ToInt32(bytes,4);
            restoredOxygenHash=SHA256.HashData(savedOxygenBytes);
            RequireSavedAir(length>=4 && length<=bytes.Length-80 &&
                bytes.AsSpan(8+length,32).SequenceEqual(restoredOxygenHash), "saved oxygen bytes changed");
            staleAirSeedPending=false;
            legacyLoadSeedPending=false;
            return true;
        }

        private static void RequireSavedAir(bool ok, string reason)
        { if (!ok) throw new InvalidOperationException("Saved air fields: " + reason); }

        private void CheckSavedAirFields(float[] temperature)
        {
            RequireSavedAir(restoredOxygenHash.SequenceEqual(SHA256.HashData(engine.Oxygen.Read)),
                "oxygen changed during map rebuild");
            for (int i=0;i<engine.Size;i++)
            {
                if (engine.ObstacleMask[i]<=0f) continue;
                RequireSavedAir(Bits(temperature[i])==Bits(engine.Temperature.Read[i]),"active temperature changed during map rebuild");
            }
        }

        // Map finalization can run on a loading thread. Bind the clock and
        // receivers on the main thread, before the first post-load game tick.
        private void ScheduleRecoveryLoad()
        {
            int tick = CurrentGameTick;
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                try
                {
                    lock (engineLock)
                    {
                        if (!recoveryLoadPending || checkpointRead != 1 || !loadedFromSave ||
                            Scribe.mode != LoadSaveMode.Inactive || CurrentGameTick != tick ||
                            map.GetComponent<AtmosphereMapComponent>() != this || !Find.Maps.Contains(map) ||
                            ordinaryCycleFailure != null || recovery != null || completedSteps != 0 ||
                            lastSimulationLaunchTick != -1 || lastSynchronizedSimulationTick != -1 ||
                            restoredOxygenHash == null || boundedMapGraph != null || boundedDeliveryLedger != null ||
                            partialAnchor != -1 || partialRestored || coarseSimulationPending)
                            throw new InvalidOperationException("Invalid recovery load boundary.");
                        RefreshRuntimeSettings();
                        bool general = DuctNetwork.IsGeneralHistory(checkpointHistory);
                        // Ordinary empty maps have no graph. A saved general owner
                        // needs the exact (possibly empty) registered geometry to
                        // authenticate V2 and its pending inputs before installation.
                        if (ductNetwork == null && (ductTopologyDirty || general)) RebuildDuctNetwork(general);
                        if (!SettledPartialInputs(general) || !RecoveryInputsReady() || preparedDucts != null ||
                            (!general && (ductGrilleComps.Length != 4 || ductFanComps.Length != 1)) ||
                            !engine.ProductionAffineScheduleEligible(settings))
                            throw new InvalidOperationException("Unavailable recovery load domain.");
                        var next = ductNetwork.RestoreBoundedHistory(map.uniqueID, tick, true, checkpointHistory,general);
                        gasManager.RequireBoundedCheckpointSpecies(next);
                        var ledger = DuctDeliveries.Restore(map.uniqueID, engine.Width, engine.Height, checkpointLoaded);
                        var grilles = next.Grilles.Select(g => ductGrilleComps.Single(c =>
                            c.parent.thingIDNumber == g.Id)).ToArray();
                        var record = PreviewRestoredInterval(intervalSaved, tick, next, MapKind.Off, null,
                            checkpointLoaded, checkpointHistory, readOwner: true);
                        if (record == null || general != (record.Kind==MapKind.GeneralDuct) || record.Kind == MapKind.StoppedFan &&
                            (next.HasFanMomentum || ductFanComps[0].EffectiveSpeed != 0f))
                            throw new InvalidOperationException("Invalid restored recovery commands.");
                        ventHistory.CheckTimeline(record.State.Committed, record.State.Observed,
                            record.State.Inputs.Select(cut => cut.End));
                        engine.RequireBoundedSupportBudget(next, record.Kind, settings, general
                            ? (record.State.Environment.Count != 0 ? record.State.Environment.Peek().Commands :
                                CaptureRecoveryDevices(MapKind.GeneralDuct)) : null);
                        try
                        {
                            installingRecovery = true;
                            InstallRecovery(record, tick, next, grilles, ledger);
                        }
                        finally { installingRecovery = false; }
                        recoveryLoadPending = false;
                        checkpointLoaded = checkpointHistory = intervalSaved = null;
                        restoredOxygenHash = null;
                    }
                    ReportRecoveryQueue();
                }
                catch (Exception failure) { LatchOrdinaryCycleFailure(failure); }
            });
        }

        private void InstallRecovery(PendingEnvironment record, int tick, DuctNetwork next,
            CompVentGrille[] grilles, DuctDeliveries ledger)
        {
            bool general = record.Kind==MapKind.GeneralDuct;
            var fanOrder=next.Fans.Select(f=>Array.FindIndex(ductFanComps,c=>c.parent.thingIDNumber==f.Id)).ToArray();
            if (!BoundedHardwareMatches(next, grilles,fanOrder) || ductGrilles.Count != grilles.Length ||
                !grilles.All(g => ductGrilles.Contains(g)) || ductFans.Count != fanOrder.Length ||
                !fanOrder.All(i=>ductFans.Contains(ductFanComps[i])) || !RecoveryInputsReady() ||
                engine.CanopyShade?.Length != engine.Size || engine.TranspirationRate?.Length != engine.Size ||
                (general ? !next.GeneralActiveHardware(GuardedPortBlock.MaxPorts)
                 : grilles.Any(g => g.EffectiveOpening != 1f &&
                    !(g.parent.thingIDNumber == record.CloseId && g.EffectiveOpening == 0f))))
                throw new InvalidOperationException("Invalid recovery receiver.");
            if (general) CaptureRecoveryDevices(MapKind.GeneralDuct);
            var fans=fanOrder.Select(i=>ductFanComps[i]).ToArray();
            partialAnchor = record.State.Observed;
            if (!RestorePendingInputs(record, tick, next, ledger, checkpointLoaded, checkpointHistory))
                throw new InvalidOperationException("Pending recovery inputs or delivery refused: " +
                    (pendingRestoreRefusal ?? "unknown") + ".");

            ductGrilleComps = grilles;
            for (int i = 0; i < grilles.Length; i++) ductGrilles[i] = grilles[i];
            ductFanComps = fans;
            for (int i = 0; i < fans.Length; i++) ductFans[i] = fans[i];
            gasManager.Ducts = ductNetwork = next;
            boundedDeliveryLedger = ledger;
            OptInBoundedMap(record.Kind, record.CloseId);
            record.Canopy.CopyTo(engine.CanopyShade, 0);
            Array.Clear(engine.TranspirationRate, 0, engine.Size);
            lastPlantStatsRebuildTick = record.CanopyTick;
            engine.WallLeak = record.Wall;
            recovery = record.State;
            lastSimulationLaunchTick = lastSynchronizedSimulationTick = lastStepPreparingTick = recovery.Launch;
            lastCompletedSimulationElapsedGameTicks = PartialInterval;
            coarseSimulationPending = recovery.Inputs.Count > 0;
            CheckRecoveryDomain();
            if (general)
            {
                NoteRecoveryOrigin($"Recovery restored from checkpoint (committed {recovery.Committed}, {recovery.Inputs.Count} pending cuts)");
                // A restore above the envelope runs the pressure warm-up too.
                lock (engineLock) engine.ArmRecoveryPressureWarmup(next);
                LogRecoveryPressureWarmup();
            }
        }
    }
}
#endif
