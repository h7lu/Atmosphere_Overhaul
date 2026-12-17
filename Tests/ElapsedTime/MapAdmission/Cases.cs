using AtmosphereOverhaul.Simulation;
using Admission = AtmosphereOverhaul.Simulation.AffineCycleAdmission;
using Dispatch = Cases.LocalAtmosphereEngine.AffineDispatch;
using MapKind = AtmosphereOverhaul.Simulation.AffineCycleAdmission.MapKind;

// Stand-ins for spawned hardware, the engine and callbacks. The owner,
// component lifecycle hooks, registration and launch checks are linked.
partial class Cases
{
    internal sealed class DuctNetwork
    {
        internal int ComponentCount = 1, Width = 250, Height = 250, NodeCount, ChainCount;
        internal bool Prepared, HasFanMomentum;
        internal int StoppedComponents;
        internal int StoppedComponentCount => ComponentCount == 1 ? 1 : StoppedComponents;
        internal void RetainDetachedPipes(bool general=false) { if (!general && StoppedComponentCount == 0) throw new InvalidOperationException(); }
        // Stub geometry; actual chain/key/storage checks have linked graph tests.
        internal const byte LayerCommon=0, LayerDevice=1;
        internal bool Retired, TransportOwner=true, InvalidStagedGeometry, RefuseNextGeometry;
        internal DuctNetwork Staged;
        internal int StageCalls, MigrationCalls;
        internal (double Temperature,double Vapor,double Oxygen)? StagedDonor;
        internal DuctNetwork StageBoundedPipeConnection(IList<int> cells,IList<byte> layers,
            Func<int,(double Temperature,double Vapor,double Oxygen)?> initialize,HashSet<int> edited,bool general)
        {
            if (!general || Retired || !TransportOwner || Prepared || cells.Count!=layers.Count || edited.Count!=1)
                throw new Exception("Wrong staged map pipe request");
            StageCalls++;
            var next=(DuctNetwork)MemberwiseClone();
            next.NodeCount=cells.Count;
            next.TransportOwner=false;
            next.Retired=false;
            next.ComponentCount=RefuseNextGeometry?0:2;
            next.InvalidStagedGeometry=RefuseNextGeometry;
            return Staged=next;
        }
         internal void AcceptBoundedMigrationFrom(DuctNetwork old,bool settled,bool previewOnly=false)
        {
            if (!settled || old.Staged!=this || old.Retired || TransportOwner)
                throw new Exception("Incorrect graph publication");
            if (previewOnly) return;
            old.Retired=true; old.TransportOwner=false; TransportOwner=true; MigrationCalls++;
        }
        internal void StageGeneralDeviceMigration(DuctNetwork next,HashSet<int> edited,
            Func<int,(double Temperature,double Vapor,double Oxygen)?> initialize,bool settled,int maxPorts)
        {
            if (!settled || Retired || Prepared || !next.GeneralActiveHardware(maxPorts)) throw new InvalidOperationException("Device stage refused");
            StageCalls++; Staged=next; next.TransportOwner=false;
            foreach(int cell in edited) next.StagedDonor=initialize(cell);
        }
        internal void RequireGeneralDeviceMigrationIdentity(DuctNetwork next,int maxPorts)
        {
            if (!GeneralActiveHardware(maxPorts) || !next.GeneralActiveHardware(maxPorts))
                throw new InvalidOperationException("Unsupported collecting registry");
        }
        internal int NodeOf(int cell,bool hidden) => NodeCount==0?-1:0;
        internal bool GeneralActiveHardware(int maxPorts,bool requireTransportOwner=true) =>
            (!requireTransportOwner || TransportOwner) && !InvalidStagedGeometry && Grilles.Length<=maxPorts &&
            Skies.Length==0 && Grilles.All(g=>g.Floor && !g.Hidden) && Fans.All(f=>!f.Hidden) &&
            GrilleKey.All(k=>k>=-1 && k<KeyCount) && FanChain.All(c=>c>=-1 && c<ChainCount);
        internal (int Id, int Cell, int DirX, int DirZ, bool Hidden)[] Fans = [];
        internal record struct SkySpec(int Duct);
        internal SkySpec[] Skies = [];
        internal int[] FanChain = [], FanSign = [], GrilleKey = [], GrilleComponent = [];
        internal int[] SkyGrille = [], SkyKey = [], KeyComponent = [0];
        internal int KeyCount => KeyComponent.Length;
        internal (int Id, int Port, int Duct, bool Floor, bool Hidden)[] Grilles = [];
    }
    internal sealed class Map(Cases component)
    {
        internal int phase;
        internal bool IsHashIntervalTick(int interval) => (Find.TickManager.TicksGame - phase) % interval == 0;
        internal int uniqueID = 1;
        internal object gasGrid = new();
        internal IntVec3 Size = new(250,250);
        internal T GetComponent<T>() where T:class => component as T;
    }
    internal readonly record struct IntVec3(int x, int z)
    {
        public static IntVec3 operator -(IntVec3 a, IntVec3 b) => new(a.x-b.x, a.z-b.z);
        internal bool InBounds(Map map) => x>=0 && z>=0 && x<map.Size.x && z<map.Size.z;
    }
    internal sealed class Thing(Map world,int id)
    {
        internal bool Spawned = true;
        internal Map Map = world;
        internal int thingIDNumber = id;
        internal IntVec3 Position = new(id,1);
        internal Rotation Rotation = new(new(1,0));
        internal T GetComp<T>() => default;
    }
    internal readonly record struct Rotation(IntVec3 FacingCell);
    internal enum DestroyMode { Vanish }
    internal class CompRefuelable {}
    internal class BaseJet
    {
        internal Thing parent;
        protected CompRefuelable fuel;
        protected int lastTick;
        public virtual void PostSpawnSetup(bool load) {}
        public virtual void PostDeSpawn(Map map, DestroyMode mode) {}
    }
    static class AtmosphereInterface { internal static bool RecoveryListeners; internal static void UnregisterAirMovers(Map map,Thing t) {} }
    enum TimeSpeed { Normal, Fast, Superfast }

    int recoveryDirtyTick = -1;
    static class Find { internal static Clock TickManager = new(); internal class Clock { internal int TicksGame=6; internal TimeSpeed CurTimeSpeed; } }
    static class Log { internal static void Message(string message) {} internal static void Warning(string message) {} internal static void Error(string message) {} }
    const int PartialInterval = 6;
    int lastSimulationLaunchTick = -1, lastSynchronizedSimulationTick = -1, completedSteps;
    int pendingSimulationElapsedGameTicks, lastCompletedSimulationElapsedGameTicks;
    bool pauseHasMoverTransfers;
    object boundedWindInputs;
    bool explosionSimulationRequested;
    readonly List<int> beamSources=[], shaftSources=[], vortexSources=[], completedAirMoverTransfers=[], pendingShipAir=[];
    static bool IsFinite(float x) => float.IsFinite(x);
    partial class LocalAtmosphereEngine { internal class WallLeakPairs {} }
    internal sealed class GrilleProps { internal bool floor=true; }
    internal record CompVentGrille(Thing parent)
    {
        internal readonly GrilleProps Props=new();
        internal IntVec3 DuctCell=parent.Position;
        internal float EffectiveOpening=1f;
        internal bool UsesHiddenGrid;
    }
    internal record Fan(Thing parent) { internal float EffectiveSpeed; internal bool UsesHiddenGrid; }
    internal record Node(Thing parent) { internal byte Layer=DuctNetwork.LayerCommon; }
    record Cowl(Thing parent,bool Open);
    internal record struct AtmosphereAirMoverHandle(int MapId,int Id);
    internal record struct AtmosphereAirMoverSettings(float Rate,bool ConditionExhaust=false);
    record struct AirMoverStep(AtmosphereAirMoverSettings Settings);
    sealed class RegisteredAirMover
    {
        internal Thing Owner;
        internal int Id,LastTick;
        internal string Key;
        internal double ValidUntilTick;
        internal IntVec3 InletOffset,OutletOffset;
        internal AtmosphereAirMoverSettings Settings;
    }
    int nextAirMoverId=1;
    Action beforeScaling, beforeAdmission;
    readonly object engineLock=new();
    readonly object incomingDeltasLock = new(), continuousSourcesLock = new();
    bool oxygenActivated;
    List<OxygenOperation> incomingOxygenOperations;
    sealed class OfferSource { internal int CellIndex; }
    readonly Dictionary<int,OfferSource> continuousSources=new();
    readonly Dictionary<int,float> pendingPointVolumes=new();
    float[] incomingTemperatureDeltas, incomingMoistureDeltas, incomingMistDeltas, incomingMixWeight, incomingMixHeat,
        incomingOxygenDeltas, incomingPressureDeltas, incomingGroundTemperatureDeltas, incomingVelocityXDeltas,
        incomingVelocityZDeltas, incomingExplosionVelocityX, incomingExplosionVelocityZ, incomingExplosionPressureResidue;

    static void CheckReviewOxygenOffers()
    {
        var c=new Cases(false,installOwner:false);
        c.recovery=new NormalRecovery();
        int cell=2510;
        var head=new IntervalOffers { Claimed=true, Generation=c.recovery.Generation, PointCells=[],
            OxygenOperations=[new OxygenOperation(cell,1,0),new OxygenOperation(cell,-1,0)] };
        c.recovery.Inputs.Enqueue(head);
        if (c.ReceivesOffer(cell,true) || !c.ReceivesOffer(cell,false))
            throw new Exception("Claimed oxygen head was not distinguished from pending owner");
        head.Generation++;
        if (!c.ReceivesOffer(cell,true)) throw new Exception("Invalid head ownership was ignored");
        head.Generation--;
        var later=new IntervalOffers { Generation=c.recovery.Generation, PointCells=[],
            OxygenOperations=[new OxygenOperation(cell,1,0),new OxygenOperation(cell,-1,0)] };
        c.recovery.Inputs.Enqueue(later);
        if (!c.ReceivesOffer(cell,true)) throw new Exception("Pending net-zero ordered operations were ignored");
        later.OxygenOperations=null;
        c.incomingOxygenOperations=[new OxygenOperation(cell,0,.5f)];
        if (!c.ReceivesOffer(cell,true)) throw new Exception("Incoming oxygen mix was ignored");
        c.incomingOxygenOperations=null;
        head.Cells.Add((cell,1,0,0,0,0,0));
        if (!c.ReceivesOffer(cell,true)) throw new Exception("Other claimed source guard was relaxed");
        head.Cells.Clear();
        if (c.ReceivesOffer(cell,true)) throw new Exception("Unexpected outstanding source");
        // a door may close on a cell that only receives additive inputs.
        later.Cells.Add((cell,1,.5f,-.01f,0,0,0));
        (later.Velocity=new List<(int,float,float)>()).Add((cell,3,-4));
        later.OxygenOperations=[new OxygenOperation(cell,-.01f,0)];
        c.incomingTemperatureDeltas=new float[c.engine.Size]; c.incomingTemperatureDeltas[cell]=2;
        c.incomingVelocityXDeltas=new float[c.engine.Size]; c.incomingVelocityXDeltas[cell]=1;
        if (!c.ReceivesOffer(cell,true) || c.ReceivesOffer(cell,true,additiveOk:true))
            throw new Exception("Additive inputs did not follow Legacy on a mask change");
        c.incomingTemperatureDeltas[cell]=float.NaN;
        if (!c.ReceivesOffer(cell,true,additiveOk:true)) throw new Exception("Nonfinite additive input was ignored");
        c.incomingTemperatureDeltas=c.incomingVelocityXDeltas=null;
        later.OxygenOperations=[new OxygenOperation(cell,50,.5f)];
        if (!c.ReceivesOffer(cell,true,additiveOk:true)) throw new Exception("Oxygen mix lost its open-cell guard");
        later.OxygenOperations=null;
        later.Cells.Add((cell+1,0,0,0,.5f,0,0));
        if (!c.ReceivesOffer(cell+1,true,additiveOk:true)) throw new Exception("Release lost its open-cell guard");
        later.Cells.Clear(); later.Velocity=null;
        c.incomingMistDeltas=new float[c.engine.Size]; c.incomingMistDeltas[cell]=1;
        if (!c.ReceivesOffer(cell,true,additiveOk:true)) throw new Exception("Incoming mist lost its open-cell guard");
        c.incomingMistDeltas=null;
        if (c.ReceivesOffer(cell,true,additiveOk:true)) throw new Exception("Unexpected outstanding source");
        Console.WriteLine("PASS applied oxygen head versus pending source ownership; additive-only cells may change mask");
    }

