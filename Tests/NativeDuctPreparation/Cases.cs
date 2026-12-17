using System;
using AtmosphereOverhaul.Simulation;

namespace AtmosphereOverhaul.Simulation
{
    // Only the types/fields used by the source-linked bridge are doubled.
    // Native PrepareStep, factorization, pressure transaction and transport are not executed.
    internal enum ExperimentalDuctSolverMode { Legacy = 0, RhsOnly = 1 }
    internal sealed class DuctNetwork
    {
        internal struct GrilleSpec { internal int Id, Port; internal bool Floor; }
        internal GrilleSpec[] Grilles = { new GrilleSpec { Id=1, Port=6 }, new GrilleSpec { Id=2, Port=7 } };
        internal int[] GrilleComponent = {0,0}, ComponentGrilles = {0,1}, ComponentGrilleCount = {2},
            ComponentGrilleStart = {0}, ComponentYOffset = {0};
        internal bool[] Open = {true,true};
        internal int ComponentCount=1;
        internal int StoppedComponentCount => ComponentCount == 1 ? 1 : 0;
        internal struct FanSpec { internal int Id; }
        internal FanSpec[] Fans=Array.Empty<FanSpec>();
        internal int[] Skies=Array.Empty<int>();
        internal float[] FanSpeed={0f}, GrilleOpening={1f,1f};
        internal bool GeneralActiveHardware(int maxPorts) => Grilles.Length<=maxPorts && Skies.Length==0;
        internal bool HasFanMomentum;
        internal double[] Ys = {1,-1,-1,1}, F0s = {0,0}, GrilleQ = {0,0};
        internal double PaPerUnit=1, FPerQ=1;
        internal bool Prepared, Recorded;
        internal double[] Fs=new double[2], FRecorded=new double[2], PortEvalUnits=new double[2];
        internal bool HasGrilles => Grilles.Length>0;
        internal bool GrilleIsOpen(int g) => Open[g];
        internal int Evaluations;
        internal void EvaluateFlows(float[] p,double[] f,double[] shift)
        {
            Evaluations++;
            f[0]=p[Grilles[0].Port]-p[Grilles[1].Port]; f[1]=-f[0];
        }
    }
    public sealed partial class LocalAtmosphereEngine
    {
        private DuctNetwork Ducts;
        private bool compressibleActive=true;
        private int Width=5, Height=5;
        private float[] StoredPressurePa=new float[25];
        private float AmbientSurfacePressurePa;
        private int Size => Width*Height;
        private sealed class TestPressure { internal float[] Read=new float[25]; }
        private readonly TestPressure Pressure=new TestPressure();
        private int LastSolveSweeps;
        private float[] ObstacleMask=new float[25],FaceOpenX=new float[25],FaceOpenZ=new float[25];
        private int chokeCandidateStamp=1, chokeChecks, chokeCalls;
        private float chokePressure;
        // Test doubles for the existing live choke implementation only. The
        // source-linked bridge performs the real comparison and copy ordering.
        private void DynamicCheckChoke(float[] beta) { chokeChecks++; }
        private bool DynamicRequireUpdateState(float[] beta,int stamp) { DynamicCheckChoke(beta); return false; }
        private float DynamicApplyChoke(ReadOnlySpan<float> p,float[] beta,float[] rhs,float h,float dt,float toSolver,float k,Action<float> observe)
        {
            chokePressure=p[6]; chokeCalls++; FaceOpenX[6]=2; FaceOpenZ[6]=3; beta[6]=4; rhs[6]=5; observe(1); return 1;
        }
        private bool ductLastWasCoarse, corruptRecord;
        private static bool GuardedSame<T>(T[] a,T[] b) => DynamicStateCheckpoint.Equal(a,b);
        // Stand-in for Native DuctsEndSolve only. Actual boundary and receipt
        // ownership run from the source-linked implementation.
        private void DuctsEndSolve(float[] p)
        {
            Array.Copy(Ducts.Fs,Ducts.FRecorded,Ducts.Fs.Length);
            for(int g=0;g<Ducts.Grilles.Length;g++) Ducts.PortEvalUnits[g]=p[Ducts.Grilles[g].Port];
            if(corruptRecord) Ducts.FRecorded[0]+=1;
            Ducts.Recorded=true;
        }
        private bool airMoverConnectivityDirty;
        private bool PrepareForTest(DuctNetwork n,Func<bool> prepare)
            => PrepareDynamicDucts(n,prepare,RequireAffineDispatch()?.RequiresPreparation ?? false);
        private int enclosureStamp=1, airMoverConnectivityStamp=1;
        private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); }
        private static void Reject(Action a, string label)
        {
            try { a(); } catch (InvalidOperationException ex) { Check(ex.Message.Contains(label), ex.Message); return; }
            throw new Exception("unexpected success: " + label);
        }
        private bool Prepare(DuctNetwork n) => PrepareForTest(n, () => {
            Ducts=n; n.Prepared=true; n.Recorded=false; return true;
        });
        private void Record(DuctNetwork n) { RequireDynamicPreparation(n); n.Recorded=true; MarkDynamicRecorded(n); }
        private void Finish(DuctNetwork n) { Ducts=null; ConsumeDynamicFinish(n); n.Prepared=false; }
        // Independent map-owned dispatch scope bound to this graph. Production
        // requires a Record receipt only under such a scope (RequiresPreparation);
        // with no scope the ordinary selector keeps the untouched Legacy path.
        private AffineDispatchScope IndependentScope(DuctNetwork n)
        {
            var decision=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,0,0,false,false,true);
            return EnterAffineDispatch(BindIndependentPassiveGraph(CaptureIndependentPassiveDispatch(decision,2,2000,20,6),decision,n));
        }
        private void RejectNoReceipt(DuctNetwork n)
        {
            using(IndependentScope(n)) Reject(()=>ConsumeDynamicFinish(n),"without Record receipt");
        }
        private void Normal()
        {
            var n=new DuctNetwork(); Check(Prepare(n),"prepare"); Check(AcquireDynamicPreparation(n)==1,"first generation");
            RequireDynamicPreparation(n); Record(n); Finish(n);
            Check(Prepare(n),"repeat"); Check(AcquireDynamicPreparation(n)==2,"second generation"); Record(n); Finish(n);
            RejectNoReceipt(n);
        }
        private void PrepareFailure()
        {
            var n=new DuctNetwork(); Prepare(n);
            Check(!PrepareForTest(n,()=>{Ducts=null;return false;}),"failed prepare");
            Reject(()=>AcquireDynamicPreparation(n),"missing current solve lease");
            Reject(()=>PrepareForTest(n,()=>{throw new InvalidOperationException("injected prepare");}),"injected prepare");
            Check(Ducts==null,"failed publication engine reference");
            Prepare(n);Check(AcquireDynamicPreparation(n)==2,"failure consumed generation");AbandonDynamicPreparation();
        }
        private void IdentityChange()
        {
            var n=new DuctNetwork(); Prepare(n); AcquireDynamicPreparation(n);
            n.Grilles[0].Id=8; Reject(()=>RequireDynamicPreparation(n),"response changed"); n.Grilles[0].Id=1;
            n.Open[0]=false; Reject(()=>RequireDynamicPreparation(n),"response changed"); n.Open[0]=true;
            n.F0s[0]=.5; Reject(()=>RequireDynamicPreparation(n),"response changed"); n.F0s[0]=0;
            airMoverConnectivityStamp++; enclosureStamp++; Reject(()=>RequireDynamicPreparation(n),"response changed");
            AbandonDynamicPreparation(); Prepare(n); Check(AcquireDynamicPreparation(n)==2,"new air stamp");
            airMoverConnectivityDirty=true; Reject(()=>RequireDynamicPreparation(n),"stale air topology"); AbandonDynamicPreparation();
        }
        private void ActiveAndRecord()
        {
            var n=new DuctNetwork(); Prepare(n); AcquireDynamicPreparation(n); bool called=false;
            Reject(()=>PrepareForTest(new DuctNetwork(),()=>{called=true;return true;}),"active transaction");
            Check(!called,"prepare mutated before rejection");
            Reject(()=>MarkDynamicRecorded(n),"missing Native Record"); Record(n);
            Reject(()=>RequireDynamicPreparation(n),"invalid solve owner");
            Reject(()=>PrepareForTest(n,()=>{called=true;return true;}),"active transaction"); Check(!called,"record replacement");
            // Models the outer rejection/quarantine after Record; no Finish permitted.
            AbandonDynamicPreparation(); RejectNoReceipt(n);
            Prepare(n); AcquireDynamicPreparation(n); Record(n); Finish(n);
        }
        private void FinishMismatch()
        {
            var n=new DuctNetwork(); Prepare(n); AcquireDynamicPreparation(n); Record(n);
            var other=new DuctNetwork { Prepared=true, Recorded=true }; Ducts=null;
            Reject(()=>ConsumeDynamicFinish(other),"graph mismatch");
            RejectNoReceipt(n);
            Prepare(n); AcquireDynamicPreparation(n); Record(n); n.Ys[0]=2;
            Reject(()=>ConsumeDynamicFinish(n),"response changed");
            Check(dynamicPreparationLease==null,"rejected receipt retained");
        }
        private void DispatchScope()
        {
            // Existing route carries no affine authority or mode pin.
            var decision=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,0,0,false,false,true);
            var rejected=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,1,0,false,false,true);
            Reject(()=>CaptureIndependentPassiveDispatch(rejected,2,2000,20,6),"topology not admitted");
            Reject(()=>CaptureIndependentPassiveDispatch(decision,2,2000,20,21),"invalid independent candidate envelope");
            var independent=CaptureIndependentPassiveDispatch(decision,2,2000,20,6);
            var seedDispatch=CaptureIndependentPassiveDispatch(decision,2,2000,20,6,GuardedPortBlock.SeedPolicy.InitialCoarse);
            Reject(()=>EnterAffineDispatch(independent),"unbound independent");
            var graph=new DuctNetwork();
            var seedBound=BindIndependentPassiveGraph(seedDispatch,decision,graph);
            Check(seedBound.SeedPolicy==GuardedPortBlock.SeedPolicy.InitialCoarse,"graph binding preserves seed policy");
            Reject(()=>BindIndependentPassiveGraph(independent,rejected,graph),"graph not admitted");
            var skyDecision=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,0,1,false,false,true,true);
            Reject(()=>BindIndependentPassiveGraph(independent,skyDecision,graph),"graph not admitted");
            var sky=CaptureIndependentPassiveDispatch(skyDecision,2,2000,20,6);
            Reject(()=>BindIndependentPassiveGraph(sky,decision,graph),"graph not admitted");
            Check(BindIndependentPassiveGraph(sky,skyDecision,graph).SkyCandidate,"sky capability retained");
            var fanDecision=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,1,0,false,false,true,false,true);
            Reject(()=>BindIndependentPassiveGraph(independent,fanDecision,graph),"graph not admitted");
            var fan=CaptureIndependentPassiveDispatch(fanDecision,2,2000,40,4);
            Reject(()=>BindIndependentPassiveGraph(fan,skyDecision,graph),"graph not admitted");
            Check(BindIndependentPassiveGraph(fan,fanDecision,graph).FanCandidate,"fan capability retained");
            var four=AffineCycleAdmission.AssessTopology(true,true,true,250,250,42,4,0,1,0,false,false,true,false,true);
            float[] targets={0f,.1f,.5f,1f,0f};
            for(int cycle=1;cycle<=40;cycle++)
            {
                float target=targets[(cycle-1)/8];
                var registry=AffineCycleAdmission.RestrictPowered(four,4,4,target,true,cycle);
                var request=CaptureIndependentPassiveDispatch(registry,2,2000,40,4);
                var fresh=AffineCycleAdmission.RestrictPowered(four,4,4,target,true,cycle);
                var command=BindIndependentPassiveGraph(request,fresh,graph).Powered;
                Check(command.Active && command.Target==target && command.RampCycle==cycle &&
                    command.MatchesPrepared(new[]{true,true,true,true}),"ramp command through graph");
            }
            var off=AffineCycleAdmission.RestrictPowered(four,4,4,0f,true,33);
            var coast=CaptureIndependentPassiveDispatch(off,2,2000,40,4);
            var boundCoast=BindIndependentPassiveGraph(coast,off,graph).Powered;
            Check(boundCoast.Active && boundCoast.Target==0f && boundCoast.RampCycle==33 &&
                boundCoast.MatchesPrepared(new[]{true,true,true,true}) &&
                !boundCoast.MatchesPrepared(new[]{true,true,false,true}),"coast-down authority");
            Reject(()=>CaptureIndependentPassiveDispatch(off,2,2000,40,6),"powered dispatch envelope");
            Reject(()=>BindIndependentPassiveGraph(fan,off,graph),"graph not admitted");
            Reject(()=>BindIndependentPassiveGraph(coast,four,graph),"graph not admitted");
            Reject(()=>BindIndependentPassiveGraph(coast,AffineCycleAdmission.RestrictPowered(four,4,4,0f,true,1),graph),"graph not admitted");
            var full=AffineCycleAdmission.RestrictPowered(four,4,4,1f,true);
            var fixedFan=CaptureIndependentPassiveDispatch(full,2,2000,40,4);
            Reject(()=>BindIndependentPassiveGraph(fixedFan,AffineCycleAdmission.RestrictPowered(four,4,4,1f,true,32),graph),"graph not admitted");
            var closed=AffineCycleAdmission.RestrictPowered(four,4,3,1f,true);
            Reject(()=>BindIndependentPassiveGraph(fixedFan,closed,graph),"graph not admitted");
            Check(closed.Powered.MatchesPrepared(new[]{false,true,true,true}) &&
                !closed.Powered.MatchesPrepared(new[]{false,false,true,true}),"closed powered mapping");
            var jetDecision=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,0,0,true,false,true,false,false,true);
            var jet=CaptureIndependentPassiveDispatch(jetDecision,2,2000,20,6);
            Reject(()=>BindIndependentPassiveGraph(jet,decision,graph),"graph not admitted");
            Reject(()=>BindIndependentPassiveGraph(independent,jetDecision,graph),"graph not admitted");
            Check(BindIndependentPassiveGraph(jet,jetDecision,graph).JetCandidate,"jet capability retained");
            var bound=BindIndependentPassiveGraph(independent,decision,graph);
            Reject(()=>new LocalAtmosphereEngine().EnterAffineDispatch(bound),"foreign independent");
            Check(bound.IndependentPassive && bound.Graph==graph && bound.RecordLimitQ==6 && !bound.Matches(independent),"independent graph binding");
            using(EnterAffineDispatch(bound))
            {
                Check(ReferenceEquals(RequireAffineDispatch(),bound),"independent scope without diagnostic session");
                Check(Prepare(graph),"independent preparation"); AcquireDynamicPreparation(graph); Record(graph);
                Ducts=null;
                Reject(()=>ConsumeDynamicFinish(new DuctNetwork { Prepared=true, Recorded=true }),"independent Finish graph changed");
                Check(dynamicPreparationLease==null && dynamicPreparationReceipt==null,"independent mismatched Finish retires receipt");
            }
            // Null scope keeps the ordinary selector and still owns the scope slot.
            using(EnterAffineDispatch(null))
            {
                Check(RequireAffineDispatch()==null,"null scope keeps the ordinary selector");
                Reject(()=>EnterAffineDispatch(null),"overlapping");
                Reject(()=>EnterAffineDispatch(bound),"overlapping");
            }
            Check(affineDispatchScope==null,"null scope released");
            using(EnterAffineDispatch(bound))
            {
                Check(ReferenceEquals(RequireAffineDispatch(),bound),"immutable selection");
                Reject(()=>EnterAffineDispatch(bound),"overlapping");
                Check(Prepare(graph),"prepared under scope"); AcquireDynamicPreparation(graph); Record(graph);
                graph.Ys[0]=2;
                Reject(()=>ConsumeDynamicFinish(graph),"response changed");
                graph.Ys[0]=1;
                Check(graph.Prepared && graph.Recorded && dynamicPreparationLease==null && dynamicPreparationReceipt==null,
                    "no Finish or reusable receipt after rejected Finish");
                Reject(()=>ConsumeDynamicFinish(graph),"without Record receipt");
            }
            Check(affineDispatchScope==null,"scope released");
            try { using(EnterAffineDispatch(bound)) throw new InvalidOperationException("injected"); }
            catch(InvalidOperationException ex) { Check(ex.Message=="injected","original cause"); }
            Check(affineDispatchScope==null,"exception releases scope");
        }
        private void BoundedDispatchScope()
        {
            const int rhs=(int)ExperimentalDuctSolverMode.RhsOnly;
            const AffineBackend bounded=AffineBackend.BoundedInterior;
            var passive=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,0,0,false,false,true);
            var graph=new DuctNetwork();
            var existing=CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6);
            Check(existing.Backend==AffineBackend.Existing,"default backend stays off");
            using(EnterAffineDispatch(BindIndependentPassiveGraph(existing,passive,graph)))
                Check(RequireAffineDispatch().Backend==AffineBackend.Existing,"default survives binding");
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,backend:(AffineBackend)42),
                "unknown affine backend");
