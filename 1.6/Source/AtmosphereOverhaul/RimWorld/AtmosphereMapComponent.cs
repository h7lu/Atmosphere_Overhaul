using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AtmosphereOverhaul.Gases;
using AtmosphereOverhaul.Debugging;
using HarmonyLib;
using RimWorld;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.Simulation.Global;
using AtmosphereOverhaul.Simulation.Patches;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent : MapComponent
    {
        private readonly MapObstacleMaskBuilder maskBuilder;
        private readonly LocalAtmosphereSettings settings;
        private readonly object engineLock = new object();
        private readonly AtmosphereGasManager gasManager;
        internal AtmosphereGasManager GasManager { get { return gasManager; } }
        private LocalAtmosphereEngine engine;
        private Task simulationTask;
        private Task patchSimulationTask;
        private Exception simulationException;
        private Exception patchSimulationException;
        // Main-thread latch. No rollback, automatic resume, or save recovery.
        private Exception ordinaryCycleFailure;
#if RW17
        private BoundedDuctCycle boundedDuctCycle;
#endif
        private bool coarseSimulationPending;
        private int completedSteps;
        private bool ambientInitialized;
        private AtmosphereOverlayDrawer humidityOverlayDrawer;
        private AtmosphereOverlayDrawer airPressureOverlayDrawer;
        private AtmosphereOverlayDrawer windOverlayDrawer;
        private AtmosphereOverlayDrawer oxygenOverlayDrawer;
        private AtmosphereOverlayDrawer groundTemperatureOverlayDrawer;
        private AtmosphereOverlayDrawer feelsLikeTemperatureOverlayDrawer;
        private WindStreamlineRenderer windStreamlineRenderer;
        private WaterMistSectionRenderer waterMistRenderer;
        private ManagedGasRenderer managedGasRenderer;
        private TemporalPatchOverlayRenderer temporalPatchOverlayRenderer;
        private TemporalPatchMistRenderer temporalPatchMistRenderer;
        private float[] pendingTemperatureDeltas;
        private float[] pendingMoistureDeltas;
        private float[] pendingDivergenceDeltas;
        private float[] pendingExplosionVelocityX;
        private float[] pendingExplosionVelocityZ;
        private float[] globalSubstepGroundTemperatureDeltas;
        private float[] globalSubstepGroundMoistureDeltas;
        private readonly List<int> outdoorThermalSourceIndices = new List<int>();

        private float[] incomingTemperatureDeltas;

        private float[] incomingMoistureDeltas;
        private float[] incomingMistDeltas;
        private float[] incomingGroundTemperatureDeltas;
        private float[] incomingVelocityXDeltas;
        private float[] incomingVelocityZDeltas;
        private float[] incomingPressureDeltas;
        private float[] incomingOxygenDeltas;

        private float[] incomingExplosionVelocityX;
        private float[] incomingExplosionVelocityZ;
        private float[] incomingExplosionPressureResidue;
        private readonly object incomingDeltasLock = new object();
        private readonly AcousticAtmosphereLayer acousticLayer;
        private readonly WindStructuralLoad windLoad = new WindStructuralLoad();
        private readonly WindPassableLoad windPassables = new WindPassableLoad();
        private readonly WindLoadField windField = new WindLoadField();
        private readonly WindRoofLoad windRoofs = new WindRoofLoad();
        private readonly PlantWindSway plantSway = new PlantWindSway();
        internal PlantWindSway PlantSway { get { return plantSway; } }
        private readonly WindTransport windTransport = new WindTransport();
        internal WindTransport WindTransport { get { return windTransport; } }
        internal LocalAtmosphereSettings Settings { get { return settings; } }
        internal LocalAtmosphereEngine Engine { get { return engine; } }

                internal float AmbientSurfacePressurePa { get { return engine != null ? engine.AmbientSurfacePressurePa : ComputeAmbientSurfacePressure(); } }

                internal static float AmbientPressureRatio(Map map)
        {
            AtmosphereMapComponent c = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            return c != null ? c.AmbientSurfacePressurePa / AtmosphereColorUtility.StandardPressurePascals : 1f;
        }

                private float ComputeAmbientSurfacePressure()
        {
            if (VacuumEnvironment.IsVacuumMap(map)) return 0f;
            GlobalAtmosphereSample globalSample;
            if (TryGetCachedGlobalSample(out globalSample) && globalSample.IsGpuAutodrive)
                return Mathf.Max(1000f, AtmosphereColorUtility.PressurePascalsFromSolver(globalSample.LowerPressureSolver));
            float elevation = 0f;
            try
            {
                global::RimWorld.Planet.Tile tile = Find.WorldGrid != null && map != null ? Find.WorldGrid[map.Tile] : null;
                if (tile != null && !tile.WaterCovered) elevation = Mathf.Max(0f, tile.elevation);
            }
            catch (Exception)
            {
                elevation = 0f;
            }
            return AtmosphereColorUtility.StandardPressurePascals * Mathf.Exp(-elevation / 8434f);
        }

                internal bool TryGetStaticPressurePascals(IntVec3 cell, out float pascals)
        {
            pascals = 0f;
            if (engine == null || map == null || !cell.InBounds(map)) return false;
            int i = map.cellIndices.CellToIndex(cell);
            if (engine.SealedPressurePa == null || i >= engine.SealedPressurePa.Length) return false;
            pascals = Mathf.Max(0f, engine.AmbientSurfacePressurePa + engine.StoredPressureAt(i));
            return true;
        }

        internal WindLoadField WindField { get { return windField; } }

                internal float WalkFactor(Pawn pawn, IntVec3 from, IntVec3 to)
        {
            return engine == null ? 1f : windTransport.WalkFactor(map, engine, temporalPatchManager, pawn, from, to, settings);
        }
        private readonly TemporalPatchManager temporalPatchManager;
        private volatile bool explosionSimulationRequested;
        private bool acousticHandoffStarted;
        private bool[] mistVisibilityActive;
        private bool[] mistDenseGameplayActive;

        private readonly Dictionary<int, ContinuousSource> continuousSources = new Dictionary<int, ContinuousSource>();
        private List<ContinuousSource> continuousSourcesForScribe;
        private readonly object continuousSourcesLock = new object();
        private int nextContinuousSourceId = 1;
        private Vector2 ambientWind;
        private int lastGlobalSampleQueryTick = int.MinValue;
        private bool hasCachedGlobalSample;
        private GlobalAtmosphereSample cachedGlobalSample;
        private bool masksDirty = true;
        private int lastSimulationLaunchTick = -1;
        private int lastSynchronizedSimulationTick = -1;
        private int pendingSimulationElapsedGameTicks;
        private int lastCompletedSimulationElapsedGameTicks;

        private const int LockFreePathIntervalThreshold = 15;
        private static bool UseLockFreePath
        {
            get { return AtmosphereOverhaulSettings.SimulationIntervalTicks <= LockFreePathIntervalThreshold; }
        }

        private float cachedLatitudeFactor = 1f;

        private float cachedLatitudeSin;
        private bool latitudeCached;
        private float pendingGroundSunPower;
        private float pendingMeanOutdoorTemperature = 20f;
        private bool groundTemperatureSeeded;

        private byte[] savedTemperatureBytes;
        private byte[] savedMoistureBytes;
        private byte[] savedMistBytes;
        private byte[] savedGroundTemperatureBytes;
        private byte[] savedOxygenBytes;
        private byte[] savedSealedPressureBytes;
        private byte[] savedPressureOddityBytes;
        private byte[] savedCompressibleBytes;

        private int lastPlantStatsRebuildTick = int.MinValue;
        private const int PlantStatsRebuildIntervalTicks = 600;

        private readonly Dictionary<Room, float> roomTempCache = new Dictionary<Room, float>();
        private readonly object roomTempCacheLock = new object();

        public AtmosphereMapComponent(Map map)
            : base(map)
        {
            maskBuilder = new MapObstacleMaskBuilder();
            gasManager = new AtmosphereGasManager(map);
            acousticLayer = new AcousticAtmosphereLayer(map.Size.x, map.Size.z);
            temporalPatchManager = new TemporalPatchManager(map.Size.x, map.Size.z);
            settings = new LocalAtmosphereSettings();
            settings.CopyFrom(LocalAtmosphereSettings.Default);
        }

        public int CompletedSteps
        {
            get { return completedSteps; }
        }

        public bool SimulationRunning
        {
            get { return (simulationTask != null && !simulationTask.IsCompleted)
                || (patchSimulationTask != null && !patchSimulationTask.IsCompleted); }
        }

        internal float MistReadoutMinimumDensity { get { return settings.MistRenderZeroDensity; } }

        // Vanilla writes its gas grid before the map components. Settle any
        // ordinary duct transfers before either side of a transfer is saved.
        [HarmonyPatch(typeof(Map), nameof(Map.ExposeData))]
        private static class OrdinaryMapSave
        {
            private static void Prefix(Map __instance)
            {
                if (Scribe.mode != LoadSaveMode.Saving) return;
                var owner = __instance.GetComponent<AtmosphereMapComponent>();
                if (owner == null) return;
#if RW17
                if (owner.recovery != null) return;
#endif
                owner.SettleOrdinaryWorkersForSave();
            }
        }

        private void SettleOrdinaryWorkersForSave()
        {
            RequireOrdinarySaveEntry();
            try
            {
                RequireOrdinaryWorkersHealthy();
                patchSimulationTask?.GetAwaiter().GetResult();
                CompleteFinishedPatchSimulation();
                if (simulationTask != null)
                {
                    simulationTask.GetAwaiter().GetResult();
                    RequireOrdinaryWorkersHealthy();
                    var gasTask = gasManager.PendingGasTask;
                    if (gasManager.HasPendingDuctGas && gasTask != null)
                    {
                        gasTask.GetAwaiter().GetResult();
                        RequireOrdinaryWorkersHealthy();
                        gasManager.CompleteScheduledBatchIfReady(true, allowDuctDrain: false);
                    }
                    CompleteFinishedSimulation();
                    if (simulationTask != null)
                        throw new InvalidOperationException("Cannot serialize uncollected local atmosphere state.");
                }
                RequireOrdinaryWorkersHealthy();
            }
            catch (Exception ex) { LatchOrdinaryCycleFailure(ex); throw; }
        }

        public override void ExposeData()
        {
#if RW17
            if (Scribe.mode == LoadSaveMode.Saving && recovery != null && stockSave == null)
                throw new InvalidOperationException("Cannot save the isolated Normal recovery.");
#endif
            // Isolated paced runs must not use the save path to wait, collect,
            // or serialize an in-flight/failed cycle. Ordinary guard is separate.
            bool ordinarySave = Scribe.mode == LoadSaveMode.Saving;
            if (Scribe.mode == LoadSaveMode.Saving) RequireOrdinarySaveEntry();
            if (ordinarySave)
            {
                RequireOrdinarySaveBoundary();
                if (patchSimulationTask != null || simulationTask != null)
                    throw new InvalidOperationException("Cannot serialize uncollected atmosphere workers.");
            }
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.LoadingVars) loadedFromSave = true;
            float ambientWindEast = ambientWind.x;
            float ambientWindNorth = ambientWind.y;
            Scribe_Values.Look(ref ambientWindEast, "ambientWindSpeed", 0f);
            Scribe_Values.Look(ref ambientWindNorth, "ambientWindNorthSpeed", 0f);
            Scribe_Values.Look(ref tornadoDueTick, "tornadoDueTick", -1);
#if RW17
            ExposeRecoveryFallback();
#endif
            ambientWind = new Vector2(ambientWindEast, ambientWindNorth);
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                lock (continuousSourcesLock)
                    continuousSourcesForScribe = new List<ContinuousSource>(continuousSources.Values);
            }
            Scribe_Collections.Look(ref continuousSourcesForScribe, "atmosphereContinuousSources", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                lock (continuousSourcesLock)
                {
                    continuousSources.Clear();
                    nextContinuousSourceId = 1;
                    if (continuousSourcesForScribe != null)
                    {
                        for (int i = 0; i < continuousSourcesForScribe.Count; i++)
                        {
                            ContinuousSource source = continuousSourcesForScribe[i];
                            if (source == null || source.Id <= 0 || source.Owner == null
                                || string.IsNullOrEmpty(source.SourceKey) || !AreSourceRatesFinite(source.RatesPerTick)
                                || source.Owner.Destroyed) continue;
                            continuousSources[source.Id] = source;
                            nextContinuousSourceId = Math.Max(nextContinuousSourceId, source.Id + 1);
                        }
                    }
                    continuousSourcesForScribe = null;
                }
            }
            if (ordinarySave) RequireOrdinarySaveBoundary();
            gasManager.ExposeData();
            ExposeAirMovers();
            ExposeDucts();
            temporalPatchManager.ExposeData();

            float[] temperatureField  = engine != null ? engine.Temperature.Read  : null;
            float[] moistureField     = engine != null ? engine.Moisture.Read     : null;
            float[] mistField         = engine != null ? engine.Mist.Read         : null;
            float[] groundTempField   = engine != null ? engine.GroundTemperature : null;
            AtmosphereScribeUtility.LookFieldInt16(ref savedTemperatureBytes,
                temperatureField, "engineTemperature", -100f, 120f);
            AtmosphereScribeUtility.LookFieldInt16(ref savedMoistureBytes,
                moistureField, "engineMoisture", 0f, 20f);
            AtmosphereScribeUtility.LookFieldInt16(ref savedMistBytes,
                mistField, "engineMist", 0f, LocalAtmosphereSettings.DefaultMaxMistDensity);
            AtmosphereScribeUtility.LookFieldInt16(ref savedGroundTemperatureBytes,
                groundTempField, "engineGroundTemp", -100f, 150f);
            AtmosphereScribeUtility.LookFieldByte(ref savedOxygenBytes,
                engine != null && engine.Oxygen != null ? engine.Oxygen.Read : null,
                "engineOxygenPercent");

            AtmosphereScribeUtility.LookFieldInt16(ref savedSealedPressureBytes,
                engine != null ? engine.SealedPressurePa : null, "engineSealedRoomPressure", -101325f, 303975f);
            AtmosphereScribeUtility.LookFieldInt16(ref savedPressureOddityBytes,
                engine != null ? engine.PressureOddityPa : null, "enginePressureOddity", -303975f, 303975f);

            AtmosphereScribeUtility.LookFieldInt16(ref savedCompressibleBytes,
                engine != null ? engine.StoredPressurePa : null, "engineCompressiblePressure", -303975f, 303975f);
#if RW17
            ExposeDeliveryCheckpoint();
#if RW17
            if (Scribe.mode == LoadSaveMode.Saving) stockSave?.Write(this);