    void ActivateRecoveryOxygen()
    {
        if (!System.Threading.Monitor.IsEntered(incomingDeltasLock) || recovery != null || oxygenActivated)
            throw new Exception("First oxygen cut changed owner out of order.");
        oxygenActivated = true;
    }
    static class AtmosphereTuningManager
    {
        public static void ApplyScaledSettings(Settings settings,int interval,int tick)
        {
            settings.ScaledInterval=interval;
            settings.ScaledTick=tick;
        }
    }
    void UpdateAirMover(Thing owner,int id,IntVec3 a,IntVec3 b,AtmosphereAirMoverSettings c) =>
        throw new Exception("Unexpected mover update");
    readonly List<RegisteredAirMover> airMovers = [];
    readonly List<AirMoverStep> pendingAirMovers = [];
    readonly List<Cowl> ductCowls = [];
    AirMoverStep[] preparedAirMovers = [];
    internal enum ExperimentalDuctSolverMode { RhsOnly=1 }
    static class AtmosphereOverhaulSettings { internal static int SimulationIntervalTicks=6; internal static bool DuctRecovery=true; }
    internal sealed class Settings
    {
        internal float CompressiblePressure=1f, EnableTemporalPatches=1f;
        internal float TimeStep=.2f;
        internal float PressureAccelerationScale=1f, CompressibleSkyCoupling=1f;
        internal int PatchActivationIntervalTicks=20, ScaledInterval, ScaledTick;
    }
    sealed class TemporalPatchManager { internal bool Active, UseGlobalSubcycling; }
    // only arming is observed here; the rule is tested in AffinePortLayout.
    internal sealed class RecoveryWarmup
    {
        internal int Armed;
        internal void Arm() => Armed++;
        internal string TakeLog() => null;
        internal string State() => Armed>0 ? "armed" : "none";
        internal string Basis() => "default 4 Q";
    }
    // only arming is observed here; the rule is tested in AffinePortLayout.
    internal sealed class RecoveryPressureWarmup
    {
        internal string TakeLog() => null;
        internal string State() => "none";
    }
    // only arming is observed here; the rule is tested in AffinePortLayout.
    internal sealed class RecoveryFlowWarmup
    {
        internal int Armed;
        internal void Arm() => Armed++;
        internal string TakeLog() => null;
        internal string State() => Armed>0 ? "armed" : "none";
    }
    internal partial class LocalAtmosphereEngine
    {
        internal readonly RecoveryWarmup RecoveryWarmup=new();
        internal readonly RecoveryPressureWarmup RecoveryPressureWarmup=new();
        internal readonly RecoveryFlowWarmup RecoveryFlowWarmup=new();
        // stub: counts arming at activation; tests drive the answer.
        internal int PressureWarmupArms;
        internal string PressureWarmupAbove;
        internal string ArmRecoveryPressureWarmup(DuctNetwork net) { PressureWarmupArms++; return PressureWarmupAbove; }
        // stub: the predicate is a read-only scan; tests drive its answer.
        internal string SeedRefusal;
        internal int SeedChecks;
        internal string RecoverySeedRefusal(Settings settings, DuctNetwork net = null) { SeedChecks++; SeedDomainNet = net; return SeedRefusal; }
        internal DuctNetwork SeedDomainNet;
        private const int Width=250, Height=250, GridSize=Width*Height;
        internal int Size => GridSize;
        internal readonly float[] ObstacleMask=Enumerable.Repeat(1f,GridSize).ToArray();
        internal sealed class TestGrid { internal float[] Read=new float[GridSize]; }
        // Detached geometry probes: the real preflight and row predicate are
        // source-linked. Geometry construction is deliberately a tripwire.
        bool airMoverConnectivityDirty=true, ChokeOn, chokeAny;
        int enclosureStamp, airMoverConnectivityStamp, geometryCalls;
        int[] enclosureOf, enclosureCells=[], boundaryNeighbour=[], aggregateCells=[], aggregateOf=[], aggregateStart=[];
        List<int> enclosureCount=[], enclosureStart=[], enclosureBoundaryCount=[], enclosureBoundaryStart=[];
        bool[] enclosureHole=[];
        float[] chokeX, chokeZ, chokeSky;
        readonly float[] RoofMask=new float[GridSize], FaceOpenX=new float[GridSize], FaceOpenZ=new float[GridSize];
        sealed class TestVents { internal int Count; internal bool[] AxisX; internal int[] Face; internal float[] Conductance; }
        TestVents Vents;
        void BuildEnclosureGeometry() { geometryCalls++; throw new InvalidOperationException("geometry reached"); }
        bool BoundedReachesEdge(int c) => throw new Exception("Unexpected geometry walk");
        bool CoupledCoarseInterior(int c) => false;
        float CompressibleStorageCoefficient(float dt,float h) => 1f;
        void FaceOf(int c,int d,out int neighbour,out int face,out bool axisX)
        {
            axisX=d<2;
            neighbour=c+(d==0?-1:d==1?1:d==2?-Width:Width);
            face=d==0||d==2?neighbour:c;
        }
        internal void CheckReviewSupport()
        {
            var graph=new DuctNetwork {
                Grilles=[(1,2510,2510,true,false),(2,2511,2511,true,false)],
                GrilleKey=[0,0], GrilleComponent=[0,0]
            };
            Admission.DeviceCommands Commands(float a,float b) => new([],[],[1,2],[a,b]);
            var settings=new Settings();
            ReviewSupportBudget(graph,MapKind.GeneralDuct,settings,Commands(0,0));
            graph.GrilleKey[0]=graph.GrilleComponent[0]=-1;
            ReviewSupportBudget(graph,MapKind.GeneralDuct,settings,Commands(1,0));
            graph.GrilleKey[0]=graph.GrilleComponent[0]=0;
            ObstacleMask[2510]=0f;
            ReviewSupportBudget(graph,MapKind.GeneralDuct,settings,Commands(1,0));
            // Even a zero-coupling graph must validate all receiver identities.
            graph.GrilleKey[0]=99;
            try { ReviewSupportBudget(graph,MapKind.GeneralDuct,settings,Commands(0,0)); throw new Exception("Invalid receiver accepted"); }
            catch (InvalidOperationException e) when(e.Message.Contains("grille key")) {}
            graph.GrilleKey[0]=0;
            ObstacleMask[2510]=1f;
            if (geometryCalls!=0) throw new Exception("Zero coupling reached coarse geometry");
            try { ReviewSupportBudget(graph,MapKind.GeneralDuct,settings,Commands(1,0)); throw new Exception("Open cut skipped geometry"); }
            catch (InvalidOperationException e) when(e.Message=="geometry reached") {}
            if (geometryCalls!=1) throw new Exception("Active support check was not reached");
            FaceOpenX[2510]=1f;
            if (!BoundedInteriorRowCovered(graph,2510,.1f,.1f,false,new[]{true,false}) ||
                BoundedInteriorRowCovered(graph,2510,.1f,.1f,false,new[]{false,false}) ||
                !BoundedInteriorRowCovered(graph,2510,.1f,.1f,false,new[]{false,true}) ||
                BoundedInteriorRowCovered(graph,2510,1f,1f,false,new[]{false,true}))
                throw new Exception("Shut port or neighbour coverage differs from the worker rule");
            Console.WriteLine("PASS general zero-coupling and active-only row coverage");
        }
        internal readonly TestGrid Temperature=new(), Moisture=new(), Oxygen=new();

        internal enum AffineBackend { Existing, BoundedInterior }
        internal record AffineDispatch(MapKind MapOwner,DuctNetwork Graph,AffineBackend Backend,
            Admission.TopologyReason Reason,Admission.PoweredCommand Powered,
            GuardedPortBlock.SeedPolicy SeedPolicy,int IsolatedSeedPa,double ScratchLimitQ,double RecordLimitQ)
        {
            internal Admission.DeviceCommands GeneralCommands { get; init; }
            internal bool[] GeneralOpen { get; init; }
            internal bool IndependentPassive => true;
            internal bool FanCandidate => Reason==Admission.TopologyReason.FanCandidate;
            internal bool SkyCandidate => Reason==Admission.TopologyReason.SkyCandidate;
            internal bool JetCandidate => Reason==Admission.TopologyReason.JetCandidate;
        }
        internal Dispatch Captured;
        internal int ScheduleChecks, Captures, Bindings;
        internal bool ProductionAffineScheduleEligible(Settings settings) { ScheduleChecks++;return true; }
        internal Dispatch CaptureIndependentPassiveDispatch(Admission.TopologyDecision decision,int mode,double pressure,
            double scratch,double record,GuardedPortBlock.SeedPolicy seed,AffineBackend backend,MapKind owner,int seedPa)
        {
            Captures++;
            return Captured=new Dispatch(owner,null,backend,decision.Reason,decision.Powered,seed,seedPa,scratch,record);
        }
        internal Dispatch BindIndependentPassiveGraph(Dispatch dispatch,Admission.TopologyDecision decision,DuctNetwork graph)
        {
            Bindings++;
            return dispatch with { Graph=graph };
        }
        internal Dispatch CaptureGeneralDuctDispatch(DuctNetwork graph, Admission.DeviceCommands commands)
        {
            Captures++; Bindings++;
            bool fan=graph.Fans.Length!=0;
            return Captured=new Dispatch(MapKind.GeneralDuct,graph,AffineBackend.BoundedInterior,
                fan?Admission.TopologyReason.FanCandidate:Admission.TopologyReason.PassiveCandidate,default,
                GuardedPortBlock.SeedPolicy.WorkingOnly,0,fan?40:20,fan?4:6) { GeneralCommands=commands,
                    GeneralOpen=GeneralSubset(graph,commands) };
        }
        bool[] GeneralSubset(DuctNetwork graph,Admission.DeviceCommands commands) =>
            graph.Grilles.Select((g,i)=>GeneralPortSelected(graph,commands,i)).ToArray();
        internal bool GeneralPortsMatch(Dispatch dispatch) => dispatch.GeneralOpen.SequenceEqual(GeneralSubset(dispatch.Graph,dispatch.GeneralCommands));
        internal void ValidateAffineDispatch(Dispatch dispatch) {}
        internal Action<DuctNetwork,MapKind> SupportBudget = (_,_) => throw new Exception("Unexpected support budget check");
        internal void RequireBoundedSupportBudget(DuctNetwork net, MapKind kind, Settings settings,
            Admission.DeviceCommands generalCommands=null)
        {
            RequireBoundedReceiverCells(net,kind==MapKind.GeneralDuct);
            if (kind==MapKind.GeneralDuct && (generalCommands==null || !generalCommands.MatchesDevices(
                net.Fans.Select(f=>f.Id).ToArray(),net.Grilles.Select(g=>g.Id).ToArray())))
                throw new Exception("Missing general support commands");
            SupportBudget(net,kind);
        }
    }
    record BoundedDuctCycle(DuctNetwork Graph);
    sealed class GasManager
    {
        internal DuctNetwork Ducts;
        internal bool HasPendingDuctGas;
        internal Task PendingGasTask;
        internal void NotifyMapDataDirty() {}
        internal void RequireBoundedCheckpointSpecies(DuctNetwork net) {}
    }
    sealed class DuctDeliveries(int map,int width,int height)
    {
        internal void AcceptGeneralDeviceEdit(int owner,DuctNetwork old,DuctNetwork next,bool settled,bool previewOnly=false)
        {
            if (owner!=map || width!=250 || height!=250) throw new InvalidOperationException();
            next.AcceptBoundedMigrationFrom(old,settled,previewOnly);
        }
    }
    DuctDeliveries boundedDeliveryLedger;
    Cowl[] ductCowlComps=[];
    DuctNetwork BuildRegisteredDuctGraph(out CompVentGrille[] grilles,out Fan[] fans,out Cowl[] cowls,bool general=false)
    {
        if (!general) throw new InvalidOperationException();
        grilles=ductGrilles.ToArray(); fans=ductFans.ToArray(); cowls=ductCowls.ToArray();
        int Cell(IntVec3 p)=>p.z*250+p.x;
        bool empty=ductNodes.Count==0;
        return new DuctNetwork { NodeCount=ductNodes.Count, ComponentCount=empty?0:2,
            KeyComponent=empty?Array.Empty<int>():new[]{0},
            Grilles=grilles.Select(g=>(g.parent.thingIDNumber,Cell(g.parent.Position),Cell(g.DuctCell),g.Props.floor,g.UsesHiddenGrid)).ToArray(),
            Fans=fans.Select(f=>(f.parent.thingIDNumber,Cell(f.parent.Position),f.parent.Rotation.FacingCell.x,f.parent.Rotation.FacingCell.z,f.UsesHiddenGrid)).ToArray(),
            GrilleKey=Enumerable.Repeat(empty?-1:0,grilles.Length).ToArray(),
            GrilleComponent=Enumerable.Repeat(empty?-1:0,grilles.Length).ToArray(),
            FanChain=Enumerable.Repeat(-1,fans.Length).ToArray(),FanSign=Enumerable.Repeat(1,fans.Length).ToArray() };
    }
    BoundedDuctCycle boundedDuctCycle;
    readonly Map map;
    DuctNetwork ductNetwork = new(), preparedDucts;
    bool ductIndexDirty;
    int overlayDirty;
    void SetOverlayDrawersDirty() => overlayDirty++;
    LocalAtmosphereEngine editPreview;
    int maskPublications;
    void RefreshRecoveryMap(bool collecting)
    {
        if (editPreview==null) throw new Exception("Unexpected mask refresh in pipe-only test");
        Action publish=null;
        if (recoveryConnectionDirty)
        {
            if (collecting) PreflightCollectingConnectionEdit(editPreview);
            else publish=StageRecoveryConnectionEdit(editPreview,true);
        }
        Array.Copy(editPreview.ObstacleMask,engine.ObstacleMask,engine.Size);
        masksDirty=false;
        recovery.Generation++;
        foreach(var cut in recovery.Inputs) cut.Generation=recovery.Generation;
        maskPublications++;
        publish?.Invoke();
    }
    int OpenSampleCell(int cell,LocalAtmosphereEngine geometry=null)
    {
        geometry=geometry??engine;
        if (geometry.ObstacleMask[cell]>0f) return cell;
        return geometry.ObstacleMask[cell+1]>0f?cell+1:-1;
    }
    CompVentGrille[] ductGrilleComps;
    Fan[] ductFanComps;
    readonly List<CompVentGrille> ductGrilles;
    readonly List<Fan> ductFans;
    readonly List<Node> ductNodes;
    readonly Settings settings=new();
    readonly TemporalPatchManager temporalPatchManager=new();
    readonly LocalAtmosphereEngine engine=new();
    readonly GasManager gasManager=new();
    bool ductTopologyDirty=false, masksDirty, recoveryLoadPending;
    Exception ordinaryCycleFailure;
    Task simulationTask, patchSimulationTask;
    Action callback;
    int drains;
    int firstRecoveryInputChecks;
    Action<int,int> beforeFirstRecoveryInputs;
    Func<string> pendingConstruction;
    string PendingUnsupportedConstruction() => pendingConstruction?.Invoke();

