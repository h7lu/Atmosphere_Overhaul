#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public static partial class AtmosphereInterface
    {
        internal static bool RecoveryListeners => StepPreparing != null || StepApplied != null;
    }

    public sealed partial class AtmosphereMapComponent
    {
        // Recovery at Normal speed. Only supported hardware, verified edits and
        // additive producers. Admission and command checks remain live.
        private sealed class RecoverySample
        {
            internal float Temperature, Humidity, Pressure, Sun, Fan;
            internal AffineCycleAdmission.DeviceCommands Commands;
            // Existing profile checks and historical diagnostics use projections.
            internal float FanAtCut => Commands.SingleFanTarget;
            internal AffineCycleAdmission.PoweredLayout Layout => Commands.ToPoweredLayout();
            internal float SpeedFor(int id) => Commands.SpeedFor(id);
            internal Vector2 Wind;
            internal float? Skin;
            internal float[] Canopy;
            internal LocalAtmosphereEngine.WallLeakPairs Wall;
        }

        private sealed class NormalRecovery
        {
            // The queue holds 48 cuts (288 ticks, about 5 s at 1x)
            // so the backlog right after a Legacy save's pressure warm-up can
            // drain instead of stopping play. Older saves hold at most 24.
            internal const int Limit = 48;
            internal readonly int MainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            internal readonly Queue<IntervalOffers> Inputs = new Queue<IntervalOffers>(Limit);
            internal readonly Queue<RecoverySample> Environment = new Queue<RecoverySample>(Limit);
            internal int Committed, Observed, Launch, CompletedAt, SkinSamples, CanopySamples, Generation;
            internal int LastCanopy = int.MinValue;
            internal bool Active;

            // Session-only queue notice state. Not checkpoint data or an admission limit.
            internal int QueueWarningLevel;
            // The newly crossed notice level (1 at half, 2 at three quarters
            // of Limit) or 0; rearmed at a third of Limit or below.
            internal int NoteQueueLevel(int count)
            {
                int level = count >= Limit * 3 / 4 ? 2 : count >= Limit / 2 ? 1 : 0;
                if (count <= Limit / 3) QueueWarningLevel = 0;
                if (level <= QueueWarningLevel) return 0;
                QueueWarningLevel = level;
                return level;
            }

            // Preserve the byte representation of a historical restored owner.
            internal bool LegacyDeviceEncoding;

            // Stage the entire unclaimed queue before the graph is retired.
            // No sample is changed by this preview; the map publishes these
            // commands only after accepting the new graph and ledger.
            internal AffineCycleAdmission.DeviceCommands[] PreviewDeviceRebind(int[] oldFans,int[] oldGrilles,
                int[] nextFans,int[] nextGrilles)
            {
                if (Active || Inputs.Count != Environment.Count || Inputs.Count > Limit || LegacyDeviceEncoding ||
                    Inputs.Any(c => c.Claimed || c.Generation != Generation))
                    throw new InvalidOperationException("Unsettled recovery device rebind.");
                return Environment.Select(s => s.Commands.RebindAfterEdit(oldFans,oldGrilles,nextFans,nextGrilles)).ToArray();
            }

            internal void RebindWalls(System.Func<int, LocalAtmosphereEngine.WallLeakPairs> atStart)
            {
                int start = Committed;
                foreach (var sample in Environment)
                {
                    if (!Active || start != Committed) sample.Wall = atStart(start);
                    start += PartialInterval;
                }
            }
        }

        internal void RequireStableReleaseTemperature()
        {
            if (recovery != null && simulationTask != null)
                throw new InvalidOperationException("Relative release during isolated recovery work.");
        }

        private NormalRecovery recovery;
        private RecoverySample admittingSample;
        private RecoverySample LaunchSample => recovery != null && recovery.Environment.Count != 0
            ? recovery.Environment.Peek() : admittingSample;

        private (AffineCycleAdmission.MapKind Kind, int? CloseId)? requestedRecovery;
        private string recoveryRequestRefusal;
        // A general request made before the first paid Normal boundary (for
        // example straight after a cold load) waits for that boundary. The wait
        // is bounded; the boundary rules themselves are unchanged.
        internal const int RecoveryRequestWaitTicks = 600;
        private int recoveryRequestTick = -1;
        private string recoverySeedWait; // last envelope refusal while waiting

        // Player notice; implemented in RecoveryNotices.cs.
        partial void NoteRecoveryRequestRefused(AffineCycleAdmission.MapKind kind, string reason);

        internal void RequestMapRecovery(AffineCycleAdmission.MapKind kind, int? closeId = null)
        {
            if (recovery != null || boundedMapGraph != null || requestedRecovery.HasValue || recoveryLoadPending)
            {
                Log.Warning("[AtmosphereOverhaul] Map already has a recovery request or owner.");
                return;
            }
            if (kind == AffineCycleAdmission.MapKind.GeneralDuct) recoveryRequestRefusal = null;
            requestedRecovery = (kind, closeId);
            recoveryRequestTick = CurrentGameTick;
            recoverySeedWait = null;
            Log.Message("[AtmosphereOverhaul] Isolated recovery requested. Use Normal and a disposable save. " +
                "New recovery saves require this build.");
        }

        // With the Duct Recovery setting on, a player home map requests
        // GeneralDuct Recovery by itself when it finishes loading or
        // generating. The request takes the same path as the debug
        // action: boundary wait, entry envelope and warm-up apply, and a
        // refusal leaves Legacy running with the usual one-time message.
        // A save that carries a Recovery checkpoint restores it instead.
        private string autoRecoveryIssued, autoRecoverySkipped;

        internal static string AutoRecoverySkip(bool playerHome, bool restoring, bool owned, bool requested)
            => !AtmosphereOverhaulSettings.DuctRecovery ? "the Duct Recovery setting is off" :
               restoring ? "saved Recovery checkpoint restores instead" :
               owned ? "map already has a bounded owner" :
               requested ? "a request is already waiting" :
               !playerHome ? "not a player home map (use the debug action)" : null;

        internal void AutoRequestRecovery(bool playerHome, string origin)
        {
            autoRecoveryIssued = null;
            autoRecoverySkipped = AutoRecoverySkip(playerHome, recoveryLoadPending,
                recovery != null || boundedMapGraph != null,
                requestedRecovery.HasValue);
            // A map handed to Legacy waits for its calm hour.
            if (autoRecoverySkipped == null && recoveryReentry != null)
                autoRecoverySkipped = $"Legacy after {recoveryReentry}; waiting for a calm hour";
            if (autoRecoverySkipped != null) return;
            RequestMapRecovery(AffineCycleAdmission.MapKind.GeneralDuct);
            if (requestedRecovery.HasValue) autoRecoveryIssued = $"{origin} at {CurrentGameTick}";
        }

        internal string AutoRecoveryState()
            => autoRecoveryIssued == null ? "n.a." + (autoRecoverySkipped != null ? " (" + autoRecoverySkipped + ")" : "") :
               requestedRecovery.HasValue ? $"issued on {autoRecoveryIssued}, waiting" :
               recovery != null && boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct ? $"issued on {autoRecoveryIssued}, activated" :
               recoveryRequestRefusal != null ? $"issued on {autoRecoveryIssued}, refused: {recoveryRequestRefusal}" :
               $"issued on {autoRecoveryIssued}";

        private void ConsumeMapRecoveryRequest()
        {
            var request = requestedRecovery.Value;
            bool general = request.Kind == AffineCycleAdmission.MapKind.GeneralDuct;
            if (general)
            {
                // Blueprints, frames and install blueprints of
                // devices Recovery does not support yet passed the placement
                // check before Recovery owned the map. Refuse, read-only.
                string pending = PendingUnsupportedConstruction();
                if (pending != null)
                {
                    requestedRecovery = null;
                    recoveryRequestRefusal = pending;
                    Log.Warning($"[AtmosphereOverhaul] Recovery request declined before activation on map {map.uniqueID} at {CurrentGameTick}. " + pending);
                    NoteRecoveryRequestRefused(request.Kind, pending);
                    return;
                }
                bool waiting = recoveryRequestTick >= 0 &&
                    CurrentGameTick - (long)recoveryRequestTick < RecoveryRequestWaitTicks;
                bool boundary = false;
                // Read-only boundary probe; nothing has been claimed yet.
                try { RecoveryOrigin(CurrentGameTick); boundary = true; }
                catch (InvalidOperationException) when (waiting)
                {
                    return;
                }
                catch (InvalidOperationException) {}
                // Activate only when the inherited pressure is finite;
                // otherwise keep waiting. Read-only. A duct-coupled
                // domain above the envelope does not wait; it activates with
                // the pressure warm-up armed.
                string seed = null;
                if (boundary) lock (engineLock) seed = engine.RecoverySeedRefusal(settings, general ? ductNetwork : null);
                if (seed != null)
                {
                    recoverySeedWait = seed;
                    if (waiting) return;
                    requestedRecovery = null;
                    string declined = "Inherited state outside the solver entry envelope: " + seed +
                        $" (waited {CurrentGameTick - recoveryRequestTick} ticks)";
                    recoveryRequestRefusal = declined;
                    Log.Warning($"[AtmosphereOverhaul] Recovery request declined before activation on map {map.uniqueID} at {CurrentGameTick}. " + declined);
                    NoteRecoveryRequestRefused(request.Kind, declined);
                    return;
                }
                if (boundary && recoverySeedWait != null)
                {
                    Log.Message($"[AtmosphereOverhaul] Recovery request on map {map.uniqueID}: inherited state within the entry envelope at {CurrentGameTick} after waiting (last outside: {recoverySeedWait}).");
                    recoverySeedWait = null;
                }
            }
            requestedRecovery = null;
            try
            {
                lock (engineLock)
                {
                    StartMapRecovery(request.Kind, request.CloseId);
                    // Only a fresh activation inherits Legacy duct flow.
                    if (general)
                    {
                        engine.RecoveryWarmup.Arm();
                        NoteRecoveryOrigin("Recovery activated from Legacy (" +
                            (autoRecoveryIssued != null ? "auto request on " + autoRecoveryIssued : "manual request") + ")");
                        engine.ArmRecoveryPressureWarmup(ductNetwork);
                        // Only a fresh activation inherits Legacy duct flow.
                        engine.RecoveryFlowWarmup.Arm();
                        LogRecoveryPressureWarmup();
                    }
                }
            }
            catch (InvalidOperationException reason)
            {
                string message = reason.Message;
                if (general && recoveryRequestTick >= 0 && CurrentGameTick - (long)recoveryRequestTick >= RecoveryRequestWaitTicks)
                    message += $" (waited {CurrentGameTick - recoveryRequestTick} ticks for a Normal recovery boundary)";
                if (general) recoveryRequestRefusal = message;
                Log.Warning($"[AtmosphereOverhaul] Recovery request declined before activation on map {map.uniqueID} at {CurrentGameTick}. " + message);
                NoteRecoveryRequestRefused(request.Kind, message);
                return;
            }
            Log.Message($"[AtmosphereOverhaul] Isolated {request.Kind} recovery enabled on map {map.uniqueID} at {CurrentGameTick}.");
        }

        // Seal idle commands before both admission reads. Producer buffers
        // remain untouched until the dispatch has passed preflight.
        private RecoverySample ReadRecoveryDevices()
        {
            var sample = new RecoverySample { Commands = CaptureRecoveryDevices() };
            return sample;
        }

        // A Recovery request is consumed on a due tick, before the first input claim.
        // An existing map must have paid the preceding interval. A new map may
        // start at zero only when this is the first full boundary.
        private int RecoveryOrigin(int tick)
        {
            int origin = lastSynchronizedSimulationTick;
            if (origin == -1 && completedSteps == 0 && lastSimulationLaunchTick == -1)
                origin = 0;
            else if (completedSteps <= 0 || origin != lastSimulationLaunchTick ||
                lastCompletedSimulationElapsedGameTicks != PartialInterval)
                throw new InvalidOperationException("Unsettled Normal recovery origin.");
            if (origin < 0 || tick - (long)origin != PartialInterval ||
                !map.IsHashIntervalTick(PartialInterval) || Find.TickManager.CurTimeSpeed != TimeSpeed.Normal ||
                recovery != null || admittingSample != null || boundedLaunchActive ||
                gasManager.PendingGasTask != null)
                throw new InvalidOperationException("Missing Normal recovery boundary.");
            return origin;
        }

        internal void OptInNormalRecovery()
        {
            int tick = CurrentGameTick;
            int origin = RecoveryOrigin(tick);
            if (boundedMapGraph == null) throw new InvalidOperationException("Missing recovery owner.");
            RequireBoundedLaunchOwner(boundedMapKind, PartialInterval, tick);
            CheckRecoveryDomain();
            RequireFreshRecoverySave(tick);
            PublishRecovery(origin, tick);
        }

        // Fresh Recovery entry. Do not infer the permitted commands from one
        // fan sample. Validate both owners before publishing either of them.
        private void StartMapRecovery(AffineCycleAdmission.MapKind kind, int? closeId)
        {
            if (kind != AffineCycleAdmission.MapKind.GeneralDuct || ductNetwork != null)
            {
                StartMapRecoveryCore(kind, closeId);
                return;
            }

            // Legacy represents a never-owned empty map by null. Stage a real
            // zero-node graph only at the ordinary idle admission boundary.
            // A declined request must leave the ordinary registry untouched.
            RecoveryOrigin(CurrentGameTick);
            if (ductNodes.Count != 0 || gasManager.Ducts != null ||
                preparedDucts != null || boundedMapGraph != null || boundedDuctCycle != null ||
                engine == null || !RecoveryInputsReady() || simulationTask != null ||
                gasManager.HasPendingDuctGas || recoveryLoadPending)
                throw new InvalidOperationException("Unsettled fresh empty recovery owner.");
            var candidate = BuildRegisteredDuctGraph(out var receivers, out var fans, out var cowls, general: true);
            if (candidate == null || candidate.NodeCount != 0)
                throw new InvalidOperationException("Expected empty registered recovery graph.");
            bool previousDirty = ductTopologyDirty;
            var previousReceivers = ductGrilleComps;
            var previousFans = ductFanComps;
            var previousCowls = ductCowlComps;
            ductNetwork = gasManager.Ducts = candidate;
            ductTopologyDirty = false;
            ductGrilleComps = receivers;
            ductFanComps = fans;
            ductCowlComps = cowls;
            try { StartMapRecoveryCore(kind, closeId); }
            finally
            {
                // Never restore Legacy ownership after bounded publication.
                if (recovery == null && boundedMapGraph == null)
                {
                    ductNetwork = gasManager.Ducts = null;
                    ductTopologyDirty = previousDirty;
                    ductGrilleComps = previousReceivers;
                    ductFanComps = previousFans;
                    ductCowlComps = previousCowls;
                }
            }
        }

        private void StartMapRecoveryCore(AffineCycleAdmission.MapKind kind, int? closeId)
        {
            int tick = CurrentGameTick;
            int origin = RecoveryOrigin(tick);
            bool stopped = kind == AffineCycleAdmission.MapKind.StoppedFan;
            bool endpoint = kind == AffineCycleAdmission.MapKind.EndpointFan;
            bool general = kind == AffineCycleAdmission.MapKind.GeneralDuct;
            if ((!stopped && !endpoint && !general && kind != AffineCycleAdmission.MapKind.StagedFan) ||
                endpoint != closeId.HasValue || boundedMapGraph != null || boundedDuctCycle != null ||
                engine == null || !SettledPartialInputs(general) || !RecoveryInputsReady() ||
                !BoundedHardwareMatches(ductNetwork) || stopped && !StoppedFanCommandsIntact())
                throw new InvalidOperationException("Unsupported fresh recovery owner.");

            LocalAtmosphereEngine.AffineDispatch dispatch = null;
            bool inactive=false;
            AffineCycleAdmission.TopologyDecision decision;
            string stage;
            bool selected=general
                ? SelectGeneralDuct(ref dispatch,out decision,out stage)
                : TrySelectAffineLaunch(AffineRequest.Bounded(true,!stopped,closeId),ref dispatch,out inactive,out _,
                    out decision,out stage,mapOwner:kind);
            if (!selected || inactive || dispatch == null || dispatch.MapOwner != kind || !MatchesIndependentGraph(dispatch))
                throw new InvalidOperationException("Recovery preflight at " + stage + ": " + decision.Reason);
            RequireFreshRecoverySave(tick,general);
            engine.RequireBoundedSupportBudget(ductNetwork, kind, settings, dispatch.GeneralCommands);
            PublishRecovery(origin, tick, kind, closeId);
        }

        private void PublishRecovery(int origin, int tick, AffineCycleAdmission.MapKind? kind = null, int? closeId = null)
        {
            var next = new NormalRecovery { Committed = origin, Observed = origin };
            lock (continuousSourcesLock)
            lock (incomingDeltasLock)
            {
                RequireFirstRecoveryInputs(origin, tick);
                if (kind.HasValue) OptInBoundedMap(kind.Value, closeId);
                ActivateRecoveryOxygen();
                recovery = next;
            }
        }

        private void StageRecoveryDevices(int tick, bool due)
        {
            if (admittingSample != null || recovery.Active || recovery.Inputs.Count != recovery.Environment.Count)
                throw new InvalidOperationException("Unexpected recovery admission owner.");
            if (recovery.Inputs.Count != 0) return;
            if (!due || tick - recovery.Observed != PartialInterval)
                throw new InvalidOperationException("Missing idle recovery boundary.");
            CheckRecoveryDomain();
            admittingSample = ReadRecoveryDevices();
        }

        private AffineCycleAdmission.DeviceCommands CaptureRecoveryDevices(AffineCycleAdmission.MapKind? requested = null)
        {
            AffineCycleAdmission.DeviceCommands commands;
            try
            {
                commands = new AffineCycleAdmission.DeviceCommands(
                    Array.ConvertAll(ductFanComps, f => f.parent.thingIDNumber),
                    Array.ConvertAll(ductFanComps, f => recoveryDeviceDirty && !ductFans.Contains(f) ? 0f : f.EffectiveSpeed),
                    Array.ConvertAll(ductGrilleComps, g => g.parent.thingIDNumber),
                    Array.ConvertAll(ductGrilleComps, g => recoveryDeviceDirty && !ductGrilles.Contains(g) ? 0f : g.EffectiveOpening));
            }
            catch (ArgumentException ex) { throw new InvalidOperationException("Invalid recovery device commands.", ex); }
            var kind=requested ?? boundedMapKind;
            if (kind == AffineCycleAdmission.MapKind.GeneralDuct) return commands;
            var layout = commands.ToPoweredLayout();
            int count = ductGrilleComps.Count(g => commands.OpeningFor(g.parent.thingIDNumber) > 0f);
            if (!ValidRecoveryCommand(kind, boundedCloseGrilleId, layout, count, commands.SingleFanTarget))
                throw new InvalidOperationException("Ineligible recovery device command.");
            return commands;
        }

        // While a handoff to Legacy is pending, the held external
        // forcings are waiting for Legacy and do not make the domain unstable.
        private bool RecoveryInputsReady(bool observing = false) =>
            !explosionSimulationRequested && (observing || !masksDirty) && FixedBoundedInterval() && settings.TimeStep == .2f &&
            patchSimulationTask == null &&
            AtmosphereOverhaulSettings.SimulationIntervalTicks == PartialInterval &&
            shaftSources.Count == 0 && installedJets.Count == 0 &&
            (RecoveryForcingsHeld || !AtmosphereInterface.RecoveryListeners &&
                beamSources.Count == 0 && vortexSources.Count == 0 &&
                airMovers.Count == 0 && pendingAirMovers.Count == 0 && completedAirMoverTransfers.Count == 0);

        private void CheckRecoveryDomain(bool observing = false)
        {
            // An event that arrived since the last tick starts the handoff.
            if (recoveryFallback == null && RecoveryFallbackEligible)
            {
                string forcing = RecoveryForcingCause();
                if (forcing != null) NoteRecoveryFallback(forcing);
            }
            HoldRecoveryExplosion();
            bool endpoint = boundedMapKind == AffineCycleAdmission.MapKind.EndpointFan;
            bool general = boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct;
            if ((!general && !endpoint && boundedMapKind != AffineCycleAdmission.MapKind.StagedFan &&
                boundedMapKind != AffineCycleAdmission.MapKind.StoppedFan) || !RecoveryInputsReady(observing) ||
                !BoundedReceiversIntact() || (general
                    ? !ductNetwork.GeneralActiveHardware(GuardedPortBlock.MaxPorts) ||
                        Array.Exists(ductFanComps,f=>(!recoveryDeviceDirty || ductFans.Contains(f)) && !(f.EffectiveSpeed>=0f && f.EffectiveSpeed<=1f)) ||
                        Array.Exists(ductGrilleComps,g=>(!recoveryDeviceDirty || ductGrilles.Contains(g)) && !(g.EffectiveOpening>=0f && g.EffectiveOpening<=1f))
                    : Array.Exists(ductGrilleComps, g => g.EffectiveOpening != 1f &&
                        !(endpoint && g.parent.thingIDNumber == boundedCloseGrilleId && g.EffectiveOpening == 0f))))
                throw new InvalidOperationException(
                    $"Unstable recovery domain {boundedMapKind}, ordinary=True, listeners={AtmosphereInterface.RecoveryListeners}, " +
                    $"explosion={explosionSimulationRequested}, masks={masksDirty}, receivers={BoundedReceiversIntact()}, " +
                    $"fixed={FixedBoundedInterval()}, patch={patchSimulationTask != null}, interval={AtmosphereOverhaulSettings.SimulationIntervalTicks}, " +
                    $"beam/shaft/vortex={beamSources.Count}/{shaftSources.Count}/{vortexSources.Count}, " +
                    $"jet/movers/pending/transfers={installedJets.Count}/{airMovers.Count}/{pendingAirMovers.Count}/{completedAirMoverTransfers.Count}, " +
                    $"open={string.Join(",", ductGrilleComps.Select(g => g.EffectiveOpening))}");
        }

        // Main thread, before the next producer tick. No engine lock, no use
        // of live pending worker arrays or field-dependent source application.
        private void ObserveRecovery(int tick)
        {
            // While a handoff is pending Recovery only pays the
            // intervals it already observed; Legacy pays the rest.
            if (recoveryFallback != null) return;
            CheckRecoveryDomain(observing: true);
            var r = recovery;
            // A full queue (Recovery fell behind the game) hands the
            // map to Legacy instead of quarantining it. This interval and
            // later ones are paid by Legacy.
            if (r.Inputs.Count >= NormalRecovery.Limit && RecoveryFallbackEligible &&
                tick == CurrentGameTick && tick - r.Observed == PartialInterval)
            {
                NoteRecoveryFallback(RecoveryBehindCause);
                return;
            }
            if (tick != CurrentGameTick || tick - r.Observed != PartialInterval ||
                r.Inputs.Count != r.Environment.Count || r.Inputs.Count >= NormalRecovery.Limit)
                throw new InvalidOperationException("Missed or full Normal recovery boundary at " + tick);
            var sample = admittingSample ?? ReadRecoveryDevices();
            // Closed cuts still reserve inputs and retain their duct owner.
            sample.Temperature = GetOutdoorTemperatureSafe();
            sample.Humidity = GetAmbientRelativeHumidity();
            sample.Pressure = ComputeAmbientSurfacePressure();
            sample.Sun = ComputeCurrentSunPower();
            sample.Skin = SampleGroundSkinExcess();
            sample.Wind = GetAmbientWind();
            sample.Wall = WallAtCut();
            if (r.LastCanopy == int.MinValue || tick - r.LastCanopy >= PlantStatsRebuildIntervalTicks)
            {
                sample.Canopy = new float[engine.Size];
                FillCanopy(sample.Canopy);
            }
            if ((sample.Skin.HasValue && !IsFinite(sample.Skin.Value)) || !IsFinite(sample.Temperature) || !IsFinite(sample.Humidity) || !IsFinite(sample.Pressure) ||
                !IsFinite(sample.Sun) || !IsFinite(sample.Wind.x) || !IsFinite(sample.Wind.y) ||
                sample.Commands==null)
                throw new InvalidOperationException("Nonfinite Normal recovery sample.");
            lock (continuousSourcesLock)
            lock (incomingDeltasLock)
                if (!ReserveOffers(r.Inputs, NormalRecovery.Limit, r.Observed, r.Generation))
                    throw new InvalidOperationException("Unsupported Normal recovery offer at " + tick + " " +
                        AdditiveRefusal(r.Observed, tick, true));
            r.Environment.Enqueue(sample);
            admittingSample = null;
            r.Observed = tick;
            if (sample.Canopy != null) r.LastCanopy = tick;
            ReportRecoveryQueue();
        }

        private void BeginRecovery(int tick)
        {
            CheckRecoveryDomain();
            var r = recovery;
            if (r.Active || boundedDuctCycle == null || r.Inputs.Count == 0 ||
                r.Inputs.Peek().End != r.Committed + PartialInterval || r.Inputs.Peek().End > tick ||
                r.Inputs.Peek().Claimed || r.Inputs.Count != r.Environment.Count ||
                Array.Exists(ductFanComps,f=>!(f.EffectiveSpeed>=0f && f.EffectiveSpeed<=1f)) || settings.TimeStep != .2f ||
                boundedWindInputs != null)
                throw new InvalidOperationException("Stale Normal recovery launch at " + tick);
            // Fan is the old scalar fan column of the launch sample, not a command owner.
            // General maps never project their many fan targets onto that column.
            if (boundedMapKind != AffineCycleAdmission.MapKind.GeneralDuct)
                LaunchSample.Fan = LaunchSample.SpeedFor(ductFanComps[0].parent.thingIDNumber);
            r.Launch = tick;
            r.Active = true;
        }

        private void ApplyRecoveryEnvironment()
        {
            var sample = LaunchSample;
            SetGroundSkinExcess(sample.Skin);
            if (sample.Skin.HasValue) recovery.SkinSamples++;
            if (sample.Canopy == null) return;
            if (engine.CanopyShade?.Length != sample.Canopy.Length || engine.TranspirationRate?.Length != engine.Size)
                throw new InvalidOperationException("Missing recovery plant receiver.");
            sample.Canopy.CopyTo(engine.CanopyShade, 0);
            Array.Clear(engine.TranspirationRate, 0, engine.Size);
            lastPlantStatsRebuildTick = recovery.Inputs.Peek().End;
            recovery.CanopySamples++;
        }

        private void ApplyRecovery()
        {
            var r = recovery;
            if (!r.Active || !boundedLaunchActive || boundedWindInputs != null ||
                temporalPatchManager.Active || temporalPatchManager.UseGlobalSubcycling)
                throw new InvalidOperationException("Invalid Normal recovery source owner.");
            if (engine.Temperature?.Read?.Length != engine.Size || engine.Temperature.Write?.Length != engine.Size ||
                engine.Temperature.Snapshot?.Length != engine.Size)
                throw new InvalidOperationException("Missing recovery temperature receiver.");
            var cut = r.Inputs.Peek();
            // The cut's source wind replaces the bounded launch capture.
            boundedWindInputs = new BoundedWindInputs(engine.Size, cut.Wind);
            if (cut.PointCells.Length != 0)
            {
                engine.EnsureAirMoverConnectivity();
                foreach (int i in cut.PointCells)
                    if (engine.ComponentCellCount(engine.AirMoverComponentOf(i)) <= 0)
                        throw new InvalidOperationException("Missing recovery point component at " + i);
            }
            ApplyOffers(cut, r.Committed, r.Generation);
        }

        // Reject a mismatched worker before gas publication or completion counters.
        private void RequireRecoveryWorker()
        {
            var r = recovery;
            if (!r.Active || boundedDuctCycle == null || r.Launch != lastSimulationLaunchTick ||
                !r.Inputs.Peek().Claimed || !BoundedReceiversIntact() || simulationException != null ||
                simulationTask.Status != System.Threading.Tasks.TaskStatus.RanToCompletion)
                throw new InvalidOperationException("Missing Normal recovery worker.");
            var sample = LaunchSample;
            sample.Commands.RequireApplied(
                Array.ConvertAll(ductNetwork.Fans, f => f.Id), ductNetwork.FanSpeed,
                Array.ConvertAll(ductNetwork.Grilles, g => g.Id), ductNetwork.GrilleOpening);
        }

        private void SettleRecovery()
        {
            if (gasManager.HasPendingDuctGas || gasManager.PendingGasTask != null)
                throw new InvalidOperationException("Missing Normal recovery delivery.");
            var r = recovery;
            var cut = r.Inputs.Dequeue();
            r.Environment.Dequeue();
            r.Committed = cut.End;
            r.CompletedAt = CurrentGameTick;
            string warmup = engine.RecoveryWarmup.TakeLog();
            if (warmup != null)
                Log.Message($"[AtmosphereOverhaul] Recovery map {map.uniqueID} at {CurrentGameTick}: " + warmup.TrimEnd());
            LogRecoveryPressureWarmup();
            r.Active = false;
            if (boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct) r.NoteQueueLevel(r.Inputs.Count);
        }

        private void LogRecoveryPressureWarmup()
        {
            string lines = engine?.RecoveryPressureWarmup.TakeLog() + engine?.RecoveryFlowWarmup.TakeLog();
            if (!string.IsNullOrEmpty(lines))
                foreach (string line in lines.TrimEnd().Split('\n'))
                    Log.Message($"[AtmosphereOverhaul] Recovery map {map.uniqueID} at {CurrentGameTick}: " + line);
        }
        partial void NoteRecoveryOrigin(string origin);
    }
}
#endif