#endif
#endif
        }

        public override void FinalizeInit()
        {
            lock (engineLock)
            {
                RefreshRuntimeSettings();
                EnsureEngine();

#if RW17
#if RW17
                if (recoveryLoadPending)
                    ventHistory = RecoveryVentHistory.Unwrap(ref intervalSaved, engine.Size, CurrentGameTick);
#endif
                bool checkpointFields=BindSavedAirFields();
#endif
                RestoreEngineSnapshot();
                InitializeAmbientFieldsIfNeeded();
#if RW17
                float[] restoredTemperature=checkpointFields ? (float[])engine.Temperature.Read.Clone() : null;
#endif
#if RW17
                try
                {
                    if (recoveryLoadPending) PrepareSavedVents();
                    RefreshCachedMapDataUnsafe();
                }
                finally { maskBuilder.ServedVents = null; }
                if (recoveryLoadPending) RestoreSavedVents();
#else
                RefreshCachedMapDataUnsafe();
#endif
#if RW17
                if (checkpointFields) CheckSavedAirFields(restoredTemperature);
#endif
                temporalPatchManager.RestoreAfterMapReady(engine, settings);
                engine.PublishSnapshot();
                SetOverlayDrawersDirty();
#if RW17
                if (recoveryLoadPending && checkpointFields) ScheduleRecoveryLoad();
#endif
            }
#if RW17
            // Request only; nothing is claimed until a Normal boundary.
            try { AutoRequestRecovery(map.IsPlayerHome, "map init"); }
            catch (Exception failure) { Log.Warning("[AtmosphereOverhaul] Automatic Recovery request skipped: " + failure.Message); }
#endif
        }

        public override void MapGenerated()
        {
            lock (engineLock)
            {
                RefreshRuntimeSettings();
                EnsureEngine();
                InitializeAmbientFieldsIfNeeded();
                RefreshCachedMapDataUnsafe();
                engine.PublishSnapshot();
                SetOverlayDrawersDirty();
            }
        }

        // Read exception fields only after observing task completion. A live
        // task is neither failed nor safe to replace. The owner retains its
        // handle on rejection; no cleanup or drain is attempted here.
        private void RequireOrdinaryWorkersHealthy()
        {
            if (ordinaryCycleFailure != null)
                throw new InvalidOperationException("Atmosphere cycle quarantined.", ordinaryCycleFailure);
            if (simulationTask != null && simulationTask.IsCompleted)
                AffineCycleFence.RequireSettledSuccess(simulationTask, simulationException);
            if (patchSimulationTask != null && patchSimulationTask.IsCompleted)
                AffineCycleFence.RequireSettledSuccess(patchSimulationTask, patchSimulationException);
            var gas = gasManager.PendingGasTask;
            if (gas != null && gas.IsCompleted) AffineCycleFence.RequireSettledSuccess(gas, null);
        }

        private void LatchOrdinaryCycleFailure(Exception failure)
        {
            if (ordinaryCycleFailure == null)
            {
                ordinaryCycleFailure = failure;
                Log.Error("[AtmosphereOverhaul] Atmosphere cycle quarantined; state may be partial. Reload a known-good save; do not retry this cycle. " + failure);
#if RW17
                if (recoveryLoadPending || recovery != null && boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct)
                {
                    Find.TickManager?.Pause();
                    ReportRecoveryFailure();
                    return;
                }
#endif
            }
            Find.TickManager?.Pause();
        }

        private void RequireOrdinarySaveEntry()
        {
#if RW17
            if (boundedLaunchActive)
                throw new InvalidOperationException("Cannot serialize an atmosphere launch during source preparation.");
#endif
            if (ordinaryCycleFailure != null)
                throw new InvalidOperationException("Cannot serialize quarantined atmosphere state.", ordinaryCycleFailure);
        }

        private void RequireOrdinarySaveBoundary()
        {
            try { RequireOrdinaryWorkersHealthy(); }
            catch (Exception ex) { LatchOrdinaryCycleFailure(ex); throw; }
        }

        // A read-only preflight of a Recovery request. Use actual spawned map
        // components, not fixture IDs, pressure seeds, environment or flags.
        // A positive result alone does not start a solve. The issuer owns the
        // request; selection receives only the requested capabilities.
        private readonly struct AffineRequest
        {
            internal readonly bool Direct, Sky, Fan, Jet, Powered;
            internal readonly int? Ramp, CloseGrilleId;
            internal readonly int IsolatedSeedPa;
            internal readonly GuardedPortBlock.SeedPolicy Seed;
            internal readonly LocalAtmosphereEngine.AffineBackend Backend;
            internal readonly double Scratch, Record;

            internal AffineRequest(bool direct,bool sky,bool fan,bool jet,bool powered,int? ramp,
                GuardedPortBlock.SeedPolicy seed,double scratch,double record,
                LocalAtmosphereEngine.AffineBackend backend=LocalAtmosphereEngine.AffineBackend.Existing, int? closeGrilleId=null, int isolatedSeedPa=0)
            {
                Direct=direct; Sky=sky; Fan=fan; Jet=jet; Powered=powered; Ramp=ramp;
                Seed=seed; Scratch=scratch; Record=record; Backend=backend; CloseGrilleId=closeGrilleId; IsolatedSeedPa=isolatedSeedPa;
            }

#if RW17
            internal static AffineRequest Bounded(bool fan,bool powered,int? closeGrilleId=null) =>
                new AffineRequest(true,false,fan,false,powered,null,GuardedPortBlock.SeedPolicy.WorkingOnly,
                    fan?40d:20d,fan?4d:6d,LocalAtmosphereEngine.AffineBackend.BoundedInterior,closeGrilleId);
#endif
        }

        private bool TrySelectAffineLaunch(AffineRequest request,ref LocalAtmosphereEngine.AffineDispatch affineDispatch,
            out bool inactiveSelection,out DuctNetwork inactiveGraph,out AffineCycleAdmission.TopologyDecision decision,
            out string stage,Action<string,AffineCycleAdmission.TopologyDecision> observe=null,
            AffineCycleAdmission.MapKind mapOwner=AffineCycleAdmission.MapKind.Off)
        {
            inactiveGraph=null;
            if (request.Direct && affineDispatch!=null)
                throw new InvalidOperationException("Independent selection conflicts with an affine protocol.");
            stage="registry";
            decision=AssessAffineTopology(true,false,request.Sky,request.Fan,request.Jet,request.Powered,request.Ramp,request.CloseGrilleId,
                mapOwner==AffineCycleAdmission.MapKind.StagedFan);
            // A fan request can never degrade to passive or inactive selection.
            // Until surviving identity transfer is certified, do not rebuild a live fan.
            if (request.Fan && request.Backend==LocalAtmosphereEngine.AffineBackend.BoundedInterior &&
                (decision.Reason!=AffineCycleAdmission.TopologyReason.FanCandidate ||
                    (ductTopologyDirty && ductNetwork!=null && ductNetwork.Fans.Length>0)))
                decision=new AffineCycleAdmission.TopologyDecision(true,true,
                    AffineCycleAdmission.Eligibility.UnsupportedTopology,AffineCycleAdmission.TopologyReason.UnsupportedPoweredLayout);
            if((mapOwner==AffineCycleAdmission.MapKind.OpenFan || mapOwner==AffineCycleAdmission.MapKind.StagedFan ||
                mapOwner==AffineCycleAdmission.MapKind.EndpointFan) &&
                !AffineCycleAdmission.MapFanCommand(mapOwner,decision.Powered))
                throw new InvalidOperationException("Live fan command outside the opted-in map domain.");
            observe?.Invoke(stage,decision);
            inactiveSelection=request.Direct && decision.SelectedRoute==AffineCycleAdmission.Route.ExistingSelection
                && decision.Reason==AffineCycleAdmission.TopologyReason.NoCoupling;
            if (!inactiveSelection && decision.SelectedRoute!=AffineCycleAdmission.Route.AffineCandidate) return false;
            if (!inactiveSelection) affineDispatch=engine.CaptureIndependentPassiveDispatch(decision,
                (int)ExperimentalDuctSolverMode.RhsOnly,GuardedPortBlock.MaxPa,request.Scratch,request.Record,
                request.Seed,request.Backend,mapOwner,request.IsolatedSeedPa);

            // Rebuild/cache transfer precedes source consumption. Reject an unsettled graph.
            if (ductTopologyDirty && !gasManager.HasPendingDuctGas) RebuildDuctNetwork();
            stage="graph";
            decision=AssessAffineTopology(true,true,request.Sky,request.Fan,request.Jet,request.Powered,request.Ramp,request.CloseGrilleId,
                mapOwner==AffineCycleAdmission.MapKind.StagedFan);
            observe?.Invoke(stage,decision);
            if (inactiveSelection)
            {
                if (decision.SelectedRoute!=AffineCycleAdmission.Route.ExistingSelection
                    || decision.Reason!=AffineCycleAdmission.TopologyReason.NoCoupling)
                {
                    decision=new AffineCycleAdmission.TopologyDecision(true,true,
                        AffineCycleAdmission.Eligibility.Unknown,AffineCycleAdmission.TopologyReason.UnknownTopology);
                    return false;
                }
                inactiveGraph=ductNetwork;
                return true;
            }
            if (decision.SelectedRoute!=AffineCycleAdmission.Route.AffineCandidate) return false;
            if (request.Fan && decision.Reason!=AffineCycleAdmission.TopologyReason.FanCandidate ||
                !affineDispatch.Powered.Matches(decision.Powered) ||
                (request.Backend==LocalAtmosphereEngine.AffineBackend.BoundedInterior && request.Fan &&
                 !request.Powered && (ductNetwork==null || ductFanComps.Length!=1 || ductFanComps[0]==null ||
                     ductFanComps[0].EffectiveSpeed!=0f || ductNetwork.HasFanMomentum)))
            {
                decision=new AffineCycleAdmission.TopologyDecision(true,true,
                    AffineCycleAdmission.Eligibility.UnsupportedTopology,AffineCycleAdmission.TopologyReason.UnsupportedPoweredLayout);
                return false;
            }
            affineDispatch=engine.BindIndependentPassiveGraph(affineDispatch,decision,ductNetwork);
            return true;
        }

        private AffineCycleAdmission.TopologyDecision AssessAffineTopology(bool optedIn,bool graphBuilt,
            bool allowSky,bool allowFan,bool allowJet,bool powered,int? rampCycle,int? closeGrilleId=null,bool stagedFan=false)
        {
            if (!optedIn)
                return AffineCycleAdmission.AssessTopology(false,false,false,0,0,0,0,0,0,0,false,false,false);
            int nodes=0, grilles=0, nonFloor=0, fans=0, skies=0;
            bool allClosed=true;
            int openCommands=0, openMask=0, fanId=0;
#if RW17
            var sealedSample = LaunchSample;
#endif
            int[] grilleIds=powered ? new int[4] : null;
            float effectiveSpeed=0f;
            bool poweredLayout=true;
            bool known=settings!=null && engine!=null && !float.IsNaN(settings.CompressiblePressure)
                && !float.IsInfinity(settings.CompressiblePressure);
            if (graphBuilt)
            {
                // The actual graph replaces the registry count. A dirty graph
                // that could not be rebuilt is not a trusted candidate.
                var net=ductNetwork;
                known &= !ductTopologyDirty;
                if (net!=null)
                {
                    nodes=net.NodeCount; grilles=net.Grilles.Length;
                    fans=net.Fans.Length; skies=net.Skies.Length;
                    if(allowFan) for(int f=0;f<fans;f++)
                        if(net.FanChain[f]<0 || net.FanChain[f]>=net.ChainCount
                            || (net.FanSign[f]!=1 && net.FanSign[f]!=-1))known=false;
                    if(powered)
                    {
                        // Use the same command source as PrepareDuctLaunch. The network
                        // speed and openings still describe the previous launch.
                        var fan=ductFanComps.Length==1 ? ductFanComps[0] : null;
                        poweredLayout=fans==1 && net.ComponentCount==1 && fan!=null &&
                            fan.parent.Spawned && fan.parent.Map==map && fan.parent.thingIDNumber==net.Fans[0].Id;
                        if(poweredLayout && (stagedFan || closeGrilleId.HasValue))
                        {
                            var at=fan.parent.Position;
                            var dir=fan.parent.Rotation.FacingCell;
                            var spec=net.Fans[0];
                            poweredLayout=!fan.UsesHiddenGrid && at.z*net.Width+at.x==spec.Cell &&
                                dir.x==spec.DirX && dir.z==spec.DirZ;
                        }
                        if(poweredLayout)
                        {
                            fanId=fan.parent.thingIDNumber;
#if RW17
                            effectiveSpeed=sealedSample?.SpeedFor(fanId) ?? fan.EffectiveSpeed;
#else
                            effectiveSpeed=fan.EffectiveSpeed;
#endif
                        }
                    }
                    // A cowl must map to an actual floor grille in the graph.
                    // Opening and active response are checked after Prepare.
                    if(allowSky) for(int k=0;k<skies;k++)
                    {
                        int g=net.SkyGrille[k];
                        if(g<0 || g>=grilles || net.SkyKey[k]<0 || !net.Grilles[g].Floor
                            || net.Grilles[g].Port!=net.Skies[k].Duct || net.Grilles[g].Duct!=net.Skies[k].Duct
                            || net.SkyKey[k]>=net.KeyCount || net.KeyComponent[net.SkyKey[k]]!=net.GrilleComponent[g])known=false;
                        for(int j=0;j<k;j++)if(net.SkyGrille[j]==g)known=false;
                    }
                    known &= ductGrilleComps.Length==grilles;
                    for (int g=0;g<grilles;g++)
                    {
                        // Same ordered component array used by PrepareDuctLaunch.
                        var comp=g<ductGrilleComps.Length?ductGrilleComps[g]:null;
                        if(comp==null || !comp.parent.Spawned || comp.parent.Map!=map
                            || comp.parent.thingIDNumber!=net.Grilles[g].Id) known=false;
                        else
                        {
#if RW17
                            float opening=sealedSample?.Layout.OpeningFor(comp.parent.thingIDNumber) ?? comp.EffectiveOpening;
#else
                            float opening=comp.EffectiveOpening;
#endif
                            if(float.IsNaN(opening) || float.IsInfinity(opening) || opening<0f)known=false;
                            allClosed &= opening==0f;
                            if(powered && g<4)
                            {
                                if(stagedFan || closeGrilleId.HasValue)
                                {
                                    var port=comp.parent.Position;
                                    var duct=comp.DuctCell;
                                    poweredLayout &= comp.Props.floor && !comp.UsesHiddenGrid &&
                                        port.z*net.Width+port.x==net.Grilles[g].Port &&
                                        duct.z*net.Width+duct.x==net.Grilles[g].Duct;
                                }
                                grilleIds[g]=comp.parent.thingIDNumber;
                                if(opening==1f) { openCommands++; openMask|=1<<g; }
                                else if(opening!=0f) poweredLayout=false;
                            }
                        }
                        if(powered && grilles==4)
                        {
                            int cell=net.Grilles[g].Port;
                            poweredLayout &= net.GrilleKey[g]>=0 && net.GrilleComponent[g]==0 &&
                                AffineCycleAdmission.PoweredPortInBounds(cell,map.Size.x,map.Size.z);
                            for(int j=0;j<g && poweredLayout;j++)
                                poweredLayout=GuardedPortBlock.SeparatedPorts(cell,net.Grilles[j].Port,map.Size.x);
                        }
                        if (!net.Grilles[g].Floor) nonFloor++;
                        if (net.GrilleComponent[g]<0) known=false;
                    }
                }
            }
            else
            {
                foreach (var node in ductNodes)
                    if (node.parent.Spawned && node.parent.Map==map) nodes++;
                foreach (var grille in ductGrilles)
                {
                    if (!grille.parent.Spawned || grille.parent.Map!=map) continue;
                    grilles++;
#if RW17
                    float opening=sealedSample?.Layout.OpeningFor(grille.parent.thingIDNumber) ?? grille.EffectiveOpening;
#else
                    float opening=grille.EffectiveOpening;
#endif
                    if(float.IsNaN(opening) || float.IsInfinity(opening) || opening<0f)known=false;
                    allClosed &= opening==0f;
                    if(powered && grilles<=4)
                    {
                        grilleIds[grilles-1]=grille.parent.thingIDNumber;
                        if(opening==1f) { openCommands++; openMask|=1<<(grilles-1); }
                        else if(opening!=0f) poweredLayout=false;
                    }
                    if (!grille.parent.Position.InBounds(map) || !grille.DuctCell.InBounds(map)) known=false;
                    if (!grille.Props.floor) nonFloor++;
                }
                foreach (var fan in ductFans)
                    if (fan.parent.Spawned && fan.parent.Map==map)
                    {
                        fans++;
                        if(powered)
                        {
                            fanId=fan.parent.thingIDNumber;
#if RW17
                            effectiveSpeed=sealedSample?.SpeedFor(fanId) ?? fan.EffectiveSpeed;
#else
                            effectiveSpeed=fan.EffectiveSpeed;
#endif
                        }
                    }
                foreach (var cowl in ductCowls)
                    if (cowl.parent.Spawned && cowl.parent.Map==map) skies++;
            }
            bool temporal=temporalPatchManager.Active || temporalPatchManager.UseGlobalSubcycling;
            // Conservatively exclude any registered/pending/prepared air mover
            // until its actual nozzle/source classification can be certified.
            bool movers=airMovers.Count!=0 || pendingAirMovers.Count!=0 || preparedAirMovers.Length!=0;
            // Only the explicitly requested single-owner conditioned-exhaust candidate.
            // Actual prepared pump footprint/return path are checked on the worker.
            if(allowJet)
            {
                Thing owner=null;
                foreach(var mover in airMovers)
                {
                    if(mover.Owner==null || !mover.Owner.Spawned || mover.Owner.Map!=map
                        || !mover.Settings.ConditionExhaust || (owner!=null && owner!=mover.Owner))known=false;
                    owner=mover.Owner;
                }
                foreach(var command in pendingAirMovers)if(!command.Settings.ConditionExhaust)known=false;
                foreach(var command in preparedAirMovers)if(!command.Settings.ConditionExhaust)known=false;
                if(owner==null)known=false;
            }
            var decision=AffineCycleAdmission.AssessTopology(true,known,settings!=null && settings.CompressiblePressure>0f,
                map.Size.x,map.Size.z,nodes,grilles,nonFloor,fans,skies,movers,temporal,
                engine!=null && engine.ProductionAffineScheduleEligible(settings),allowSky,allowFan,allowJet,allClosed);
            // Obstacle state and actual affine rows are verified again after preparation.
            var layout=powered && openMask!=0
                ? new AffineCycleAdmission.PoweredLayout(fanId,grilleIds,openMask) : default;
            if(stagedFan)
                return AffineCycleAdmission.RestrictStagedFan(decision,grilles,openCommands,effectiveSpeed,
                    powered && poweredLayout && !rampCycle.HasValue && !closeGrilleId.HasValue,layout);
            if(closeGrilleId.HasValue)
                return AffineCycleAdmission.RestrictEndpointFan(decision,grilles,openCommands,effectiveSpeed,
                    powered && poweredLayout && !rampCycle.HasValue,layout,closeGrilleId.Value);
            return powered ? AffineCycleAdmission.RestrictPowered(decision,grilles,openCommands,
                effectiveSpeed,poweredLayout,rampCycle,layout) : decision;
        }

        public override void MapComponentTick()
        {
#if RW17
            if (boundedLaunchActive) return;
#endif
#if RW17
            if (recoveryLoadPending && ordinaryCycleFailure == null)
                LatchOrdinaryCycleFailure(new InvalidOperationException("Unfinished recovery load before tick."));
#endif
            if (ordinaryCycleFailure != null) { Find.TickManager?.Pause(); return; }
            EnsureEngine();
            // Either gas drain can throw after a partial storage mutation:
            // CompleteScheduledBatchIfReady and CompleteFinishedSimulation.
            // Failures latch without retrying partially applied work.
            try
            {
                CollectFinishedTasks();
            }
            catch (Exception ex) { LatchOrdinaryCycleFailure(ex); return; }

            int simulationIntervalTicks = AtmosphereOverhaulSettings.SimulationIntervalTicks;
            int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            bool simulationTick = map.IsHashIntervalTick(simulationIntervalTicks);
            if (simulationTick && (patchSimulationTask != null || (simulationTask != null && simulationTask.IsCompleted)))
                coarseSimulationPending = true;
            TickAcousticLayer(currentTick);
            try { TickTemporalPatch(currentTick, simulationTick); }
            catch (Exception ex) { LatchOrdinaryCycleFailure(ex); return; }
            if (map.IsHashIntervalTick(250)) RefreshWallLeak();

            if (map.IsHashIntervalTick(settings.MistPawnEffectIntervalTicks))
            {
                ApplyWaterMistPawnEffects();
            }

            windRoofs.TickEffects(map, currentTick);
            plantSway.Tick(map, engine, settings, currentTick);
            windLoad.Tick(map, engine, temporalPatchManager, windField, settings, currentTick);
            windPassables.Tick(map, engine, temporalPatchManager, windField, settings, currentTick);
            windRoofs.Tick(map, engine, temporalPatchManager, windField, settings, currentTick);
            windTransport.Tick(map, engine, temporalPatchManager, windField, settings, currentTick);
            TickLocalForcings();
#if RW17
            if (recovery != null)
            {
                // Hold external events for a handoff to Legacy.
                try
                {
                    // Recovery runs again; the re-entry wait is over.
                    if (recoveryReentry != null && recoveryFallback == null) recoveryReentry = null;
                    HoldRecoveryExplosion();
                    if (recoveryFallback == null)
                    {
                        string forcing = RecoveryFallbackEligible ? RecoveryForcingCause() : null;
                        if (forcing != null) NoteRecoveryFallback(forcing);
                    }
                    TryReleaseRecovery(currentTick);
                }
                catch (Exception ex) { LatchOrdinaryCycleFailure(ex); return; }
            }
            if (recovery != null)
            {
                try
                {
                    // Speed controls how often the game advances. The same
                    // six-tick intervals remain owed across a speed change.
                    if (ductTopologyDirty || explosionSimulationRequested ||
                        simulationIntervalTicks != PartialInterval)
                        throw new InvalidOperationException(
                            $"Recovery at {currentTick}: mask={masksDirty}, graph={ductTopologyDirty}, explosion={explosionSimulationRequested}, " +
                            $"interval={simulationIntervalTicks}, speed={Find.TickManager.CurTimeSpeed}, observed={recovery.Observed}, " +
                            $"active={recovery.Active}, count={recovery.Inputs.Count}, firstDirty={recoveryDirtyTick}.");
                    if (!recovery.Active && (masksDirty || recoveryConnectionDirty))
                    {
                        if (gasManager.PendingGasTask != null)
                        {
                            if (simulationTick) ObserveRecovery(currentTick);
                            return;
                        }
                        ReconcileRecoveryEdits();
                    }
                    if (simulationTick)
                    {
                        if (recovery.Inputs.Count != 0) ObserveRecovery(currentTick);
                    }
                    if (!recovery.Active && recovery.Inputs.Count > 0) coarseSimulationPending = true;
                }
                catch (Exception ex) { LatchOrdinaryCycleFailure(ex); return; }
            }
#endif

            // A task may finish after the synchronization at the top of this
            // tick. Every scheduler must consume it before replacing its handle.
            if ((simulationTick || coarseSimulationPending || explosionSimulationRequested)
                && AffineCycleFence.LocalHandlesConsumed(simulationTask, patchSimulationTask)
#if RW17
                // A draining Recovery owner launches only observed cuts.
                && !(recovery != null && recoveryFallback != null && recovery.Inputs.Count == 0)
#endif
                )
            {
                RefreshRuntimeSettings(out int scaledInterval, out int scaledTick);
                if (masksDirty)
                {
#if RW17
                    if (recovery != null)
                    {
                        try
                        {
                            lock (engineLock) RefreshRecoveryMap(false);
                            SetOverlayDrawersDirty();
                        }
                        catch (Exception ex) { LatchOrdinaryCycleFailure(ex); return; }
                    }
                    else
#endif
                        RebuildObstacleMask();
                }
#if RW17
                if (simulationTick && recovery == null) TickRecoveryReentry(currentTick);
                if (simulationTick && requestedRecovery.HasValue) ConsumeMapRecoveryRequest();
                if (PendingVents && ventHistory.Changes[0].After <= recovery.Committed)
                {
                    try
                    {
                        if (gasManager.PendingGasTask != null)
                        {
                            if (simulationTick && recovery.Inputs.Count == 0) ObserveRecovery(currentTick);
                            coarseSimulationPending = true;
                            return;
                        }
                        lock (engineLock) ServeRecoveryVents();
                    }
                    catch (Exception ex) { LatchOrdinaryCycleFailure(ex); return; }
                }
#endif
                try
                {
#if RW17
                    if (recovery != null) StageRecoveryDevices(currentTick, simulationTick);
#endif
                    LocalAtmosphereEngine.AffineDispatch affineDispatch = null;
                    bool inactiveSelection=false;
                    DuctNetwork inactiveGraph=null;
#if RW17
                    if (boundedMapGraph!=null)
                    {
                        if (!SelectBoundedMap(ref affineDispatch,out inactiveSelection,out inactiveGraph,
                            out var admission,out string sourceStage))
                            throw new InvalidOperationException("Unsupported bounded map at "+sourceStage+": "+admission.Reason);
                    }
                    if (boundedDuctCycle!=null)
                        throw new InvalidOperationException("Uncollected bounded transport at launch.");
                    bool boundedWorker=affineDispatch?.Backend==LocalAtmosphereEngine.AffineBackend.BoundedInterior;
                    var ownerAtEntry=boundedMapKind;
                    boundedLaunchActive=boundedWorker || boundedMapGraph!=null;
                    if (boundedLaunchActive)
                    {
                        if (boundedWorker ? !affineDispatch.IndependentPassive || affineDispatch.MapOwner!=ownerAtEntry
                            : !inactiveSelection)
                            throw new InvalidOperationException("Missing bounded dispatch owner.");
                        if (scaledInterval!=simulationIntervalTicks || scaledTick!=currentTick)
                            throw new InvalidOperationException("Bounded runtime scaling disagrees with the scheduled interval or tick.");
                        RequireBoundedLaunchOwner(ownerAtEntry,simulationIntervalTicks,currentTick);
                    }
#endif
                    // Subscribers can change the graph or commands. Validate again before draining inputs.
                    RaiseStepPreparing(Find.TickManager != null ? Find.TickManager.TicksGame : 0);
#if RW17
                    if (boundedLaunchActive) RequireBoundedLaunchOwner(ownerAtEntry,simulationIntervalTicks,currentTick);
#endif
                    if (affineDispatch?.IndependentPassive==true)
                    {
                        engine.ValidateAffineDispatch(affineDispatch);
                        if (!MatchesIndependentGraph(affineDispatch))
                            throw new InvalidOperationException("Independent commands changed before source consumption.");
#if RW17
                        if (boundedWorker)
                        {
                            if (ownerAtEntry!=AffineCycleAdmission.MapKind.Off)
                            {
                                if (masksDirty) throw new InvalidOperationException("Bounded masks changed before source consumption.");
                                engine.RequireBoundedSupportBudget(affineDispatch.Graph,ownerAtEntry,settings,affineDispatch.GeneralCommands);
                            }
                            boundedDuctCycle=new BoundedDuctCycle(affineDispatch.Graph);
                        }
#endif
                    }
                    if (inactiveSelection && (ductTopologyDirty || !ReferenceEquals(inactiveGraph,ductNetwork)
                        || AssessAffineTopology(true,true,false,false,false,false,null).Reason!=AffineCycleAdmission.TopologyReason.NoCoupling))
                        throw new InvalidOperationException("Inactive selection changed before source consumption.");
#if RW17
                    if (recovery != null)
                    {
                        if (recovery.Inputs.Count == 0) ObserveRecovery(currentTick);
                        BeginRecovery(currentTick);
                    }
#endif
                    PrepareTemperatureSources();
                    explosionSimulationRequested = false;
                    coarseSimulationPending = false;
                    lastSimulationLaunchTick = currentTick;
                    StartSimulationTask(affineDispatch,inactiveSelection,inactiveGraph);
                }
                catch (Exception ex)
                {
                    LatchOrdinaryCycleFailure(ex);
                    return;
                }
#if RW17
                finally { boundedLaunchActive=false; }
#endif
            }

#if RW17
            if (recovery != null && lastSimulationLaunchTick == currentTick) simulationTick = true;
#endif
            if (!simulationTick && currentTick >= gasManager.NextDispatchTick)
            {
                try
                {
                    gasManager.SetTemporalPatchSnapshot(temporalPatchManager.PublishedSnapshot);
                    if (UseLockFreePath)
                    {
                        gasManager.TickGasScheduler(engine, settings, simulationIntervalTicks, currentTick, simulationTick);
                    }
                    else
                    {
                        lock (engineLock)
                        {
                            gasManager.TickGasScheduler(engine, settings, simulationIntervalTicks, currentTick, simulationTick);
                        }
                    }
                }
                catch (Exception ex) { LatchOrdinaryCycleFailure(ex); return; }
            }
        }

        private void CollectFinishedTasks()
        {
            RequireOrdinaryWorkersHealthy();
            // Ordinary duct queues belong to successful local collection, not
            // independent scheduled-gas/air-mover collection (even if local is busy).
            gasManager.CompleteScheduledBatchIfReady(true, allowDuctDrain: false);
            gasManager.TickWorkers(engine);
            CompleteFinishedPatchSimulation();
            CompleteFinishedSimulation();
        }

        public override void MapComponentUpdate()
        {
            if (ordinaryCycleFailure != null)
            {
                Find.TickManager?.Pause();
                return;
            }
        }

        public override void MapComponentDraw()
        {
            EnsureEngine();
            DrawActiveAtmosphereOverlays();
        }

        public override void MapRemoved()
        {
            GasRenderBudgetManager.ClearMap(map);

            AtmosphereOverhaul.Patches.AtmosphereComponentCache.Invalidate(map);
            AtmosphereOverhaul.Plants.SoilWaterMapComponent.Forget(map);
            AtmosphereOverhaul.Pawns.DrinkSpots.Forget(map);
            gasManager.WaitForRunningTask(250);
            if (simulationTask != null)
            {
                try
                {
                    simulationTask.Wait(250);
                }
                catch (Exception ex)
                {
                    Log.Warning("[AtmosphereOverhaul] Local atmosphere task ended during map removal: " + ex);
                }
            }
            if (patchSimulationTask != null)
            {
                try { patchSimulationTask.Wait(250); }
                catch (Exception ex) { Log.Warning("[AtmosphereOverhaul] Temporal patch task ended during map removal: " + ex); }
            }
        }

        public void RebuildObstacleMask()
        {
#if RW17
            if (recovery != null)
            {
                MarkCachedMapDataDirty();
                return;
            }
#endif
            lock (engineLock)
            {
                EnsureEngine();
                gasManager.NotifyMapDataDirty();
                if (SimulationRunning)
                {
                    masksDirty = true;
                    return;
                }

                RefreshCachedMapDataUnsafe();
                SetOverlayDrawersDirty();
            }
        }

        public void MarkCachedMapDataDirty()
        {

#if RW17
            if (recovery != null && !masksDirty && !recoveryVentRefresh) recoveryDirtyTick = CurrentGameTick;
#endif
            Volatile.Write(ref masksDirty, true);
            gasManager.NotifyMapDataDirty();
        }

        public void ClearFlow()
        {
            lock (engineLock)
            {
                EnsureEngine();
                if (SimulationRunning)
                {
                    return;
                }

                engine.ClearFlow();
                engine.PublishSnapshot();
                SetOverlayDrawersDirty();
            }
        }

        public bool TryGetSample(IntVec3 cell, out LocalAtmosphereSample sample)
        {

            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null || !cell.InBounds(map))
            {
                sample = default(LocalAtmosphereSample);
                return false;
            }

            int index = cell.z * localEngine.Width + cell.x;
            sample = localEngine.SampleSnapshot(index);
            temporalPatchManager.TryBlendSample(index, ref sample);
            acousticLayer.AddToSample(index, ref sample);
            return true;
        }

        public bool TryGetSample(int index, out LocalAtmosphereSample sample)
        {
            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null || (uint)index >= (uint)localEngine.Size)
            {
                sample = default(LocalAtmosphereSample);
                return false;
            }

            sample = localEngine.SampleSnapshot(index);
            temporalPatchManager.TryBlendSample(index, ref sample);
            acousticLayer.AddToSample(index, ref sample);
            return true;
        }

        public bool TryGetGroundTemperature(IntVec3 cell, out float groundTemp)
        {
            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null || !cell.InBounds(map) || localEngine.GroundTemperatureSnapshot == null)
            {
                groundTemp = 0f;
                return false;
            }

            int index = cell.z * localEngine.Width + cell.x;
            if ((uint)index >= (uint)localEngine.GroundTemperatureSnapshot.Length)
            {
                groundTemp = 0f;
                return false;
            }

            groundTemp = localEngine.GroundTemperatureSnapshot[index];
            temporalPatchManager.TryGetGroundTemperature(index, groundTemp, out groundTemp);
            return true;
        }

        public bool TryGetWindSnapshotData(out float[] velocityX, out float[] velocityZ, out float[] obstacleMask)
        {

            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null)
            {
                velocityX = null;
                velocityZ = null;
                obstacleMask = null;
                return false;
            }

            velocityX = localEngine.VelocityXSnapshot;
            velocityZ = localEngine.VelocityZSnapshot;
            obstacleMask = localEngine.ObstacleMask;
            return velocityX != null && velocityZ != null && obstacleMask != null;
        }

        public bool TryGetMistSnapshotData(out float[] mist, out float[] obstacleMask)
        {
            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null)
            {
                mist = null;
                obstacleMask = null;
                return false;
            }

            mist = localEngine.MistSnapshot;
            obstacleMask = localEngine.ObstacleMask;
            return mist != null && obstacleMask != null;
        }

        public float GetMistObscuranceFactor(ShootLine shootLine)
        {

            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null)
            {
                return 1f;
            }

            float[] mist = localEngine.MistSnapshot;
            float[] obstacleMask = localEngine.ObstacleMask;
            if (mist == null || mist.Length == 0 || obstacleMask == null)
            {
                return 1f;
            }

            float threshold = settings.MaxMistDensity * settings.MistVisibilityThresholdRatio;
            if (threshold <= 0f)
            {
                return 1f;
            }

            EnsureMistGameplayStateBuffers(localEngine.Size);
            float releaseThreshold = threshold * Mathf.Clamp01(settings.MistGameplayReleaseRatio);
            float strongestMist = 0f;
            foreach (IntVec3 cell in shootLine.Points())
            {
                if (!cell.InBounds(map))
                {
                    continue;
                }

                int index = map.cellIndices.CellToIndex(cell);
                if ((uint)index >= (uint)obstacleMask.Length || obstacleMask[index] <= 0.5f)
                {
                    continue;
                }

                float mistDensity = mist[index];
                temporalPatchManager.TryGetMist(index, mistDensity, out mistDensity);
                bool active = UpdateHysteresis(
                    mistVisibilityActive[index], mistDensity, threshold, releaseThreshold);
                mistVisibilityActive[index] = active;
                if (active && mistDensity > strongestMist)
                {
                    strongestMist = mistDensity;
                }
            }

            if (strongestMist <= releaseThreshold)
            {
                return 1f;
            }

            float normalizedMist = Mathf.InverseLerp(releaseThreshold, settings.MaxMistDensity, strongestMist);
            return Mathf.Lerp(1f, settings.MinimumMistVisibilityFactor, normalizedMist);
        }

        private void EnsureMistGameplayStateBuffers(int size)
        {
            if (mistVisibilityActive == null || mistVisibilityActive.Length != size)
                mistVisibilityActive = new bool[size];
            if (mistDenseGameplayActive == null || mistDenseGameplayActive.Length != size)
                mistDenseGameplayActive = new bool[size];
        }

        private static bool UpdateHysteresis(bool active, float value, float activation, float release)
        {
            return active ? value > release : value >= activation;
        }

        public float GetGasObscuranceFactor(ShootLine shootLine)
        {

            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null)
            {
                return 1f;
            }
            return gasManager.GetShootLineObscuranceFactor(shootLine);
        }

        public bool TryGetAuthoritativeTemperature(IntVec3 cell, out float temperature)
        {

            LocalAtmosphereEngine localEngine = engine;
            if (localEngine != null && cell.InBounds(map))
            {
                int idx = map.cellIndices.CellToIndex(cell);
                if (localEngine.TryGetTemperatureSnapshot(idx, out float snapshotTemp))
                {
                    temporalPatchManager.TryGetTemperature(idx, snapshotTemp, out temperature);
                    return true;
                }
            }

            lock (engineLock)
            {
                EnsureEngine();
                InitializeAmbientFieldsIfNeeded();
                if (!cell.InBounds(map))
                {
                    temperature = 21f;
                    return false;
                }

                temperature = engine.GetTemperature(map.cellIndices.CellToIndex(cell));
                return true;
            }
        }

        public float GetAverageAuthoritativeTemperature(Room room)
        {
            if (room == null)
            {
                return GetOutdoorTemperatureSafe();
            }

            float cached;
            lock (roomTempCacheLock)
            {
                if (roomTempCache.TryGetValue(room, out cached))
                {
                    return cached;
                }
            }

            float value;

            if (UseLockFreePath && engine != null)
            {
                if (room.CellCount == 0)
                {
                    value = GetOutdoorTemperatureSafe();
                }
                else
                {
                    float sum = 0f;
                    int count = 0;
                    foreach (IntVec3 cell in room.Cells)
                    {
                        int idx = map.cellIndices.CellToIndex(cell);
                        if (engine.TryGetTemperatureSnapshot(idx, out float snapshotTemp))
                        {
                            temporalPatchManager.TryGetTemperature(idx, snapshotTemp, out snapshotTemp);
                            sum += snapshotTemp;
                            count++;
                        }
                    }

                    value = count == 0 ? GetOutdoorTemperatureSafe() : sum / count;
                }
            }
            else
            {
                lock (engineLock)
                {
                    EnsureEngine();
                    InitializeAmbientFieldsIfNeeded();
                    if (room.CellCount == 0)
                    {
                        value = GetOutdoorTemperatureSafe();
                    }
                    else
                    {
                        float sum = 0f;
                        int count = 0;
                        foreach (IntVec3 cell in room.Cells)
                        {
                            sum += engine.GetTemperature(map.cellIndices.CellToIndex(cell));
                            count++;
                        }

                        value = count == 0 ? GetOutdoorTemperatureSafe() : sum / count;
                    }
                }
            }

            lock (roomTempCacheLock)
            {
                roomTempCache[room] = value;
            }

            return value;
        }

        public void AddAtmosphereGas(IntVec3 origin, AtmosphereGasType gasType, float amount)
        {
            lock (engineLock)
            {
                EnsureEngine();
                InitializeAmbientFieldsIfNeeded();
                if (!origin.InBounds(map) || amount <= 0f)
                {
                    return;
                }

                switch (gasType)
                {
                    case AtmosphereGasType.WaterMist:
                        AddLocalizedMistUnsafe(origin, amount);
                        engine.PublishSnapshot();
                        break;
                    default:
                        gasManager.AddGas(origin, gasType, amount);
                        break;
                }

                SetOverlayDrawersDirty();
            }
        }

        public void FillMapAtmosphereGasPercentage(AtmosphereGasType gasType, float densityPercent)
        {
            lock (engineLock)
            {
                EnsureEngine();
                InitializeAmbientFieldsIfNeeded();

                float clampedPercent = Mathf.Clamp01(densityPercent);
                int size = map.cellIndices.NumGridCells;

                switch (gasType)
                {
                    case AtmosphereGasType.WaterMist:
                    {
                        float mistDensity = settings.MaxMistDensity * clampedPercent;
                        for (int index = 0; index < size; index++)
                        {
                            if (engine.ObstacleMask[index] <= 0f)
                            {
                                engine.SetMist(index, 0f);
                                continue;
                            }

                            engine.SetMist(index, mistDensity);
                        }

                        engine.PublishSnapshot();
                        break;
                    }
                    default:
                    {
                        if (!gasManager.FillGasPercentage(gasType, clampedPercent))
                        {
                            return;
                        }

                        break;
                    }
                }

                SetOverlayDrawersDirty();
            }
        }

        public bool TryGetAtmosphereGasDensity(IntVec3 cell, AtmosphereGasType gasType, out float density)
        {

            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null || !cell.InBounds(map))
            {
                density = 0f;
                return false;
            }

            int index = map.cellIndices.CellToIndex(cell);
            switch (gasType)
            {
                case AtmosphereGasType.WaterMist:
                {
                    float[] mist = localEngine.MistSnapshot;
                    if (mist == null || (uint)index >= (uint)mist.Length)
                    {
                        density = 0f;
                        return false;
                    }
                    density = mist[index];
                    temporalPatchManager.TryGetMist(index, density, out density);
                    return true;
                }
                default:
                    return gasManager.TryGetDensity(cell, gasType, out density);
            }
        }

                public void AppendWindLoadReadoutLine(IntVec3 cell, List<string> lines)
        {
            if (engine == null || !cell.InBounds(map)) return;
            if (windTransport.TryGetReadout(map, engine, cell, settings, out string transportLine))
                lines.Add(transportLine);
        }

        public void AppendAtmosphereGasReadoutLines(IntVec3 cell, List<string> lines)
        {

            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null)
            {
                return;
            }
            gasManager.AppendReadoutLines(cell, lines);
        }

        private void EnsureEngine()
        {
            if (engine != null)
            {
                return;
            }

            engine = new LocalAtmosphereEngine(map.Size.x, map.Size.z);

            engine.AmbientSurfacePressurePa = ComputeAmbientSurfacePressure();
            gasManager.EnsureInitialized(engine.Size);
        }

                private void RestoreEngineSnapshot()
        {
            bool restoredAirField = false;

            if (savedTemperatureBytes != null && savedTemperatureBytes.Length >= engine.Size * 2)
            {
                AtmosphereScribeUtility.DecodeInt16(
                    savedTemperatureBytes, engine.Temperature.Read, -100f, 120f);
                Array.Copy(engine.Temperature.Read, engine.Temperature.Write, engine.Size);
                savedTemperatureBytes = null;
                restoredAirField = true;
            }

            if (savedMoistureBytes != null && savedMoistureBytes.Length >= engine.Size * 2)
            {
                AtmosphereScribeUtility.DecodeInt16(
                    savedMoistureBytes, engine.Moisture.Read, 0f, 20f);
                Array.Copy(engine.Moisture.Read, engine.Moisture.Write, engine.Size);
                savedMoistureBytes = null;
                restoredAirField = true;
            }

            if (savedMistBytes != null && savedMistBytes.Length >= engine.Size * 2)
            {
                AtmosphereScribeUtility.DecodeInt16(
                    savedMistBytes, engine.Mist.Read,
                    0f, LocalAtmosphereSettings.DefaultMaxMistDensity);
                Array.Copy(engine.Mist.Read, engine.Mist.Write, engine.Size);
                savedMistBytes = null;
                restoredAirField = true;
            }

            if (savedGroundTemperatureBytes != null
                && savedGroundTemperatureBytes.Length >= engine.Size * 2)
            {
                AtmosphereScribeUtility.DecodeInt16(
                    savedGroundTemperatureBytes, engine.GroundTemperature, -100f, 150f);
                savedGroundTemperatureBytes = null;
                groundTemperatureSeeded = true;
            }

            if (savedOxygenBytes != null && savedOxygenBytes.Length >= engine.Size)
            {
                Array.Copy(savedOxygenBytes, engine.Oxygen.Read, engine.Size);
                Array.Copy(savedOxygenBytes, engine.Oxygen.Write, engine.Size);
                savedOxygenBytes = null;
            }

            if (savedSealedPressureBytes != null && savedSealedPressureBytes.Length >= engine.Size * 2)
            {
                AtmosphereScribeUtility.DecodeInt16(savedSealedPressureBytes, engine.SealedPressurePa, -101325f, 303975f);
                savedSealedPressureBytes = null;
                if (savedPressureOddityBytes != null && savedPressureOddityBytes.Length >= engine.Size * 2)
                    AtmosphereScribeUtility.DecodeInt16(savedPressureOddityBytes, engine.PressureOddityPa, -303975f, 303975f);
                savedPressureOddityBytes = null;
                engine.NotifySealedPressureRestored();
            }
            if (savedCompressibleBytes != null && savedCompressibleBytes.Length >= engine.Size * 2)
            {
                AtmosphereScribeUtility.DecodeInt16(savedCompressibleBytes, engine.EnsureStoredPressure(), -303975f, 303975f);
                savedCompressibleBytes = null;
                engine.NotifyCompressiblePressureRestored();
            }

            if (restoredAirField)
            {
                ambientInitialized = true;
            }
        }

        private void RefreshRuntimeSettings() => RefreshRuntimeSettings(out _, out _);

        private void RefreshRuntimeSettings(out int interval, out int currentTick)
        {
            lock (engineLock)
            {
                currentTick = CurrentGameTick;
                interval = AtmosphereOverhaulSettings.SimulationIntervalTicks;
                AtmosphereTuningManager.ApplyScaledSettings(settings, interval, currentTick);

                Vector2 currentAmbientWind = GetAmbientWind();
                settings.AmbientWindSpeed = currentAmbientWind.x;
                settings.AmbientWindNorthSpeed = currentAmbientWind.y;
                settings.AmbientTemperatureCelsius = GetOutdoorTemperatureSafe(settings.AmbientTemperatureCelsius);
                RefreshGroundSkinExcess();
                ApplyMapAmbientOverrides();
            }
        }

        private float? SampleGroundSkinExcess()
        {
            if (!VacuumEnvironment.IsVacuumMap(map) && TryGetCachedGlobalSample(out var sample) && sample.IsGpuAutodrive)
                return Mathf.Clamp(sample.GroundTemperatureCelsius - sample.LowerTemperatureCelsius, -30f, 50f);
            return null;
        }

        private void RefreshGroundSkinExcess()
        {
            SetGroundSkinExcess(SampleGroundSkinExcess());
        }

        private void SetGroundSkinExcess(float? excess)
        {
            if (excess.HasValue) settings.GroundSkinExcessCelsius = excess.Value;
            settings.GroundSkinExcessValid = excess.HasValue ? 1f : 0f;
        }

        private void InitializeAmbientFieldsIfNeeded()
        {
            if (ambientInitialized)
            {
                return;
            }

            float temperature = GetOutdoorTemperatureSafe();
            float humidity = GetAmbientRelativeHumidity();
            engine.SetUniformAmbient(temperature, humidity, settings.OxygenPercent);
            ambientInitialized = true;

            if (VacuumEnvironment.IsVacuumMap(map)) vacuumSeedPending = true;

            else
            {
                staleAirSeedPending = true;

                if (loadedFromSave) legacyLoadSeedPending = true;
            }

            if (!groundTemperatureSeeded)
            {
                engine.SeedGroundTemperatureUniform(temperature);
                groundTemperatureSeeded = true;
            }
        }

        private void EnsureLatitudeCached()
        {
            if (latitudeCached)
            {
                return;
            }

            float factor = 1f;
            float latSin = 0f;
            try
            {
                if (Find.WorldGrid != null)
                {
                    Vector2 longLat = Find.WorldGrid.LongLatOf(map.Tile);
                    float latRad = longLat.y * Mathf.Deg2Rad;
                    factor = Mathf.Max(settings.MinLatitudeFactor, Mathf.Cos(latRad));
                    latSin = Mathf.Sin(latRad);
                }
            }
            catch (Exception ex)
            {
                Log.Warning("[AtmosphereOverhaul] Failed to read map latitude, defaulting to 1.0: " + ex.Message);
                factor = 1f;
                latSin = 0f;
            }

            cachedLatitudeFactor = factor;
            cachedLatitudeSin = latSin;
            latitudeCached = true;
        }

        private float ComputeCurrentSunPower()
        {
            EnsureLatitudeCached();
            if (settings.EnableGroundHeating <= 0f || settings.MaxSolarPower <= 0f)
            {
                return 0f;
            }

            float solar = 0f;
            try
            {
                int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                GlobalSolarSample solarSample;
                if (GlobalSolarUtility.TrySample(map.Tile, currentTick, out solarSample))
                {
                    solar = solarSample.SolarIrradiance01;
                }
            }
            catch
            {
                solar = 0f;
            }

            float weatherDim = 1f;
            try
            {
                if (map.weatherManager != null)
                {
                    weatherDim = map.weatherManager.CurWeatherAccuracyMultiplier;
                }
            }
            catch
            {
                weatherDim = 1f;
            }

            float cloudLight;
            if (GroundLight.TryCloudFactor(map, out cloudLight))
            {
                float blocker = 1f;
                float celestial = GenCelestial.CurCelestialSunGlow(map);
                if (celestial > 0.3f && map.skyManager != null)
                    blocker = Mathf.Clamp01(map.skyManager.CurSkyGlow / Mathf.Max(0.01f, celestial * cloudLight));
                return settings.MaxSolarPower * solar * cloudLight * blocker;
            }

            float cloudDim = 1f;
            GlobalAtmosphereSample globalSample;
            if (TryGetCachedGlobalSample(out globalSample))
            {
                cloudDim = Mathf.Clamp01(1f - globalSample.CloudCoverage01 * 0.45f);
            }

            return settings.MaxSolarPower * solar * weatherDim * cloudDim;
        }

        private void PrepareTemperatureSources()
        {
            lock (engineLock)
            {
                EnsureEngine();
#if RW17
                if (recovery != null && recovery.Inputs.Peek().OxygenOperations is List<OxygenOperation> operations)
                {
                    RequireOxygenReceivers(operations);
                    engine.EnsureOxygenResiduals();
                }
#endif
                InitializeAmbientFieldsIfNeeded();
                EnsureTemperatureDeltaBuffer();
                EnsureMoistureDeltaBuffer();
                EnsureDivergenceDeltaBuffer();
                EnsureExplosionVelocityBuffers();
                Array.Clear(pendingTemperatureDeltas, 0, pendingTemperatureDeltas.Length);
                Array.Clear(pendingMoistureDeltas, 0, pendingMoistureDeltas.Length);
                Array.Clear(pendingDivergenceDeltas, 0, pendingDivergenceDeltas.Length);
                Array.Clear(pendingExplosionVelocityX, 0, pendingExplosionVelocityX.Length);
                Array.Clear(pendingExplosionVelocityZ, 0, pendingExplosionVelocityZ.Length);

                int coarseInterval = AtmosphereOverhaulSettings.SimulationIntervalTicks;
                temporalPatchManager.BeginDetection(settings, coarseInterval);
                PreparePendingFieldDeltasUnsafe();

#if RW17
                if (recovery != null)
                {
                    ApplyRecoveryEnvironment();
                    pendingGroundSunPower = LaunchSample.Sun;
                    temporalPatchManager.CommitDetection(engine, settings, coarseInterval, CurrentGameTick,
                        lastSimulationLaunchTick, pendingGroundSunPower, pendingMeanOutdoorTemperature, pendingDivergenceDeltas);
                    ApplyRecovery();
                    return;
                }
#endif
                RebuildPlantStatsUnsafe();
                pendingGroundSunPower = ComputeCurrentSunPower();

                int currentTick;
#if RW17
                if (boundedLaunchActive)
                    currentTick=DrainBoundedIncoming(coarseInterval);
                else
#endif
                {
                    DrainIncomingTemperatureDeltasUnsafe();
                    DrainExternalIncomingDeltasUnsafe();
                    currentTick=CommitDetectedSourcesUnsafe(coarseInterval);
                }
                temporalPatchManager.AdvanceTo(engine, settings, currentTick, pendingGroundSunPower, ApplyPatchTargetWindAfterSolverUnsafe);
                PrepareAirMovers(currentTick);
            }
        }

        private int CommitDetectedSourcesUnsafe(int coarseInterval)
        {
            int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            ConsiderContinuousSourcesForPatchUnsafe(currentTick, coarseInterval);
            temporalPatchManager.CommitDetection(engine, settings, coarseInterval,
                currentTick, lastSimulationLaunchTick, pendingGroundSunPower,
                pendingMeanOutdoorTemperature, pendingDivergenceDeltas);
            ApplyContinuousSourcesUnsafe();
            return currentTick;
        }