    bool SettledPartialInputs(bool general=false) => ordinaryCycleFailure == null &&
        !boundedLaunchActive && !masksDirty && !ductTopologyDirty && !explosionSimulationRequested &&
        !temporalPatchManager.Active && !temporalPatchManager.UseGlobalSubcycling &&
        simulationTask == null && patchSimulationTask == null && gasManager.PendingGasTask == null &&
        !gasManager.HasPendingDuctGas && !pauseHasMoverTransfers && completedAirMoverTransfers.Count == 0 &&
        CurrentBoundedDomain(general) == (general?MapKind.GeneralDuct:MapKind.FullFan);

    void RequireFirstRecoveryInputs(int origin, int tick)
    {
        firstRecoveryInputChecks++;
        if (!System.Threading.Monitor.IsEntered(continuousSourcesLock) ||
            !System.Threading.Monitor.IsEntered(incomingDeltasLock) || recovery != null || boundedDuctCycle != null || drains != 0 ||
            origin < 0 || tick - origin != PartialInterval)
            throw new InvalidOperationException("First recovery inputs were requested after ownership changed.");
        beforeFirstRecoveryInputs?.Invoke(origin, tick);
    }

    void RequireFreshRecoverySave(int tick,bool general=false)
    {
        if (tick != Find.TickManager.TicksGame || !SettledPartialInputs(general) ||
            ductNetwork.Fans.Any(f => f.Hidden) || ductNetwork.Grilles.Any(g => g.Hidden))
            throw new InvalidOperationException("Fresh recovery cannot be represented by the pinned map checkpoint.");
    }
    void RaiseStepPreparing(int tick) => callback?.Invoke();
    void RebuildDuctNetwork() => throw new Exception("Unexpected graph rebuild");
    Cases(bool fan,bool stopped=false,bool installOwner=true,int passiveGrilles=2)
    {
        map=new Map(this);
        gasManager.Ducts=ductNetwork;
        ductFanComps=fan ? [new Fan(new Thing(map,7)) { EffectiveSpeed=stopped?0f:1f }] : [];
        ductNetwork.Fans=fan ? [(7,257,1,0,false)] : [];
        ductGrilleComps=Enumerable.Range(1,fan?4:passiveGrilles)
            .Select(i=>new CompVentGrille(new Thing(map,i) { Position=new(3*i,5) })).ToArray();
        int Cell(IntVec3 position) => position.z*ductNetwork.Width+position.x;
        ductNetwork.Grilles=ductGrilleComps.Select(g=>(g.parent.thingIDNumber,Cell(g.parent.Position),
            Cell(g.DuctCell),g.Props.floor,g.UsesHiddenGrid)).ToArray();
        ductNetwork.GrilleKey=new int[ductGrilleComps.Length];
        ductNetwork.GrilleComponent=new int[ductGrilleComps.Length];
        ductNetwork.FanChain=fan?[0]:[];
        ductNetwork.FanSign=fan?[1]:[];
        ductNetwork.ChainCount=fan?1:0;
        ductGrilles=ductGrilleComps.ToList();
        ductFans=ductFanComps.ToList();
        ductNodes=ductGrilles.Select(g=>new Node(g.parent)).Concat(ductFans.Select(f=>new Node(f.parent))).ToList();
        ductNetwork.NodeCount=ductNodes.Count;
        if(installOwner)OptInBoundedMap(stopped?MapKind.StoppedFan:fan?MapKind.FullFan:MapKind.PassivePair);
    }

    void Check(bool inactive)
    {
        if(inactive)foreach(var item in ductGrilles)item.EffectiveOpening=0f;
        var dispatch=Select(out var inactiveGraph,inactive);
        void Rejected(Action act)
        {
            try { act(); }
            catch (InvalidOperationException) { return; }
            throw new Exception($"Missing rejection at interval {AtmosphereOverhaulSettings.SimulationIntervalTicks}, tick {Find.TickManager.TicksGame}, drains {drains}, reserved {boundedDuctCycle!=null}");
        }
        void Late(Action change,Action reset)
        {
            int called=0;
            callback=()=>{ called++; Rejected(RequireOrdinarySaveEntry); change(); };
            Rejected(()=>Prepare(dispatch,inactive,inactiveGraph));
            if (called!=1 || drains!=0 || boundedLaunchActive || boundedDuctCycle!=null)
                throw new Exception("Source drain or owner mutation");
            reset();
            RequireOrdinarySaveEntry();
        }
        var jet = new CompPairedJet { parent=new Thing(map,9) };
        var other = new CompPairedJet { parent=new Thing(map,10) };
        Late(()=>{ jet.PostSpawnSetup(false); other.PostSpawnSetup(true); jet.PostDeSpawn(map); },
             ()=>other.PostDeSpawn(map));
        foreach (int open in new[]{0,1})
        {
            Late(()=>ductCowls.Add(new Cowl(jet.parent,open!=0)), ductCowls.Clear);
            Late(()=>ductNetwork.Skies=[new(open)], ()=>ductNetwork.Skies=[]);
            Late(()=>RegisterAirMover(jet.parent,"nozzle",new(1,2),new(1,3),new(open)),airMovers.Clear);
        }
        Late(()=>pendingAirMovers.Add(new(new(0))),pendingAirMovers.Clear);
        Late(()=>preparedAirMovers=[new(new(0))],()=>preparedAirMovers=[]);
        var kind=boundedMapKind;
        Late(()=>boundedMapKind=MapKind.Off,()=>boundedMapKind=kind);

        callback=()=>throw new Exception("Stale launch reached callback");
        // A transient change at scaling can be gone by the first launch check.
        beforeScaling=()=>AtmosphereOverhaulSettings.SimulationIntervalTicks=12;
        beforeAdmission=()=>AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        Rejected(()=>Prepare(dispatch,inactive,inactiveGraph));
        beforeScaling=()=>Find.TickManager.TicksGame=7;
        beforeAdmission=()=>Find.TickManager.TicksGame=6;
        Rejected(()=>Prepare(dispatch,inactive,inactiveGraph));
        beforeScaling=null;
        beforeAdmission=()=>AtmosphereOverhaulSettings.SimulationIntervalTicks=12;
        Rejected(()=>Prepare(dispatch,inactive,inactiveGraph));
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        beforeAdmission=()=>Find.TickManager.TicksGame=7;
        Rejected(()=>Prepare(dispatch,inactive,inactiveGraph));
        Find.TickManager.TicksGame=6;
        beforeAdmission=null;
        foreach (int changed in new[]{3,12})
            Late(()=>AtmosphereOverhaulSettings.SimulationIntervalTicks=changed,()=>AtmosphereOverhaulSettings.SimulationIntervalTicks=6);
        Late(()=>Find.TickManager.TicksGame=7,()=>Find.TickManager.TicksGame=6);
        Late(()=>settings.PatchActivationIntervalTicks=6,()=>settings.PatchActivationIntervalTicks=20);
        Late(()=>temporalPatchManager.Active=true,()=>temporalPatchManager.Active=false);
        Late(()=>temporalPatchManager.UseGlobalSubcycling=true,()=>temporalPatchManager.UseGlobalSubcycling=false);
        Late(()=>simulationTask=Task.CompletedTask,()=>simulationTask=null);
        Late(()=>patchSimulationTask=Task.CompletedTask,()=>patchSimulationTask=null);
        Late(()=>ordinaryCycleFailure=new Exception(),()=>ordinaryCycleFailure=null);
        Late(()=>gasManager.HasPendingDuctGas=true,()=>gasManager.HasPendingDuctGas=false);
        var grid=map.gasGrid;
        Late(()=>map.gasGrid=new object(),()=>map.gasGrid=grid);
        Late(()=>map.uniqueID++,()=>map.uniqueID--);
        Late(()=>boundedMapGraph=null,()=>boundedMapGraph=ductNetwork);
        if (!inactive) Late(MarkCachedMapDataDirty,()=>masksDirty=false);
        var otherMap=new Map(this);
        var grille=ductGrilleComps[0];
        var receiver=grille.parent;
        var receiverPosition=receiver.Position;
        Late(()=>receiver.thingIDNumber++,()=>receiver.thingIDNumber--);
        Late(()=>receiver.Position=new(receiverPosition.x,receiverPosition.z+1),()=>receiver.Position=receiverPosition);
        Late(()=>receiver.Spawned=false,()=>receiver.Spawned=true);
        Late(()=>receiver.Map=otherMap,()=>receiver.Map=map);
        Late(()=>ductGrilleComps[0]=null,()=>ductGrilleComps[0]=grille);
        Late(()=>grille.Props.floor=false,()=>grille.Props.floor=true);
        Late(()=>grille.UsesHiddenGrid=true,()=>grille.UsesHiddenGrid=false);
        var lastGrille=ductGrilleComps[ductGrilleComps.Length-1];
        Late(()=>lastGrille.DuctCell=new(lastGrille.parent.Position.x,2),()=>lastGrille.DuctCell=lastGrille.parent.Position);
        if(ductFanComps.Length!=0)
        {
            var fan=ductFanComps[0];
            var device=fan.parent;
            Late(()=>ductFanComps[0]=null,()=>ductFanComps[0]=fan);
            Late(()=>device.thingIDNumber++,()=>device.thingIDNumber--);
            Late(()=>device.Position=new(7,2),()=>device.Position=new(7,1));
            Late(()=>device.Rotation=new(new(0,1)),()=>device.Rotation=new(new(1,0)));
            Late(()=>fan.UsesHiddenGrid=true,()=>fan.UsesHiddenGrid=false);
            Late(()=>device.Spawned=false,()=>device.Spawned=true);
            Late(()=>device.Map=otherMap,()=>device.Map=map);
            Late(()=>fan.EffectiveSpeed=0f,()=>fan.EffectiveSpeed=1f);
            Late(()=>grille.EffectiveOpening=0f,()=>grille.EffectiveOpening=1f);
        }
        else if(inactive) Late(()=>grille.EffectiveOpening=1f,()=>grille.EffectiveOpening=0f);
        jet.PostSpawnSetup(true);
        callback=()=>throw new Exception("Unsupported map reached callback");
        Rejected(()=>Prepare(dispatch,inactive,inactiveGraph));
        jet.PostDeSpawn(map);
        CheckSupportBudget(dispatch,inactive,inactiveGraph);
    }

    void CheckInFlightEdit()
    {
        // Hardware is pinned, while the next command and door mask can
        // change before the old worker is collected.
        ductFanComps[0].EffectiveSpeed=1;
        CheckSupportBudget(Select(out _),false);
        ductFanComps[0].EffectiveSpeed=0;
        ductGrilleComps[0].EffectiveOpening=0;
        masksDirty=true;
        if(!BoundedReceiversIntact())throw new Exception("Pending command redirected a finished step");
        var grid=map.gasGrid;
        map.gasGrid=new object();
        if(BoundedReceiversIntact())throw new Exception("Replaced grid accepted a finished step");
        map.gasGrid=grid;
        map.uniqueID++;
        if(BoundedReceiversIntact())throw new Exception("Changed map accepted a finished step");
        map.uniqueID--;
        ductGrilleComps[0].parent.Position=new(2,1);
        if(BoundedReceiversIntact())throw new Exception("Moved grille accepted a finished step");
    }