#if AO_B10_BOUNDED
            var fan=AffineCycleAdmission.AssessTopology(true,true,true,250,250,42,4,0,1,0,false,false,true,false,true);
            var sky=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,0,1,false,false,true,true);
            var jet=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,0,0,true,false,true,false,false,true);
            var unsupported=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,1,0,false,false,true);
            var ids=new[]{11,12,13,14};
            var layout=new AffineCycleAdmission.PoweredLayout(10,ids,15);
            var powered=AffineCycleAdmission.RestrictPowered(fan,4,4,1f,true,layout:layout);
            Reject(()=>CaptureIndependentPassiveDispatch(AffineCycleAdmission.RestrictPowered(fan,4,4,1f,true),
                rhs,2000,40,4,backend:bounded),"bounded backend envelope");
            var ramp=AffineCycleAdmission.RestrictPowered(fan,4,4,.5f,true,18,layout);
            var rampDispatch=CaptureIndependentPassiveDispatch(ramp,rhs,2000,40,4);
            Check(BindIndependentPassiveGraph(rampDispatch,ramp,graph).Powered.RampCycle==18,"historical ramp remains existing");
            Reject(()=>CaptureIndependentPassiveDispatch(ramp,rhs,2000,40,4,backend:bounded),"bounded backend envelope");
            var fullRamp=AffineCycleAdmission.RestrictPowered(fan,4,4,1f,true,25,layout);
            Reject(()=>CaptureIndependentPassiveDispatch(fullRamp,rhs,2000,40,4,backend:bounded),"bounded backend envelope");
            Reject(()=>CaptureIndependentPassiveDispatch(unsupported,rhs,2000,20,6,backend:bounded),"topology not admitted");
            Reject(()=>CaptureIndependentPassiveDispatch(sky,rhs,2000,20,6,backend:bounded),"unobserved WorkingOnly");
            Reject(()=>CaptureIndependentPassiveDispatch(jet,rhs,2000,20,6,backend:bounded),"unobserved WorkingOnly");
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,
                GuardedPortBlock.SeedPolicy.HighInitialCoarse,bounded),"unobserved WorkingOnly");
            Reject(()=>CaptureIndependentPassiveDispatch(passive,2/*unsupported mode*/,
                2000,20,6,backend:bounded),"unobserved WorkingOnly");
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,5,backend:bounded),"bounded backend envelope");
            Reject(()=>CaptureIndependentPassiveDispatch(fan,rhs,2000,20,6,backend:bounded),"bounded backend envelope");
            var lowSeed=GuardedPortBlock.SeedPolicy.InitialCoarse;
            var highSeed=GuardedPortBlock.SeedPolicy.HighInitialCoarse;
            foreach(int seed in new[]{600,1600,4000})
            {
                bool high=seed==4000;
                var witness=CaptureIndependentPassiveDispatch(passive,rhs,2000,high?40:20,
                    high?40:seed==1600?20:6,high?highSeed:lowSeed,bounded,isolatedSeedPa:seed);
                Check(BindIndependentPassiveGraph(witness,passive,graph).IsolatedSeedPa==seed,"isolated R01 binding");
            }
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,lowSeed,bounded,
                isolatedSeedPa:1600),"bounded backend envelope");
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,40,40,lowSeed,bounded,
                isolatedSeedPa:4000),"invalid isolated seed");
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,lowSeed,bounded,
                AffineCycleAdmission.MapKind.PassivePair,600),"invalid isolated seed");
            var pair=AffineCycleAdmission.MapKind.PassivePair;
            var fullFan=AffineCycleAdmission.MapKind.FullFan;
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,mapOwner:pair),"map ownership");
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,backend:bounded,mapOwner:fullFan),"map ownership");
            Reject(()=>CaptureIndependentPassiveDispatch(fan,rhs,2000,40,4,backend:bounded,mapOwner:fullFan),"map ownership");
            Reject(()=>CaptureIndependentPassiveDispatch(powered,rhs,2000,40,4,backend:bounded,mapOwner:pair),"map ownership");
            var issued=CaptureIndependentPassiveDispatch(powered,rhs,2000,40,4,backend:bounded,mapOwner:fullFan);
            using(EnterAffineDispatch(BindIndependentPassiveGraph(issued,powered,graph)))
                Check(RequireAffineDispatch().MapOwner==fullFan,
                    "map-owned fan without observer");
            var selected=CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,backend:bounded,mapOwner:pair);
            Check(selected.IndependentPassive && selected.Backend==bounded && selected.Graph==null,"explicit bounded selection");
            Reject(()=>EnterAffineDispatch(selected),"unbound independent");
            Reject(()=>new LocalAtmosphereEngine().BindIndependentPassiveGraph(selected,passive,graph),"graph not admitted");
            Reject(()=>BindIndependentPassiveGraph(selected,fan,graph),"graph not admitted");
            var bound=BindIndependentPassiveGraph(selected,passive,graph);
            Reject(()=>new LocalAtmosphereEngine().EnterAffineDispatch(bound),"foreign independent");
            Reject(()=>BindIndependentPassiveGraph(bound,passive,new DuctNetwork()),"graph not admitted");
            Check(bound.MapOwner==pair && bound.Backend==bounded && bound.Graph==graph && !bound.Matches(selected) && !bound.Matches(existing),
                "bound backend and ownership");
            using(EnterAffineDispatch(bound))
            {
                Check(RequireAffineDispatch().Backend==bounded,"bounded authority without a trace");
                Check(Prepare(graph),"bounded preparation");
                AcquireDynamicPreparation(graph); Record(graph); Finish(graph);
            }
            Array.Fill(ObstacleMask,1f);
            var multi=new DuctNetwork {
                Fans=new[]{new DuctNetwork.FanSpec{Id=10},new DuctNetwork.FanSpec{Id=11}},
                FanSpeed=new[]{.25f,.75f}, GrilleOpening=new[]{1f,.5f},
                Grilles=new[]{new DuctNetwork.GrilleSpec{Id=1,Port=6,Floor=true},new DuctNetwork.GrilleSpec{Id=2,Port=7,Floor=true}}
            };
            var commands=new AffineCycleAdmission.DeviceCommands(new[]{11,10},new[]{.75f,.25f},new[]{2,1},new[]{.5f,1f});
            var general=CaptureGeneralDuctDispatch(multi,commands);
            Check(general.Graph==multi && general.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct &&
                general.FanCandidate && general.RecordLimitQ==4 && general.GeneralCommands==commands,"general bounded authority");
            using(EnterAffineDispatch(general))
            {
                multi.FanSpeed[1]=.125f;
                Reject(()=>Prepare(multi),"Recovery fan target was not applied");
                multi.FanSpeed[1]=.75f;
                Check(Prepare(multi),"general prepared graph and commands");
                Reject(()=>SolveGeneralClosedAtmosphere<int>(general,()=>throw new Exception("unexpected callback")),"general closed authority");
                AcquireDynamicPreparation(multi); Record(multi); Finish(multi);
            }
            // A connected, commanded-open grille becomes inactive only
            // because its actual receiving cell is solid at admission.
            ObstacleMask[6]=ObstacleMask[7]=0f;
            var blockedGraph=new DuctNetwork {
                GrilleOpening=new[]{1f,1f}, Open=new[]{false,false}, Ys=new double[4], FanSpeed=new float[0]
            };
            var blockedCommands=new AffineCycleAdmission.DeviceCommands(new int[0],new float[0],new[]{1,2},new[]{1f,1f});
            var blocked=CaptureGeneralDuctDispatch(blockedGraph,blockedCommands);
            Check(!blocked.GeneralHasCoupling && blocked.GeneralCommands.HasActiveGrille && GeneralPortsMatch(blocked),"blocked commands remain open");
            using(EnterAffineDispatch(blocked))
            {
                Check(Prepare(blockedGraph),"blocked graph preparation");
                Check(SolveGeneralClosedAtmosphere(blocked,()=>19)==19,"blocked graph zero response");
                Finish(blockedGraph);
            }
            ObstacleMask[6]=1f;
            Check(!GeneralPortsMatch(blocked),"reopened receiver invalidates old subset");
            var partiallyBlocked=CaptureGeneralDuctDispatch(blockedGraph,blockedCommands);
            Check(partiallyBlocked.GeneralHasCoupling && partiallyBlocked.GeneralPortOpen(0) &&
                !partiallyBlocked.GeneralPortOpen(1),"one reopened port in coupled subset");
            ObstacleMask[7]=float.NaN;
            Reject(()=>CaptureGeneralDuctDispatch(blockedGraph,blockedCommands),"invalid general receiver mask");
            ObstacleMask[7]=1f;
            Console.WriteLine("PASS general blocked receiver, exact zero response, reopen and stale subset refusal");
            var closedCommands=new AffineCycleAdmission.DeviceCommands(new[]{10,11},new[]{.25f,.75f},new[]{1,2},new[]{0f,.001f});
            DuctNetwork ClosedGraph() => new DuctNetwork {
                Fans=new[]{new DuctNetwork.FanSpec{Id=10},new DuctNetwork.FanSpec{Id=11}},
                FanSpeed=new[]{.25f,.75f}, GrilleOpening=new[]{0f,.001f}, Open=new[]{false,false},
                Ys=new double[4], F0s=new double[2]
            };
            var closedGraph=ClosedGraph();
            var closedDispatch=CaptureGeneralDuctDispatch(closedGraph,closedCommands);
            using(EnterAffineDispatch(closedDispatch))
            {
                Check(Prepare(closedGraph),"closed preparation still owns graph");
                int calls=0;
                int result=SolveGeneralClosedAtmosphere(closedDispatch,()=>{
                    Check(Ducts==null && closedGraph.Prepared && !closedGraph.Recorded,"detached atmospheric solve");
                    Pressure.Read[6]=.25f; Pressure.Read[7]=.5f; calls++; return 42;
                });
                Check(result==42 && calls==1 && ReferenceEquals(Ducts,closedGraph) && closedGraph.Recorded &&
                    closedGraph.FRecorded[0]==0 && closedGraph.FRecorded[1]==0 && closedGraph.PortEvalUnits[0]==.25 &&
                    closedGraph.PortEvalUnits[1]==.5,"closed zero Record on original graph");
                Reject(()=>SolveGeneralClosedAtmosphere(closedDispatch,()=>0),"general closed authority");
                Finish(closedGraph);
            }
            foreach(int fault in new[]{0,1,2,3})
            {
                closedGraph=ClosedGraph(); closedDispatch=CaptureGeneralDuctDispatch(closedGraph,closedCommands);
                if(fault==0) closedGraph.Ys[0]=1;
                if(fault==1) closedGraph.Fs[0]=1;
                using(EnterAffineDispatch(closedDispatch))
                {
                    Check(Prepare(closedGraph),"fault witness prepared");
                    int calls=0;
                    corruptRecord=fault==3;
                    try
                    {
                        Reject(()=>SolveGeneralClosedAtmosphere(closedDispatch,()=>{
                            calls++; if(fault==2)throw new InvalidOperationException("injected closed atmosphere"); return 0;
                        }),fault==0?"inactive response row/column":fault==1?"general closed response is not zero":
                            fault==2?"injected closed atmosphere":"general closed Record mismatch");
                    }
                    finally { corruptRecord=false; }
                    Check(calls==(fault<2?0:1) && ReferenceEquals(Ducts,closedGraph) &&
                        dynamicPreparationLease==null && dynamicPreparationReceipt==null,"closed refusal leaves no Finish receipt");
                    Reject(()=>Finish(closedGraph),"dynamic Finish without Record receipt");
                }
            }
            foreach(bool empty in new[]{false,true})
            {
                var detachedGraph=new DuctNetwork {
                    Grilles=empty?new DuctNetwork.GrilleSpec[0]:new[]{new DuctNetwork.GrilleSpec{Id=1,Port=6,Floor=true}},
                    GrilleComponent=empty?new int[0]:new[]{-1}, GrilleOpening=empty?new float[0]:new[]{1f},
                    Open=empty?new bool[0]:new[]{false}, ComponentGrilles=new int[0], ComponentGrilleCount=new[]{0},
                    ComponentGrilleStart=new[]{0}, ComponentYOffset=new[]{0}, Ys=new[]{0d},
                    F0s=new double[empty?0:1], Fs=new double[empty?0:1], FRecorded=new double[empty?0:1],
                    PortEvalUnits=new double[empty?0:1], FanSpeed=new float[0]
                };
                var detachedCommands=new AffineCycleAdmission.DeviceCommands(new int[0],new float[0],
                    empty?new int[0]:new[]{1},empty?new float[0]:new[]{1f});
                var detachedDispatch=CaptureGeneralDuctDispatch(detachedGraph,detachedCommands);
                Check(!detachedDispatch.GeneralHasCoupling && detachedCommands.HasActiveGrille==!empty,"connection versus opening");
                using(EnterAffineDispatch(detachedDispatch))
                {
                    Check(Prepare(detachedGraph),"detached graph preparation");
                    Check(SolveGeneralClosedAtmosphere(detachedDispatch,()=>17)==17 && detachedGraph.Recorded,
                        "portless or disconnected zero-response Record");
                    Finish(detachedGraph);
                }
            }
            Console.WriteLine("PASS general closed/portless/disconnected atmosphere bridge, exact zero response, one receipt, failure containment");
            var stopped=CaptureIndependentPassiveDispatch(fan,rhs,2000,40,4,backend:bounded);
            Check(BindIndependentPassiveGraph(stopped,fan,graph).Backend==bounded,"bounded stopped fan");
            var stoppedMap=AffineCycleAdmission.MapKind.StoppedFan;
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,backend:bounded,mapOwner:stoppedMap),"map ownership");
            Reject(()=>CaptureIndependentPassiveDispatch(powered,rhs,2000,40,4,backend:bounded,mapOwner:stoppedMap),"map ownership");
            var stoppedGraph=new DuctNetwork {
                Fans=new[]{new DuctNetwork.FanSpec{Id=10}}, Open=new[]{true,true,true,true},
                Grilles=new[]{new DuctNetwork.GrilleSpec{Id=1,Port=6,Floor=true}, new DuctNetwork.GrilleSpec{Id=2,Port=7,Floor=true},
                    new DuctNetwork.GrilleSpec{Id=3,Port=11,Floor=true}, new DuctNetwork.GrilleSpec{Id=4,Port=12,Floor=true}},
                GrilleComponent=new[]{0,0,0,0}, ComponentGrilles=new[]{0,1,2,3}, ComponentGrilleCount=new[]{4},
                Ys=new double[16], F0s=new double[4]
            };
            var stoppedOwner=CaptureIndependentPassiveDispatch(fan,rhs,2000,40,4,backend:bounded,mapOwner:stoppedMap);
            Reject(()=>BindIndependentPassiveGraph(stoppedOwner,powered,stoppedGraph),"graph not admitted");
            var stoppedBound=BindIndependentPassiveGraph(stoppedOwner,fan,stoppedGraph);
            using(EnterAffineDispatch(stoppedBound))
            {
                Check(stoppedBound.MapOwner==stoppedMap && !stoppedBound.Powered.Active,
                    "stopped map owner without powered command or observer");
                stoppedGraph.ComponentCount=2;
                Reject(()=>Prepare(stoppedGraph),"prepared stopped fan changed");
                Check(!AffineCycleAdmission.MapSupports(stoppedMap,2,4,3,true,default) &&
                    AffineCycleAdmission.MapSupports(stoppedMap,2,4,3,true,default,true) &&
                    !AffineCycleAdmission.MapSupports(stoppedMap,2,4,2,true,default,true) &&
                    !AffineCycleAdmission.MapSupports(AffineCycleAdmission.MapKind.FullFan,2,4,3,true,default,true),
                    "split requires stopped hardware and unchanged joint support");
                stoppedGraph.ComponentCount=1;
                stoppedGraph.Open[1]=false;
                Reject(()=>Prepare(stoppedGraph),"prepared stopped fan grille changed");
                stoppedGraph.Open[1]=true;
                stoppedGraph.HasFanMomentum=true;
                Reject(()=>Prepare(stoppedGraph),"prepared stopped fan changed");
                stoppedGraph.HasFanMomentum=false;
                stoppedGraph.FanSpeed[0]=1f;
                Reject(()=>Prepare(stoppedGraph),"prepared stopped fan changed");
                stoppedGraph.FanSpeed[0]=0f;
                Check(dynamicPreparationLease==null && Prepare(stoppedGraph),"stopped map prepares after clean inputs");
                AcquireDynamicPreparation(stoppedGraph);
                AbandonDynamicPreparation();
            }
            var moving=CaptureIndependentPassiveDispatch(powered,rhs,2000,40,4,backend:bounded);
            Reject(()=>BindIndependentPassiveGraph(moving,fan,graph),"graph not admitted");
            var stale=AffineCycleAdmission.RestrictPowered(fan,4,3,1f,true,
                layout:new AffineCycleAdmission.PoweredLayout(10,ids,11));
            Reject(()=>BindIndependentPassiveGraph(moving,stale,graph),"graph not admitted");
            var boundPowered=BindIndependentPassiveGraph(moving,powered,graph);
            Check(boundPowered.Backend==bounded && boundPowered.FanCandidate && boundPowered.Powered.Matches(powered.Powered),
                "bounded powered authority survives binding");
            Check(CaptureIndependentPassiveDispatch(powered,rhs,2000,40,4).Backend==AffineBackend.Existing,
                "explicit solve leaves default selection unchanged");

            AffineCycleAdmission.TopologyDecision Endpoint(float target,int closeId,int count=4,int mask=15,int fanId=10)
                => AffineCycleAdmission.RestrictEndpointFan(fan,4,count,target,true,
                    new AffineCycleAdmission.PoweredLayout(fanId,ids,mask),closeId);
            var staged=AffineCycleAdmission.MapKind.StagedFan;
            AffineCycleAdmission.TopologyDecision Stage(float target,int mask=15)
                => AffineCycleAdmission.RestrictStagedFan(fan,4,4,target,true,
                    new AffineCycleAdmission.PoweredLayout(10,ids,mask));
            foreach(var target in new[]{0f,0.1f,0.5f,1f})
            {
                var selectedStage=Stage(target);
                var req=CaptureIndependentPassiveDispatch(selectedStage,rhs,2000,40,4,backend:bounded,mapOwner:staged);
                var boundStage=BindIndependentPassiveGraph(req,selectedStage,graph);
                Check(boundStage.Powered.Target==target && !boundStage.Powered.RampCycle.HasValue &&
                    AffineCycleAdmission.MapSupports(staged,1,4,3,true,boundStage.Powered) &&
                    !AffineCycleAdmission.MapSupports(staged,1,4,2,true,boundStage.Powered),"staged command and support");
                using(EnterAffineDispatch(boundStage))
                    Check(ReferenceEquals(RequireAffineDispatch(),boundStage),
                        "staged fan without trace");
                Reject(()=>BindIndependentPassiveGraph(req,Stage(target==1f?0f:1f),graph),"graph not admitted");
                Reject(()=>CaptureIndependentPassiveDispatch(selectedStage,rhs,2000,40,4,backend:bounded),"map ownership");
                Reject(()=>CaptureIndependentPassiveDispatch(selectedStage,rhs,2000,40,4,backend:bounded,mapOwner:fullFan),"map ownership");
            }
            foreach(var bad in new[]{Stage(float.NaN),Stage(.25f),Stage(.5f,11),Stage(-1f)})
                Check(bad.SelectedRoute==AffineCycleAdmission.Route.Reject,"unsupported staged command");
            var off=Endpoint(0f,13);
            var full=Endpoint(1f,13);
            var closed=Endpoint(1f,13,3,11);
            Reject(()=>CaptureIndependentPassiveDispatch(off,rhs,2000,40,4),"endpoint fan requires bounded backend");
            var openFan=AffineCycleAdmission.MapKind.OpenFan;
            foreach(var open in new[]{off,full})
            {
                var request=CaptureIndependentPassiveDispatch(open,rhs,2000,40,4,backend:bounded,mapOwner:openFan);
                Check(BindIndependentPassiveGraph(request,open,graph).MapOwner==openFan,"map endpoint command");
            }
            Reject(()=>CaptureIndependentPassiveDispatch(closed,rhs,2000,40,4,backend:bounded,mapOwner:openFan),"map ownership");
            Reject(()=>CaptureIndependentPassiveDispatch(off,rhs,2000,40,4,backend:bounded,mapOwner:fullFan),"map ownership");
            foreach(var endpoint in new[]{off,full,closed})
            {
                var command=CaptureIndependentPassiveDispatch(endpoint,rhs,2000,40,4,backend:bounded);
                var current=BindIndependentPassiveGraph(command,endpoint,graph);
                Check(current.Powered.Active && current.Powered.CloseGrilleId==13
                    && current.Powered.Target==endpoint.Powered.Target && !current.Powered.RampCycle.HasValue,
                    "bound endpoint preserves target and close owner");
                using(EnterAffineDispatch(current))
                    Check(ReferenceEquals(RequireAffineDispatch(),current),
                        "endpoint authority without regression trace");
            }
            var endpointFull=CaptureIndependentPassiveDispatch(full,rhs,2000,40,4,backend:bounded);
            foreach(var changed in new[]{off,closed,powered,Endpoint(1f,14)})
                Reject(()=>BindIndependentPassiveGraph(endpointFull,changed,graph),"graph not admitted");
            var endpointMap=AffineCycleAdmission.MapKind.EndpointFan;
            foreach(var endpoint in new[]{off,full,closed})
            {
                var request=CaptureIndependentPassiveDispatch(endpoint,rhs,2000,40,4,backend:bounded,mapOwner:endpointMap);
                var boundEndpoint=BindIndependentPassiveGraph(request,endpoint,graph);
                bool closing=endpoint.Powered.OpenCount==3;
                Check(boundEndpoint.MapOwner==endpointMap && boundEndpoint.Powered.Active &&
                    boundEndpoint.Powered.CloseGrilleId==13 && boundEndpoint.Powered.Target==endpoint.Powered.Target &&
                    boundEndpoint.Powered.MatchesPrepared(new[]{true,true,!closing,true}) &&
                    !boundEndpoint.Powered.MatchesPrepared(new[]{true,true,true,false}),
                    "endpoint map preserves target and prepared grille mask");
                using(EnterAffineDispatch(boundEndpoint))
                    Check(ReferenceEquals(RequireAffineDispatch(),boundEndpoint),
                        "endpoint map authority without regression trace");
            }
            var mapFull=CaptureIndependentPassiveDispatch(full,rhs,2000,40,4,backend:bounded,mapOwner:endpointMap);
            foreach(var changed in new[]{off,closed,powered,Endpoint(1f,14),Endpoint(1f,13,fanId:20)})
                Reject(()=>BindIndependentPassiveGraph(mapFull,changed,graph),"graph not admitted");
            Reject(()=>CaptureIndependentPassiveDispatch(powered,rhs,2000,40,4,backend:bounded,mapOwner:endpointMap),
                "map ownership");
