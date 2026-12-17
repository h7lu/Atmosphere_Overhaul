#if RW17
using System;
using System.IO;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using Verse;
using MapKind = AtmosphereOverhaul.Simulation.AffineCycleAdmission.MapKind;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        [ThreadStatic] private static RecoverySave stockSave;

        // Reject a graph the writer could never preserve, including hidden
        // ports on a stopped fan. Preview keeps every carry with its owner.
        private void RequireFreshRecoverySave(int tick,bool general = false)
        {
            if (boundedDeliveryLedger != null || !engine.ProductionAffineScheduleEligible(settings))
                throw new InvalidOperationException("Unexpected recovery save domain.");
            gasManager.RequireBoundedCheckpointSpecies(ductNetwork);
            ductNetwork.PreviewBoundedCheckpoint(map.uniqueID, tick, true,
                new DuctDeliveries(map.uniqueID, engine.Width, engine.Height), general);
        }

        // SaveGame catches failures from SafeSaver. Its caller must still see
        // the failure before any queued scene change or shutdown can run.
        [HarmonyPatch(typeof(GameDataSaveLoader), "SaveGame", new[] { typeof(string) })]
        private static class RecoveryGameSave
        {
            [HarmonyPriority(Priority.First + 1)]
            private static void Prefix(string __0, out RecoverySave __state)
            {
                __state = null;
                RecoveryRequest.Active?.Enter(__0);
                if (stockSave != null) throw new InvalidOperationException("Nested recovery save.");
                if (Current.Game == null) return;
                var owners = Find.Maps.Select(m => m.GetComponent<AtmosphereMapComponent>()).ToArray();
                if (owners.Any(c => c?.recoveryLoadPending == true))
                    throw new InvalidOperationException("Cannot save an incomplete recovery load.");
                if (!owners.Any(c => c?.recovery != null)) return;
                if (Find.GameInfo.permadeathMode && __0 != Find.GameInfo.permadeathModeUniqueName)
                    throw new InvalidOperationException("Unexpected permadeath save name.");
                var hooks = Harmony.GetPatchInfo(AccessTools.Method(typeof(SafeSaver), "Save",
                    new[] { typeof(string), typeof(string), typeof(Action), typeof(bool) }));
                var output = Harmony.GetPatchInfo(AccessTools.Method(typeof(ScribeSaver), nameof(ScribeSaver.FinalizeSaving)));
                if (hooks == null || !hooks.Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(RecoveryWriter)) ||
                    !hooks.Postfixes.Any(p => p.PatchMethod.DeclaringType == typeof(RecoveryWriter)) ||
                    output == null || !output.Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(RecoveryOutput)) ||
                    !output.Postfixes.Any(p => p.PatchMethod.DeclaringType == typeof(RecoveryOutput)))
                    throw new InvalidOperationException("Missing recovery writer.");
                stockSave = __state = new RecoverySave(GenFilePaths.FilePathForSavedGame(__0),
                    Find.GameInfo.permadeathMode, owners);
            }

            private static Exception Finalizer(string __0, Exception __exception, RecoverySave __state)
            {
                if (__state != null)
                {
                    stockSave = null;
                    __state.End();
                    if (__state.Published)
                    {
                        if (__exception == null) RecoveryRequest.Active?.Confirm();
                        return __exception;
                    }
                    __exception = __exception ?? new InvalidOperationException("Game save did not write a verified recovery snapshot.");
                }
                if (RecoveryRequest.Active != null)
                    return __exception ?? new InvalidOperationException("Skipped recovery save.");
                if (__exception != null && (__state == null || !__state.Bound) && HasRecoveryOwner())
                    ReportSaveFailure(__0, __exception);
                return __exception;
            }
        }

        // Validate before SafeSaver returns, while lastSaveTick still points
        // at the previous successful save.
        [HarmonyPatch(typeof(SafeSaver), "Save", new[] { typeof(string), typeof(string), typeof(Action), typeof(bool) })]
        private static class RecoveryWriter
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix(string __0, string __1, ref Action __2, bool __3, out RecoverySave __state)
            {
                __state = stockSave;
                if (__state != null) __state.Bind(__0, __1, ref __2, __3);
            }

            private static void Postfix(string __0, RecoverySave __state, bool __runOriginal)
            {
                if (__state == null) return;
                if (!__runOriginal) throw new InvalidOperationException("Skipped recovery writer.");
                __state.Publish(__0);
            }
        }

        // SafeSaver.DoSave catches this failure before rotating the active
        // file. Check the actual output after Scribe closes its stream.
        [HarmonyPatch(typeof(ScribeSaver), nameof(ScribeSaver.FinalizeSaving))]
        private static class RecoveryOutput
        {
            private static void Prefix(ScribeSaver __instance, Stream ___saveStream, out string __state)
            {
                __state = stockSave != null && ReferenceEquals(__instance, Scribe.saver)
                    ? (___saveStream as FileStream)?.Name : null;
            }

            [HarmonyPriority(Priority.Last)]
            private static void Postfix(ScribeSaver __instance, string __state, bool __runOriginal)
            {
                if (stockSave != null && ReferenceEquals(__instance, Scribe.saver))
                    stockSave.Verify(__runOriginal ? __state : null);
            }
        }

        private bool PartialPauseMoversAbsent() => !gasManager.PauseHasMoverTransfers &&
            completedAirMoverTransfers.Count == 0 && installedJets.Count == 0 &&
            airMovers.Count == 0 && pendingAirMovers.Count == 0 && preparedAirMovers.Length == 0;

        // The stock save action already owns a paused world. Collect only work
        // that was dispatched before that action. Never run extra intervals.
        private void SettleRecoveryForSave()
        {
            RequireOrdinarySaveEntry();
            if (recovery == null || recovery.MainThread != Environment.CurrentManagedThreadId ||
                !Find.TickManager.Paused || patchSimulationTask != null || ductTopologyDirty ||
                !BoundedReceiversIntact() || !PartialPauseMoversAbsent() ||
                recovery.Active != (simulationTask != null) || recovery.Active != (boundedDuctCycle != null))
                throw new InvalidOperationException("Invalid recovery save boundary.");

            // ExposeData already joins the current worker during a stock save.
            // Move that join ahead of vanilla's grid snapshot, with no tick veto.
            var local = simulationTask;
            var gas = gasManager.PendingGasTask;
            try
            {
                local?.GetAwaiter().GetResult();
                gas?.GetAwaiter().GetResult();
                RequireOrdinaryWorkersHealthy();
            }
            catch (Exception failure) { LatchOrdinaryCycleFailure(failure); throw; }
            if (local != null) SettleBoundedSaveWorkers(refreshAtCollection: true);
            else if (gas != null)
            {
                if (gasManager.HasPendingDuctGas)
                    throw new InvalidOperationException("Unowned duct batch before save.");
                try { gasManager.CompleteScheduledBatchIfReady(true, allowDuctDrain: false); }
                catch (Exception failure) { LatchOrdinaryCycleFailure(failure); throw; }
            }
            ReconcileRecoveryEdits();
            RequireBoundedSaveSettled();
        }

        // Called on the paused map before binding a writer. No task waits
        // or additional tick. Never let Scribe perform a receiver payment
        // after vanilla has already written the packed gas grid.
        private void SettleBoundedSaveWorkers(bool refreshAtCollection = false)
        {
            RequireOrdinarySaveEntry();
            var local = simulationTask;
            var gas = gasManager.PendingGasTask;
            var graph = ductNetwork;
            var cycle = boundedDuctCycle;
            if (!Find.TickManager.Paused || patchSimulationTask != null ||
                local == null || !local.IsCompleted || (gas != null && !gas.IsCompleted) ||
                graph == null || cycle == null || graph != gasManager.Ducts || ductTopologyDirty ||
                masksDirty && !refreshAtCollection || !PartialPauseMoversAbsent() || (boundedMapGraph != null && !BoundedReceiversIntact()))
                throw new InvalidOperationException("Unready bounded save owner.");

            try
            {
                RequireOrdinaryWorkersHealthy();
                var batch = cycle.InspectQueued(graph, gasManager.Ducts);
                if (gas != null) gasManager.CompleteScheduledBatchIfReady(true, allowDuctDrain: false);
                RequireOrdinaryWorkersHealthy();
                if (gasManager.PendingGasTask != null || simulationTask != local || boundedDuctCycle != cycle ||
                    ductNetwork != graph || gasManager.Ducts != graph || graph.PendingGas.Count != 1 ||
                    graph.PendingGas[0] != batch || !PartialPauseMoversAbsent() || masksDirty && !refreshAtCollection || ductTopologyDirty ||
                    !Find.TickManager.Paused || patchSimulationTask != null ||
                    (boundedMapGraph != null && !BoundedReceiversIntact()))
                    throw new InvalidOperationException("Bounded save batch changed.");
                CompleteFinishedSimulation();
                RequireBoundedSaveSettled();
                if (ductNetwork != graph || graph.GasAmountRef != batch.Amount)
                    throw new InvalidOperationException("Bounded save lost its drain receipt.");
            }
            catch (Exception failure) { LatchOrdinaryCycleFailure(failure); throw; }
        }

        private void RequireBoundedSaveSettled()
        {
            RequireOrdinarySaveEntry();
            RequireOrdinaryWorkersHealthy();
            if (!Find.TickManager.Paused || simulationTask != null ||
                patchSimulationTask != null || gasManager.PendingGasTask != null || boundedDuctCycle != null ||
                ductNetwork == null || ductNetwork != gasManager.Ducts || ductTopologyDirty ||
                ductNetwork.Prepared || ductNetwork.PendingGas.Count != 0 || gasManager.HasPendingDuctGas ||
                !PartialPauseMoversAbsent())
                throw new InvalidOperationException("Unsettled bounded save.");
        }

        private (string Delivery, string History, string Interval) CaptureRecoverySnapshot(int tick)
        {
            RequireBoundedSaveSettled();
            CheckRecoveryDomain();
            if (!SettledPartialInputs(boundedMapKind == MapKind.GeneralDuct) || recovery == null || admittingSample != null ||
                recovery.Launch != lastSimulationLaunchTick || recovery.Launch != lastSynchronizedSimulationTick ||
                lastCompletedSimulationElapsedGameTicks != PartialInterval)
                throw new InvalidOperationException("Recovery save owner changed.");
            var snapshot = PreviewSettledRecovery(recovery, tick, lastPlantStatsRebuildTick, engine.CanopyShade,
                engine.WallLeak, ductNetwork, boundedMapKind, boundedCloseGrilleId, boundedDeliveryLedger);
            return (snapshot.Delivery, snapshot.History, WithVentHistory(snapshot.Interval, tick));
        }

        // One synchronous GameDataSaveLoader invocation. All maps owe exactly
        // one component receipt, including maps without a recovery queue.
        private sealed class RecoverySave
        {
            private sealed class Snapshot
            {
                internal AtmosphereMapComponent Owner;
                internal int Id;
                internal object Grid;
                internal uint[] Words;
                internal (string Delivery, string History, string Interval) Data;
            }

            private readonly Snapshot[] maps;
            private readonly int tick;
            private readonly Game game = Current.Game;
            private readonly bool backup;
            private readonly string target;
            private readonly BoundedSaveAttempt attempt;
            private bool verified;
            internal bool Bound { get; private set; }
            internal bool Published { get; private set; }

            internal RecoverySave(string path, bool leaveOldFile, AtmosphereMapComponent[] owners)
            {
                tick = CurrentGameTick;
                target = Path.GetFullPath(path);
                backup = leaveOldFile;
                if (!Find.TickManager.Paused || Scribe.mode != LoadSaveMode.Inactive ||
                    owners.Any(owner => owner == null) || owners.Distinct().Count() != owners.Length)
                    throw new InvalidOperationException("Missing recovery save owners.");
                foreach (var owner in owners)
                {
                    owner.RequireOrdinarySaveEntry();
                    if (owner.recovery != null) owner.SettleRecoveryForSave();
                }
                maps = owners.Select(Freeze).ToArray();
                attempt = new BoundedSaveAttempt(target, maps.Select(s =>
                    (s.Id, (object)s.Owner, s.Data.Delivery, s.Data.History, s.Data.Interval)).ToArray());
                foreach (var s in maps)
                    if (s.Words != null) attempt.BindGrid(s.Id, s.Owner, s.Words);
            }

            private Snapshot Freeze(AtmosphereMapComponent owner)
            {
                var map = owner.map;
                var s = new Snapshot { Owner = owner, Id = map.uniqueID, Grid = map.gasGrid };
                if (owner.recovery == null) return s;
                s.Data = owner.CaptureRecoverySnapshot(tick);
                s.Words = new uint[map.cellIndices.NumGridCells];
                for (int i = 0; i < s.Words.Length; i++) s.Words[i] = map.gasGrid.GetDirect(i);
                return s;
            }

            private void Check()
            {
                if (Current.Game != game || CurrentGameTick != tick || !Find.TickManager.Paused || Find.Maps.Count != maps.Length)
                    throw new InvalidOperationException("Moved recovery save clock or map set.");
                foreach (var s in maps)
                {
                    var owner = s.Owner;
                    var map = owner.map;
                    if (map.uniqueID != s.Id || map.gasGrid != s.Grid || !Find.Maps.Contains(map) ||
                        map.GetComponent<AtmosphereMapComponent>() != owner ||
                        (owner.recovery != null) != (s.Words != null))
                        throw new InvalidOperationException("Replaced recovery save owner.");
                    if (s.Words == null) continue;
                    if (owner.CaptureRecoverySnapshot(tick) != s.Data || map.cellIndices.NumGridCells != s.Words.Length)
                        throw new InvalidOperationException("Recovery payload changed.");
                    for (int i = 0; i < s.Words.Length; i++)
                        if (map.gasGrid.GetDirect(i) != s.Words[i])
                            throw new InvalidOperationException("Recovery grid changed.");
                }
            }

            internal void Bind(string path, string document, ref Action save, bool leaveOldFile)
            {
                if (Bound || target != Path.GetFullPath(path) || document != "savegame" ||
                    backup != leaveOldFile || Scribe.mode != LoadSaveMode.Inactive)
                    throw new InvalidOperationException("Wrong recovery save call.");
                save = attempt.Wrap(target, save, Check);
                Bound = true;
            }

            internal void Write(AtmosphereMapComponent owner)
            {
                if (!Bound || Published || Scribe.mode != LoadSaveMode.Saving)
                    throw new InvalidOperationException("Unbound recovery writer.");
                var data = maps.Single(s => s.Owner == owner).Data;
                if (data.Interval != null)
                {
                    Scribe_Values.Look(ref data.Delivery, CheckpointTag);
                    Scribe_Values.Look(ref data.History, HistoryTag);
                    Scribe_Values.Look(ref data.Interval, IntervalTag);
                }
                attempt.Complete(owner.map.uniqueID, owner);
            }

            internal void Verify(string file)
            {
                if (!Bound || verified || Scribe.mode != LoadSaveMode.Inactive ||
                    file != target && file != target + ".new")
                    throw new InvalidOperationException("Unexpected recovery output.");
                Check();
                attempt.VerifyOutput(file);
                verified = true;
            }

            internal void Publish(string path)
            {
                if (!verified || Published || Scribe.mode != LoadSaveMode.Inactive)
                    throw new InvalidOperationException("Unverified recovery output.");
                attempt.Published(Path.GetFullPath(path));
                Published = true;
            }

            internal void End() => attempt.EndCall();
        }
    }
}
#endif