    void CheckStoppedFan()
    {
        var dispatch=Select(out _);
        var fan=ductFanComps[0];
        var grille=ductGrilleComps[0];
        void Late(Action change,Action reset)
        {
            int calls=0;
            callback=()=>{ calls++; change(); };
            try
            {
                Prepare(dispatch,false);
                throw new Exception("Invalid stopped fan reached source drain");
            }
            catch (InvalidOperationException)
            {
                if (calls!=1 || drains!=0 || boundedLaunchActive || boundedDuctCycle!=null)
                    throw new Exception("Stopped fan owner or sources changed");
            }
            finally { reset(); }
        }
        ductNetwork.ComponentCount=2;
        if (BoundedMapReady()) throw new Exception("Unverified split admitted");
        ductNetwork.StoppedComponents=2;
        if (!BoundedMapReady()) throw new Exception("Verified split rejected");
        ductNetwork.ComponentCount=3;
        if (!BoundedMapReady()) throw new Exception("Split with detached pipe rejected");
        ductNetwork.StoppedComponents=1;
        if (!BoundedMapReady()) throw new Exception("Connected owner with detached pipes rejected");
        fan.EffectiveSpeed=1f;
        if (BoundedMapReady()) throw new Exception("Powered detached graph admitted");
        fan.EffectiveSpeed=0f;
        ductNetwork.StoppedComponents=0;
        ductNetwork.ComponentCount=1;
        Late(()=>fan.EffectiveSpeed=1f,()=>fan.EffectiveSpeed=0f);
        Late(()=>ductNetwork.HasFanMomentum=true,()=>ductNetwork.HasFanMomentum=false);
        Late(()=>grille.EffectiveOpening=0f,()=>grille.EffectiveOpening=1f);
        Late(()=>fan.parent.thingIDNumber++,()=>fan.parent.thingIDNumber--);
        Late(()=>fan.parent.Rotation=new(new(0,1)),()=>fan.parent.Rotation=new(new(1,0)));
        Late(()=>masksDirty=true,()=>masksDirty=false);
        CheckSupportBudget(dispatch,false);
    }

    void CheckSupportBudget(Dispatch dispatch,bool inactive,DuctNetwork inactiveGraph=null)
    {
        bool expectsBudget=dispatch!=null && dispatch.MapOwner!=MapKind.Off;
        var rejection=new InvalidOperationException("Test support budget rejection");
        bool reject=true;
        int checksAtEntry=engine.ScheduleChecks, budgetCalls=0, callbackCalls=0;
        callback=()=>callbackCalls++;
        engine.SupportBudget=(graph,owner)=>
        {
            budgetCalls++;
            if (!expectsBudget || callbackCalls!=budgetCalls || engine.ScheduleChecks-checksAtEntry!=budgetCalls ||
                graph!=ductNetwork || owner!=dispatch.MapOwner || !boundedLaunchActive || boundedDuctCycle!=null || drains!=0)
                throw new Exception("Support budget checked outside the selected pre-drain boundary");
            if (reject) throw rejection;
        };
        if (expectsBudget)
        {
            try
            {
                Prepare(dispatch,inactive,inactiveGraph);
                throw new Exception("Support budget rejection reached source drain");
            }
            catch (InvalidOperationException failure) when (ReferenceEquals(failure,rejection))
            {
                if (budgetCalls!=1 || drains!=0 || boundedLaunchActive || boundedDuctCycle!=null)
                    throw new Exception("Support budget rejection changed sources or cycle owner");
            }
        }

        reject=false;
        Prepare(dispatch,inactive,inactiveGraph);
        if (settings.ScaledInterval!=AtmosphereOverhaulSettings.SimulationIntervalTicks || settings.ScaledTick!=Find.TickManager.TicksGame)
            throw new Exception("Accepted launch differs from settings call");
        if (budgetCalls!=(expectsBudget?2:0) || drains!=1 ||
            (inactive ? boundedDuctCycle!=null : boundedDuctCycle?.Graph!=ductNetwork))
            throw new Exception("Clean launch did not preserve its source and support ownership");
    }

    void CheckDetached()
    {
        Dispatch dispatch=null;
        if(!TrySelectAffineLaunch(AffineRequest.Bounded(false,false),ref dispatch,out bool inactive,out _,out _,out _) ||
            inactive || dispatch.MapOwner!=MapKind.Off || dispatch.SeedPolicy!=GuardedPortBlock.SeedPolicy.WorkingOnly)
            throw new Exception("Detached candidate changed");
        CheckSupportBudget(dispatch,false);
    }

    void CheckReceiverPreflight(bool closeReceiver=false)
    {
        int g=ductNetwork.Grilles.Length-1, port=ductNetwork.Grilles[g].Port;
        if(closeReceiver) ductGrilleComps[g].EffectiveOpening=0f;
        var dispatch=Select(out _);
        engine.SupportBudget=(_,_)=>{};
        int callbacks=0;
        callback=()=>{ callbacks++; engine.ObstacleMask[port]=float.NaN; };
        try
        {
            Prepare(dispatch,false);
            throw new Exception("Blocked receiver reached the source drain");
        }
        catch(InvalidOperationException failure) when(failure.Message=="Missing or blocked bounded gas receiver cell.")
        {
            if(callbacks!=1 || drains!=0 || boundedLaunchActive || boundedDuctCycle!=null)
                throw new Exception("Receiver refusal changed source or cycle ownership");
        }
        callback=null;
        engine.ObstacleMask[port]=1f;
        Prepare(dispatch,false);
        if(drains!=1 || boundedDuctCycle?.Graph!=ductNetwork)
            throw new Exception("Valid receiver did not reach the source drain once");
    }

    static void CheckInactiveReceiver()
    {
        var idle=new Cases(false);
        foreach(var grille in idle.ductGrilles) grille.EffectiveOpening=0f;
        idle.engine.ObstacleMask[idle.ductNetwork.Grilles[1].Port]=0f;
        var dispatch=idle.Select(out var graph,expectedInactive:true);
        idle.Prepare(dispatch,true,graph);
        if(idle.drains!=1 || idle.boundedDuctCycle!=null)
            throw new Exception("Inactive no-coupling selection changed");
    }

    Dispatch Select(out DuctNetwork inactiveGraph,bool expectedInactive=false)
    {
        var trace=new List<(string Stage,Admission.TopologyDecision Decision)>();
        var reason=expectedInactive?Admission.TopologyReason.NoCoupling:
            boundedMapKind==MapKind.PassivePair?Admission.TopologyReason.PassiveCandidate:Admission.TopologyReason.FanCandidate;
        var route=expectedInactive?Admission.Route.ExistingSelection:Admission.Route.AffineCandidate;
        Dispatch dispatch=null;
        if(!SelectBoundedMap(ref dispatch,out bool inactive,out inactiveGraph,out var final,out string stage,
            (at,decision)=>trace.Add((at,decision))) || inactive!=expectedInactive || stage!="graph" || final.Reason!=reason ||
            !trace.Select(item=>item.Stage).SequenceEqual(new[]{"registry","graph"}) ||
            trace.Any(item=>item.Decision.SelectedRoute!=route || item.Decision.Reason!=reason))
            throw new Exception("Registry and graph did not agree on the selected route");
        if(expectedInactive)
        {
            if(dispatch!=null || inactiveGraph!=ductNetwork)throw new Exception("Inactive selection acquired affine authority");
        }
        else
        {
            if(dispatch?.Graph!=ductNetwork || inactiveGraph!=null || dispatch.MapOwner!=boundedMapKind ||
                dispatch.Backend!=LocalAtmosphereEngine.AffineBackend.BoundedInterior ||
                dispatch.SeedPolicy!=GuardedPortBlock.SeedPolicy.WorkingOnly || dispatch.IsolatedSeedPa!=0 ||
                !dispatch.Powered.Matches(trace[0].Decision.Powered) || !dispatch.Powered.Matches(trace[1].Decision.Powered))
                throw new Exception("Affine dispatch lost the independent map binding");
        }
        return dispatch;
    }

    void CheckSettledOptIn(MapKind expected,bool inactive=false)
    {
        if(inactive)foreach(var grille in ductGrilles)grille.EffectiveOpening=0f;
        int budgetCalls=0;
        engine.SupportBudget=(graph,owner)=>
        {
            budgetCalls++;
            if(inactive || graph!=ductNetwork || owner!=expected || boundedMapGraph!=null || boundedDuctCycle!=null ||
                drains!=0 || engine.Captures!=1 || engine.Bindings!=1 || engine.ScheduleChecks!=3 ||
                engine.Captured.IsolatedSeedPa!=0 ||
                engine.Captured.SeedPolicy!=GuardedPortBlock.SeedPolicy.WorkingOnly)
                throw new Exception("Opt-in budget did not use the settled independent selection");
        };
        OptInSettledMap();
        if(boundedMapKind!=expected || boundedMapGraph!=ductNetwork || budgetCalls!=(inactive?0:1) ||
            engine.Captures!=(inactive?0:1) || engine.Bindings!=(inactive?0:1))
            throw new Exception("Incorrect settled opt-in ownership");
        var dispatch=Select(out var inactiveGraph,inactive);
        if(!inactive && (dispatch.Powered.Active!=(expected==MapKind.FullFan) ||
            dispatch.Powered.Target!=(expected==MapKind.FullFan?1f:0f)))
            throw new Exception("Opt-in inferred a different fan command");
        CheckSupportBudget(dispatch,inactive,inactiveGraph);
    }

    void RejectOptIn(string reason,int captures=0)
    {
        try
        {
            OptInSettledMap();
            throw new Exception("Invalid map opted in");
        }
        catch(InvalidOperationException failure) when(failure.Message.Contains(reason))
        {
            if(boundedMapKind!=MapKind.Off || boundedMapGraph!=null || boundedDuctCycle!=null || drains!=0 ||
                engine.Captures!=captures || engine.Bindings!=0)
                throw new Exception("Rejected opt-in installed an owner or reached sources");
        }
    }

    static void CheckIssuer()
    {
        new Cases(false,installOwner:false).CheckSettledOptIn(MapKind.PassivePair);
        new Cases(false,installOwner:false).CheckSettledOptIn(MapKind.PassivePair,inactive:true);
        new Cases(true,installOwner:false).CheckSettledOptIn(MapKind.FullFan);
        new Cases(true,stopped:true,installOwner:false).CheckSettledOptIn(MapKind.StoppedFan);
        foreach(int ports in new[]{3,4})
            new Cases(false,installOwner:false,passiveGrilles:ports).RejectOptIn("Unsupported bounded hardware");

        foreach(float mode in new[]{0f,-1f,float.NaN,float.PositiveInfinity})
        {
            var disabled=new Cases(false,installOwner:false);
            disabled.settings.CompressiblePressure=mode;
            disabled.RejectOptIn("Unsupported bounded hardware");
        }
        var latent=new Cases(true,installOwner:false);
        latent.settings.PatchActivationIntervalTicks=6;
        latent.RejectOptIn("Unsupported bounded hardware");
        latent.settings.EnableTemporalPatches=0;
        latent.CheckSettledOptIn(MapKind.FullFan);

        var busy=new Cases(false,installOwner:false);
        busy.gasManager.PendingGasTask=Task.CompletedTask;
        busy.RejectOptIn("idle map");
        busy.gasManager.PendingGasTask=null;
        busy.CheckSettledOptIn(MapKind.PassivePair);

        var dirtyDoor=new Cases(true,installOwner:false);
        dirtyDoor.MarkCachedMapDataDirty();
        dirtyDoor.RejectOptIn("idle map");
        dirtyDoor.masksDirty=false;
        dirtyDoor.CheckSettledOptIn(MapKind.FullFan);

        var mismatched=new Cases(true,installOwner:false);
        mismatched.ductGrilles.Reverse();
        mismatched.RejectOptIn("graph",captures:1);

        var moving=new Cases(true,stopped:true,installOwner:false);
        moving.ductNetwork.HasFanMomentum=true;
        moving.RejectOptIn("registry");
    }