#else
            Reject(()=>CaptureIndependentPassiveDispatch(passive,rhs,2000,20,6,backend:bounded),
                "bounded affine backend unavailable in this build");
#endif
        }
        private void R09InactiveDispatch()
        {
            const int rhs=(int)ExperimentalDuctSolverMode.RhsOnly;
            const AffineBackend bounded=AffineBackend.BoundedInterior;
#if AO_B10_BOUNDED
            const AffineBackend activeBackend=bounded;
#else
            const AffineBackend activeBackend=AffineBackend.Existing;
#endif
            var graph=new DuctNetwork();
            AffineCycleAdmission.TopologyDecision Assess(bool requested)
                => AffineCycleAdmission.AssessTopology(requested,true,true,5,5,2,graph.Grilles.Length,
                    0,0,0,false,false,true,allClosed:Array.TrueForAll(graph.Open, open=>!open));
            var selected=CaptureIndependentPassiveDispatch(Assess(true),rhs,2000,20,6,backend:activeBackend);

            Array.Clear(graph.Open,0,graph.Open.Length);
            var inactive=Assess(true);
            Check(inactive.SelectedRoute==AffineCycleAdmission.Route.ExistingSelection
                && inactive.Reason==AffineCycleAdmission.TopologyReason.NoCoupling,
                "closed passive graph keeps the existing route even with a request");
            Reject(()=>CaptureIndependentPassiveDispatch(inactive,rhs,2000,20,6,backend:bounded),
                "topology not admitted");
            Reject(()=>BindIndependentPassiveGraph(selected,inactive,graph),"graph not admitted");

            // Exercise the source-linked lease and Finish boundary after the
            // inactive map selector would pass a null dispatch to the worker.
            using(EnterAffineDispatch(null))
            {
                Check(RequireAffineDispatch()==null,"inactive scope has no affine dispatch");
                Ducts=graph;
                graph.Prepared=true;
                Reject(()=>AcquireDynamicPreparation(graph),"missing current solve lease");
                Finish(graph);
                Check(dynamicPreparation==null && dynamicPreparationLease==null && dynamicPreparationReceipt==null,
                    "closed graph used the ordinary Finish boundary without allocating an affine owner");
            }

            graph.Open[0]=true;
            Check(Assess(true).Reason==AffineCycleAdmission.TopologyReason.PassiveCandidate
                && Assess(false).Reason==AffineCycleAdmission.TopologyReason.NoRequest,
                "opening a grille invalidates inactivity without automatically opting in");
        }
        private void ResourcePreflight()
        {
            var n=new DuctNetwork(); bool called=false;
            Action prepare=()=>PrepareForTest(n,()=>{called=true;Ducts=n;n.Prepared=true;return true;});
            // The resource budget applies only under an independent dispatch scope.
            using(IndependentScope(n))
            {
                n.Grilles=new DuctNetwork.GrilleSpec[17];
                Reject(prepare,"FullGrilles");
                Check(!called && Ducts==null && dynamicPreparationLease==null &&
                    dynamicPreparation.CurrentStage==DuctPreparationIdentity.Stage.Empty,"pre-prepare grille rejection");
                n=new DuctNetwork(); Width=513;Height=512;
                Reject(prepare,"GridCells");Check(!called && Ducts==null && dynamicPreparationLease==null,"pre-prepare grid rejection");
                Width=Height=5;n.Ys=new double[5];
                Reject(prepare,"response packing bounds");
                Check(called && Ducts==null && dynamicPreparationLease==null &&
                    dynamicPreparation.CurrentStage==DuctPreparationIdentity.Stage.Empty,"post-prepare packing rejection");
            }
            n=new DuctNetwork();
            using(IndependentScope(n))
            {
                Check(Prepare(n),"valid prepare after detached rejection");
                Check(AcquireDynamicPreparation(n)==1,"resource rejection consumed generation");
                Record(n);Finish(n);
            }

            // An independently admitted candidate requires the same preflight.
            var decision=AffineCycleAdmission.AssessTopology(true,true,true,5,5,2,2,0,0,0,false,false,true);
            n=new DuctNetwork();called=false;
            var independent=CaptureIndependentPassiveDispatch(decision,2,2000,20,6);
            var bound=BindIndependentPassiveGraph(independent,decision,n);
            using(EnterAffineDispatch(bound))
            {
                Width=513;Height=512;
                Reject(()=>PrepareForTest(n,()=>{called=true;Ducts=n;n.Prepared=true;return true;}),"GridCells");
                Check(!called && Ducts==null && dynamicPreparationLease==null,"independent oversized preflight");
                Width=Height=5;
                Check(PrepareForTest(n,()=>{called=true;Ducts=n;n.Prepared=true;return true;}) && called,
                    "independent in-bounds prepare reached callback");
                Check(AcquireDynamicPreparation(n)==2,"independent preflight generation");
                Record(n);Finish(n);
            }
        }
        private void AffineRecordBridge()
        {
            var n=new DuctNetwork(); Check(Prepare(n),"prepare");
            long generation=AcquireDynamicPreparation(n);
            // Manufactured terminal operands, not an independent numerical solve.
            // The existing AffinePortLayout suite exercises the actual kernel.
            var final=new GuardedPortBlock.Input { Sweeps=24, Pressure=new float[25] };
            final.Pressure[6]=1; final.Pressure[7]=1;
            var result=new AffineDynamicSolve.Result { Generation=generation,
                Solve=new DynamicGuardedSolve.Result { Final=final }, FullFlow=new[]{2d,-2d}, PortUnits=new[]{1d,1d} };
            var exact=new[]{2d,-2d}; var policy=new AffineDynamicSolve.RecordPolicy(2,true);
            bool started=false, rates=false;
            Action publish=()=>PublishAffineRecord(n,result,exact,policy,24,()=>{rates=true;},ref started);
            Action untouched=()=>Check(!started && !rates && !n.Recorded && dynamicPreparationReceipt==null
                && LastSolveSweeps==0 && Pressure.Read[6]==0 && n.Fs[0]==0,"pre-write rejection mutated state");
            result.Generation++; Reject(publish,"stale or repeated"); untouched(); result.Generation=generation;
            Reject(()=>PublishAffineRecord(n,result,exact,default(AffineDynamicSolve.RecordPolicy),24,()=>{rates=true;},ref started),"not authorized"); untouched();
            Reject(()=>PublishAffineRecord(n,result,exact,new AffineDynamicSolve.RecordPolicy(1,true),24,()=>{rates=true;},ref started),"transport screen"); untouched();
            final.Pressure[7]=-1;result.PortUnits[1]=-1;
            Reject(publish,"affine Record vacuum port pressure below storage floor"); untouched();
            final.Pressure[7]=1;result.PortUnits[1]=1;
            exact[0]=1; Reject(publish,"Record operands"); untouched(); exact[0]=2;
            result.PortUnits[0]=0; Reject(publish,"port pressure mismatch"); untouched(); result.PortUnits[0]=1;
            n.Ys[0]=2; Reject(publish,"response changed"); untouched(); n.Ys[0]=1;
            publish(); Check(started && rates && n.Recorded && dynamicPreparationReceipt!=null && LastSolveSweeps==24
                && Pressure.Read[6]==1 && n.FRecorded[0]==2,"successful Record and receipt");
            Finish(n);
            Check(dynamicPreparationLease==null && dynamicPreparationReceipt==null,"receipt consumed");
            // Separate cycle, inject after first boundary write. Outer caller
            // owns restoration; a failed helper must not mint a receipt.
            Check(Prepare(n),"second prepare");result.Generation=AcquireDynamicPreparation(n);started=false;
            corruptRecord=true;Reject(publish,"Record mismatch");
            Check(started && n.Recorded && dynamicPreparationReceipt==null,"post-write fault misclassified or issued receipt");
            AbandonDynamicPreparation();RejectNoReceipt(n);
        }
        private void AffineOperatorBridge()
        {
            var n=new DuctNetwork(); Check(Prepare(n),"prepare");
            long serial=AcquireDynamicPreparation(n);
            var alpha=new float[25];var beta=new float[25];var pn=new float[25];var rhs=new float[25];
            var omega=new float[25];var groups=new[]{new[]{6,7}};
            Pressure.Read[6]=1;Pressure.Read[7]=-1;
            var a=BuildPreparedAffineInput(24,alpha,beta,pn,rhs,omega,groups,null,2000,20,false);
            Check(chokeChecks==1 && ReferenceEquals(a.Pressure,Pressure.Read) && ReferenceEquals(a.X,FaceOpenX)
                && ReferenceEquals(a.Z,FaceOpenZ) && ReferenceEquals(a.Beta,beta) && ReferenceEquals(a.Rhs,rhs)
                && ReferenceEquals(a.Mask,ObstacleMask) && ReferenceEquals(a.Alpha,alpha) && ReferenceEquals(a.Pn,pn)
                && ReferenceEquals(a.Omega,omega) && ReferenceEquals(a.CoarseGroups,groups) && a.Sweeps==24
                && a.PressureLimitPa==2000 && a.FlowLimitQ==20,"represented input binding");
            var u=new DynamicGuardedSolve.Update(a,4,false);u.X[6]=9;
            Reject(()=>AdvancePreparedAffineRows(u.Rows,beta,rhs,rhs,1,1,1,1,null,null),"epoch mismatch");
            Check(chokeCalls==0 && rhs[6]==0,"mismatch mutated live fields");u.X[6]=0;
            u.X[6]=-0.0f;
            Reject(()=>AdvancePreparedAffineRows(u.Rows,beta,rhs,rhs,1,1,1,1,null,null),"epoch mismatch");
            Check(chokeCalls==0,"signed zero change reached choke");u.X[6]=0;
            int stage=0;
            var effective=AdvancePreparedAffineRows(u.Rows,beta,rhs,rhs,1,1,1,1,
                ()=>{Check(stage++==0 && chokeCalls==0,"pre-choke order");},
                p=>{Check(stage++==1 && chokeCalls==1 && p[6]==1 && rhs[6]==5,"post-choke source order");p[6]=99;
                    var next=(float[])rhs.Clone();next[6]=8;return next;},
                u,(update,next)=>{Check(stage++==2 && update.Rhs[6]==0 && next[6]==8,"audit before epoch copy");});
            Check(stage==3 && u.X[6]==2 && u.Z[6]==3 && u.Beta[6]==4 && u.Rhs[6]==8
                && effective[6]==8 && rhs[6]==5 && Pressure.Read[6]==1,"represented update and detached pressure");
            u=new DynamicGuardedSolve.Update(a,12,false);
            Reject(()=>AdvancePreparedAffineRows(u.Rows,beta,rhs,rhs,1,1,1,1,null,p=>{throw new InvalidOperationException("source failure");}),"source failure");
            Check(chokeCalls==2 && u.X[6]==2 && u.Rhs[6]==5 && rhs[6]==5,"fault before epoch copy; outer rollback required");
            Pressure.Read[6]=.75f;
            u=new DynamicGuardedSolve.Update(a,16,false);
            Pressure.Read[6]=1;
            FaceOpenX[6]=u.X[6]=9;
            Reject(()=>AdvancePreparedAffineRows(u.Rows,beta,rhs,rhs,1,1,1,1,null,null,
                requireSupport:()=>{Check(chokeCalls==3 && FaceOpenX[6]==2 && u.X[6]==9,"support order");
                    throw new InvalidOperationException("support changed");}),"support changed");
            Check(chokePressure==.75f && u.Rows.Pressure[6]==.75f && Pressure.Read[6]==1,"wrong choke pressure");
            Check(u.X[6]==9 && rhs[6]==5,"support failure published rows");
            var checkpoint=new DynamicStateCheckpoint();checkpoint.ArraySlot(()=>Pressure.Read);
            var result=new AffineDynamicSolve.Result {Generation=serial,Solve=new DynamicGuardedSolve.Result {Final=a},FullFlow=new[]{2d,-2d}};
            result.Generation++;Reject(()=>RequirePreparedAffineTerminal(n,result,serial,checkpoint,beta,rhs),"terminal represented state");
            Check(n.Evaluations==0,"evaluated stale terminal");result.Generation=serial;
            result.FullFlow[0]=3;Reject(()=>RequirePreparedAffineTerminal(n,result,serial,checkpoint,beta,rhs),"terminal exact flow");
            result.FullFlow[0]=2;var exact=RequirePreparedAffineTerminal(n,result,serial,checkpoint,beta,rhs);
            Check(exact[0]==2 && exact[1]==-2 && n.Evaluations==2 && !n.Recorded && dynamicPreparationReceipt==null,
                "terminal comparison must not Record");
            var savedX=FaceOpenX;
            var savedZ=FaceOpenZ;
            u=new DynamicGuardedSolve.Update(a,16,false);
            try {
                Reject(()=>AdvancePreparedAffineRows(u.Rows,beta,rhs,rhs,1,1,1,1,null,null,
                    u,(update,next)=>{FaceOpenX=new float[Size];FaceOpenX[6]=99;FaceOpenZ=new float[Size-1];}),"updated affine row shape");
                Check(u.X[6]==savedX[6],"short row copied a prefix");
                Check(FaceOpenX[6]==99 && savedX[6]==2,"later invalid row rejected after earlier row was copied");
                Check(u.X[6]==savedX[6],"detached X changed before all epoch rows validated");
            } finally { FaceOpenX=savedX;FaceOpenZ=savedZ; }
            AbandonDynamicPreparation();
        }
        private void LegacyNoop()
        {
            var n=new DuctNetwork(); ConsumeDynamicFinish(n); AbandonDynamicPreparation();
            Check(dynamicPreparation==null,"ordinary path allocated owner");
            RejectNoReceipt(n);
            Check(dynamicPreparation==null,"missing independent receipt allocated owner");
            using(IndependentScope(n))
            {
                Check(Prepare(n),"independent prepare"); Check(AcquireDynamicPreparation(n)==1,"independent generation");
                Record(n); Finish(n);
                Reject(()=>ConsumeDynamicFinish(n),"without Record receipt");
            }
            ConsumeDynamicFinish(n);
        }
        private static void CheckpointEquality()
        {
            float pz=BitConverter.Int32BitsToSingle(0), nz=BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
            float nan1=BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00001)), nan2=BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00002));
            double dz=BitConverter.Int64BitsToDouble(0), dnz=BitConverter.Int64BitsToDouble(long.MinValue);
            double dnan1=BitConverter.Int64BitsToDouble(0x7ff8000000000001L), dnan2=BitConverter.Int64BitsToDouble(0x7ff8000000000002L);
            Check(DynamicStateCheckpoint.Equal<float>(null,null),"null equality");
            Check(!DynamicStateCheckpoint.Equal<float>(null,new float[0]),"null mismatch");
            Check(!DynamicStateCheckpoint.Equal(new float[0],new float[1]),"length mismatch");
            Check(DynamicStateCheckpoint.Equal(new float[0],new float[0]),"empty equality");
            float[] fs={pz,nz,nan1,nan2,float.PositiveInfinity,float.NegativeInfinity,1f,-2f};
            double[] ds={dz,dnz,dnan1,dnan2,double.PositiveInfinity,double.NegativeInfinity,1d,-2d};
            foreach(float x in fs)foreach(float y in fs)
                Check(DynamicStateCheckpoint.Equal(new[]{x},new[]{y})==(BitConverter.SingleToInt32Bits(x)==BitConverter.SingleToInt32Bits(y)),"float bit equality");
            foreach(double x in ds)foreach(double y in ds)
                Check(DynamicStateCheckpoint.Equal(new[]{x},new[]{y})==(BitConverter.DoubleToInt64Bits(x)==BitConverter.DoubleToInt64Bits(y)),"double bit equality");
            Check(DynamicStateCheckpoint.Equal(new[]{1,2},new[]{1,2})&&!DynamicStateCheckpoint.Equal(new[]{1,2},new[]{1,3}),"int equality");
            Check(DynamicStateCheckpoint.Equal(new[]{true,false},new[]{true,false})&&!DynamicStateCheckpoint.Equal(new[]{true},new[]{false}),"bool equality");
            Check(DynamicStateCheckpoint.Equal(new string[]{null,"a"},new string[]{null,"a"})&&!DynamicStateCheckpoint.Equal(new[]{"a"},new[]{"b"}),"reference equality semantics");
            var field=new float[62500];field[0]=nan1;field[field.Length-1]=nz;
            var original=field;var checkpoint=new DynamicStateCheckpoint();checkpoint.ArraySlot(()=>field,v=>field=v);
            Check(checkpoint.Matches(),"initial checkpoint");field[field.Length-1]=pz;
            Check(!checkpoint.Matches(),"signed zero mutation");checkpoint.Restore();
            Check(checkpoint.Matches()&&ReferenceEquals(field,original)&&BitConverter.SingleToInt32Bits(field[field.Length-1])==BitConverter.SingleToInt32Bits(nz),"restore bits");
            field=(float[])original.Clone();Check(!checkpoint.Matches(),"array identity mismatch");checkpoint.Restore();
            Check(ReferenceEquals(field,original)&&checkpoint.Matches(),"restore identity");
            var other=(float[])field.Clone();other[0]=nan2;Check(!DynamicStateCheckpoint.Equal(field,other),"early NaN payload mismatch");
            // Exercise unaligned lengths and first/middle/last mismatches,
            // including beyond the vector tail and the full R10 map length.
            foreach(int n in new[]{1,3,7,8,9,15,16,17,31,32,33,63,64,65,62500})
            {
                var fx=new float[n];var dx=new double[n];
                for(int i=0;i<n;i++){fx[i]=fs[i%fs.Length];dx[i]=ds[i%ds.Length];}
                var fy=(float[])fx.Clone();var dy=(double[])dx.Clone();
                Check(DynamicStateCheckpoint.Equal(fx,fy)&&DynamicStateCheckpoint.Equal(dx,dy),"multi-element bit equality");
                foreach(int i in new[]{0,n/2,n-1})
                {
                    int fb=BitConverter.SingleToInt32Bits(fy[i]);long db=BitConverter.DoubleToInt64Bits(dy[i]);
                    fy[i]=BitConverter.Int32BitsToSingle(fb^unchecked((int)0x80000000));
                    dy[i]=BitConverter.Int64BitsToDouble(db^long.MinValue);
                    Check(!DynamicStateCheckpoint.Equal(fx,fy)&&!DynamicStateCheckpoint.Equal(dx,dy),"multi-element bit mismatch");
                    fy[i]=fx[i];dy[i]=dx[i];
                }
            }
            Console.WriteLine("checkpoint bitwise equality and restoration PASS");
        }
        private static bool PreviousValueEqual<T>(T[] a,T[] b)
        {
            var comparer=System.Collections.Generic.EqualityComparer<T>.Default;
            for(int i=0;i<a.Length;i++)if(!comparer.Equals(a[i],b[i]))return false;
            return true;
        }
        private static void CheckpointTopologyEquality()
        {
            Check(DynamicStateCheckpoint.Equal<int>(null,null)&&DynamicStateCheckpoint.Equal<bool>(null,null),"topology null equality");
            Check(!DynamicStateCheckpoint.Equal<int>(null,new int[0])&&!DynamicStateCheckpoint.Equal<bool>(new bool[0],null),"topology null mismatch");
            Check(!DynamicStateCheckpoint.Equal(new int[0],new int[1])&&!DynamicStateCheckpoint.Equal(new bool[0],new bool[1]),"topology length mismatch");
            Check(DynamicStateCheckpoint.Equal(new int[0],new int[0])&&DynamicStateCheckpoint.Equal(new bool[0],new bool[0]),"topology empty equality");
            foreach(int n in new[]{1,3,7,8,9,15,16,17,31,32,33,63,64,65,62500})
            {
                var ids=new int[n];var holes=new bool[n];
                for(int i=0;i<n;i++){ids[i]=i%3==0?int.MinValue:i%3==1?int.MaxValue:i;holes[i]=i%3==0;}
                var otherIds=(int[])ids.Clone();var otherHoles=(bool[])holes.Clone();
                Check(DynamicStateCheckpoint.Equal(ids,otherIds)&&DynamicStateCheckpoint.Equal(holes,otherHoles),"topology equal arrays");
                foreach(int i in new[]{0,n/2,n-1})
                {
                    otherIds[i]^=1;otherHoles[i]=!otherHoles[i];
                    Check(!DynamicStateCheckpoint.Equal(ids,otherIds)&&!DynamicStateCheckpoint.Equal(holes,otherHoles),"topology mutation");
                    otherIds[i]=ids[i];otherHoles[i]=holes[i];
                }
            }
            var cells=new int[62500];var hole=new bool[62500];
            var origCells=cells;var origHole=hole;
            var checkpoint=new DynamicStateCheckpoint();checkpoint.ArraySlot(()=>cells,v=>cells=v);checkpoint.ArraySlot(()=>hole,v=>hole=v);
            cells[31250]=42;Check(!checkpoint.Matches(),"enclosure mutation");checkpoint.Restore();
            hole[62499]=true;Check(!checkpoint.Matches(),"hole mutation");checkpoint.Restore();
            cells=(int[])cells.Clone();hole=(bool[])hole.Clone();Check(!checkpoint.Matches(),"topology identity mutation");checkpoint.Restore();
            Check(ReferenceEquals(cells,origCells)&&ReferenceEquals(hole,origHole)&&checkpoint.Matches()&&cells[31250]==0&&!hole[62499],"topology rollback");
            // Narrow equal-array screen, not a Native timing gate. Warm both paths.
            var c2=(int[])cells.Clone();var h2=(bool[])hole.Clone();
            Action oldCheck=()=>Check(PreviousValueEqual(cells,c2)&&PreviousValueEqual(hole,h2),"old comparison");
            Action newCheck=()=>Check(DynamicStateCheckpoint.Equal(cells,c2)&&DynamicStateCheckpoint.Equal(hole,h2),"new comparison");
            for(int i=0;i<64;i++){oldCheck();newCheck();}
            Func<Action,double> measure=check=>{
                var sw=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<166;i++)check();sw.Stop();return sw.Elapsed.TotalMilliseconds;
            };
            for(int i=0;i<3;i++)
            {
                double before,after;
                if(i%2==0){before=measure(oldCheck);after=measure(newCheck);}
                else{after=measure(newCheck);before=measure(oldCheck);}
                Console.WriteLine("topology comparison 166 pairs old/new ms: "+before.ToString("F4",System.Globalization.CultureInfo.InvariantCulture)+" / "+after.ToString("F4",System.Globalization.CultureInfo.InvariantCulture));
            }
            Console.WriteLine("checkpoint topology value equality and restoration PASS");
        }
        internal static void Run()
        {
            Action<LocalAtmosphereEngine>[] tests={e=>e.Normal(),e=>e.PrepareFailure(),e=>e.IdentityChange(),e=>e.ActiveAndRecord(),e=>e.FinishMismatch(),e=>e.LegacyNoop()};
            for(int i=0;i<tests.Length;i++){tests[i](new LocalAtmosphereEngine());Console.WriteLine("W"+(i+1).ToString("D2")+" PASS");}
            Console.WriteLine("6/6 B04b source-linked bridge cases passed");
            new LocalAtmosphereEngine().ResourcePreflight();Console.WriteLine("native preparation resource preflight PASS");
            new LocalAtmosphereEngine().DispatchScope();Console.WriteLine("affine dispatch scope PASS");
            new LocalAtmosphereEngine().BoundedDispatchScope();Console.WriteLine("bounded backend dispatch PASS");
            new LocalAtmosphereEngine().R09InactiveDispatch();Console.WriteLine("R09 inactive dispatch and lease boundary PASS");
            new LocalAtmosphereEngine().AffineRecordBridge();Console.WriteLine("affine Record bridge PASS");
            new LocalAtmosphereEngine().AffineOperatorBridge();Console.WriteLine("affine operator bridge PASS");
            CheckpointEquality();
            CheckpointTopologyEquality();
        }
    }
}
internal static class Cases { public static void Main() { LocalAtmosphereEngine.Run(); } }