#if RW17
        // Registration and removal flush several channels in this order.
        // Keep the registry stable through rate application. Subsequent
        // one-shots may enter the next batch once both drains finish.
        private int DrainBoundedIncoming(int coarseInterval)
        {
            lock (continuousSourcesLock)
            {
                lock (incomingDeltasLock)
                {
                    RequireBoundedIncomingTargets();
                    RequireBoundedRateTargets(CurrentGameTick);
                    if (boundedWindInputs!=null)
                        throw new InvalidOperationException("Unclaimed bounded wind inputs.");
                    boundedWindInputs=CaptureBoundedWind(CurrentGameTick);
                    DrainIncomingTemperatureDeltasUnsafe();
                    DrainExternalIncomingDeltasUnsafe();
                }
                int tick=CommitDetectedSourcesUnsafe(coarseInterval);
                foreach (var source in continuousSources.Values)
                    if (source.RatesPerTick.MaintainTargetWind && source.RatesPerTick.TargetWindBlendPerTick>0f)
                        source.LastApplicationDeltaTicks=0;
                return tick;
            }
        }

        private BoundedWindInputs boundedWindInputs;

        // Command order matters when several owners target the same cell.
        // Nothing in the worker references a mutable registration or owner.
        private sealed class BoundedWindInputs
        {
            private readonly int size;
            private readonly List<(int cell,Vector2 target,float blend)> inputs;
            private bool applied;

            internal BoundedWindInputs(int size,List<(int cell,Vector2 target,float blend)> inputs)
            {
                this.size=size;
                this.inputs=inputs;
            }

            internal void Apply(float[] vx,float[] vz)
            {
                if (applied || vx?.Length!=size || vz?.Length!=size || ReferenceEquals(vx,vz))
                    throw new InvalidOperationException("Invalid bounded wind receiver.");
                applied=true;
                if (inputs==null) return;
                foreach (var item in inputs)
                {
                    int i=item.cell;
                    vx[i]+=(item.target.x-vx[i])*item.blend;
                    vz[i]+=(item.target.y-vz[i])*item.blend;
                }
            }
        }

        private BoundedWindInputs CaptureBoundedWind(int tick) =>
            new BoundedWindInputs(engine.Size,SourceWindCommands(tick));

        // Shared by the bounded launch and Recovery cuts.
        private List<(int cell,Vector2 target,float blend)> SourceWindCommands(int tick)
        {
            List<(int cell,Vector2 target,float blend)> inputs=null;
            foreach (var source in continuousSources.Values)
            {
                var rates=source.RatesPerTick;
                // A registration update may already have flushed the previous
                // span to queued velocity. Its elapsed stamp is not fresh work.
                int dt=tick-source.LastAppliedTick;
                if (!rates.MaintainTargetWind || rates.TargetWindBlendPerTick<=0f || dt<=0) continue;
                float blend=1f-Mathf.Pow(1f-rates.TargetWindBlendPerTick,dt);
                Vector2 target=Vector2.ClampMagnitude(rates.TargetWind,Mathf.Max(0f,settings.MaxWindSpeed));
                if (!IsFinite(blend) || !IsFinite(target.x) || !IsFinite(target.y))
                    throw new InvalidOperationException("Invalid bounded wind command.");
                if (inputs==null) inputs=new List<(int,Vector2,float)>();
                inputs.Add((source.CellIndex,target,blend));
            }
            return inputs;
        }

        private void RequireBoundedRateTargets(int tick)
        {
            Dictionary<int,(float heat,float water)> totals=null;
            foreach (var src in continuousSources.Values)
            {
                if (src==null || src.LastAppliedTick<0 || src.LastAppliedTick>tick ||
                    !AreSourceRatesFinite(src.RatesPerTick))
                    throw new InvalidOperationException("Invalid bounded source cursor or rate.");
                if (src.LastAppliedTick==tick) continue;
                var r=src.RatesPerTick;
                bool air=r.TemperaturePerTick!=0 || r.MoisturePerTick!=0 || r.MistPerTick!=0 ||
                    r.PressurePerTick!=0 || r.OxygenPercentPerTick!=0 || r.WindPerTick.x!=0 ||
                    r.WindPerTick.y!=0 || r.MaintainTargetWind;
                if (!air && r.GroundTemperaturePerTick==0) continue;
                int c=src.CellIndex;
                var owner=src.Owner;
                if (owner==null || owner.Destroyed || !owner.Spawned || owner.Map!=map ||
                    (uint)c>=(uint)engine.Size || (long)owner.Position.x+src.OwnerOffsetX!=c%engine.Width ||
                    (long)owner.Position.z+src.OwnerOffsetZ!=c/engine.Width ||
                    (air && (!(engine.ObstacleMask[c]>0f) || !IsFinite(engine.ObstacleMask[c]))))
                    throw new InvalidOperationException("Unsettled bounded source target.");
                int dt=tick-src.LastAppliedTick;
                if (!IsFinite(r.GroundTemperaturePerTick*dt) || !IsFinite(r.MistPerTick*dt) ||
                    !IsFinite(r.WindPerTick.x*dt) || !IsFinite(r.WindPerTick.y*dt) ||
                    !IsFinite(r.PressurePerTick*dt) || !IsFinite(r.OxygenPercentPerTick*dt))
                    throw new InvalidOperationException("Nonfinite elapsed bounded source.");
                if (r.TemperaturePerTick==0f && r.MoisturePerTick==0f) continue;
                // Mirror the one-shot addition and registry order before
                // consuming either queue. Two finite rates can overflow together.
                if (totals==null) totals=new Dictionary<int,(float,float)>();
                if (!totals.TryGetValue(c,out var sum))
                {
                    sum.heat=pendingTemperatureDeltas[c]+(incomingTemperatureDeltas?[c] ?? 0f);
                    sum.water=pendingMoistureDeltas[c]+(incomingMoistureDeltas?[c] ?? 0f);
                }
                sum.heat+=r.TemperaturePerTick*dt;
                sum.water+=r.MoisturePerTick*dt;
                if (!IsFinite(sum.heat) || !IsFinite(sum.water))
                    throw new InvalidOperationException("Nonfinite accumulated bounded source.");
                totals[c]=sum;
            }
        }

        private void RequireBoundedTarget(float[] values)
        {
            if (values==null) return;
            if (values.Length!=engine.Size)
                throw new InvalidOperationException("Bounded input grid size changed.");
            var mask=engine.ObstacleMask;
            for (int i=0;i<values.Length;i++)
                if (values[i]!=0f && (!IsFinite(values[i]) || !(mask[i]>0f) || !IsFinite(mask[i])))
                    throw new InvalidOperationException("Invalid or blocked bounded air input at "+i);
        }

        private void RequireBoundedIncomingTargets()
        {
            if (engine.ObstacleMask?.Length!=engine.Size)
                throw new InvalidOperationException("Missing bounded input mask.");
            RequireBoundedTarget(incomingTemperatureDeltas);
            RequireBoundedTarget(incomingMoistureDeltas);
            RequireBoundedTarget(incomingMistDeltas);
            RequireBoundedTarget(incomingVelocityXDeltas);
            RequireBoundedTarget(incomingVelocityZDeltas);
            RequireBoundedTarget(incomingPressureDeltas);
            RequireBoundedTarget(incomingOxygenDeltas);
#if RW17
            RequireOxygenReceivers(incomingOxygenOperations);
#endif
            RequireBoundedTarget(incomingExplosionVelocityX);
            RequireBoundedTarget(incomingExplosionVelocityZ);
            RequireBoundedTarget(incomingExplosionPressureResidue);
            RequireBoundedTarget(incomingMixWeight);
            RequireBoundedTarget(incomingMixHeat);
            if ((incomingMixWeight==null)!=(incomingMixHeat==null))
                throw new InvalidOperationException("Incomplete bounded heat mix.");
            if (incomingMixWeight!=null)
                for (int i=0;i<engine.Size;i++)
                    if (incomingMixWeight[i]<0f || (incomingMixWeight[i]==0f && incomingMixHeat[i]!=0f))
                        throw new InvalidOperationException("Invalid bounded heat mix at "+i);
        }