    static void CheckRecoveryOrigin()
    {
        static Cases Stopped()
        {
            var c=new Cases(true,stopped:true,installOwner:false);
            c.engine.SupportBudget=(graph,kind)=>
            {
                if(graph!=c.ductNetwork || kind!=MapKind.StoppedFan)
                    throw new Exception("Invalid recovery support preflight");
            };
            c.OptInSettledMap();
            return c;
        }
        static void Reject(Cases c)
        {
            try { c.OptInNormalRecovery(); }
            catch(InvalidOperationException) when(c.recovery==null && c.drains==0) { return; }
            throw new Exception("Unexpected recovery origin or source drain");
        }
        var first=Stopped();
        first.OptInNormalRecovery();
        if(first.recovery.Committed!=0) throw new Exception("First recovery boundary");
        Reject(new Cases(true));
        Find.TickManager.TicksGame=103;
        Reject(Stopped());
        var live=Stopped();
        live.completedSteps=2;
        live.lastSynchronizedSimulationTick=live.lastSimulationLaunchTick=97;
        live.lastCompletedSimulationElapsedGameTicks=6;
        Reject(live);
        live.map.phase=1;
        live.settings.TimeStep=.4f;
        Reject(live);
        live.settings.TimeStep=.2f;
        AtmosphereInterface.RecoveryListeners=true;
        Reject(live);
        AtmosphereInterface.RecoveryListeners=false;
        live.gasManager.HasPendingDuctGas=true;
        Reject(live);
        live.gasManager.HasPendingDuctGas=false;
        live.gasManager.PendingGasTask=Task.CompletedTask;
        Reject(live);
        live.gasManager.PendingGasTask=null;
        live.lastCompletedSimulationElapsedGameTicks=12;
        Reject(live);
        live.lastCompletedSimulationElapsedGameTicks=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Fast;
        Reject(live);
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        live.OptInNormalRecovery();
        var state=live.recovery;
        if(state.Committed!=97 || state.Observed!=97) throw new Exception("Phased recovery origin");
        live.settings.TimeStep=.4f;
        try { live.StageRecoveryDevices(103,true); throw new Exception("Unscaled input reservation"); }
        catch(InvalidOperationException) when(live.admittingSample==null && state.Inputs.Count==0) {}
        live.settings.TimeStep=.2f;
        live.StageRecoveryDevices(103,true);
        // Producer data and worker success stand in for the linked offer tests.
        state.Inputs.Enqueue(new IntervalOffers { End=103, PointCells=[] });
        state.Environment.Enqueue(live.admittingSample);
        live.admittingSample=null;
        state.Observed=103;
        live.boundedDuctCycle=new(live.ductNetwork);
        live.BeginRecovery(103);
        state.Inputs.Peek().Claimed=true;
        live.lastSimulationLaunchTick=103;
        if(live.WorkerDuration()!=6) throw new Exception("Initial duration");
        Find.TickManager.CurTimeSpeed=TimeSpeed.Fast;
        live.CheckTick(104,6,false);
        Find.TickManager.CurTimeSpeed=TimeSpeed.Superfast;
        live.CheckTick(109,6,true);
        try { live.CheckTick(109,12,true); throw new Exception("Changed fixed interval accepted"); }
        catch(InvalidOperationException) {}
        state.Inputs.Enqueue(new IntervalOffers { End=109, PointCells=[] });
        state.Environment.Enqueue(live.ReadRecoveryDevices());
        state.Observed=109;
        Find.TickManager.TicksGame=113;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        live.CheckTick(113,6,false);
        live.gasManager.HasPendingDuctGas=true;
        try { live.SettleRecovery(); throw new Exception("Skipped gas"); }
        catch(InvalidOperationException) when(state.Active && state.Inputs.Count==2 && state.Committed==97) {}
        live.gasManager.HasPendingDuctGas=false;
        live.SettleRecovery();
        live.lastSynchronizedSimulationTick=103;
        live.BeginRecovery(113);
        live.lastSimulationLaunchTick=113;
        state.Inputs.Peek().Claimed=true;
        if(live.WorkerDuration()!=6 || live.pendingSimulationElapsedGameTicks!=6)
            throw new Exception("Launch spacing replaced represented ticks");
        Find.TickManager.TicksGame=114;
        live.SettleRecovery();
        if(state.CompletedAt!=114 || state.Committed!=109 || state.Launch!=113 || state.Inputs.Count!=0 ||
            state.Environment.Count!=0 || state.Active) throw new Exception("Unobserved retirement");
        Find.TickManager.TicksGame=6;
    }

    static void CheckFreshMapRecovery()
    {
        static Cases Fresh(MapKind kind)
        {
            var c = new Cases(true, stopped: kind == MapKind.StoppedFan, installOwner: false);
            if (kind == MapKind.StagedFan) c.ductFanComps[0].EffectiveSpeed = .5f;
            c.engine.SupportBudget = (graph, owner) =>
            {
                if (graph != c.ductNetwork || owner != kind || c.boundedMapGraph != null ||
                    c.recovery != null || c.boundedDuctCycle != null || c.drains != 0 || c.firstRecoveryInputChecks != 0)
                    throw new Exception("Fresh-map support preflight ran after owner installation.");
            };
            return c;
        }

        static void Rejected(Cases c, MapKind kind, int? closeId = null, int expectedInputs = 0)
        {
            try { c.StartMapRecovery(kind, closeId); }
            catch (InvalidOperationException)
            {
                if (c.boundedMapGraph != null || c.recovery != null || c.boundedDuctCycle != null || c.drains != 0 ||
                    c.boundedMapKind != MapKind.Off || c.firstRecoveryInputChecks != expectedInputs || c.oxygenActivated)
                    throw new Exception("Rejected fresh map changed owner or consumed sources.");
                return;
            }
            throw new Exception("Unsupported fresh map entered recovery.");
        }

        foreach (var kind in new[] { MapKind.StoppedFan, MapKind.StagedFan, MapKind.EndpointFan })
        {
            Find.TickManager.TicksGame = 6;
            var c = Fresh(kind);
            int? closeId = kind == MapKind.EndpointFan ? c.ductNetwork.Grilles[0].Id : null;
            c.beforeFirstRecoveryInputs = (origin, tick) =>
            {
                if (origin != 0 || tick != 6 || c.boundedMapGraph != null || c.recovery != null || c.drains != 0)
                    throw new Exception("First input validation followed fresh owner installation.");
            };
            c.StartMapRecovery(kind, closeId);
            if (c.recovery == null || c.recovery.Committed != 0 || c.recovery.Observed != 0 ||
                c.boundedMapKind != kind || c.boundedMapGraph != c.ductNetwork || c.boundedDuctCycle != null ||
                c.drains != 0 || c.firstRecoveryInputChecks != 1 || !c.oxygenActivated || c.boundedCloseGrilleId != closeId)
                throw new Exception("Fresh map did not establish the requested recovery origin and pinned owner.");
            var sample = c.ReadRecoveryDevices();
            var capturedFan = c.ductFanComps[0];
            var capturedGrille = c.ductGrilleComps[0];
            float capturedSpeed = capturedFan.EffectiveSpeed, capturedOpening = capturedGrille.EffectiveOpening;
            capturedFan.EffectiveSpeed = .123f;
            capturedGrille.EffectiveOpening = .25f;
            if (sample.Commands.SpeedFor(capturedFan.parent.thingIDNumber) != capturedSpeed ||
                sample.Commands.OpeningFor(capturedGrille.parent.thingIDNumber) != capturedOpening)
                throw new Exception("Captured cut command follows mutable device registry.");
            capturedFan.EffectiveSpeed = capturedSpeed;
            capturedGrille.EffectiveOpening = capturedOpening;
        }

        Find.TickManager.TicksGame = 6;
        Rejected(Fresh(MapKind.FullFan), MapKind.FullFan);
        Rejected(Fresh(MapKind.StagedFan), MapKind.StagedFan, closeId: 1);
        Rejected(Fresh(MapKind.EndpointFan), MapKind.EndpointFan);

        var clock = Fresh(MapKind.StoppedFan);
        Find.TickManager.TicksGame = 7;
        Rejected(clock, MapKind.StoppedFan);
        Find.TickManager.TicksGame = 6;

        foreach (var invalidate in new Action<Cases>[] {
            c => c.ordinaryCycleFailure = new Exception("failed cycle"),
            c => c.simulationTask = Task.CompletedTask,
            c => c.gasManager.HasPendingDuctGas = true,
            c => c.masksDirty = true,
            c => c.ductTopologyDirty = true,
            c => c.pauseHasMoverTransfers = true
        })
        {
            var c = Fresh(MapKind.StoppedFan);
            invalidate(c);
            Rejected(c, MapKind.StoppedFan);
        }

        var support = Fresh(MapKind.StoppedFan);
        support.engine.SupportBudget = (_, _) => throw new InvalidOperationException("No support budget.");
        Rejected(support, MapKind.StoppedFan);

        var firstInputs = Fresh(MapKind.StoppedFan);
        firstInputs.beforeFirstRecoveryInputs = (_, _) => throw new InvalidOperationException("Input reservation refused.");
        Rejected(firstInputs, MapKind.StoppedFan, expectedInputs: 1);

        var hidden = Fresh(MapKind.StoppedFan);
        hidden.ductNetwork.Fans = [(7, 257, 1, 0, true)];
        hidden.ductFanComps[0].UsesHiddenGrid = true;
        Rejected(hidden, MapKind.StoppedFan);


        var refusedRequest = Fresh(MapKind.StoppedFan);
        refusedRequest.RequestMapRecovery(MapKind.FullFan);
        refusedRequest.ConsumeMapRecoveryRequest();
        if (refusedRequest.requestedRecovery.HasValue || refusedRequest.boundedMapGraph != null ||
            refusedRequest.recovery != null || refusedRequest.boundedDuctCycle != null || refusedRequest.drains != 0)
            throw new Exception("Refused issued request remained armed or changed map state.");

        var issued = Fresh(MapKind.StoppedFan);
        Find.TickManager.TicksGame = 103;
        issued.map.phase = 1;
        issued.completedSteps = 1;
        issued.lastSimulationLaunchTick = issued.lastSynchronizedSimulationTick = 97;
        issued.lastCompletedSimulationElapsedGameTicks = PartialInterval;
        issued.RequestMapRecovery(MapKind.StoppedFan);
        issued.ConsumeMapRecoveryRequest();
        if (issued.requestedRecovery.HasValue || issued.recovery == null || issued.recovery.Committed != 97 ||
            issued.recovery.Observed != 97 || issued.boundedMapGraph != issued.ductNetwork ||
            issued.boundedMapKind != MapKind.StoppedFan || issued.drains != 0)
            throw new Exception("Accepted issued request did not preserve its paid 97-to-103 recovery origin.");
        Find.TickManager.TicksGame = 6;
    }

    static void CheckGeneralActiveOwner()
    {
        Find.TickManager.TicksGame=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        var c=new Cases(false,installOwner:false,passiveGrilles:6);
        c.ductNetwork.ComponentCount=2;
        c.ductNetwork.KeyComponent=new[]{0,1};
        c.ductNetwork.GrilleComponent=new[]{0,0,0,1,1,1};
        c.ductNetwork.GrilleKey=(int[])c.ductNetwork.GrilleComponent.Clone();
        c.ductGrilleComps[0].EffectiveOpening=.5f;
        c.engine.SupportBudget=(graph,kind)=>{
            if(graph!=c.ductNetwork || kind!=MapKind.GeneralDuct)throw new Exception("Wrong general preflight owner");
        };
        c.StartMapRecovery(MapKind.GeneralDuct,null);
        if (c.boundedMapKind!=MapKind.GeneralDuct || c.recovery==null || c.firstRecoveryInputChecks!=1 || !c.oxygenActivated)
            throw new Exception("General fresh map did not publish one owner");
        c.StageRecoveryDevices(6,true);
        Dispatch dispatch=null;
        if (!c.SelectBoundedMap(ref dispatch,out bool inactive,out _,out _,out _) || inactive ||
            dispatch.GeneralCommands.OpeningFor(c.ductNetwork.Grilles[0].Id)!=.5f || !c.MatchesIndependentGraph(dispatch))
            throw new Exception("General active selection lost graph or sealed commands");
        c.ductGrilleComps[0].EffectiveOpening=.75f;
        if (!c.MatchesIndependentGraph(dispatch)) throw new Exception("A later command rewrote a sealed cut");
        foreach(bool fan in new[]{false,true})
        {
            var closed=new Cases(fan,installOwner:false,passiveGrilles:6);
            foreach(var g in closed.ductGrilleComps) g.EffectiveOpening=.001f;
            closed.engine.SupportBudget=(graph,kind)=>{
                if(graph!=closed.ductNetwork || kind!=MapKind.GeneralDuct)throw new Exception("Wrong closed preflight owner");
            };
            closed.StartMapRecovery(MapKind.GeneralDuct,null);
            closed.StageRecoveryDevices(6,true);
            Dispatch shut=null;
            if (!closed.SelectBoundedMap(ref shut,out bool detached,out _,out _,out _) || detached ||
                shut==null || shut.GeneralCommands.HasActiveGrille || !closed.MatchesIndependentGraph(shut) ||
                closed.recovery==null || closed.boundedMapGraph!=closed.ductNetwork || !closed.oxygenActivated || closed.drains!=0)
                throw new Exception("All-closed general cut lost bounded ownership");
            // Reopening the live device cannot rewrite an already sealed cut.
            closed.ductGrilleComps[0].EffectiveOpening=.25f;
            if (!closed.MatchesIndependentGraph(shut) || shut.GeneralCommands.HasActiveGrille)
                throw new Exception("Reopened device changed sealed closed cut");
            // No active/inactive fallback dispatch; the next sealed command is
            // sampled normally while the existing graph and recovery remain.
            closed.admittingSample=closed.ReadRecoveryDevices();
            Dispatch reopened=null;
            if (!closed.SelectBoundedMap(ref reopened,out detached,out _,out _,out _) || detached ||
                !reopened.GeneralCommands.HasActiveGrille || closed.MatchesIndependentGraph(shut) ||
                !closed.MatchesIndependentGraph(reopened)) throw new Exception("Reopen did not bind new command");
        }
        foreach (int count in new[]{0,2})
        {
            var waiting=new Cases(false,installOwner:false,passiveGrilles:count);
            if (count==0)
            {
                waiting.ductNodes.Add(new Node(new Thing(waiting.map,90)));
                waiting.ductNetwork.NodeCount=1;
            }
            else
            {
                Array.Fill(waiting.ductNetwork.GrilleKey,-1);
                Array.Fill(waiting.ductNetwork.GrilleComponent,-1);
            }
            waiting.engine.SupportBudget=(_,_)=>{};
            waiting.StartMapRecovery(MapKind.GeneralDuct,null);
            waiting.StageRecoveryDevices(6,true);
            Dispatch admitted=null;
            if (!waiting.SelectBoundedMap(ref admitted,out bool inactiveWaiting,out _,out _,out _) || inactiveWaiting ||
                admitted.Graph!=waiting.ductNetwork || admitted.GeneralCommands.HasActiveGrille!=(count>0) ||
                !waiting.MatchesIndependentGraph(admitted)) throw new Exception("Lost portless/disconnected owner");
        }
        Console.WriteLine("PASS general active/closed/reopened and portless/disconnected map selection and sealed commands");
    }