#endif
        private void DrainIncomingTemperatureDeltasUnsafe()
        {
            float[] incoming;
            lock (incomingDeltasLock)
            {
                incoming = incomingTemperatureDeltas;
                if (incoming == null)
                {
                    return;
                }

                int length = Math.Min(incoming.Length, pendingTemperatureDeltas.Length);
                for (int i = 0; i < length; i++)
                {
                    float v = incoming[i];
                    if (v != 0f)
                    {
                        pendingTemperatureDeltas[i] += v;
                        incoming[i] = 0f;
                    }
                }
            }
        }

        public sealed class ContinuousSource : IExposable
        {
            public ContinuousSource() { }
            public int Id;
            public int CellIndex;
            public Thing Owner;
            public string SourceKey;
            public int OwnerOffsetX;
            public int OwnerOffsetZ;
            public AtmosphereSourceRates RatesPerTick;
            public int LastAppliedTick;
            public int PatchLastAppliedTick;
            public int LastApplicationDeltaTicks;

            public void ExposeData()
            {
                Scribe_Values.Look(ref Id, "id", 0);
                Scribe_Values.Look(ref CellIndex, "cellIndex", 0);
                Scribe_References.Look(ref Owner, "owner");
                Scribe_Values.Look(ref SourceKey, "sourceKey");
                Scribe_Values.Look(ref OwnerOffsetX, "ownerOffsetX", 0);
                Scribe_Values.Look(ref OwnerOffsetZ, "ownerOffsetZ", 0);
                Scribe_Values.Look(ref LastAppliedTick, "lastAppliedTick", 0);
                Scribe_Values.Look(ref PatchLastAppliedTick, "patchLastAppliedTick", LastAppliedTick);
                Scribe_Values.Look(ref RatesPerTick.TemperaturePerTick, "temperaturePerTick", 0f);
                Scribe_Values.Look(ref RatesPerTick.GroundTemperaturePerTick, "groundTemperaturePerTick", 0f);
                Scribe_Values.Look(ref RatesPerTick.MoisturePerTick, "moisturePerTick", 0f);
                Scribe_Values.Look(ref RatesPerTick.MistPerTick, "mistPerTick", 0f);
                Scribe_Values.Look(ref RatesPerTick.WindPerTick.x, "windEastPerTick", 0f);
                Scribe_Values.Look(ref RatesPerTick.WindPerTick.y, "windNorthPerTick", 0f);
                Scribe_Values.Look(ref RatesPerTick.PressurePerTick, "pressurePerTick", 0f);
                Scribe_Values.Look(ref RatesPerTick.OxygenPercentPerTick, "oxygenPercentPerTick", 0f);
                Scribe_Values.Look(ref RatesPerTick.MaintainTargetWind, "maintainTargetWind", false);
                Scribe_Values.Look(ref RatesPerTick.TargetWind.x, "targetWindEast", 0f);
                Scribe_Values.Look(ref RatesPerTick.TargetWind.y, "targetWindNorth", 0f);
                Scribe_Values.Look(ref RatesPerTick.TargetWindBlendPerTick, "targetWindBlendPerTick", 0f);
            }
        }

        internal void EnqueueTemperatureExternalDelta(int index, float deltaCelsius)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || (uint)index >= (uint)size || deltaCelsius == 0f)
            {
                return;
            }
            lock (incomingDeltasLock)
            {
                EnsureIncomingTemperatureDeltaBufferLocked(size);
                incomingTemperatureDeltas[index] += deltaCelsius;
            }
            temporalPatchManager.RecordImpulse(CurrentGameTick, index, temperature: deltaCelsius);
        }

        internal void EnqueueMoistureExternalDelta(int index, float deltaVapor)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || (uint)index >= (uint)size || deltaVapor == 0f) return;
            lock (incomingDeltasLock)
            {
                EnsureBufferLocked(ref incomingMoistureDeltas, size);
                incomingMoistureDeltas[index] += deltaVapor;
            }
            temporalPatchManager.RecordImpulse(CurrentGameTick, index, moisture: deltaVapor);
        }

        internal void EnqueueMistExternalDelta(int index, float deltaMist)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || (uint)index >= (uint)size || deltaMist == 0f) return;
            lock (incomingDeltasLock)
            {
                EnsureBufferLocked(ref incomingMistDeltas, size);
                incomingMistDeltas[index] += deltaMist;
            }
            temporalPatchManager.RecordImpulse(CurrentGameTick, index, mist: deltaMist);
        }

        internal void EnqueueGroundTemperatureExternalDelta(int index, float deltaCelsius)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || (uint)index >= (uint)size || deltaCelsius == 0f) return;
            lock (incomingDeltasLock)
            {
                EnsureBufferLocked(ref incomingGroundTemperatureDeltas, size);
                incomingGroundTemperatureDeltas[index] += deltaCelsius;
            }
            temporalPatchManager.RecordImpulse(CurrentGameTick, index, groundTemperature: deltaCelsius);
        }

        internal void EnqueueVelocityExternalDelta(int index, float dvx, float dvz)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || (uint)index >= (uint)size) return;
            if (dvx == 0f && dvz == 0f) return;
            lock (incomingDeltasLock)
            {
                if (dvx != 0f)
                {
                    EnsureBufferLocked(ref incomingVelocityXDeltas, size);
                    incomingVelocityXDeltas[index] += dvx;
                }
                if (dvz != 0f)
                {
                    EnsureBufferLocked(ref incomingVelocityZDeltas, size);
                    incomingVelocityZDeltas[index] += dvz;
                }
            }
            temporalPatchManager.RecordImpulse(CurrentGameTick, index, velocityX: dvx, velocityZ: dvz);
        }

        internal void EnqueuePressureExternalDelta(int index, float deltaSolver)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || (uint)index >= (uint)size || deltaSolver == 0f) return;
            lock (incomingDeltasLock)
            {
                EnsureBufferLocked(ref incomingPressureDeltas, size);
                incomingPressureDeltas[index] += deltaSolver;
            }
            temporalPatchManager.RecordImpulse(CurrentGameTick, index, pressure: deltaSolver);
        }

        internal void EnqueueOxygenExternalDelta(int index, float deltaPercent)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || (uint)index >= (uint)size || deltaPercent == 0f) return;
            lock (incomingDeltasLock)
            {
#if RW17
                QueueOxygenDeltaLocked(index, deltaPercent, size);
#else
                EnsureBufferLocked(ref incomingOxygenDeltas, size);
                incomingOxygenDeltas[index] += deltaPercent;
#endif
            }
            temporalPatchManager.RecordImpulse(CurrentGameTick, index, oxygen: deltaPercent);
        }

        private static void EnsureBufferLocked(ref float[] buffer, int size)
        {
            if (buffer == null || buffer.Length != size)
            {
                buffer = new float[size];
            }
        }

        private void DrainExternalIncomingDeltasUnsafe()
        {
            if (engine == null) return;
            lock (incomingDeltasLock)
            {
                int size = engine.Size;

                float[] mixW = incomingMixWeight, mixH = incomingMixHeat;
                if (mixW != null && mixW.Length == size)
                {
                    for (int i = 0; i < size; i++)
                    {
                        float w = mixW[i];
                        if (w <= 0f) continue;
                        float gas = mixH[i] / w, f = Math.Min(1f, w);
                        engine.AddTemperatureDelta(i, (gas - engine.GetTemperature(i)) * f);
                        mixW[i] = 0f; mixH[i] = 0f;
                    }
                }

                float[] moist = incomingMoistureDeltas;
                if (moist != null)
                {
                    int len = Math.Min(moist.Length, pendingMoistureDeltas.Length);
                    for (int i = 0; i < len; i++)
                    {
                        float v = moist[i];
                        if (v != 0f) { pendingMoistureDeltas[i] += v; moist[i] = 0f; }
                    }
                }

                float[] mist = incomingMistDeltas;
                float[] mistField = engine.Mist != null ? engine.Mist.Read : null;
                if (mist != null && mistField != null)
                {
                    int len = Math.Min(mist.Length, mistField.Length);
                    for (int i = 0; i < len; i++)
                    {
                        float v = mist[i];
                        if (v != 0f)
                        {
                            float next = mistField[i] + v;
                            if (next < 0f) next = 0f;
                            mistField[i] = next;
                            mist[i] = 0f;
                        }
                    }
                }

                float[] gt = incomingGroundTemperatureDeltas;
                float[] gtField = engine.GroundTemperature;
                if (gt != null && gtField != null)
                {
                    int len = Math.Min(gt.Length, gtField.Length);
                    for (int i = 0; i < len; i++)
                    {
                        float v = gt[i];
                        if (v != 0f) { gtField[i] += v; gt[i] = 0f; }
                    }
                }

                float[] vx = incomingVelocityXDeltas;
                float[] vxField = engine.VelocityX != null ? engine.VelocityX.Read : null;
                float[] mask = engine.ObstacleMask;
                if (vx != null && vxField != null)
                {
                    int len = Math.Min(vx.Length, vxField.Length);
                    for (int i = 0; i < len; i++)
                    {
                        float v = vx[i];
                        if (v != 0f)
                        {
                            float m = mask != null && i < mask.Length ? mask[i] : 1f;
                            vxField[i] += v * m;
                            vx[i] = 0f;
                        }
                    }
                }

                float[] vz = incomingVelocityZDeltas;
                float[] vzField = engine.VelocityZ != null ? engine.VelocityZ.Read : null;
                if (vz != null && vzField != null)
                {
                    int len = Math.Min(vz.Length, vzField.Length);
                    for (int i = 0; i < len; i++)
                    {
                        float v = vz[i];
                        if (v != 0f)
                        {
                            float m = mask != null && i < mask.Length ? mask[i] : 1f;
                            vzField[i] += v * m;
                            vz[i] = 0f;
                        }
                    }
                }

                float[] pr = incomingPressureDeltas;
                float[] prField = engine.Pressure != null ? engine.Pressure.Read : null;
                if (pr != null && prField != null)
                {
                    int len = Math.Min(pr.Length, prField.Length);
                    for (int i = 0; i < len; i++)
                    {
                        float v = pr[i];
                        if (v == 0f) continue;

                        if (engine.CompressibleActive) engine.AddStoredPressurePa(i, v * AtmosphereColorUtility.CurrentSolverPressureToPascals());
                        else prField[i] += v;
                        pr[i] = 0f;
                    }
                }

                float[] oxygen = incomingOxygenDeltas;
                if (oxygen != null)
                {
                    int len = Math.Min(oxygen.Length, engine.Size);
                    for (int i = 0; i < len; i++)
                    {
                        float value = oxygen[i];
                        if (value == 0f) continue;
                        engine.AddOxygenPercent(i, value);
                        oxygen[i] = 0f;
                    }
                }

#if RW17
                ApplyOxygenOperations(incomingOxygenOperations);
                incomingOxygenOperations = null;
#if RW17
                firstCutOxygen?.Clear();
#endif
#endif
                // Held explosion inputs wait for the Legacy launch.
#if RW17
                if (!heldExplosion)
#endif
                {
                DrainIntoPending(incomingExplosionVelocityX, pendingExplosionVelocityX);
                DrainIntoPending(incomingExplosionVelocityZ, pendingExplosionVelocityZ);
                }
                if (incomingExplosionPressureResidue != null
#if RW17
                    && !heldExplosion
#endif
                    )
                {
                    temporalPatchManager.RouteExplosionResidueHandoff(
                        incomingExplosionPressureResidue,
                        settings.ExplosionMaxOverpressureKPa,
                        settings.ExplosionMaxRarefactionKPa);
                    engine.AddExplosionPressureResidue(
                        incomingExplosionPressureResidue,
                        settings.ExplosionMaxOverpressureKPa,
                        settings.ExplosionMaxRarefactionKPa);
                    Array.Clear(incomingExplosionPressureResidue, 0, incomingExplosionPressureResidue.Length);
                }
            }
        }

        private void TickTemporalPatch(int currentTick, bool coarseSimulationTick)
        {
            if (!temporalPatchManager.Active || SimulationRunning || coarseSimulationTick
                || settings.EnableTemporalPatches <= 0f) return;
            if (!temporalPatchManager.IsFineStepDue(currentTick)) return;
            // A task may have completed since the tick-start synchronization.
            // Do not replace an unconsumed handle or clear its exception.
            CompleteFinishedPatchSimulation();
            if (!AffineCycleFence.LocalHandlesConsumed(simulationTask, patchSimulationTask)) return;
            float sunPower = ComputeCurrentSunPower();
            lock (engineLock)
            {
                if (engine == null) return;
                if (masksDirty)
                {
                    RefreshCachedMapDataUnsafe();
                    SetOverlayDrawersDirty();
                }
                if (!temporalPatchManager.RefreshTopologyBeforeFineStep(engine, settings)) return;
                RoutePendingAcousticResidueToPatchUnsafe();
                ApplyPatchContinuousSourcesUnsafe(currentTick);
            }
            patchSimulationException = null;
            patchSimulationTask = Task.Factory.StartNew(() =>
            {
                try
                {
                    lock (engineLock)
                        temporalPatchManager.AdvanceTo(engine, settings, currentTick, sunPower, ApplyPatchTargetWindAfterSolverUnsafe);
                }
                catch (Exception ex) { patchSimulationException = ex; throw; }
            }, TaskCreationOptions.DenyChildAttach);
        }

        private void CompleteFinishedPatchSimulation()
        {
            if (patchSimulationTask == null || !patchSimulationTask.IsCompleted) return;
            RequireOrdinaryWorkersHealthy();
            if (patchSimulationException != null)
                Log.Error("[AtmosphereOverhaul] Temporal atmosphere patch simulation failed: " + patchSimulationException);
            else
            {
                TemporalPatchSnapshot snapshot = temporalPatchManager.PublishedSnapshot;
                gasManager.SetTemporalPatchSnapshot(snapshot);
                gasManager.AdvanceTemporalPatchGases(snapshot, settings, engine,
                    temporalPatchManager.LastPublishedCadenceTicks);
            }
            patchSimulationTask = null;
            patchSimulationException = null;
        }

        private void RoutePendingAcousticResidueToPatchUnsafe()
        {
            if (!temporalPatchManager.Active) return;
            lock (incomingDeltasLock)
            {
                temporalPatchManager.RouteExplosionResidueHandoff(
                    incomingExplosionPressureResidue,
                    settings.ExplosionMaxOverpressureKPa,
                    settings.ExplosionMaxRarefactionKPa);
            }
        }

        private void TickAcousticLayer(int currentTick)
        {
            if (!acousticLayer.Active || engine == null)
            {
                acousticHandoffStarted = false;
                TrackBlastExposure(currentTick);
                return;
            }
            bool handedOff;
            bool changed;
            lock (incomingDeltasLock)
            {
                EnsureBufferLocked(ref incomingExplosionPressureResidue, engine.Size);
                changed = acousticLayer.Tick(
                    engine,
                    currentTick,
                    settings.ExplosionAcousticPressureCutoffKPa,
                    incomingExplosionPressureResidue,
                    out handedOff);
            }
            if (handedOff && !acousticHandoffStarted)
            {
                acousticHandoffStarted = true;
                explosionSimulationRequested = true;
            }
            if (changed) SetOverlayDrawersDirty();
            TrackBlastExposure(currentTick);
        }

        private static void DrainIntoPending(float[] incoming, float[] pending)
        {
            if (incoming == null || pending == null) return;
            int length = Math.Min(incoming.Length, pending.Length);
            for (int i = 0; i < length; i++)
            {
                float value = incoming[i];
                if (value == 0f) continue;
                pending[i] += value;
                incoming[i] = 0f;
            }
        }

                internal bool TryQueueExplosionAtmosphere(Explosion explosion, List<IntVec3> affectedCells)
        {
            if (explosion == null || explosion.Map != map) return false;
            return TryQueueExplosionAtmosphere(explosion.Position, explosion.radius, explosion.damType, explosion.damAmount, affectedCells);
        }

                internal bool TryQueueExplosionAtmosphere(IntVec3 center, float explosionRadius, DamageDef damType, int damAmount, List<IntVec3> affectedCells)
        {
            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null || damType == null || affectedCells == null || affectedCells.Count == 0)
                return false;

            ResolvedExplosionAtmosphere resolved;
            if (!ExplosionAtmosphereResolver.TryResolve(
                damType,
                explosionRadius,
                damAmount,
                affectedCells.Count,
                settings,
                out resolved))
                return false;

            float supportSq = resolved.SupportRadius * resolved.SupportRadius;
            float sigmaSq2 = 2f * resolved.CoreRadius * resolved.CoreRadius;
            float[] obstacle = localEngine.ObstacleMask;
            List<int> indices = new List<int>();
            List<int> fireballIndices = new List<int>();
            List<float> weights = new List<float>();
            float weightSum = 0f;
            int minX = center.x;
            int maxX = center.x;
            int minZ = center.z;
            int maxZ = center.z;

            for (int n = 0; n < affectedCells.Count; n++)
            {
                IntVec3 cell = affectedCells[n];
                if (!cell.InBounds(map)) continue;
                if (cell.x <= 0 || cell.z <= 0
                    || cell.x >= localEngine.Width - 1 || cell.z >= localEngine.Height - 1)
                    continue;
                float dx = cell.x - center.x;
                float dz = cell.z - center.z;
                float distanceSq = dx * dx + dz * dz;
                int index = cell.z * localEngine.Width + cell.x;
                if ((uint)index >= (uint)localEngine.Size || obstacle[index] <= 0f) continue;
                if (distanceSq <= explosionRadius * explosionRadius)
                    fireballIndices.Add(index);
                if (distanceSq > supportSq) continue;
                float weight = Mathf.Exp(-distanceSq / sigmaSq2);
                indices.Add(index);
                weights.Add(weight);
                weightSum += weight;
                if (cell.x < minX) minX = cell.x;
                if (cell.x > maxX) maxX = cell.x;
                if (cell.z < minZ) minZ = cell.z;
                if (cell.z > maxZ) maxZ = cell.z;
            }

            if (indices.Count == 0 || weightSum <= 0f) return false;

            const float airDensity = 1.2f;
            const float speedOfSound = 343f;
            const float ambientPressurePa = 101325f;
            float airCellHeatCapacity = airDensity * 1005f
                * Mathf.Max(0.1f, settings.ExplosionAirColumnHeight);
            float blastTntKg = resolved.EquivalentTntKg * resolved.BlastFactor;
            float cubeRootBlast = blastTntKg > 0f ? Mathf.Pow(blastTntKg, 1f / 3f) : 0f;
            float heatPerWeight = resolved.HeatEnergyJoules / weightSum;
            List<AcousticInjectionCell> acousticCells = resolved.BlastFactor > 0f
                ? new List<AcousticInjectionCell>(indices.Count) : null;
            bool queuedSolverImpulse = false;
            int sourceTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;

            lock (incomingDeltasLock)
            {
                if (resolved.HeatEnergyJoules > 0f)
                    EnsureIncomingTemperatureDeltaBufferLocked(localEngine.Size);
                if (resolved.BlastFactor > 0f && resolved.ResidualWindFraction > 0f)
                {
                    EnsureBufferLocked(ref incomingExplosionVelocityX, localEngine.Size);
                    EnsureBufferLocked(ref incomingExplosionVelocityZ, localEngine.Size);
                }

                for (int n = 0; n < indices.Count; n++)
                {
                    int index = indices[n];
                    float weight = weights[n];
                    int x = index % localEngine.Width;
                    int z = index / localEngine.Width;
                    float dx = x - center.x;
                    float dz = z - center.z;
                    float distance = Mathf.Sqrt(dx * dx + dz * dz);

                    if (resolved.HeatEnergyJoules > 0f)
                    {
                        float deltaT = heatPerWeight * weight / airCellHeatCapacity;
                        incomingTemperatureDeltas[index] += Mathf.Min(
                            resolved.MaxTemperatureDelta, deltaT);
                        temporalPatchManager.RecordImpulse(sourceTick, index,
                            temperature: Mathf.Min(resolved.MaxTemperatureDelta, deltaT));
                        queuedSolverImpulse = true;
                    }

                    if (resolved.BlastFactor <= 0f) continue;
                    float effectiveDistance = Mathf.Max(0.5f, distance);
                    float scaledDistance = Mathf.Max(0.15f, effectiveDistance / cubeRootBlast);
                    float z2 = scaledDistance * scaledDistance;
                    float peakPressure = (1772f / (z2 * scaledDistance)
                        - 114f / z2 + 108f / scaledDistance) * weight * resolved.BlastPressureScale;
                    peakPressure = Mathf.Clamp(peakPressure, 0f, resolved.MaxOverpressureKPa);
                    if (peakPressure <= 0f) continue;

                    if (distance > 0.001f && resolved.ResidualWindFraction > 0f)
                    {
                        float pressurePa = peakPressure * 1000f;
                        float particleSpeed = pressurePa / (airDensity * speedOfSound)
                            / Mathf.Sqrt(1f + pressurePa / (2f * ambientPressurePa));
                        float residualSpeed = Mathf.Min(resolved.MaxWindSpeed,
                            particleSpeed * resolved.ResidualWindFraction);
                        incomingExplosionVelocityX[index] += residualSpeed * dx / distance;
                        incomingExplosionVelocityZ[index] += residualSpeed * dz / distance;
                        temporalPatchManager.RecordImpulse(sourceTick, index,
                            velocityX: residualSpeed * dx / distance,
                            velocityZ: residualSpeed * dz / distance);
                        queuedSolverImpulse = true;
                    }
                }
            }

            if (acousticCells != null)
                BuildAcousticSource(center, cubeRootBlast, resolved.MaxOverpressureKPa, explosionRadius, resolved.AcousticCourant, resolved.BlastPressureScale, obstacle, acousticCells, ref minX, ref maxX, ref minZ, ref maxZ);
            if (acousticCells != null && acousticCells.Count > 0)
            {
                int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                acousticLayer.Inject(
                    acousticCells,
                    fireballIndices,
                    minX,
                    maxX,
                    minZ,
                    maxZ,
                    currentTick,
                    resolved.AcousticLifetimeTicks,
                    resolved.AcousticHandoffDelayTicks,
                    resolved.AcousticHandoffRatePerTick,
                    resolved.AirMassFactor,
                    center.x,
                    center.z,
                    explosionRadius,
                    obstacle,
                    resolved.AcousticCourant,
                    resolved.AcousticDamping,
                    settings.ExplosionUnroofedAcousticDecayPerTick,
                    resolved.AcousticWindGain,
                    resolved.MaxOverpressureKPa,
                    resolved.MaxRarefactionKPa,
                    resolved.MaxWindSpeed);
                SetOverlayDrawersDirty();
            }

            if (queuedSolverImpulse) explosionSimulationRequested = true;
            return queuedSolverImpulse || (acousticCells != null && acousticCells.Count > 0);
        }

        private const float BlastInjectionScaledDistance = 6f;
        private const float BlastInjectionPeakCapKPa = 4000f;
        private const float BlastInjectionMaxRadius = 60f;

        private void BuildAcousticSource(IntVec3 center, float cubeRootBlast, float maxOverpressureKPa, float explosionRadius, float courant, float pressureScale,
            float[] obstacle, List<AcousticInjectionCell> output, ref int minX, ref int maxX, ref int minZ, ref int maxZ)
        {
            LocalAtmosphereEngine localEngine = engine;
            int width = localEngine.Width, height = localEngine.Height;
            float reach = Mathf.Clamp(BlastInjectionScaledDistance * cubeRootBlast, Mathf.Max(1f, explosionRadius), BlastInjectionMaxRadius);
            float reachSq = reach * reach;
            float cap = Mathf.Min(BlastInjectionPeakCapKPa, maxOverpressureKPa);
            bool[] seen = new bool[localEngine.Size];
            Queue<int> queue = new Queue<int>();
            int start = center.z * width + center.x;
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                int x = index % width, z = index / width;
                float dx = x - center.x, dz = z - center.z;
                float distance = Mathf.Sqrt(dx * dx + dz * dz);
                float scaled = Mathf.Max(0.15f, Mathf.Max(0.5f, distance) / cubeRootBlast);
                float z2 = scaled * scaled;
                float peak = Mathf.Clamp((1772f / (z2 * scaled) - 114f / z2 + 108f / scaled) * pressureScale, 0f, cap);
                if (peak > 0f)
                {
                    int delay = distance <= explosionRadius ? 0 : Mathf.CeilToInt((distance - explosionRadius) / Mathf.Max(0.05f, courant));
                    output.Add(new AcousticInjectionCell { Index = index, PressureKPa = peak, DelayTicks = delay });
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (z < minZ) minZ = z;
                    if (z > maxZ) maxZ = z;
                }
                for (int d = 0; d < 4; d++)
                {
                    int nx = d == 0 ? x - 1 : d == 1 ? x + 1 : x, nz = d == 2 ? z - 1 : d == 3 ? z + 1 : z;
                    if (nx <= 0 || nz <= 0 || nx >= width - 1 || nz >= height - 1) continue;
                    int n = nz * width + nx;
                    if (seen[n] || obstacle[n] <= 0f) continue;
                    float ex = nx - center.x, ez = nz - center.z;
                    if (ex * ex + ez * ez > reachSq) continue;
                    seen[n] = true;
                    queue.Enqueue(n);
                }
            }
        }

        internal int RegisterContinuousSource(Thing owner, string sourceKey, int cellIndex, AtmosphereSourceRates ratesPerTick)
        {
            int size = engine != null ? engine.Size : 0;
            if (owner == null || owner.Destroyed || owner.Map != map
                || string.IsNullOrEmpty(sourceKey) || !AreSourceRatesFinite(ratesPerTick)
                || size <= 0 || (uint)cellIndex >= (uint)size) return 0;
            ratesPerTick = CanonicalZeroRates(ratesPerTick);
            int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int id;
            lock (continuousSourcesLock)
            {
                foreach (ContinuousSource existing in continuousSources.Values)
                {
                    if (existing.Owner != owner || existing.SourceKey != sourceKey) continue;
                    FlushContinuousIntervalToQueues(existing, currentTick);
                    existing.CellIndex = cellIndex;
                    existing.OwnerOffsetX = cellIndex % engine.Width - owner.Position.x;
                    existing.OwnerOffsetZ = cellIndex / engine.Width - owner.Position.z;
                    existing.RatesPerTick = ratesPerTick;
                    existing.LastAppliedTick = currentTick;
                    existing.PatchLastAppliedTick = currentTick;
                    return existing.Id;
                }
                id = nextContinuousSourceId++;
                continuousSources[id] = new ContinuousSource
                {
                    Id = id,
                    CellIndex = cellIndex,
                    Owner = owner,
                    SourceKey = sourceKey,
                    OwnerOffsetX = cellIndex % engine.Width - owner.Position.x,
                    OwnerOffsetZ = cellIndex / engine.Width - owner.Position.z,
                    RatesPerTick = ratesPerTick,
                    LastAppliedTick = currentTick,
                    PatchLastAppliedTick = currentTick,
                };
            }
            return id;
        }

        internal bool UpdateContinuousSource(Thing owner, int sourceId, int? cellIndex, AtmosphereSourceRates ratesPerTick)
        {
            lock (continuousSourcesLock)
            {
                ContinuousSource src;
                if (!continuousSources.TryGetValue(sourceId, out src) || src.Owner != owner) return false;
                int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                FlushContinuousIntervalToQueues(src, currentTick);
                src.RatesPerTick = CanonicalZeroRates(ratesPerTick);
                src.LastAppliedTick = currentTick;
                src.PatchLastAppliedTick = currentTick;
                if (cellIndex.HasValue)
                {
                    int i = cellIndex.Value;
                    if ((uint)i >= (uint)(engine != null ? engine.Size : 0)) return false;
                    if (temporalPatchManager.OwnsCore(src.CellIndex)
                        && !temporalPatchManager.OwnsCore(i)) temporalPatchManager.RequestExpansion(i);
                    src.CellIndex = i;
                    src.OwnerOffsetX = i % engine.Width - owner.Position.x;
                    src.OwnerOffsetZ = i / engine.Width - owner.Position.z;
                }
                return true;
            }
        }

        internal bool UnregisterContinuousSource(Thing owner, int sourceId)
        {
            lock (continuousSourcesLock)
            {
                ContinuousSource source;
                if (!continuousSources.TryGetValue(sourceId, out source) || source.Owner != owner) return false;
                int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                FlushContinuousIntervalToQueues(source, currentTick);
                return continuousSources.Remove(sourceId);
            }
        }

        internal int UnregisterContinuousSources(Thing owner)
        {
            lock (continuousSourcesLock)
            {
                List<int> ids = new List<int>();
                foreach (KeyValuePair<int, ContinuousSource> pair in continuousSources)
                    if (pair.Value.Owner == owner)
                    {
                        int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                        FlushContinuousIntervalToQueues(pair.Value, currentTick);
                        ids.Add(pair.Key);
                    }
                for (int i = 0; i < ids.Count; i++) continuousSources.Remove(ids[i]);
                return ids.Count;
            }
        }

        internal bool TryGetContinuousSourceId(Thing owner, string sourceKey, out int sourceId)
        {
            sourceId = 0;
            lock (continuousSourcesLock)
            {
                foreach (KeyValuePair<int, ContinuousSource> pair in continuousSources)
                    if (pair.Value.Owner == owner && pair.Value.SourceKey == sourceKey)
                    { sourceId = pair.Key; return true; }
                return false;
            }
        }

        private void ApplyContinuousSourcesUnsafe()
        {
            if (engine == null) return;
            int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int size = engine.Size;
            float[] mistField = engine.Mist != null ? engine.Mist.Read : null;
            float[] gtField = engine.GroundTemperature;
            float[] vxField = engine.VelocityX != null ? engine.VelocityX.Read : null;
            float[] vzField = engine.VelocityZ != null ? engine.VelocityZ.Read : null;
            float[] prField = engine.Pressure != null ? engine.Pressure.Read : null;
            float[] mask = engine.ObstacleMask;

            lock (continuousSourcesLock)
            {
                if (continuousSources.Count == 0) return;
                List<int> expiredIds = null;
                foreach (ContinuousSource src in continuousSources.Values)
                {
                    if (src.Owner == null || src.Owner.Destroyed || !src.Owner.Spawned || src.Owner.Map != map
                        || !AreSourceRatesFinite(src.RatesPerTick))
                    {
                        if (expiredIds == null) expiredIds = new List<int>();
                        expiredIds.Add(src.Id);
                        continue;
                    }
                    int cellX = src.Owner.Position.x + src.OwnerOffsetX;
                    int cellZ = src.Owner.Position.z + src.OwnerOffsetZ;
                    if ((uint)cellX >= (uint)engine.Width || (uint)cellZ >= (uint)engine.Height)
                        continue;
                    int i = cellZ * engine.Width + cellX;
                    src.CellIndex = i;
                    if ((uint)i >= (uint)size) continue;
                    AtmosphereSourceRates r = src.RatesPerTick;
                    float m = mask != null && i < mask.Length ? mask[i] : 1f;
                    int dt = currentTick - src.LastAppliedTick;
                    if (temporalPatchManager.OwnsCore(i))
                    {
                        int patchDt = currentTick - src.PatchLastAppliedTick;
                        if (patchDt > 0)
                        {
                            temporalPatchManager.ApplyOwnedSource(i,
                                r.TemperaturePerTick * patchDt, r.MoisturePerTick * patchDt,
                                r.MistPerTick * patchDt, r.GroundTemperaturePerTick * patchDt,
                                r.WindPerTick.x * patchDt * m, r.WindPerTick.y * patchDt * m,
                                r.PressurePerTick * patchDt, r.OxygenPercentPerTick * patchDt);
                        }
                        src.PatchLastAppliedTick = currentTick;
                        src.LastAppliedTick = currentTick;
                        src.LastApplicationDeltaTicks = patchDt;
                        continue;
                    }
                    src.PatchLastAppliedTick = currentTick;
                    if (dt <= 0) continue;
                    src.LastAppliedTick = currentTick;
                    src.LastApplicationDeltaTicks = dt;

                    if (r.TemperaturePerTick != 0f && i < pendingTemperatureDeltas.Length)
                        pendingTemperatureDeltas[i] += r.TemperaturePerTick * dt;
                    if (r.MoisturePerTick != 0f && i < pendingMoistureDeltas.Length)
                        pendingMoistureDeltas[i] += r.MoisturePerTick * dt;
                    if (r.GroundTemperaturePerTick != 0f && gtField != null && i < gtField.Length)
                        gtField[i] += r.GroundTemperaturePerTick * dt;
                    if (r.MistPerTick != 0f && mistField != null && i < mistField.Length)
                    {
                        float next = mistField[i] + r.MistPerTick * dt;
                        if (next < 0f) next = 0f;
                        mistField[i] = next;
                    }
                    if (r.WindPerTick.x != 0f && vxField != null && i < vxField.Length)
                        vxField[i] += r.WindPerTick.x * dt * m;
                    if (r.WindPerTick.y != 0f && vzField != null && i < vzField.Length)
                        vzField[i] += r.WindPerTick.y * dt * m;
                    if (r.PressurePerTick != 0f && prField != null && i < prField.Length)
                        prField[i] += r.PressurePerTick * dt;
                    if (r.OxygenPercentPerTick != 0f)
                        engine.AddOxygenPercent(i, r.OxygenPercentPerTick * dt);
                }
                if (expiredIds != null)
                    for (int i = 0; i < expiredIds.Count; i++) continuousSources.Remove(expiredIds[i]);
            }
        }

        private void FlushContinuousIntervalToQueues(ContinuousSource source, int currentTick)
        {
            bool patchOwned = temporalPatchManager.OwnsCore(source.CellIndex);
            int startTick = patchOwned ? source.PatchLastAppliedTick : source.LastAppliedTick;
            int elapsed = currentTick - startTick;
            if (elapsed <= 0) return;
            AtmosphereSourceRates rates = source.RatesPerTick;
            EnqueueTemperatureExternalDelta(source.CellIndex, rates.TemperaturePerTick * elapsed);
            EnqueueMoistureExternalDelta(source.CellIndex, rates.MoisturePerTick * elapsed);
            EnqueueMistExternalDelta(source.CellIndex, rates.MistPerTick * elapsed);
            EnqueueGroundTemperatureExternalDelta(source.CellIndex, rates.GroundTemperaturePerTick * elapsed);
            EnqueueVelocityExternalDelta(source.CellIndex,
                rates.WindPerTick.x * elapsed, rates.WindPerTick.y * elapsed);
            if (rates.MaintainTargetWind && engine != null
                && (uint)source.CellIndex < (uint)engine.Size)
            {
                LocalAtmosphereSample sample = engine.SampleSnapshot(source.CellIndex);
                temporalPatchManager.TryBlendSample(source.CellIndex, ref sample);
                Vector2 target = Vector2.ClampMagnitude(rates.TargetWind, settings.MaxWindSpeed);
                float blend = 1f - Mathf.Pow(1f - Mathf.Clamp01(rates.TargetWindBlendPerTick), elapsed);
                EnqueueVelocityExternalDelta(source.CellIndex,
                    (target.x - sample.VelocityX) * blend,
                    (target.y - sample.VelocityZ) * blend);
            }
            EnqueuePressureExternalDelta(source.CellIndex, rates.PressurePerTick * elapsed);
            EnqueueOxygenExternalDelta(source.CellIndex, rates.OxygenPercentPerTick * elapsed);
            source.LastAppliedTick = currentTick;
            source.PatchLastAppliedTick = currentTick;
            source.LastApplicationDeltaTicks = elapsed;
        }

        private void ApplyPatchContinuousSourcesUnsafe(int currentTick)
        {
            if (!temporalPatchManager.Active || engine == null) return;
            lock (continuousSourcesLock)
            {
                foreach (ContinuousSource src in continuousSources.Values)
                {
                    if (src.Owner == null || src.Owner.Destroyed || !src.Owner.Spawned || src.Owner.Map != map) continue;
                    int x = src.Owner.Position.x + src.OwnerOffsetX;
                    int z = src.Owner.Position.z + src.OwnerOffsetZ;
                    if ((uint)x >= (uint)engine.Width || (uint)z >= (uint)engine.Height) continue;
                    int i = z * engine.Width + x;
                    if (!temporalPatchManager.OwnsCore(i))
                    {
                        if (temporalPatchManager.OwnsCore(src.CellIndex))
                            temporalPatchManager.RequestExpansion(i);
                        src.CellIndex = i;
                        continue;
                    }
                    src.CellIndex = i;
                    int dt = currentTick - src.PatchLastAppliedTick;
                    if (dt <= 0) continue;
                    AtmosphereSourceRates r = src.RatesPerTick;
                    float mask = engine.ObstacleMask[i];
                    temporalPatchManager.ApplyOwnedSource(i,
                        r.TemperaturePerTick * dt, r.MoisturePerTick * dt,
                        r.MistPerTick * dt, r.GroundTemperaturePerTick * dt,
                        r.WindPerTick.x * dt * mask, r.WindPerTick.y * dt * mask,
                        r.PressurePerTick * dt, r.OxygenPercentPerTick * dt);
                    src.PatchLastAppliedTick = currentTick;
                    src.LastAppliedTick = currentTick;
                    src.LastApplicationDeltaTicks = dt;
                }
            }
        }

        private void ConsiderContinuousSourcesForPatchUnsafe(int currentTick, int coarseInterval)
        {
            lock (continuousSourcesLock)
            {
                foreach (ContinuousSource src in continuousSources.Values)
                {
                    if (src.Owner == null || src.Owner.Destroyed || !src.Owner.Spawned || src.Owner.Map != map) continue;
                    int x = src.Owner.Position.x + src.OwnerOffsetX;
                    int z = src.Owner.Position.z + src.OwnerOffsetZ;
                    if ((uint)x >= (uint)engine.Width || (uint)z >= (uint)engine.Height) continue;
                    int i = z * engine.Width + x;
                    AtmosphereSourceRates r = src.RatesPerTick;
                    int elapsed = Math.Max(1, currentTick - src.LastAppliedTick);
                    temporalPatchManager.ConsiderCell(i, r.PressurePerTick * elapsed,
                        r.TemperaturePerTick * elapsed, r.WindPerTick.x * elapsed,
                        r.WindPerTick.y * elapsed, engine, settings, coarseInterval);
                }
            }
        }

        internal int EngineSize { get { return engine != null ? engine.Size : 0; } }
        internal int EngineWidth { get { return engine != null ? engine.Width : 0; } }

        internal void EnsureInterfaceReady()
        {
            if (engine != null) return;
            lock (engineLock) EnsureEngine();
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static int CurrentGameTick
        {
            get { return Find.TickManager != null ? Find.TickManager.TicksGame : 0; }
        }

        private void ApplyPatchTargetWindAfterSolverUnsafe(int elapsedTicks)
        {
            lock (continuousSourcesLock)
            {
                foreach (ContinuousSource source in continuousSources.Values)
                {
                    AtmosphereSourceRates rates = source.RatesPerTick;
                    int i = source.CellIndex;
                    if (!rates.MaintainTargetWind || (uint)i >= (uint)engine.Size
                        || engine.ObstacleMask[i] <= 0f) continue;
                    temporalPatchManager.ApplyOwnedTargetWind(i, rates.TargetWind,
                        rates.TargetWindBlendPerTick, elapsedTicks, settings.MaxWindSpeed);
                }
            }
        }

        private void ApplyTargetWindSourcesAfterSolverUnsafe()
        {
            if (engine == null) return;
            float[] vx = engine.VelocityX != null ? engine.VelocityX.Read : null;
            float[] vz = engine.VelocityZ != null ? engine.VelocityZ.Read : null;
            if (vx == null || vz == null) return;
            float[] mask = engine.ObstacleMask;
            lock (continuousSourcesLock)
            {
                foreach (ContinuousSource source in continuousSources.Values)
                {
                    AtmosphereSourceRates rates = source.RatesPerTick;
                    int i = source.CellIndex;
                    int dt = source.LastApplicationDeltaTicks;
                    if (!rates.MaintainTargetWind || rates.TargetWindBlendPerTick <= 0f || dt <= 0
                        || (uint)i >= (uint)vx.Length || (uint)i >= (uint)vz.Length) continue;
                    float m = mask != null && i < mask.Length ? mask[i] : 1f;
                    if (m <= 0f) continue;
                    float blend = 1f - Mathf.Pow(1f - rates.TargetWindBlendPerTick, dt);
                    Vector2 target = Vector2.ClampMagnitude(rates.TargetWind, Mathf.Max(0f, settings.MaxWindSpeed));
                    vx[i] += (target.x - vx[i]) * blend;
                    vz[i] += (target.y - vz[i]) * blend;
                    source.LastApplicationDeltaTicks = 0;
                }
            }
        }

        // The source registry is saved as XML values, which drop the
        // sign of zero, while the Recovery partial window stores raw bits. Keep
        // live rates free of negative zero so both records agree after a load.
        // Adding +0 maps -0 to +0 and leaves every other value unchanged.
        private static AtmosphereSourceRates CanonicalZeroRates(AtmosphereSourceRates r)
        {
            r.TemperaturePerTick += 0f; r.GroundTemperaturePerTick += 0f;
            r.MoisturePerTick += 0f; r.MistPerTick += 0f;
            r.WindPerTick.x += 0f; r.WindPerTick.y += 0f;
            r.PressurePerTick += 0f; r.OxygenPercentPerTick += 0f;
            r.TargetWind.x += 0f; r.TargetWind.y += 0f; r.TargetWindBlendPerTick += 0f;
            return r;
        }

        private static bool AreSourceRatesFinite(AtmosphereSourceRates rates)
        {
            return IsFinite(rates.TemperaturePerTick) && IsFinite(rates.GroundTemperaturePerTick)
                && IsFinite(rates.MoisturePerTick) && IsFinite(rates.MistPerTick)
                && IsFinite(rates.WindPerTick.x) && IsFinite(rates.WindPerTick.y)
                && IsFinite(rates.PressurePerTick) && IsFinite(rates.TargetWind.x)
                && IsFinite(rates.OxygenPercentPerTick)
                && IsFinite(rates.TargetWind.y) && IsFinite(rates.TargetWindBlendPerTick)
                && rates.TargetWindBlendPerTick >= 0f && rates.TargetWindBlendPerTick <= 1f;
        }

        internal bool TryGetMoistureAbsolute(IntVec3 cell, out float vapor)
        {
            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null || !cell.InBounds(map) || localEngine.AbsoluteVaporSnapshot == null)
            {
                vapor = 0f;
                return false;
            }
            int index = cell.z * localEngine.Width + cell.x;
            float[] arr = localEngine.AbsoluteVaporSnapshot;
            if (arr == null || (uint)index >= (uint)arr.Length) { vapor = 0f; return false; }
            vapor = arr[index];
            temporalPatchManager.TryGetMoisture(index, vapor, out vapor);
            return true;
        }

                private void RebuildPlantStatsUnsafe()
        {
            if (engine == null)
            {
                return;
            }

            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (lastPlantStatsRebuildTick != int.MinValue
                && (now - lastPlantStatsRebuildTick) < PlantStatsRebuildIntervalTicks)
            {
                return;
            }
            lastPlantStatsRebuildTick = now;

            float[] canopy = engine.CanopyShade;
            float[] transp = engine.TranspirationRate;
            if (canopy == null || transp == null)
            {
                return;
            }

            Array.Clear(canopy, 0, canopy.Length);
            Array.Clear(transp, 0, transp.Length);
            FillCanopy(canopy);
        }

        private void FillCanopy(float[] canopy)
        {
            List<Thing> plants = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);
            if (plants == null)
            {
                return;
            }

            CellIndices indices = map.cellIndices;
            int cellCount = canopy.Length;
            int plantCount = plants.Count;
            for (int pi = 0; pi < plantCount; pi++)
            {
                Plant plant = plants[pi] as Plant;
                if (plant == null)
                {
                    continue;
                }

                PlantStatsTable.PlantAtmosphereStats stats = PlantStatsTable.Lookup(plant.def);
                if (stats.CanopyShade <= 0f && stats.Transpiration <= 0f)
                {
                    continue;
                }

                float growth = plant.Growth;
                if (growth <= 0f)
                {
                    continue;
                }

                int idx = indices.CellToIndex(plant.Position);
                if ((uint)idx >= (uint)cellCount)
                {
                    continue;
                }

                float addShade = stats.CanopyShade * growth;
                if (addShade > 0f)
                {
                    float total = canopy[idx] + addShade;
                    canopy[idx] = total > 1f ? 1f : total;
                }

            }
        }

        private void QueueLocalizedTemperatureDelta(IntVec3 origin, Room preferredRoom, float delta)
        {
            if (Mathf.Approximately(delta, 0f))
            {
                return;
            }

            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null)
            {
                return;
            }

            float[] obstacleMask = localEngine.ObstacleMask;
            if (obstacleMask == null)
            {
                return;
            }

            CellIndices cellIndices = map.cellIndices;
            int width = map.Size.x;
            int height = map.Size.z;

            int validCellCount = 0;
            int[] validIndices = QueueValidIndicesScratch;
            for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
            {
                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    if (Math.Abs(offsetX) + Math.Abs(offsetZ) > 1)
                    {
                        continue;
                    }

                    int cx = origin.x + offsetX;
                    int cz = origin.z + offsetZ;
                    if (cx < 0 || cz < 0 || cx >= width || cz >= height)
                    {
                        continue;
                    }

                    int idx = cellIndices.CellToIndex(cx, cz);
                    if ((uint)idx >= (uint)obstacleMask.Length || obstacleMask[idx] <= 0f)
                    {
                        continue;
                    }

                    if (preferredRoom != null)
                    {
                        IntVec3 cell = new IntVec3(cx, 0, cz);
                        if (cell.GetRoom(map) != preferredRoom)
                        {
                            continue;
                        }
                    }

                    validIndices[validCellCount++] = idx;
                }
            }

            if (validCellCount == 0)
            {
                return;
            }

            float perCellDelta = delta / validCellCount;
            lock (incomingDeltasLock)
            {
                EnsureIncomingTemperatureDeltaBufferLocked(obstacleMask.Length);
                float[] buffer = incomingTemperatureDeltas;
                for (int i = 0; i < validCellCount; i++)
                {
                    int idx = validIndices[i];
                    if ((uint)idx < (uint)buffer.Length)
                    {
                        buffer[idx] += perCellDelta;
                        temporalPatchManager.RecordImpulse(CurrentGameTick, idx, temperature: perCellDelta);
                    }
                }
            }
        }

        private readonly int[] QueueValidIndicesScratch = new int[5];

        private readonly List<Room> PushHeatRoomsScratch = new List<Room>(8);

        private void EnsureIncomingTemperatureDeltaBufferLocked(int size)
        {
            if (incomingTemperatureDeltas == null || incomingTemperatureDeltas.Length != size)
            {
                incomingTemperatureDeltas = new float[size];
            }
        }

                internal bool ApplyRoomTemperatureWrite(Room room, float value, float maxDelta)
        {
            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null || room == null) return false;
            float[] mask = localEngine.ObstacleMask;
            if (mask == null) return false;
            float delta = value - GetAverageAuthoritativeTemperature(room);
            if (float.IsNaN(delta) || Mathf.Abs(delta) < 1e-4f) return false;
            delta = Mathf.Clamp(delta, -maxDelta, maxDelta);
            CellIndices cellIndices = map.cellIndices;
            lock (incomingDeltasLock)
            {
                EnsureIncomingTemperatureDeltaBufferLocked(mask.Length);
                float[] buffer = incomingTemperatureDeltas;
                foreach (IntVec3 c in room.Cells)
                {
                    int idx = cellIndices.CellToIndex(c);
                    if ((uint)idx >= (uint)buffer.Length || mask[idx] <= 0f) continue;
                    buffer[idx] += delta;
                    temporalPatchManager.RecordImpulse(CurrentGameTick, idx, temperature: delta);
                }
            }
            return true;
        }

        public bool PushHeat(IntVec3 cell, float energy)
        {

            if (!cell.InBounds(map))
            {
                return false;
            }

            Room room = cell.GetRoom(map);
            if (room != null)
            {
                QueueLocalizedTemperatureDelta(cell, room, energy);
                return true;
            }

            List<Room> adjacentRooms = PushHeatRoomsScratch;
            adjacentRooms.Clear();
            for (int i = 0; i < 8; i++)
            {
                IntVec3 adjacent = cell + GenAdj.AdjacentCells[i];
                if (!adjacent.InBounds(map))
                {
                    continue;
                }

                Room adjacentRoom = adjacent.GetRoom(map);
                if (adjacentRoom != null && !adjacentRooms.Contains(adjacentRoom))
                {
                    adjacentRooms.Add(adjacentRoom);
                }
            }

            if (adjacentRooms.Count == 0)
            {
                return false;
            }

            float splitEnergy = energy / adjacentRooms.Count;
            for (int i = 0; i < adjacentRooms.Count; i++)
            {
                QueueLocalizedTemperatureDelta(cell, adjacentRooms[i], splitEnergy);
            }

            adjacentRooms.Clear();
            return true;
        }

        private bool MatchesIndependentGraph(LocalAtmosphereEngine.AffineDispatch dispatch)
        {
            if (ductTopologyDirty || ductNetwork==null || !ReferenceEquals(dispatch.Graph,ductNetwork))return false;
#if RW17
            if (dispatch.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct)
                return CurrentBoundedDomain(true)==AffineCycleAdmission.MapKind.GeneralDuct &&
                    engine.ProductionAffineScheduleEligible(settings) && dispatch.GeneralCommands!=null &&
                    engine.GeneralPortsMatch(dispatch) && dispatch.GeneralCommands.SameValues(
                        LaunchSample?.Commands ?? CaptureRecoveryDevices(AffineCycleAdmission.MapKind.GeneralDuct));
#endif
            if (dispatch.Backend==LocalAtmosphereEngine.AffineBackend.BoundedInterior && dispatch.FanCandidate &&
                !dispatch.Powered.Active && (ductFanComps.Length!=1 || ductFanComps[0]==null ||
                    ductFanComps[0].EffectiveSpeed!=0f || ductNetwork.HasFanMomentum))return false;
            var current=AssessAffineTopology(true,true,dispatch.SkyCandidate,dispatch.FanCandidate,
                dispatch.JetCandidate,dispatch.Powered.Active,dispatch.Powered.RampCycle,
                dispatch.Powered.Policy==AffineCycleAdmission.PoweredPolicy.EndpointFan
                    ? (int?)dispatch.Powered.CloseGrilleId : null,
                dispatch.MapOwner==AffineCycleAdmission.MapKind.StagedFan);
            return current.SelectedRoute==AffineCycleAdmission.Route.AffineCandidate &&
                dispatch.Powered.Matches(current.Powered) && current.Reason==(dispatch.JetCandidate
                    ? AffineCycleAdmission.TopologyReason.JetCandidate : dispatch.FanCandidate
                    ? AffineCycleAdmission.TopologyReason.FanCandidate : dispatch.SkyCandidate
                    ? AffineCycleAdmission.TopologyReason.SkyCandidate : AffineCycleAdmission.TopologyReason.PassiveCandidate);
        }

        private void StartSimulationTask(LocalAtmosphereEngine.AffineDispatch affineDispatch,bool inactiveSelection,DuctNetwork inactiveGraph)
        {
            engine.ValidateAffineDispatch(affineDispatch);
            simulationException = null;
            float sunPowerForCycle = pendingGroundSunPower;
            int synchronizationTick = lastSimulationLaunchTick;
            int elapsedTicksForCycle = lastSynchronizedSimulationTick >= 0
                ? Math.Max(1, synchronizationTick - lastSynchronizedSimulationTick)
                : AtmosphereOverhaulSettings.SimulationIntervalTicks;
#if RW17
            var recoverySample = LaunchSample;
            if (recoverySample != null) elapsedTicksForCycle = recovery.Inputs.Peek().End - recovery.Committed;
#endif
            pendingSimulationElapsedGameTicks = elapsedTicksForCycle;

            EnsureLatitudeCached();
            settings.CoriolisParameter = settings.CoriolisStrength * cachedLatitudeSin;
            PrepareLocalForcings(synchronizationTick);
            engine.ValidateAffineDispatch(affineDispatch);
            if (affineDispatch!=null && affineDispatch.IndependentPassive
                && (ductTopologyDirty || !ReferenceEquals(affineDispatch.Graph,ductNetwork)))
                throw new InvalidOperationException("Independent affine topology changed after source preparation.");
            if(inactiveSelection && (ductTopologyDirty || !ReferenceEquals(inactiveGraph,ductNetwork)
                || AssessAffineTopology(true,true,false,false,false,false,null).Reason!=AffineCycleAdmission.TopologyReason.NoCoupling))
                throw new InvalidOperationException("Inactive affine selection changed after source preparation.");
            PrepareDuctLaunch();
            if(inactiveSelection && preparedDucts!=null)
            {
                if(!ReferenceEquals(inactiveGraph,preparedDucts) || preparedDucts.Fans.Length!=0 || preparedDucts.Skies.Length!=0)
                    throw new InvalidOperationException("Inactive affine prepared graph changed.");
                foreach(float opening in preparedDucts.GrilleOpening)
                    if(opening!=0f)throw new InvalidOperationException("Inactive affine opening changed.");
            }
            if (affineDispatch!=null && affineDispatch.IndependentPassive)
            {
                if (!ReferenceEquals(affineDispatch.Graph,preparedDucts) || !MatchesIndependentGraph(affineDispatch))
                    throw new InvalidOperationException("Independent affine domain changed after source preparation.");
            }
#if RW17
            var windInputs=boundedWindInputs;
            if ((windInputs!=null)!=boundedLaunchActive)
                throw new InvalidOperationException("Bounded wind launch mismatch.");
            boundedWindInputs=null;
#endif
            simulationTask = Task.Factory.StartNew(() =>
            {
                try
                {
                    lock (engineLock)
                    using (engine.EnterAffineDispatch(affineDispatch))
                    {

                        if (temporalPatchManager.UseGlobalSubcycling)
                        {
                            RunGlobalSubcyclingUnsafe(sunPowerForCycle, synchronizationTick, elapsedTicksForCycle);
                        }
                        else
                        {
                            engine.ApplyGroundEnergy(pendingTemperatureDeltas, pendingMoistureDeltas, settings, sunPowerForCycle);
                            LocalForcing.BeforeStep(engine, preparedBeams, preparedBeamCount, pendingTemperatureDeltas, elapsedTicksForCycle);
                            temporalPatchManager.ExcludeOwnedSources(pendingTemperatureDeltas,
                                pendingMoistureDeltas, pendingDivergenceDeltas,
                                pendingExplosionVelocityX, pendingExplosionVelocityZ);
                            engine.ApplyTemperatureDeltas(pendingTemperatureDeltas);
                            engine.ApplyMoistureDeltas(pendingMoistureDeltas);
                            engine.ApplyDivergenceDeltas(pendingDivergenceDeltas);
                            if (temporalPatchManager.Active)
                            {
                                engine.AdvanceProvisional(settings);
                                temporalPatchManager.MergeBeforeGlobalProjection(engine);
                                ApplyAirMoversUnsafe(settings, 1f);
                                LocalForcing.ShaftVolumeSources(engine, settings, preparedShafts, preparedShaftCount, elapsedTicksForCycle, 1f);
                                ApplyJetTransportUnsafe(settings, 1f);
                                PrepareDuctStepUnsafe(settings);
                                engine.ProjectAndFinalize(settings);
                                engine.ApplyWallLeakage(elapsedTicksForCycle);
                                CompleteJetTransportUnsafe(settings);
                                CompleteDuctStepUnsafe(settings);
                            }
                            else
                            {
                                engine.AdvanceProvisional(settings);
                                ApplyAirMoversUnsafe(settings, 1f);
                                LocalForcing.ShaftVolumeSources(engine, settings, preparedShafts, preparedShaftCount, elapsedTicksForCycle, 1f);
                                ApplyJetTransportUnsafe(settings, 1f);
                                PrepareDuctStepUnsafe(settings);
                                // A pre-source inactive selection is not a fallback from a
                                // failed solve. Confirm the actual prepared response remains inactive.
                                if(inactiveSelection && engine.Ducts!=null)
                                    for(int g=0;g<engine.Ducts.Grilles.Length;g++)
                                        if(engine.Ducts.GrilleIsOpen(g))
                                            throw new InvalidOperationException("Inactive affine selection became active during preparation.");
                                engine.ProjectAndFinalize(settings);
#if RW17
                                if (recoverySample != null) engine.ApplyWallLeakage(elapsedTicksForCycle, recoverySample.Wall);
                                else
#endif
                                engine.ApplyWallLeakage(elapsedTicksForCycle);
                                CompleteJetTransportUnsafe(settings);
                                CompleteDuctStepUnsafe(settings);
                            }
                        }
                        engine.ApplyVelocityDeltasAfterSolver(
                            pendingExplosionVelocityX,
                            pendingExplosionVelocityZ,
                            settings.MaxWindSpeed);
#if RW17
                        if (windInputs!=null) windInputs.Apply(engine.VelocityX.Read,engine.VelocityZ.Read);
                        else
#endif
                            ApplyTargetWindSourcesAfterSolverUnsafe();
                        LocalForcing.AfterSolve(engine, settings, preparedVortices, preparedVortexCount, preparedBeams, preparedBeamCount, elapsedTicksForCycle);
                        LocalForcing.ApplyShafts(engine, settings, preparedShafts, preparedShaftCount, elapsedTicksForCycle);
                        temporalPatchManager.RebaseAfterGlobalProjection(engine, synchronizationTick);
                        engine.PublishSnapshot();
                        temporalPatchManager.AfterGlobalSnapshotPublished();
                    }
                }
                catch (Exception ex)
                {
                    simulationException = ex;
                    throw;
                }
            }, TaskCreationOptions.DenyChildAttach);
        }

                private bool vacuumSeedPending;
        private bool loadedFromSave, legacyLoadSeedPending;

        private void RefreshWallLeak()
        {
            RefreshMaxStoredPressure();
            LocalAtmosphereEngine e = engine;
            if (e == null || e.ObstacleMask == null || map.edificeGrid == null) return;
            e.WallLeak = WallLeakBuilder.Build(map, e);
#if RW17
            projectedVentWall = null;
#endif
        }

        private void RunGlobalSubcyclingUnsafe(float sunPower, int synchronizationTick, int elapsedTicks)
        {
            int size = engine.Size;
            if (globalSubstepGroundTemperatureDeltas == null || globalSubstepGroundTemperatureDeltas.Length != size)
            {
                globalSubstepGroundTemperatureDeltas = new float[size];
                globalSubstepGroundMoistureDeltas = new float[size];
            }
            int cadence = settings.PatchSubstepTicks;
            int[] schedule = TemporalPatchSubstepSchedule.Build(elapsedTicks, cadence);
            for (int stepIndex = 0; stepIndex < schedule.Length; stepIndex++)
            {
                int stepTicks = schedule[stepIndex];
                LocalAtmosphereSettings substep = stepTicks == cadence
                    ? AtmosphereTuningManager.GetSettingsForInterval(stepTicks, synchronizationTick)
                    : AtmosphereTuningManager.GetSettingsForExactTail(stepTicks, synchronizationTick);
                substep.CoriolisParameter = settings.CoriolisParameter;
                substep.AmbientTemperatureCelsius = settings.AmbientTemperatureCelsius;
                substep.GroundSkinExcessCelsius = settings.GroundSkinExcessCelsius;
                substep.GroundSkinExcessValid = settings.GroundSkinExcessValid;
                substep.AmbientRelativeHumidity = settings.AmbientRelativeHumidity;
                substep.AmbientWindSpeed = settings.AmbientWindSpeed;
                substep.AmbientWindNorthSpeed = settings.AmbientWindNorthSpeed;
                Array.Clear(globalSubstepGroundTemperatureDeltas, 0, size);
                Array.Clear(globalSubstepGroundMoistureDeltas, 0, size);
                engine.ApplyGroundEnergy(globalSubstepGroundTemperatureDeltas,
                    globalSubstepGroundMoistureDeltas, substep, sunPower);
                engine.ApplyTemperatureDeltas(globalSubstepGroundTemperatureDeltas);
                engine.ApplyMoistureDeltas(globalSubstepGroundMoistureDeltas);
                float fraction = stepTicks / (float)elapsedTicks;
                engine.ApplyTemperatureDeltas(pendingTemperatureDeltas, fraction);
                engine.ApplyMoistureDeltas(pendingMoistureDeltas, fraction);
                engine.ApplyDivergenceDeltas(pendingDivergenceDeltas, fraction);
                engine.AdvanceProvisional(substep);
                ApplyAirMoversUnsafe(substep, fraction);
                LocalForcing.ShaftVolumeSources(engine, substep, preparedShafts, preparedShaftCount, elapsedTicks, fraction);
                ApplyJetTransportUnsafe(substep, fraction);
                PrepareDuctStepUnsafe(substep);
                engine.ProjectAndFinalize(substep);
                engine.ApplyWallLeakage(stepTicks);
                CompleteJetTransportUnsafe(substep);
                CompleteDuctStepUnsafe(substep);
            }
        }

        private void CompleteFinishedSimulation()
        {
            if (simulationTask == null || !simulationTask.IsCompleted)
            {
                return;
            }

            RequireOrdinaryWorkersHealthy();
            // A successful local worker may still be waiting for a gas handle
            // to be collected. Do not count the cycle before its duct drain.
            if (gasManager.HasPendingDuctGas && gasManager.PendingGasTask != null) return;
            if (simulationException != null)
            {
                Log.Error("[AtmosphereOverhaul] Local atmosphere simulation failed: " + simulationException);
            }

#if RW17
#if RW17
            if (recovery != null) RequireRecoveryWorker();
#endif
            boundedDuctCycle?.RequireQueued(ductNetwork,gasManager.Ducts,
                gasManager.PendingGasTask==null && map.gasGrid!=null &&
                (boundedMapGraph==null || BoundedReceiversIntact()));
#endif
            PruneApiRegions();
            lock (engineLock)
            {
                if (masksDirty)
                {
#if RW17
                    if (recovery != null) RefreshRecoveryMap(true);
                    else
#endif
                        RefreshCachedMapDataUnsafe();
                    engine.PublishSnapshot();
                }

                if (ApplyApiRegionHoldsUnsafe()) engine.PublishSnapshot();
            }

#if RW17
            if (boundedMapGraph != null && boundedDuctCycle != null &&
                (completedAirMoverTransfers.Count != 0 || gasManager.PauseHasMoverTransfers ||
                 masksDirty || !BoundedReceiversIntact()))
                throw new InvalidOperationException("Conflicting bounded drain owner.");
#endif
            gasManager.NotifySnapshotPublished();
            CompleteAirMoverGasTransfers();
            CompleteDuctsMainThread();
#if RW17
            boundedDuctCycle?.Complete(ductNetwork,gasManager.Ducts);
            if (boundedMapGraph!=null && gasManager.PendingGasTask==null)
            {
                if (masksDirty || !BoundedReceiversIntact())
                    throw new InvalidOperationException("Changed receiver before bounded payment.");
                if (boundedDuctCycle == null)
                    gasManager.RepaySettledGives(boundedMapGraph,engine.ObstacleMask);
#if RW17
                if (recovery != null && boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct && boundedDeliveryLedger != null)
                    gasManager.RepayMapDeliveries(boundedDeliveryLedger,engine.ObstacleMask,general:true);
#endif
            }
#endif
            if (gasManager.HasPendingDuctGas)
                throw new InvalidOperationException("Ordinary duct drain did not consume pending queue.");
            gasManager.SetTemporalPatchSnapshot(temporalPatchManager.PublishedSnapshot);
            gasManager.AdvanceTemporalPatchGases(temporalPatchManager.PublishedSnapshot, settings, engine,
                temporalPatchManager.LastPublishedCadenceTicks);

            lock (roomTempCacheLock)
            {
                roomTempCache.Clear();
            }

#if RW17
            if (recovery != null) SettleRecovery();
#endif
            completedSteps++;
            bool cycleSucceeded = simulationException == null && !simulationTask.IsFaulted && !simulationTask.IsCanceled;
            if (cycleSucceeded)
                lastCompletedSimulationElapsedGameTicks = pendingSimulationElapsedGameTicks;
            int previousSynchronizedTick = lastSynchronizedSimulationTick;
            lastSynchronizedSimulationTick = lastSimulationLaunchTick;
#if RW17
            boundedDuctCycle=null;
#endif
            simulationTask = null;
            simulationException = null;
            SetOverlayDrawersDirty();
            RaiseStepApplied(previousSynchronizedTick);
        }

        private void DrawActiveAtmosphereOverlays()
        {
            if (Find.ScreenshotModeHandler.Active)
            {
                return;
            }

            EnsureOverlayDrawers();

            if (AtmosphereOverlaySettings.ShowHumidityOverlay)
            {
                humidityOverlayDrawer.MarkForDraw();
            }

            if (AtmosphereOverlaySettings.ShowAirPressureOverlay)
            {
                airPressureOverlayDrawer.MarkForDraw();
            }

            if (AtmosphereOverlaySettings.ShowWindOverlay)
            {
                windOverlayDrawer.MarkForDraw();
            }

            if (AtmosphereOverlaySettings.ShowOxygenOverlay)
            {
                oxygenOverlayDrawer.MarkForDraw();
            }

            if (AtmosphereOverlaySettings.ShowGroundTemperatureOverlay)
            {
                groundTemperatureOverlayDrawer.MarkForDraw();
            }

            if (AtmosphereOverlaySettings.ShowFeelsLikeTemperatureOverlay)
            {
                feelsLikeTemperatureOverlayDrawer.MarkForDraw();
            }

            DrawSoilWaterOverlay();

            if (AtmosphereOverlaySettings.ShowStreamlineOverlay)
            {
                DrawWindStreamlines();
            }

            int riskTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int riskInterval = Mathf.Max(1, settings != null ? settings.WindDamageCheckIntervalTicks : 30);
            bool riskRefresh = riskTick - lastRiskOverlayTick >= riskInterval || riskTick < lastRiskOverlayTick;
            if (riskRefresh) lastRiskOverlayTick = riskTick;
            if (AtmosphereOverlaySettings.ShowBuildingFailureRiskOverlay)
            {
                if (riskRefresh) buildingRiskOverlayDrawer.SetDirty();
                buildingRiskOverlayDrawer.MarkForDraw();
            }
            if (AtmosphereOverlaySettings.ShowRoofFailureRiskOverlay)
            {
                if (riskRefresh) roofRiskOverlayDrawer.SetDirty();
                roofRiskOverlayDrawer.MarkForDraw();
            }
            buildingRiskOverlayDrawer.Update();
            roofRiskOverlayDrawer.Update();

            DrawWaterMistLayer();
            if (Find.CameraDriver != null)
            {
                if (managedGasRenderer == null) managedGasRenderer = new ManagedGasRenderer(map);
                managedGasRenderer.Draw(gasManager, ClampViewRect(Find.CameraDriver.CurrentViewRect));
            }

            humidityOverlayDrawer.Update();
            airPressureOverlayDrawer.Update();
            windOverlayDrawer.Update();
            oxygenOverlayDrawer.Update();
            groundTemperatureOverlayDrawer.Update();
            feelsLikeTemperatureOverlayDrawer.Update();

            TemporalPatchSnapshot patch = temporalPatchManager.PublishedSnapshot;
            if (patch != null)
            {
                if (temporalPatchOverlayRenderer == null) temporalPatchOverlayRenderer = new TemporalPatchOverlayRenderer(map);
                TemporalPatchSnapshot previous = temporalPatchManager.PreviousPublishedSnapshot;
                int cadence = temporalPatchManager.ConfiguredSubstepTicks;
                if (AtmosphereOverlaySettings.ShowHumidityOverlay)
                    temporalPatchOverlayRenderer.Draw(AtmosphereOverlayLayer.Humidity, patch, previous, cadence);
                if (AtmosphereOverlaySettings.ShowAirPressureOverlay)
                    temporalPatchOverlayRenderer.Draw(AtmosphereOverlayLayer.AirPressure, patch, previous, cadence);
                if (AtmosphereOverlaySettings.ShowWindOverlay)
                    temporalPatchOverlayRenderer.Draw(AtmosphereOverlayLayer.Wind, patch, previous, cadence);
                if (AtmosphereOverlaySettings.ShowOxygenOverlay)
                    temporalPatchOverlayRenderer.Draw(AtmosphereOverlayLayer.Oxygen, patch, previous, cadence);
            }
        }

        private void DrawWindStreamlines()
        {
            float[] velocityX;
            float[] velocityZ;
            float[] obstacleMask;
            if (!TryGetWindSnapshotData(out velocityX, out velocityZ, out obstacleMask))
            {
                return;
            }

            if (windStreamlineRenderer == null)
            {
                windStreamlineRenderer = new WindStreamlineRenderer(map.Size.x, map.Size.z);
            }

            windStreamlineRenderer.PatchSnapshot = temporalPatchManager.PublishedSnapshot;
            windStreamlineRenderer.Fog = map.fogGrid;
            windStreamlineRenderer.PressureSnapshot = engine != null ? engine.PressureSnapshot : null;
            windStreamlineRenderer.PressureToPascals = AtmosphereColorUtility.CurrentSolverPressureToPascals();
            windStreamlineRenderer.Draw(velocityX, velocityZ, obstacleMask, Find.CameraDriver.CurrentViewRect);
        }

        private void DrawWaterMistLayer()
        {
            if (Find.CameraDriver == null)
            {
                return;
            }

            float[] mist;
            float[] obstacleMask;
            if (!TryGetMistSnapshotData(out mist, out obstacleMask))
            {
                return;
            }

            if (waterMistRenderer == null)
            {
                waterMistRenderer = new WaterMistSectionRenderer(map);
            }

            waterMistRenderer.Draw(
                mist,
                obstacleMask,
                ClampViewRect(Find.CameraDriver.CurrentViewRect),
                settings.MaxMistDensity,
                settings.MistRenderZeroDensity,
                settings.MistRenderFullDensity,
                temporalPatchManager.PublishedSnapshot != null
                    ? temporalPatchManager.PublishedSnapshot.Topology : null);
            TemporalPatchSnapshot patch = temporalPatchManager.PublishedSnapshot;
            if (patch != null)
            {
                if (temporalPatchMistRenderer == null) temporalPatchMistRenderer = new TemporalPatchMistRenderer(map);
                temporalPatchMistRenderer.Draw(patch, settings.MistRenderZeroDensity, settings.MistRenderFullDensity);
            }
        }

        private AtmosphereRiskOverlayDrawer buildingRiskOverlayDrawer, roofRiskOverlayDrawer;
        private int lastRiskOverlayTick = -1000000;

                internal float BuildingRiskAt(int index)
        {
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int interval = settings != null ? settings.WindDamageCheckIntervalTicks : 60;

            return Mathf.Max(Mathf.Max(windLoad.LoadAt(index, tick, interval), windPassables.LoadAt(index, tick, interval)),
                FacilityRiskAt(index, tick));
        }

                internal float StructureLoadAt(IntVec3 cell)
        {
            if (settings == null) return -1f;
            int index = map.cellIndices.CellToIndex(cell);
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int interval = settings.WindDamageCheckIntervalTicks;
            return Mathf.Max(windLoad.LoadAt(index, tick, interval), windPassables.LoadAt(index, tick, interval));
        }

                internal float RoofRiskAt(int index)
        {
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int interval = settings != null ? settings.WindDamageCheckIntervalTicks : 60;
            return windRoofs.RiskAt(map, index, tick, interval);
        }

        private void EnsureOverlayDrawers()
        {
            if (buildingRiskOverlayDrawer == null) buildingRiskOverlayDrawer = new AtmosphereRiskOverlayDrawer(map, this, false);
            if (roofRiskOverlayDrawer == null) roofRiskOverlayDrawer = new AtmosphereRiskOverlayDrawer(map, this, true);
            if (humidityOverlayDrawer == null)
            {
                humidityOverlayDrawer = new AtmosphereOverlayDrawer(map, this, AtmosphereOverlayLayer.Humidity);
            }

            if (airPressureOverlayDrawer == null)
            {
                airPressureOverlayDrawer = new AtmosphereOverlayDrawer(map, this, AtmosphereOverlayLayer.AirPressure);
            }

            if (windOverlayDrawer == null)
            {
                windOverlayDrawer = new AtmosphereOverlayDrawer(map, this, AtmosphereOverlayLayer.Wind);
            }

            if (feelsLikeTemperatureOverlayDrawer == null)
            {
                feelsLikeTemperatureOverlayDrawer = new AtmosphereOverlayDrawer(map, this, AtmosphereOverlayLayer.FeelsLikeTemperature);
            }

            if (groundTemperatureOverlayDrawer == null)
            {
                groundTemperatureOverlayDrawer = new AtmosphereOverlayDrawer(map, this, AtmosphereOverlayLayer.GroundTemperature);
            }

            if (oxygenOverlayDrawer == null)
            {
                oxygenOverlayDrawer = new AtmosphereOverlayDrawer(map, this, AtmosphereOverlayLayer.Oxygen);
            }
        }

        private void SetOverlayDrawersDirty()
        {

            if (Find.PlaySettings != null && Find.PlaySettings.showTemperatureOverlay && map != null && map == Find.CurrentMap
                && map.mapTemperature != null)
                map.mapTemperature.Drawer.SetDirty();
            if (feelsLikeTemperatureOverlayDrawer != null)
            {
                feelsLikeTemperatureOverlayDrawer.SetDirty();
            }
            if (groundTemperatureOverlayDrawer != null)
            {
                groundTemperatureOverlayDrawer.SetDirty();
            }
            if (humidityOverlayDrawer != null)
            {
                humidityOverlayDrawer.SetDirty();
            }

            if (airPressureOverlayDrawer != null)
            {
                airPressureOverlayDrawer.SetDirty();
            }

            if (windOverlayDrawer != null)
            {
                windOverlayDrawer.SetDirty();
            }

            if (oxygenOverlayDrawer != null)
            {
                oxygenOverlayDrawer.SetDirty();
            }

            if (waterMistRenderer != null)
            {
                waterMistRenderer.SetDirty();
            }
        }

        private void ApplyWaterMistPawnEffects()
        {
            lock (engineLock)
            {
                EnsureEngine();
                float threshold = settings.MaxMistDensity * settings.DenseMistThoughtThresholdRatio;
                ApplyMistToPawns(engine.MistSnapshot, temporalPatchManager.PublishedSnapshot, threshold,
                    threshold * Mathf.Clamp01(settings.MistGameplayReleaseRatio));
            }
        }

        private void ApplyMistToPawns(float[] mist, TemporalPatchSnapshot patch, float threshold, float releaseThreshold)
        {
            if (mist == null || mist.Length == 0 || threshold <= 0f) return;
            EnsureMistGameplayStateBuffers(mist.Length);
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn == null || pawn.Dead || !pawn.Spawned || pawn.needs == null || pawn.needs.mood == null || pawn.needs.mood.thoughts == null)
                {
                    continue;
                }

                int index = map.cellIndices.CellToIndex(pawn.Position);
                if (index < 0 || index >= mist.Length)
                {
                    continue;
                }

                float cellMist = mist[index];
                // Preserve the existing zero on a temporal lookup miss.
                TemporalPatchManager.TryGetMist(patch, index, cellMist, out cellMist);
                bool active = UpdateHysteresis(
                    mistDenseGameplayActive[index], cellMist, threshold, releaseThreshold);
                mistDenseGameplayActive[index] = active;
                if (!active) continue;

                pawn.needs.mood.thoughts.memories.TryGainMemory(ThoughtMaker.MakeThought(ThoughtDefOf.SoakingWet, 0));
            }
        }

        private float[] previousObstacleMask;

        private void RebuildObstacleMaskUnsafe()
        {

            if (previousObstacleMask == null || previousObstacleMask.Length != engine.Size) previousObstacleMask = new float[engine.Size];
            Array.Copy(engine.ObstacleMask, previousObstacleMask, engine.Size);
            maskBuilder.Rebuild(map, engine);
            ApplyApiRegionMasksUnsafe();
            engine.ReconcileOpenedCells(previousObstacleMask);
            engine.InvalidateAirMoverConnectivity();
        }

        private void RefreshCachedMapDataUnsafe()
        {
#if RW17
            if (recovery != null && !recoveryVentRefresh) throw new InvalidOperationException("Changed Normal recovery generation.");
#endif
            RebuildObstacleMaskUnsafe();
            windLoad.Rebuild(map, engine, settings);
            windPassables.RebuildBuildings(map, engine, settings);
            windRoofs.Rebuild(map, engine, settings);
            temporalPatchManager.NotifyTopologyChanged();
            settings.AmbientTemperatureCelsius = GetOutdoorTemperatureSafe();
            engine.SetBlockedCellsToAmbient(settings.AmbientTemperatureCelsius);
            masksDirty = false;
            if (vacuumSeedPending)
            {
                vacuumSeedPending = false;
                engine.AmbientSurfacePressurePa = ComputeAmbientSurfacePressure();
                SeedSealedRoomsFromVanilla();
            }
            bool legacyLoad = legacyLoadSeedPending;
            legacyLoadSeedPending = false;
            if (legacyLoad) SeedLegacyRoomTemperatures();
            if (staleAirSeedPending)
            {
                staleAirSeedPending = false;
                SeedStaleAir(out _, out _, legacyLoad ? BuildHomeAirProtection() : null);
            }
            ApplyPendingShipAir();
        }

        private void EnsureTemperatureDeltaBuffer()
        {
            if (pendingTemperatureDeltas == null || pendingTemperatureDeltas.Length != engine.Size)
            {
                pendingTemperatureDeltas = new float[engine.Size];
            }
        }

        private void EnsureMoistureDeltaBuffer()
        {
            if (pendingMoistureDeltas == null || pendingMoistureDeltas.Length != engine.Size)
            {
                pendingMoistureDeltas = new float[engine.Size];
            }
        }

        private void EnsureDivergenceDeltaBuffer()
        {
            if (pendingDivergenceDeltas == null || pendingDivergenceDeltas.Length != engine.Size)
            {
                pendingDivergenceDeltas = new float[engine.Size];
            }
        }

        private void PreparePendingFieldDeltasUnsafe()
        {
#if RW17
            var sample = LaunchSample;
            float outdoorTemperature = sample?.Temperature ?? GetOutdoorTemperatureSafe();
            float outdoorHumidity = sample?.Humidity ?? GetAmbientRelativeHumidity();
#else
            float outdoorTemperature = GetOutdoorTemperatureSafe();
            float outdoorHumidity = GetAmbientRelativeHumidity();
#endif
            settings.AmbientRelativeHumidity = outdoorHumidity;
            float outdoorVapor = engine.RelativeHumidityToAbsoluteVapor(outdoorTemperature, outdoorHumidity, settings);
            settings.AmbientTemperatureCelsius = outdoorTemperature;
#if RW17
            Vector2 currentAmbientWind = sample?.Wind ?? GetAmbientWind();
            engine.AmbientSurfacePressurePa = sample?.Pressure ?? ComputeAmbientSurfacePressure();
#else
            Vector2 currentAmbientWind = GetAmbientWind();
            engine.AmbientSurfacePressurePa = ComputeAmbientSurfacePressure();
#endif
            settings.AmbientWindSpeed = currentAmbientWind.x;
            settings.AmbientWindNorthSpeed = currentAmbientWind.y;

            float outdoorTempRelax = settings.OutdoorTemperatureRelaxation;
            if (settings.EnableGroundHeating > 0f)
            {
                outdoorTempRelax *= 0.5f;
            }

            int sizeX = map.Size.x;
            int sizeZ = map.Size.z;

            double outdoorTempSum = 0d;
            int outdoorCellCount = 0;

            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    IntVec3 cell = new IntVec3(x, 0, z);
                    int index = map.cellIndices.CellToIndex(cell);
                    if (engine.ObstacleMask[index] <= 0f)
                    {
                        continue;
                    }

                    if (engine.RoofMask[index] > 0.5f)
                    {
                        continue;
                    }

                    float temperature = engine.GetTemperature(index);
                    float moisture = engine.GetMoisture(index);

                    pendingTemperatureDeltas[index] += (outdoorTemperature - temperature) * outdoorTempRelax;
                    pendingMoistureDeltas[index] += (outdoorVapor - moisture) * settings.OutdoorHumidityRelaxation;

                    outdoorTempSum += temperature;
                    outdoorCellCount++;
                }
            }

            float meanOutdoorTemperature = outdoorCellCount > 0
                ? (float)(outdoorTempSum / outdoorCellCount)
                : outdoorTemperature;
            pendingMeanOutdoorTemperature = meanOutdoorTemperature;

            float threshold = settings.ThermalPressureTemperatureThreshold;
            float unroofedCoef = -settings.UnroofedThermalPressureLoss;
            float confinedCoef = settings.ConfinedThermalPressureGain;
            outdoorThermalSourceIndices.Clear();
            double outdoorDivergenceSum = 0d;

            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    IntVec3 cell = new IntVec3(x, 0, z);
                    int index = map.cellIndices.CellToIndex(cell);
                    if (engine.ObstacleMask[index] <= 0f)
                    {
                        continue;
                    }

                    float temperature = engine.GetTemperature(index);
                    bool roofed = engine.RoofMask[index] > 0.5f;

                    if (roofed && engine.CompressibleActive) continue;
                    float reference = roofed ? outdoorTemperature : meanOutdoorTemperature;
                    float temperatureDelta = temperature - reference;
                    if (Mathf.Abs(temperatureDelta) < threshold)
                    {
                        continue;
                    }

                    float pressureSource = temperatureDelta * (roofed ? confinedCoef : unroofedCoef);

                    if (pressureSource > MaxPressureSourcePerCell)
                    {
                        pressureSource = MaxPressureSourcePerCell;
                    }
                    else if (pressureSource < -MaxPressureSourcePerCell)
                    {
                        pressureSource = -MaxPressureSourcePerCell;
                    }
                    pendingDivergenceDeltas[index] += pressureSource;
                    if (!roofed)
                    {
                        outdoorThermalSourceIndices.Add(index);
                        outdoorDivergenceSum += pressureSource;
                    }
                    temporalPatchManager.ConsiderCell(index, pressureSource,
                        pendingTemperatureDeltas[index], pendingExplosionVelocityX[index],
                        pendingExplosionVelocityZ[index], engine, settings,
                        AtmosphereOverhaulSettings.SimulationIntervalTicks);
                }
            }

            if (outdoorThermalSourceIndices.Count > 0 && Math.Abs(outdoorDivergenceSum) > 1e-7d)
            {
                float correction = (float)(outdoorDivergenceSum / outdoorThermalSourceIndices.Count);
                for (int n = 0; n < outdoorThermalSourceIndices.Count; n++)
                    pendingDivergenceDeltas[outdoorThermalSourceIndices[n]] -= correction;
            }
        }

        private const float MaxPressureSourcePerCell = 160f;

        private float GetAmbientRelativeHumidity()
        {
            if (VacuumEnvironment.IsVacuumMap(map)) return 0f;
            GlobalAtmosphereSample globalSample;
            if (TryGetCachedGlobalSample(out globalSample))
            {
                return Mathf.Clamp01(globalSample.LowerHumidity01);
            }

            float humidity = Mathf.Clamp01(GetOutdoorRainfallSafe() / 3000f);
            if (!WeatherEngineChoice.UsesSimulator && map.weatherManager != null)
            {

                float dry = humidity * settings.NonRainAmbientHumidityScale;
                float precipitation = Mathf.Clamp01(Mathf.Max(map.weatherManager.RainRate, map.weatherManager.SnowRate) * 2f);
                float derived = Mathf.Lerp(dry, 0.95f, precipitation);
                WeatherDef current = map.weatherManager.curWeather;
                return current != null && current.defName.Contains("Fog") ? Mathf.Max(derived, 0.97f) : derived;
            }
            if (map.weatherManager != null && map.weatherManager.RainRate > settings.RainHumidityThreshold)
            {
                return humidity;
            }

            return humidity * settings.NonRainAmbientHumidityScale;
        }

        private void EnsureExplosionVelocityBuffers()
        {
            if (pendingExplosionVelocityX == null || pendingExplosionVelocityX.Length != engine.Size)
                pendingExplosionVelocityX = new float[engine.Size];
            if (pendingExplosionVelocityZ == null || pendingExplosionVelocityZ.Length != engine.Size)
                pendingExplosionVelocityZ = new float[engine.Size];
        }

        private Vector2 GetAmbientWind()
        {

            if (VacuumEnvironment.IsVacuumMap(map) || (map != null && map.Biome != null && map.Biome.noAmbientWind)) return Vector2.zero;
            GlobalAtmosphereSample globalSample;
            if (TryGetCachedGlobalSample(out globalSample))
            {
                return Vector2.ClampMagnitude(
                    new Vector2(globalSample.LowerWindEast, globalSample.LowerWindNorth),
                    Mathf.Max(0f, settings.MaxWindSpeed));
            }

            if (!WeatherEngineChoice.UsesSimulator && ambientWind.sqrMagnitude < 1e-6f)
                return VanillaWeatherDerivation.AmbientWind(map, settings.MaxWindSpeed);
            return ambientWind;
        }

        private float GetOutdoorTemperatureSafe()
        {
            return GetOutdoorTemperatureSafe(20f);
        }

        private float GetOutdoorTemperatureSafe(float fallback)
        {
            if (VacuumEnvironment.IsVacuumMap(map)) return VacuumEnvironment.AmbientFor(map);
            GlobalAtmosphereSample globalSample;
            if (TryGetCachedGlobalSample(out globalSample))
            {
                return globalSample.LowerTemperatureCelsius;
            }

            if (map == null || map.mapTemperature == null)
            {
                return fallback;
            }

            try
            {
                return map.mapTemperature.OutdoorTemp;
            }
            catch (ArgumentOutOfRangeException)
            {
                return fallback;
            }
            catch (NullReferenceException)
            {
                return fallback;
            }
        }

        private bool TryGetCachedGlobalSample(out GlobalAtmosphereSample sample)
        {
            int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (lastGlobalSampleQueryTick == int.MinValue
                || currentTick < lastGlobalSampleQueryTick
                || currentTick - lastGlobalSampleQueryTick >= GlobalClimateConstants.GlobalFrameIntervalTicks)
            {
                lastGlobalSampleQueryTick = currentTick;
                hasCachedGlobalSample = GlobalAtmosphereInterface.TryGetSample(map, currentTick, out cachedGlobalSample);
            }

            if (hasCachedGlobalSample)
            {
                sample = cachedGlobalSample;
                return true;
            }

            sample = default(GlobalAtmosphereSample);
            return false;
        }

        private float GetOutdoorRainfallSafe()
        {
            if (map == null)
            {
                return 0f;
            }

            try
            {
                return map.TileInfo.rainfall;
            }
            catch (ArgumentOutOfRangeException)
            {
                return 0f;
            }
            catch (NullReferenceException)
            {
                return 0f;
            }
        }

        private CellRect ClampViewRect(CellRect viewRect)
        {
            int minX = Mathf.Clamp(viewRect.minX, 0, map.Size.x - 1);
            int minZ = Mathf.Clamp(viewRect.minZ, 0, map.Size.z - 1);
            int maxX = Mathf.Clamp(viewRect.maxX, 0, map.Size.x - 1);
            int maxZ = Mathf.Clamp(viewRect.maxZ, 0, map.Size.z - 1);
            return new CellRect(minX, minZ, maxX - minX + 1, maxZ - minZ + 1);
        }

        private void AddLocalizedMistUnsafe(IntVec3 origin, float amount)
        {
            if (Mathf.Approximately(amount, 0f))
            {
                return;
            }

            int validCellCount = 0;
            for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
            {
                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    if (Math.Abs(offsetX) + Math.Abs(offsetZ) > 1)
                    {
                        continue;
                    }

                    IntVec3 cell = new IntVec3(origin.x + offsetX, 0, origin.z + offsetZ);
                    if (!cell.InBounds(map))
                    {
                        continue;
                    }

                    int index = map.cellIndices.CellToIndex(cell);
                    if (engine.ObstacleMask[index] <= 0f)
                    {
                        continue;
                    }

                    validCellCount++;
                }
            }

            if (validCellCount == 0)
            {
                return;
            }

            float perCellAmount = amount / validCellCount;
            for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
            {
                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    if (Math.Abs(offsetX) + Math.Abs(offsetZ) > 1)
                    {
                        continue;
                    }

                    IntVec3 cell = new IntVec3(origin.x + offsetX, 0, origin.z + offsetZ);
                    if (!cell.InBounds(map))
                    {
                        continue;
                    }

                    int index = map.cellIndices.CellToIndex(cell);
                    if (engine.ObstacleMask[index] <= 0f)
                    {
                        continue;
                    }

                    engine.AddMistDelta(index, perCellAmount);
                }
            }
        }

        internal Vector2 EffectiveAmbientWind { get { return GetAmbientWind(); } }

        public void SetAmbientWind(Vector2 wind)
        {
            if (!IsFinite(wind.x) || !IsFinite(wind.y)) return;
            lock (engineLock)
            {
                EnsureEngine();
                float max = Mathf.Max(0f, settings.MaxWindSpeed);
                Vector2 clampedWind = Vector2.ClampMagnitude(wind, max);
                ambientWind = clampedWind;
                settings.AmbientWindSpeed = clampedWind.x;
                settings.AmbientWindNorthSpeed = clampedWind.y;
                if (!SimulationRunning)
                {
                    engine.PublishSnapshot();
                    SetOverlayDrawersDirty();
                }
            }
        }

        internal bool TryGetMist(IntVec3 cell, out float mist)
        {
            LocalAtmosphereEngine localEngine = engine;
            if (localEngine == null || !cell.InBounds(map) || localEngine.MistSnapshot == null)
            {
                mist = 0f;
                return false;
            }
            int index = cell.z * localEngine.Width + cell.x;
            float[] arr = localEngine.MistSnapshot;
            if (arr == null || (uint)index >= (uint)arr.Length) { mist = 0f; return false; }
            mist = arr[index];
            temporalPatchManager.TryGetMist(index, mist, out mist);
            return true;
        }

        internal void EnqueueExternalDeltas(int index, AtmosphereDeltas deltas, float scale)
        {
            if (scale <= 0f) return;
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || (uint)index >= (uint)size) return;
            lock (incomingDeltasLock)
            {
                if (deltas.Temperature != 0f)
                {
                    EnsureIncomingTemperatureDeltaBufferLocked(size);
                    incomingTemperatureDeltas[index] += deltas.Temperature * scale;
                }
                if (deltas.GroundTemperature != 0f)
                {
                    EnsureBufferLocked(ref incomingGroundTemperatureDeltas, size);
                    incomingGroundTemperatureDeltas[index] += deltas.GroundTemperature * scale;
                }
                if (deltas.Moisture != 0f)
                {
                    EnsureBufferLocked(ref incomingMoistureDeltas, size);
                    incomingMoistureDeltas[index] += deltas.Moisture * scale;
                }
                if (deltas.Mist != 0f)
                {
                    EnsureBufferLocked(ref incomingMistDeltas, size);
                    incomingMistDeltas[index] += deltas.Mist * scale;
                }
                if (deltas.Wind.x != 0f)
                {
                    EnsureBufferLocked(ref incomingVelocityXDeltas, size);
                    incomingVelocityXDeltas[index] += deltas.Wind.x * scale;
                }
                if (deltas.Wind.y != 0f)
                {
                    EnsureBufferLocked(ref incomingVelocityZDeltas, size);
                    incomingVelocityZDeltas[index] += deltas.Wind.y * scale;
                }
                if (deltas.Pressure != 0f)
                {
                    EnsureBufferLocked(ref incomingPressureDeltas, size);
                    incomingPressureDeltas[index] += deltas.Pressure * scale;
                }
                if (deltas.OxygenPercent != 0f)
                {
#if RW17
                    QueueOxygenDeltaLocked(index, deltas.OxygenPercent * scale, size);
#else
                    EnsureBufferLocked(ref incomingOxygenDeltas, size);
                    incomingOxygenDeltas[index] += deltas.OxygenPercent * scale;
#endif
                }
            }
            temporalPatchManager.RecordImpulse(CurrentGameTick, index,
                temperature: deltas.Temperature * scale,
                moisture: deltas.Moisture * scale,
                mist: deltas.Mist * scale,
                groundTemperature: deltas.GroundTemperature * scale,
                velocityX: deltas.Wind.x * scale,
                velocityZ: deltas.Wind.y * scale,
                pressure: deltas.Pressure * scale,
                oxygen: deltas.OxygenPercent * scale);
        }
    }
}