    static void CheckGeneralPipeEdits()
    {
        Find.TickManager.TicksGame=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        foreach (bool fan in new[]{false,true})
        {
            var c=new Cases(fan,installOwner:false,passiveGrilles:6);
            c.engine.SupportBudget=(_,_)=>{};
            c.StartMapRecovery(MapKind.GeneralDuct,null);
            var old=c.ductNetwork;
            var sample=c.ReadRecoveryDevices();
            var cut=new IntervalOffers { End=6,PointCells=[] };
            c.recovery.Inputs.Enqueue(cut);
            c.recovery.Environment.Enqueue(sample);
            c.recovery.Observed=6;
            c.recovery.Active=true;
            var node=new Node(new Thing(c.map,123) { Position=new IntVec3(40,40) });
            c.RegisterDuctNode(node);
            if (!c.recoveryConnectionDirty || c.ductTopologyDirty || !c.ductIndexDirty || old.Retired)
                throw new Exception("General pipe notification lost the current graph");
            RejectEdit(c);
            c.recovery.Active=false;
            c.gasManager.HasPendingDuctGas=true;
            RejectEdit(c);
            c.gasManager.HasPendingDuctGas=false;
            if (old.StageCalls!=0) throw new Exception("Busy pipe edit staged a graph");
            old.RefuseNextGeometry=true;
            RejectEdit(c);
            old.RefuseNextGeometry=false;
            c.engine.SupportBudget=(graph,kind)=>throw new InvalidOperationException("refused support");
            RejectEdit(c);
            c.engine.SupportBudget=(graph,kind)=>{
                if (graph!=old.Staged || graph.TransportOwner || old.Retired || kind!=MapKind.GeneralDuct)
                    throw new Exception("Support check followed publication");
            };
            c.ReconcileRecoveryEdits();
            var next=c.ductNetwork;
            if (next==old || next!=c.boundedMapGraph || next!=c.gasManager.Ducts || !old.Retired ||
                !next.TransportOwner || c.recoveryConnectionDirty || c.overlayDirty!=1 ||
                c.recovery.Inputs.Peek()!=cut || c.recovery.Environment.Peek()!=sample || cut.Claimed)
                throw new Exception("General pipe publication lost queue or graph ownership");
            Dispatch dispatch=null;
            if (!c.SelectBoundedMap(ref dispatch,out bool inactive,out _,out _,out _) || inactive ||
                dispatch.Graph!=next || !dispatch.GeneralCommands.SameValues(sample.Commands))
                throw new Exception("Sealed command not rebound to surviving hardware");
            c.DeregisterDuctNode(node);
            c.engine.SupportBudget=(_,_)=>{};
            c.ReconcileRecoveryEdits();
            if (!next.Retired || c.ductNetwork==next || c.recoveryConnectionDirty || c.overlayDirty!=2)
                throw new Exception("General pipe removal not published");
        }
        Console.WriteLine("PASS general pipe registry, busy/refused staging, settled publication and sealed commands");

        static void RejectEdit(Cases c)
        {
            var owner=c.ductNetwork;
            try { c.ReconcileRecoveryEdits(); }
            catch (InvalidOperationException)
            {
                if (c.ductNetwork!=owner || c.boundedMapGraph!=owner || c.gasManager.Ducts!=owner ||
                    owner.Retired || !c.recoveryConnectionDirty || c.recovery.Inputs.Count!=1 ||
                    c.recovery.Inputs.Peek().Claimed || c.overlayDirty!=0)
                    throw new Exception("Refused edit mutated graph or input ownership");
                return;
            }
            throw new Exception("Unsupported edit published a graph");
        }
    }

    static void CheckGeneralDeviceEdits()
    {
        Find.TickManager.TicksGame=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        var c=new Cases(true,installOwner:false);
        c.engine.SupportBudget=(_,_)=>{};
        c.StartMapRecovery(MapKind.GeneralDuct,null);
        var old=c.ductNetwork;
        var sample=c.ReadRecoveryDevices();
        c.recovery.Inputs.Enqueue(new IntervalOffers { End=6,PointCells=[] });
        c.recovery.Environment.Enqueue(sample); c.recovery.Observed=6;
        var removed=c.ductGrilleComps[0];
        var added=new CompVentGrille(new Thing(c.map,123){Position=new IntVec3(40,40)});
        c.recovery.Active=true;
        c.DeregisterDuctGrille(removed); removed.parent.Spawned=false;
        c.RegisterDuctGrille(added);
        var removedFan=c.ductFanComps[0];
        var addedFan=new Fan(new Thing(c.map,124){Position=new IntVec3(41,40)}){EffectiveSpeed=.5f};
        var removedNode=c.ductNodes.Single(n=>n.parent==removedFan.parent);
        removedNode.Layer=DuctNetwork.LayerDevice;
        c.DeregisterDuctNode(removedNode);
        c.DeregisterDuctFan(removedFan); removedFan.parent.Spawned=false;
        c.RegisterDuctNode(new Node(addedFan.parent){Layer=DuctNetwork.LayerDevice});
        c.RegisterDuctFan(addedFan);
        if (!c.BoundedReceiversIntact() || !c.recoveryConnectionDirty || c.ductTopologyDirty || old.Retired ||
            c.ReadRecoveryDevices().Commands.OpeningFor(removed.parent.thingIDNumber)!=0f ||
            c.ReadRecoveryDevices().Commands.SpeedFor(removedFan.parent.thingIDNumber)!=0f)
            throw new Exception("In-flight device edit lost pinned receiver");
        void Refuse()
        {
            try { c.ReconcileRecoveryEdits(); }
            catch(InvalidOperationException) {
                if (c.ductNetwork!=old || old.Retired || c.boundedDeliveryLedger!=null ||
                    !c.recoveryConnectionDirty || !sample.Commands.MatchesDevices(old.Fans.Select(f=>f.Id).ToArray(),old.Grilles.Select(g=>g.Id).ToArray()))
                    throw new Exception("Refusal consumed device edit");
                return;
            }
            throw new Exception("Device edit unexpectedly accepted");
        }
        Refuse(); c.recovery.Active=false;
        c.gasManager.HasPendingDuctGas=true; Refuse(); c.gasManager.HasPendingDuctGas=false;
        c.engine.SupportBudget=(_,_)=>throw new InvalidOperationException("support refused"); Refuse();
        c.engine.SupportBudget=(graph,kind)=>{if(old.Retired || graph.TransportOwner || kind!=MapKind.GeneralDuct) throw new Exception("Late preflight");};
        c.ReconcileRecoveryEdits();
        if (!old.Retired || c.ductNetwork==old || c.ductNetwork!=c.boundedMapGraph || c.ductNetwork!=c.gasManager.Ducts ||
            c.recoveryConnectionDirty || c.boundedDeliveryLedger==null || !c.BoundedReceiversIntact() ||
            sample.Commands.OpeningFor(123)!=0f || c.ReadRecoveryDevices().Commands.OpeningFor(123)!=1f ||
            sample.Commands.SpeedFor(124)!=0f || c.ReadRecoveryDevices().Commands.SpeedFor(124)!=.5f)
            throw new Exception("Settled device edit lost owner or command projection");
        Console.WriteLine("PASS general device registry busy/refused and settled graph/command publication");
    }

    static void CheckCombinedGeneralEdits()
    {
        Find.TickManager.TicksGame=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        var c=new Cases(false,installOwner:false);
        c.engine.SupportBudget=(_,_)=>{};
        c.StartMapRecovery(MapKind.GeneralDuct,null);
        var old=c.ductNetwork;
        var sample=c.ReadRecoveryDevices();
        var cut=new IntervalOffers { End=6,PointCells=[] };
        c.recovery.Inputs.Enqueue(cut); c.recovery.Environment.Enqueue(sample);
        c.recovery.Observed=6;
        int cell=40*250+40;
        c.editPreview=new LocalAtmosphereEngine();
        c.editPreview.ObstacleMask[cell]=0f;
        c.editPreview.Temperature.Read[cell+1]=31f;
        c.engine.Temperature.Read[cell]=12f;
        c.editPreview.SupportBudget=(graph,kind)=>{};
        c.masksDirty=true;
        var added=new List<CompVentGrille>();
        for(int i=0;i<17-old.Grilles.Length;i++)
        {
            var grille=new CompVentGrille(new Thing(c.map,300+i){Position=new IntVec3(70+i,70)});
            added.Add(grille); c.RegisterDuctGrille(grille);
        }
        void Refuse(Action action)
        {
            try { action(); }
            catch(InvalidOperationException)
            {
                if (!c.masksDirty || c.engine.ObstacleMask[cell]!=1f || c.maskPublications!=0 ||
                    c.recovery.Generation!=0 || cut.Generation!=0 || c.recovery.Inputs.Peek()!=cut ||
                    c.recovery.Environment.Peek()!=sample || old.Retired || c.ductNetwork!=old ||
                    c.boundedMapGraph!=old || c.gasManager.Ducts!=old || c.boundedDeliveryLedger!=null)
                    throw new Exception("Refused combined edit mutated live ownership or mask");
                return;
            }
            throw new Exception("Unsupported combined edit accepted");
        }
        Refuse(()=>c.ReconcileRecoveryEdits());
        // Collection must reject the same oversized registry before mask
        // publication, without retiring the old graph or its claimed cut.
        c.recovery.Active=true; cut.Claimed=true;
        Refuse(()=>c.RefreshRecoveryMap(true));
        c.recovery.Active=false; cut.Claimed=false;
        foreach(var grille in added) { c.DeregisterDuctGrille(grille); grille.parent.Spawned=false; }
        var node=new Node(new Thing(c.map,199){Position=new IntVec3(40,40)});
        c.RegisterDuctNode(node);
        // Retain a real device change so the same staged device path runs.
        c.RegisterDuctGrille(new CompVentGrille(new Thing(c.map,200){Position=new IntVec3(41,40)}));
        c.editPreview.SupportBudget=(_,_)=>throw new InvalidOperationException("preview support refused");
        Refuse(()=>c.ReconcileRecoveryEdits());
        c.editPreview.SupportBudget=(graph,kind)=>
        {
            if(c.engine.ObstacleMask[cell]!=1f || c.editPreview.ObstacleMask[cell]!=0f || old.Retired ||
                graph.StagedDonor?.Temperature!=31d)
                throw new Exception("Combined edit did not use staged geometry/donor before publication");
        };
        c.ReconcileRecoveryEdits();
        if(c.maskPublications!=1 || c.engine.ObstacleMask[cell]!=0f || c.recovery.Generation!=1 ||
            cut.Generation!=1 || !old.Retired || c.ductNetwork==old || c.ductNetwork!=c.gasManager.Ducts ||
            c.ductNetwork!=c.boundedMapGraph || c.recoveryConnectionDirty || c.boundedDeliveryLedger==null)
            throw new Exception("Combined edit lost mask, graph, or queue ownership");
        Console.WriteLine("PASS combined mask/device refusal, collecting registry preflight and prospective donor publication");
    }

    static void CheckGeneralEmptyGraph()
    {
        Find.TickManager.TicksGame=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        var c=new Cases(false,installOwner:false);
        c.engine.SupportBudget=(_,_)=>{};
        c.StartMapRecovery(MapKind.GeneralDuct,null);
        var old=c.ductNetwork;
        var sample=c.ReadRecoveryDevices();
        var cut=new IntervalOffers { End=6,PointCells=[] };
        c.recovery.Inputs.Enqueue(cut);
        c.recovery.Environment.Enqueue(sample); c.recovery.Observed=6;
        foreach (var node in c.ductNodes.ToArray()) c.DeregisterDuctNode(node);
        c.ReconcileRecoveryEdits();
        var unbound=c.ductNetwork;
        if (!old.Retired || unbound.NodeCount!=0 || unbound.Grilles.Length!=2 ||
            unbound.GrilleKey.Any(k=>k!=-1) || !c.BoundedReceiversIntact() ||
            !sample.Commands.HasActiveGrille || c.recovery.Inputs.Peek()!=cut)
            throw new Exception("Last pipe removal lost unbound registry or sealed cut");
        foreach (var grille in c.ductGrilles.ToArray()) { c.DeregisterDuctGrille(grille); grille.parent.Spawned=false; }
        c.ReconcileRecoveryEdits();
        var empty=c.ductNetwork;
        Dispatch dispatch=null;
        if (!unbound.Retired || empty.NodeCount!=0 || empty.Grilles.Length!=0 || empty.Fans.Length!=0 ||
            !c.SelectBoundedMap(ref dispatch,out bool inactive,out _,out _,out _) || inactive ||
            dispatch.Graph!=empty || !c.MatchesIndependentGraph(dispatch) || sample.Commands.HasActiveGrille)
            throw new Exception("Empty owner did not retain sealed cut and dispatch");
        var newNode=new Node(new Thing(c.map,123){Position=new IntVec3(40,40)});
        c.RegisterDuctNode(newNode);
        c.ReconcileRecoveryEdits();
        if (!empty.Retired || c.ductNetwork.NodeCount!=1 || c.ductNetwork!=c.gasManager.Ducts ||
            c.ductNetwork!=c.boundedMapGraph || c.recoveryConnectionDirty || !c.BoundedReceiversIntact() ||
            c.recovery.Inputs.Peek()!=cut || c.recovery.Environment.Peek()!=sample)
            throw new Exception("First pipe construction lost empty owner");
        Console.WriteLine("PASS general last pipe, unbound registry, empty owner and first pipe construction");
    }

    static void CheckGeneralFanRotation()
    {
        Find.TickManager.TicksGame=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        var c=new Cases(true,installOwner:false);
        c.engine.SupportBudget=(_,_)=>{};
        c.StartMapRecovery(MapKind.GeneralDuct,null);
        var old=c.ductNetwork;
        var fan=c.ductFanComps[0];
        var sample=c.ReadRecoveryDevices();
        var cut=new IntervalOffers { End=6,PointCells=[] };
        c.recovery.Inputs.Enqueue(cut); c.recovery.Environment.Enqueue(sample); c.recovery.Observed=6;
        c.recovery.Active=true;
        fan.parent.Rotation=new(new(0,1));
        c.NotifyDuctLayoutChanged();
        if (!c.BoundedReceiversIntact() || !c.recoveryConnectionDirty || c.ductTopologyDirty || old.Retired ||
            old.Fans[0].DirX!=1 || c.ReadRecoveryDevices().Commands.SpeedFor(fan.parent.thingIDNumber)!=1f)
            throw new Exception("Rotation redirected old worker or command");
        void Refuse()
        {
            try { c.ReconcileRecoveryEdits(); }
            catch (InvalidOperationException)
            {
                if(c.ductNetwork!=old || old.Retired || !c.recoveryConnectionDirty || c.boundedDeliveryLedger!=null)
                    throw new Exception("Refused rotation changed ownership");
                return;
            }
            throw new Exception("Rotation published before settlement");
        }
        Refuse(); c.recovery.Active=false;
        c.gasManager.HasPendingDuctGas=true; Refuse(); c.gasManager.HasPendingDuctGas=false;
        c.engine.SupportBudget=(_,_)=>throw new InvalidOperationException("support refused"); Refuse();
        c.engine.SupportBudget=(_,_)=>{};
        c.ReconcileRecoveryEdits();
        if (!old.Retired || c.ductNetwork==old || c.ductNetwork!=c.gasManager.Ducts ||
            c.ductNetwork!=c.boundedMapGraph || c.ductNetwork.Fans[0].DirX!=0 || c.ductNetwork.Fans[0].DirZ!=1 ||
            c.ductNetwork.Fans[0].Id!=old.Fans[0].Id || c.recoveryConnectionDirty || !c.BoundedReceiversIntact() ||
            c.recovery.Inputs.Peek()!=cut || c.recovery.Environment.Peek()!=sample ||
            sample.Commands.SpeedFor(fan.parent.thingIDNumber)!=1f)
            throw new Exception("Settled rotation lost old command or new geometry");
        // No opt-in: preserve the old rebuild notification.
        var ordinary=new Cases(true,installOwner:false);
        ordinary.NotifyDuctLayoutChanged();
        if (!ordinary.ductTopologyDirty || ordinary.recoveryConnectionDirty)
            throw new Exception("Changed ordinary layout notification");
        Console.WriteLine("PASS general fan rotation busy/refused/settled and ordinary notification");
    }

    static void CheckFreshEmptyRecovery()
    {
        Find.TickManager.TicksGame=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        foreach (int ports in new[]{0,2})
        foreach (bool initiallyDirty in new[]{false,true})
        {
            var c=new Cases(false,installOwner:false,passiveGrilles:ports);
            c.ductNodes.Clear();
            c.ductNetwork=c.gasManager.Ducts=null;
            c.ductTopologyDirty=initiallyDirty;
            // As on ordinary graphless maps, the live registry can still
            // contain unbound grilles, but the graph arrays are empty.
            c.ductGrilleComps=[];
            var original=c.ductGrilleComps;
            var originalFans=c.ductFanComps;
            var originalCowls=c.ductCowlComps;
            // placement is refused while GeneralDuct Recovery is
            // requested, restoring or active, and not after a declined request.
            if (c.RecoveryOwnsDucts) throw new Exception("Legacy map refused unsupported devices");
            c.recoveryLoadPending=true;
            if (!c.RecoveryOwnsDucts) throw new Exception("Restoring map allowed unsupported devices");
            c.recoveryLoadPending=false;
            void Refuse()
            {
                c.RequestMapRecovery(MapKind.GeneralDuct);
                if (!c.RecoveryOwnsDucts) throw new Exception("Requested map allowed unsupported devices");
                c.ConsumeMapRecoveryRequest();
                if (c.requestedRecovery.HasValue || c.ductNetwork!=null || c.gasManager.Ducts!=null ||
                    c.boundedMapGraph!=null || c.recovery!=null || c.oxygenActivated || c.drains!=0 ||
                    !ReferenceEquals(c.ductGrilleComps,original) || !ReferenceEquals(c.ductFanComps,originalFans) ||
                    !ReferenceEquals(c.ductCowlComps,originalCowls) || c.ductGrilles.Count!=ports ||
                    c.ductTopologyDirty!=initiallyDirty || c.RecoveryOwnsDucts)
                    throw new Exception("Declined empty request changed ordinary ownership");
            }
            c.gasManager.HasPendingDuctGas=true; Refuse(); c.gasManager.HasPendingDuctGas=false;
            c.engine.SupportBudget=(_,_)=>throw new InvalidOperationException("support refused"); Refuse();
            c.engine.SupportBudget=(_,_)=>{};
            c.beforeFirstRecoveryInputs=(_,_)=>throw new InvalidOperationException("input refused"); Refuse();
            c.beforeFirstRecoveryInputs=null;
            // an unsupported blueprint or frame refuses the request
            // with its reason before any boundary or seed read.
            int seedChecks=c.engine.SeedChecks;
            c.pendingConstruction=()=>"pending wall vent grille"; Refuse();
            if (c.recoveryRequestRefusal!="pending wall vent grille" || c.engine.SeedChecks!=seedChecks)
                throw new Exception("Pending unsupported construction did not refuse read-only");
            c.pendingConstruction=null;
            // an external forcing still refuses a fresh request.
            c.vortexSources.Add(1); Refuse(); c.vortexSources.Clear();
            c.recoveryReentry="tornado";
            if (!c.RecoveryOwnsDucts) throw new Exception("Re-entry wait allowed unsupported devices");
            c.recoveryReentry=null;
            c.RequestMapRecovery(MapKind.GeneralDuct);
            c.ConsumeMapRecoveryRequest();
            if (c.recovery==null || c.boundedMapKind!=MapKind.GeneralDuct || !c.oxygenActivated ||
                c.ductNetwork!=c.boundedMapGraph || c.ductNetwork!=c.gasManager.Ducts ||
                c.ductNetwork.NodeCount!=0 || c.ductNetwork.Grilles.Length!=ports ||
                c.ductNetwork.GrilleKey.Any(k=>k!=-1) || c.drains!=0 || c.ductTopologyDirty || !c.BoundedReceiversIntact() ||
                !c.RecoveryOwnsDucts)
                throw new Exception("Fresh empty request did not publish exact registered graph");
            // on an active Recovery map an external forcing starts
            // a handoff instead of an unstable domain; an explosion is held.
            c.CheckRecoveryDomain();
            if (c.recoveryFallback!=null || c.RecoveryForcingsHeld || c.heldExplosion)
                throw new Exception("Stable Recovery map started a handoff");
            c.vortexSources.Add(1);
            c.CheckRecoveryDomain();
            if (c.recoveryFallback!="tornado" || !c.RecoveryForcingsHeld || !c.RecoveryInputsReady())
                throw new Exception("Tornado did not start a held handoff");
            c.explosionSimulationRequested=true;
            c.CheckRecoveryDomain();
            if (!c.heldExplosion || c.explosionSimulationRequested || c.recoveryFallback!="tornado")
                throw new Exception("Explosion was not held for Legacy");
            c.vortexSources.Clear();
            c.recoveryFallback=null; c.recoveryFallbackTick=-1; c.heldExplosion=false;
            // Recovery is 1x only; a faster speed hands the map over
            // and keeps re-entry waiting until the game is back at 1x.
            Find.TickManager.CurTimeSpeed=TimeSpeed.Fast;
            c.CheckRecoveryDomain();
            if (c.recoveryFallback!=RecoverySpeedCause || c.RecoveryForcingCause()!=RecoverySpeedCause)
                throw new Exception("Fast speed did not start a handoff");
            Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
            if (c.RecoveryForcingCause()!=null) throw new Exception("1x is not calm");
            c.recoveryFallback=null; c.recoveryFallbackTick=-1;
            c.StageRecoveryDevices(6,true);
            Dispatch dispatch=null;
            if (!c.SelectBoundedMap(ref dispatch,out bool inactive,out _,out _,out _) || inactive ||
                dispatch.Graph!=c.ductNetwork || !c.MatchesIndependentGraph(dispatch))
                throw new Exception("Fresh empty request lost normal dispatch");
        }
        Console.WriteLine("PASS fresh graphless general request, rollback on refusal and unbound registry; placement owner; pending construction; held forcing; speed");
    }

    static void CheckGeneralReceiverMask()
    {
        Find.TickManager.TicksGame=6;
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        var c=new Cases(false,installOwner:false);
        c.engine.SupportBudget=(_,_)=>{};
        var old=c.ductNetwork;
        int port=old.Grilles[0].Port;
        var previous=(float[])c.engine.ObstacleMask.Clone();
        c.engine.ObstacleMask[port]=0f;
        RequireRecoveryReceiverMasks(old,previous,c.engine.ObstacleMask,true);
        RequireRecoveryReceiverMasks(old,c.engine.ObstacleMask,previous,true);
        void Refuse(float value,bool general)
        {
            var mask=(float[])previous.Clone(); mask[port]=value;
            try { RequireRecoveryReceiverMasks(old,previous,mask,general); }
            catch(InvalidOperationException) { return; }
            throw new Exception("Invalid receiver mask accepted");
        }
        Refuse(0f,false); Refuse(float.NaN,true); Refuse(-1f,true);
        c.StartMapRecovery(MapKind.GeneralDuct,null);
        c.StageRecoveryDevices(6,true);
        Dispatch dispatch=null;
        if (!c.SelectBoundedMap(ref dispatch,out bool inactive,out _,out _,out _) || inactive ||
            dispatch.GeneralOpen[0] || !dispatch.GeneralOpen[1] || !c.MatchesIndependentGraph(dispatch))
            throw new Exception("Blocked general receiver not admitted as inactive port");
        c.engine.ObstacleMask[port]=1f;
        if(c.MatchesIndependentGraph(dispatch)) throw new Exception("Stale general subset accepted");
        dispatch=null;
        if(!c.SelectBoundedMap(ref dispatch,out inactive,out _,out _,out _) || inactive ||
            !dispatch.GeneralOpen[0] || !c.MatchesIndependentGraph(dispatch))
            throw new Exception("Reopened receiver not admitted");
        Console.WriteLine("PASS general receiver mask transitions and stale subset refusal");
    }

    static void CheckRecoveryQueueNotices()
    {
        var r = new NormalRecovery { Committed = 60, Observed = 66 };
        // thresholds scale with the limit (24, 36, rearm 16 of 48).
        int[] counts = { 0, 23, 24, 25, 36, 48, 35, 36, 24, 23, 24, 16, 24, 36, 0 };
        int[] levels = { 0, 0, 1, 0, 2, 0, 0, 0, 0, 0, 0, 0, 1, 2, 0 };
        for (int i = 0; i < counts.Length; i++)
            if (r.NoteQueueLevel(counts[i]) != levels[i])
                throw new Exception("Incorrect queue notice crossing/rearm at " + i);
        if (r.QueueWarningLevel != 0 || r.Committed != 60 ||
            r.Observed != 66 || r.Active || r.Inputs.Count != 0 || r.Environment.Count != 0 ||
            NormalRecovery.Limit != 48)
            throw new Exception("Queue notices changed Recovery state or capacity");
        var cold = new NormalRecovery();
        if (cold.NoteQueueLevel(37) != 2 || cold.NoteQueueLevel(37) != 0)
            throw new Exception("Incorrect cold queue observation");
        Find.TickManager.TicksGame = 6;
        AtmosphereOverhaulSettings.SimulationIntervalTicks = 6;
        var refused = new Cases(false, installOwner: false);
        refused.ductTopologyDirty = true;
        refused.RequestMapRecovery(MapKind.GeneralDuct);
        refused.ConsumeMapRecoveryRequest();
        if (string.IsNullOrEmpty(refused.recoveryRequestRefusal) || refused.requestedRecovery.HasValue ||
            refused.recovery != null || refused.boundedMapGraph != null || refused.drains != 0)
            throw new Exception("Recovery request refusal lost its reason or changed ownership");
        refused.RequestMapRecovery(MapKind.GeneralDuct);
        if (refused.recoveryRequestRefusal != null || !refused.requestedRecovery.HasValue)
            throw new Exception("New recovery request retained a stale refusal");
        Console.WriteLine("PASS recovery queue notice hysteresis and notice-only ownership");
    }

    // the automatic request (Duct Recovery setting on) uses the ordinary request path.
    static void CheckAutoRecoveryRequest()
    {
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        static Cases Fresh()
        {
            Find.TickManager.TicksGame=12;
            var c=new Cases(false,installOwner:false,passiveGrilles:2);
            c.ductNodes.Clear();
            c.ductNetwork=c.gasManager.Ducts=null;
            c.ductGrilleComps=[];
            c.engine.SupportBudget=(_,_)=>{};
            c.completedSteps=0;
            c.lastSimulationLaunchTick=c.lastSynchronizedSimulationTick=-1;
            return c;
        }
        var home=Fresh();
        home.AutoRequestRecovery(true,"map init");
        if (!home.requestedRecovery.HasValue || home.requestedRecovery.Value.Kind!=MapKind.GeneralDuct ||
            home.recoveryRequestTick!=12 || !home.AutoRecoveryState().Contains("issued on map init at 12, waiting"))
            throw new Exception("Auto request was not issued as an ordinary GeneralDuct request: "+home.AutoRecoveryState());
        home.ConsumeMapRecoveryRequest();
        if (!home.requestedRecovery.HasValue || home.recovery!=null)
            throw new Exception("Auto request was consumed before the first Normal boundary");
        home.completedSteps=1;
        home.lastSimulationLaunchTick=home.lastSynchronizedSimulationTick=6;
        home.lastCompletedSimulationElapsedGameTicks=PartialInterval;
        home.ConsumeMapRecoveryRequest();
        if (home.recovery==null || home.boundedMapKind!=MapKind.GeneralDuct || home.engine.RecoveryWarmup.Armed!=1 ||
            !home.AutoRecoveryState().EndsWith("activated"))
            throw new Exception("Auto request did not activate at the first paid boundary: "+home.AutoRecoveryState());

        var away=Fresh();
        away.AutoRequestRecovery(false,"map init");
        if (away.requestedRecovery.HasValue || !away.AutoRecoveryState().StartsWith("n.a. (not a player home map"))
            throw new Exception("Non-home map was auto-requested");
        var restoring=Fresh();
        restoring.recoveryLoadPending=true;
        restoring.AutoRequestRecovery(true,"map init");
        if (restoring.requestedRecovery.HasValue || !restoring.AutoRecoveryState().Contains("checkpoint restores instead"))
            throw new Exception("Saved Recovery checkpoint was re-requested");


        var expired=Fresh();
        expired.AutoRequestRecovery(true,"map init");
        Find.TickManager.TicksGame=12+RecoveryRequestWaitTicks;
        expired.ConsumeMapRecoveryRequest();
        if (expired.requestedRecovery.HasValue || expired.recovery!=null || expired.ordinaryCycleFailure!=null ||
            !expired.AutoRecoveryState().Contains("refused: Missing Normal recovery boundary"))
            throw new Exception("Refused auto request did not leave Legacy running with its reason: "+expired.AutoRecoveryState());
        Console.WriteLine("PASS automatic GeneralDuct request on home maps");
    }

    static void CheckDeferredAutoRequest()
    {
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        static Cases ColdLoaded()
        {
            Find.TickManager.TicksGame=12;
            var c=new Cases(false,installOwner:false,passiveGrilles:2);
            c.ductNodes.Clear();
            c.ductNetwork=c.gasManager.Ducts=null;
            c.ductGrilleComps=[];
            c.engine.SupportBudget=(_,_)=>{};
            // Cold load: no paid interval since load, so the fresh-map origin is 0.
            c.completedSteps=0;
            c.lastSimulationLaunchTick=c.lastSynchronizedSimulationTick=-1;
            c.RequestMapRecovery(MapKind.GeneralDuct);
            c.ConsumeMapRecoveryRequest();
            if (!c.requestedRecovery.HasValue || c.recoveryRequestRefusal!=null || c.recovery!=null ||
                c.boundedMapGraph!=null || c.ductNetwork!=null || c.drains!=0 || c.engine.RecoveryWarmup.Armed!=0)
                throw new Exception("Cold-load request was consumed before the first Normal boundary");
            return c;
        }
        var waiting=ColdLoaded();
        Find.TickManager.CurTimeSpeed=TimeSpeed.Fast;
        waiting.completedSteps=1;
        waiting.lastSimulationLaunchTick=waiting.lastSynchronizedSimulationTick=6;
        waiting.lastCompletedSimulationElapsedGameTicks=PartialInterval;
        waiting.ConsumeMapRecoveryRequest();
        if (!waiting.requestedRecovery.HasValue || waiting.recovery!=null)
            throw new Exception("Non-Normal speed consumed a waiting request");
        Find.TickManager.CurTimeSpeed=TimeSpeed.Normal;
        waiting.ConsumeMapRecoveryRequest();
        if (waiting.requestedRecovery.HasValue || waiting.recovery==null || waiting.recovery.Committed!=6 ||
            waiting.boundedMapKind!=MapKind.GeneralDuct || waiting.recoveryRequestRefusal!=null || waiting.drains!=0)
            throw new Exception("Waiting request did not activate at the first paid Normal boundary");
        if (waiting.engine.RecoveryWarmup.Armed!=1)
            throw new Exception("Fresh GeneralDuct activation did not arm the warm-up exactly once");

        var expired=ColdLoaded();
        Find.TickManager.TicksGame=12+RecoveryRequestWaitTicks-6;
        expired.ConsumeMapRecoveryRequest();
        if (!expired.requestedRecovery.HasValue) throw new Exception("Request expired early");
        Find.TickManager.TicksGame=12+RecoveryRequestWaitTicks;
        expired.ConsumeMapRecoveryRequest();
        if (expired.requestedRecovery.HasValue || expired.recovery!=null || expired.boundedMapGraph!=null ||
            expired.ductNetwork!=null || expired.drains!=0 || expired.recoveryRequestRefusal==null ||
            !expired.recoveryRequestRefusal.Contains("Missing Normal recovery boundary") ||
            !expired.recoveryRequestRefusal.Contains("waited " + RecoveryRequestWaitTicks) ||
            expired.engine.RecoveryWarmup.Armed!=0)
            throw new Exception("Expired request was not declined with its boundary reason");
        // an inherited state outside the entry envelope keeps the
        // request waiting at paid boundaries, activates once it is inside,
        // and declines with the worst cell after the wait.
        var envelope=ColdLoaded();
        envelope.completedSteps=1;
        envelope.lastSimulationLaunchTick=envelope.lastSynchronizedSimulationTick=6;
        envelope.lastCompletedSimulationElapsedGameTicks=PartialInterval;
        envelope.engine.SeedRefusal="inherited pressure cell=66041 (66,203) actual=2387.5 Pa limit=2000 Pa";
        envelope.ConsumeMapRecoveryRequest();
        if (!envelope.requestedRecovery.HasValue || envelope.recovery!=null || envelope.engine.SeedChecks!=1 ||
            envelope.recoveryRequestRefusal!=null || envelope.engine.RecoveryWarmup.Armed!=0 || envelope.drains!=0)
            throw new Exception("Envelope refusal did not keep the request waiting without mutation");
        // a GeneralDuct request screens only the duct-coupled domain.
        if (!ReferenceEquals(envelope.engine.SeedDomainNet,envelope.ductNetwork))
            throw new Exception("GeneralDuct entry screen did not receive the duct network for its domain");
        envelope.engine.SeedRefusal=null;
        envelope.ConsumeMapRecoveryRequest();
        if (envelope.requestedRecovery.HasValue || envelope.recovery==null || envelope.engine.RecoveryWarmup.Armed!=1)
            throw new Exception("Request did not activate once the inherited state was inside the envelope");
        // every fresh GeneralDuct activation evaluates the pressure warm-up once.
        if (envelope.engine.PressureWarmupArms!=1)
            throw new Exception("Fresh activation did not evaluate the pressure warm-up: "+envelope.engine.PressureWarmupArms);
        // every fresh GeneralDuct activation arms the entry flow warm-up once.
        if (envelope.engine.RecoveryFlowWarmup.Armed!=1)
            throw new Exception("Fresh activation did not arm the entry flow warm-up: "+envelope.engine.RecoveryFlowWarmup.Armed);

        var outside=ColdLoaded();
        outside.completedSteps=1;
        outside.lastSimulationLaunchTick=outside.lastSynchronizedSimulationTick=6;
        outside.lastCompletedSimulationElapsedGameTicks=PartialInterval;
        outside.engine.SeedRefusal="inherited pressure cell=7 (7,0) actual=2100 Pa limit=2000 Pa";
        Find.TickManager.TicksGame=12+RecoveryRequestWaitTicks;
        outside.lastSimulationLaunchTick=outside.lastSynchronizedSimulationTick=12+RecoveryRequestWaitTicks-PartialInterval;
        outside.ConsumeMapRecoveryRequest();
        if (outside.requestedRecovery.HasValue || outside.recovery!=null || outside.boundedMapGraph!=null ||
            outside.recoveryRequestRefusal==null || !outside.recoveryRequestRefusal.Contains("entry envelope") ||
            !outside.recoveryRequestRefusal.Contains("cell=7") || outside.engine.RecoveryWarmup.Armed!=0)
            throw new Exception("Persistent envelope refusal was not declined with its worst cell: "+outside.recoveryRequestRefusal);
        Find.TickManager.TicksGame=6;
        Console.WriteLine("PASS general request waits for the first paid Normal boundary, then bounded decline; only a fresh activation arms the warm-up; entry envelope waits, activates and declines");
    }

    static void Main()
    {
        CheckRecoveryQueueNotices();
        CheckDeferredAutoRequest();
        CheckAutoRecoveryRequest();
        CheckGeneralReceiverMask();
        CheckGeneralFanRotation();
        CheckReviewOxygenOffers();
        new Cases(false,installOwner:false).engine.CheckReviewSupport();
        CheckFreshEmptyRecovery();
        CheckGeneralEmptyGraph();
        CheckGeneralDeviceEdits();
        CheckCombinedGeneralEdits();
        CheckGeneralActiveOwner();
        CheckGeneralPipeEdits();
        foreach (int interval in new[]{3,12})
        {
            AtmosphereOverhaulSettings.SimulationIntervalTicks=interval;
            Find.TickManager.TicksGame=24;
            foreach (bool inactive in new[]{false,true})
            {
                var c=new Cases(false);
                if (inactive) foreach (var grille in c.ductGrilles) grille.EffectiveOpening=0f;
                c.CheckSupportBudget(c.Select(out var graph,inactive),inactive,graph);
            }
            new Cases(true).CheckInFlightEdit();
        }
        AtmosphereOverhaulSettings.SimulationIntervalTicks=6;
        Find.TickManager.TicksGame=6;
        new Cases(false).Check(false);
        new Cases(false).Check(true);
        new Cases(true).Check(false);
        new Cases(true).CheckInFlightEdit();
        new Cases(true,stopped:true).CheckStoppedFan();
        new Cases(false,installOwner:false).CheckDetached();
        new Cases(false).CheckReceiverPreflight();
        new Cases(true).CheckReceiverPreflight(closeReceiver:true);
        new Cases(true,stopped:true).CheckReceiverPreflight();
        CheckInactiveReceiver();
        CheckIssuer();
        CheckRecoveryOrigin();
        CheckFreshMapRecovery();
        Console.WriteLine("PASS bounded registry, graph, opt-in, callback and support budget checks");
    }
}
