using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation
{
    // Guarded solve across a coefficient transition on copied operands; it
    // never writes live engine state. Keep the closed C implementation and its
    // guards unchanged.
    internal static class DynamicGuardedSolve
    {
#if RW17
        internal const NumericalSchedule InteriorSchedule=NumericalSchedule.BoundedInterior;
#elif RW17
        internal const NumericalSchedule InteriorSchedule=NumericalSchedule.InteriorMic;
#endif
        internal enum Fault { None, AfterUpdate, AfterWindow, BeforeReturn }
        internal enum NumericalSchedule { ExistingMap, DetachedNoCoarse192Then100
#if RW17
            , ImmediateGmres
#if RW17
            , BoundedInterior
#elif RW17
            , InteriorMic
#endif
#endif
        }

        // A bounded Native refresh cannot retain these spans. The four
        // writable rows belong to Detach(source), never to a lease, captured
        // window, live engine or caller. The accepted pressure is read-only.
        internal delegate void ScopedStep(ScopedUpdate rows);
        internal readonly ref struct ScopedUpdate
        {
            internal readonly int CompletedSweeps;
            internal readonly bool IsFinal;
            internal readonly ReadOnlySpan<float> Pressure;
            internal readonly Span<float> X, Z, Beta, Rhs;

            internal ScopedUpdate(int completed, bool final, float[] p, float[] x, float[] z, float[] beta, float[] rhs)
            {
                CompletedSweeps = completed; IsFinal = final;
                Pressure = p; X = x; Z = z; Beta = beta; Rhs = rhs;
            }
        }

        internal sealed class Update
        {
            internal readonly int CompletedSweeps;
            internal readonly bool IsFinal;
            internal readonly float[] X, Z, Beta, Rhs;
            private readonly float[] pressure;
            internal Update(GuardedPortBlock.Input a, int completed, bool final)
            {
                CompletedSweeps = completed; IsFinal = final;
                X = Copy(a.X); Z = Copy(a.Z); Beta = Copy(a.Beta); Rhs = Copy(a.Rhs);
                pressure = Copy(a.Pressure);
            }
            internal ScopedUpdate Rows => new ScopedUpdate(CompletedSweeps, IsFinal, pressure, X, Z, Beta, Rhs);
            internal float PressureAt(int cell) => pressure[cell];
        }
        internal sealed class Transition
        {
            internal int CompletedSweeps;
            internal bool IsFinal;
            internal long BeforeEpoch, AfterEpoch;
            internal DynamicOperatorEpoch.Change Change;
        }
        internal sealed class Window
        {
            internal int FirstSweep, LastSweep;
            internal long Epoch;
            internal GuardedPortBlock.Result Solve;
            // Immediate-only replay evidence: bind the exact entry to the
            // accepted Krylov projection before the guarded SOR sweep.
            internal float[] EntryPressure, ProjectedPressure;
            internal double[] EntryFlow, ProjectedFlow;
            internal int KrylovSteps, FactorBuilds;
#if RW17
            internal long FactorEpoch;
            internal int BoundedBuilds, BoundedNonzeros, MicSteps, MicCapped, MicReuses;
            internal long BoundedWork;
#endif
            // Selected witness only: detached operands, never reused by the solver.
            internal GuardedPortBlock.Input CapturedInput;
        }
        internal sealed class Result
        {
            internal readonly List<Window> Windows = new List<Window>();
            internal readonly List<Transition> Transitions = new List<Transition>();
            internal GuardedPortBlock.Input Final;
            internal long FinalEpoch;
            internal NumericalSchedule Schedule;
#if RW17
            internal int KrylovSteps, FactorBuilds, FullProducts, GridSolves, ProjectionProducts;
#if RW17
            internal int MicSteps, MicCapped, MicRows, MicReuses;
#if RW17
            internal int BoundedBuilds, BoundedNonzeros, BoundedRows, SeedFactorBuilds;
            internal long TriangularVisits, LiftVisits;
            internal long BoundedWork;
#endif
#endif
#endif
        }
        private static void Need(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("DynamicGuardedSolve: " + reason);
        }
        private static T[] Copy<T>(T[] a) => a == null ? null : (T[])a.Clone();
        private static GuardedPortBlock.Input Detach(GuardedPortBlock.Input a)
        {
            return new GuardedPortBlock.Input {
                Width=a.Width, Height=a.Height, Sweeps=a.Sweeps, Pressure=Copy(a.Pressure),
                Mask=Copy(a.Mask), Alpha=Copy(a.Alpha), Beta=Copy(a.Beta), Pn=Copy(a.Pn),
                Rhs=Copy(a.Rhs), X=Copy(a.X), Z=Copy(a.Z), Omega=Copy(a.Omega), JacobiWeight=a.JacobiWeight,
                Ports=Copy(a.Ports), Y=a.Y==null?null:(double[,])a.Y.Clone(), F0=Copy(a.F0),
                InitialFlow=Copy(a.InitialFlow), PaPerUnit=a.PaPerUnit, FPerQ=a.FPerQ,
                PressureLimitPa=a.PressureLimitPa, FlowLimitQ=a.FlowLimitQ, PressureGuardCells=Copy(a.PressureGuardCells),
                CertifyCombinedDominance=a.CertifyCombinedDominance,
                DiscardPortStoreFloorTrial=a.DiscardPortStoreFloorTrial,
                AllowCertifiedExtendedBacktrack=a.AllowCertifiedExtendedBacktrack,
                CoarseGroups=a.CoarseGroups==null?null:Array.ConvertAll(a.CoarseGroups,g=>Copy(g)),
                AdditionalBlockCells=Copy(a.AdditionalBlockCells)
            };
        }
        // Only the window length and execution of an already eligible coarse
        // basis differ from the full logical epoch input. No support reselection.
        private static GuardedPortBlock.Input WindowInput(GuardedPortBlock.Input a,int sweeps,bool coarse,Action<float[],double[]> evaluate)
        {
            return new GuardedPortBlock.Input {
                Width=a.Width, Height=a.Height, Sweeps=sweeps, Pressure=a.Pressure,
                Mask=a.Mask, Alpha=a.Alpha, Beta=a.Beta, Pn=a.Pn, Rhs=a.Rhs,
                X=a.X, Z=a.Z, Omega=a.Omega, JacobiWeight=a.JacobiWeight, Ports=a.Ports, Y=a.Y, F0=a.F0,
                InitialFlow=a.InitialFlow, PaPerUnit=a.PaPerUnit, FPerQ=a.FPerQ,
                PressureLimitPa=a.PressureLimitPa, FlowLimitQ=a.FlowLimitQ, PressureGuardCells=a.PressureGuardCells,
                CertifyCombinedDominance=a.CertifyCombinedDominance,
                DiscardPortStoreFloorTrial=a.DiscardPortStoreFloorTrial,
                AllowCertifiedExtendedBacktrack=a.AllowCertifiedExtendedBacktrack,
                CoarseGroups=coarse?a.CoarseGroups:null, AdditionalBlockCells=a.AdditionalBlockCells, Evaluate=evaluate
            };
        }
        private static bool UpdateAt(int done,int total)
            => done==total-1 || (done>0 && done<total && done%4==0);
        private static bool CoarseAt(int done,int total) => done%8==0 || done==total;

        // The callback may modify only its detached coefficients; external
        // side effects are prohibited. There is no Native evaluator or Record
        // callback in this increment. Caller-owned arrays are never written.
        // Intermediate updates follow a completed sweep (and its coarse action
        // if scheduled). The final update is moved before the last sweep.
        internal static Result Run(GuardedPortBlock.Input source, DynamicOperatorEpoch.Topology topology,
            Action<Update> update, Fault fault=Fault.None)
            => RunCore(source,topology,update,null,fault,false);

        // Explicit affine path; the existing entries remain passive.
        // Affine policy is immutable for the whole schedule, not a mutable Input flag.
        internal static Result RunAffine(GuardedPortBlock.Input source, DynamicOperatorEpoch.Topology topology,
            Action<Update> update, Action<float[],double[]> evaluate, Fault fault=Fault.None,Action<int,long> timing=null,bool initializeCoarse=false,bool detachedHighSeed=false,
            GuardedPortBlock.SeedPolicy seedPolicy=GuardedPortBlock.SeedPolicy.WorkingOnly,bool captureWindows=false,bool stagedNoCoarse=false,bool immediate=false,bool captureImmediateInputs=false,bool poweredFloor=false,bool interiorMic=false,
            ScopedStep scopedUpdate=null)
        {
#if RW17
            Need(scopedUpdate==null || (interiorMic && !captureWindows && update==null),"scoped update conflict");
#else
            Need(scopedUpdate==null,"scoped update unavailable");
#endif
            if(interiorMic)
            {
#if RW17
                Need(source!=null && source.Sweeps==24 && source.CertifyCombinedDominance && source.Omega!=null &&
                    source.JacobiWeight==1f && source.AdditionalBlockCells==null && !source.AllowCertifiedExtendedBacktrack &&
                    !source.DiscardPortStoreFloorTrial && evaluate!=null && (update!=null || scopedUpdate!=null) &&
                    !immediate && !stagedNoCoarse && !captureImmediateInputs && !poweredFloor &&
#if !RW17
                    !captureWindows &&
#endif
                    !initializeCoarse && !detachedHighSeed, "interior schedule scope");
                GuardedPortBlock.RequireAffineResourceBudget(source);
                if(seedPolicy!=GuardedPortBlock.SeedPolicy.WorkingOnly)
                {
#if RW17
                    // Only a detached projection can see the authorized R01/R02
                    // envelope. Every exterior sweep requires a working store.
                    Need(!captureWindows && (seedPolicy==GuardedPortBlock.SeedPolicy.DetachedFourPort ||
                        (source.Ports.Length==2 && topology?.GrilleOpen?.Length==2 &&
                         topology.GrilleOpen[0] && topology.GrilleOpen[1] && topology.GrilleComponents?.Length==2 &&
                         topology.GrilleComponents[0]>=0)) && SelectImmediateSeed(source,topology,seedPolicy),
                        "interior detached entry");
#else
                    throw new InvalidOperationException("interior schedule scope");
#endif
                }
                return RunCore(source,topology,update,evaluate,fault,true,timing,captureWindows:captureWindows,
                    schedule:InteriorSchedule,entry:seedPolicy,scopedUpdate:scopedUpdate);
#else
                throw new InvalidOperationException("interior schedule unavailable");
#endif
            }
            Need(!poweredFloor || immediate, "powered floor requires Immediate");
            Need(!captureImmediateInputs || immediate,"Immediate input capture requires Immediate schedule");
            if(immediate)
            {
#if RW17
                Need(!stagedNoCoarse && !initializeCoarse && !detachedHighSeed && !captureWindows,"immediate schedule conflict");
                return RunImmediate(source,topology,update,evaluate,fault,timing,seedPolicy,captureImmediateInputs,poweredFloor);
#else
                throw new InvalidOperationException("immediate unavailable in this build");
#endif
            }
            if(stagedNoCoarse)
            {
                Need(seedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly && !initializeCoarse && !detachedHighSeed,"staged no-coarse seed authority");
                return RunBoundedNoCoarseSchedule(source,topology,update,evaluate,fault,timing,captureWindows);
            }
            Need(source!=null && source.CertifyCombinedDominance,"affine combined certificate required");
            Need(evaluate!=null,"missing affine evaluator");
            Need(source.Omega==null ? source.Sweeps==23 && source.JacobiWeight==2f/3f
                : source.Sweeps==24 && source.JacobiWeight==1f,"unsupported affine sweep method");
            GuardedPortBlock.RequireAffineResourceBudget(source);
            if(seedPolicy!=GuardedPortBlock.SeedPolicy.WorkingOnly)
            {
                Need(!initializeCoarse && !detachedHighSeed,"ambiguous initial seed authority");
                initializeCoarse=SelectInitialCoarse(source,topology,seedPolicy,out detachedHighSeed);
            }
            return RunCore(source,topology,update,evaluate,fault,true,timing,initializeCoarse,detachedHighSeed,captureWindows);
        }
        // Entry used by the managed tests. The production route shares the
        // bounded kernel through RunAffine. This entry grants no Record authority.
        internal static Result RunDetachedNoCoarseSchedule(GuardedPortBlock.Input source,
            DynamicOperatorEpoch.Topology topology, Action<Update> update,
            Action<float[],double[]> evaluate, Fault fault=Fault.None)
            => RunBoundedNoCoarseSchedule(source,topology,update,evaluate,fault,null,true);

        // The bounded numerical kernel shared by the production and test entries.
        private static Result RunBoundedNoCoarseSchedule(GuardedPortBlock.Input source,
            DynamicOperatorEpoch.Topology topology, Action<Update> update, Action<float[],double[]> evaluate,
            Fault fault,Action<int,long> timing,bool captureWindows)
        {
            // Report every rejected clause. The two-port
            // intercept predicate follows the existing closed passive layout
            // balance contract; nonzero inertial memory is not an active fan.
            const string scope="bounded no-coarse schedule scope: ";
            Need(source!=null,scope+"source missing");
            List<string> rejected=null;
            void Reject(string detail)
            {
                if(rejected==null)rejected=new List<string>();
                rejected.Add(detail);
            }
            if(!source.CertifyCombinedDominance)Reject("combined certificate");
            if(source.Width!=250 || source.Height!=250)
                Reject("geometry="+source.Width+"x"+source.Height);
            if(source.Sweeps!=24 || source.Omega==null || source.JacobiWeight!=1f)
                Reject("method sweeps="+source.Sweeps+" omegaPresent="+(source.Omega!=null)
                    +" jacobiWeight="+source.JacobiWeight.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
            if(source.Ports==null || source.Ports.Length!=2 || source.Ports[0]!=2578 || source.Ports[1]!=2585)
                Reject("ports="+ScopeVector(source.Ports));
            if(!BalancedNoCoarseIntercept(source.F0))
                Reject("F0="+ScopeVector(source.F0));
            if(source.CoarseGroups!=null || source.AdditionalBlockCells!=null)
                Reject("support coarse="+(source.CoarseGroups==null?-1:source.CoarseGroups.Length)
                    +" additional="+(source.AdditionalBlockCells==null?-1:source.AdditionalBlockCells.Length));
            if(source.DiscardPortStoreFloorTrial || source.AllowCertifiedExtendedBacktrack)
                Reject("guard flags discard="+source.DiscardPortStoreFloorTrial
                    +" backtrack="+source.AllowCertifiedExtendedBacktrack);
            if(source.PressureLimitPa!=GuardedPortBlock.MaxPa || source.FlowLimitQ!=20d)
                Reject("envelope Pa="+source.PressureLimitPa.ToString("R",System.Globalization.CultureInfo.InvariantCulture)
                    +" Q="+source.FlowLimitQ.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
            if(topology==null)Reject("topology missing");
            if(topology!=null && (topology.GrilleOpen==null || topology.GrilleOpen.Length!=2 || !topology.GrilleOpen[0] || !topology.GrilleOpen[1]))
                Reject("open="+ScopeVector(topology.GrilleOpen));
            if(topology!=null && (topology.GrilleComponents==null || topology.GrilleComponents.Length!=2
                || topology.GrilleComponents[0]<0 || topology.GrilleComponents[0]!=topology.GrilleComponents[1]))
                Reject("components="+ScopeVector(topology.GrilleComponents));
            if(evaluate==null)Reject("evaluator missing");
            if(rejected!=null)Need(false,scope+string.Join("; ",rejected));
            GuardedPortBlock.RequireAffineResourceBudget(source);
            return RunCore(source,topology,update,evaluate,fault,true,timing:timing,captureWindows:captureWindows,
                schedule:NumericalSchedule.DetachedNoCoarse192Then100);
        }
        // Same balance tolerance as AffineDynamicSolve.RequirePassiveLayout
        // for this exact two-port, single closed component. Native admission
        // still checks the prepared layout independently before this kernel.
        private static bool BalancedNoCoarseIntercept(double[] f0)
        {
            if(f0==null || f0.Length!=2)return false;
            double a=f0[0],b=f0[1];
            if(double.IsNaN(a) || double.IsInfinity(a) ||
                double.IsNaN(b) || double.IsInfinity(b))return false;
            return Math.Abs(a+b)<=1e-10*Math.Max(1d,Math.Max(Math.Abs(a),Math.Abs(b)));
        }
        // Only used when the isolated staged entry rejects. Bound diagnostic
        // size even for a malformed caller, preserve round-trip double values.
        private static string ScopeVector<T>(T[] values)
        {
            if(values==null)return "null";
            if(values.Length>2)return "length="+values.Length;
            var text=new string[values.Length];
            for(int i=0;i<values.Length;i++)
                text[i]=values[i] is double d ? d.ToString("R",System.Globalization.CultureInfo.InvariantCulture)
                    : Convert.ToString(values[i],System.Globalization.CultureInfo.InvariantCulture);
            return "["+string.Join(",",text)+"]";
        }
        // Select initialization from represented state, not cycle ordinal.
        // The caller has already granted a bounded seed inspection policy.
        // Resource/shape checks precede this; the unchanged core certifies all
        // matrix, evaluator, initial correction and accepted-iterate conditions.
        internal static bool SelectInitialCoarse(GuardedPortBlock.Input source,DynamicOperatorEpoch.Topology topology,
            GuardedPortBlock.SeedPolicy policy,out bool high)
        {
            high=false;
            Need(policy==GuardedPortBlock.SeedPolicy.InitialCoarse || policy==GuardedPortBlock.SeedPolicy.HighInitialCoarse,
                "invalid initial seed policy");
            var disposition=GuardedPortBlock.RequireAffineSeed(source,true,policy==GuardedPortBlock.SeedPolicy.HighInitialCoarse);
            if(disposition==GuardedPortBlock.SeedDisposition.Working)return false;
            Need(topology!=null && topology.GrilleComponents!=null && topology.GrilleComponents.Length==2
                && topology.GrilleComponents[0]==topology.GrilleComponents[1]
                && source.Ports.Length==2 && source.Ports[0]!=source.Ports[1] && source.F0[0]==0d && source.F0[1]==0d
                && source.Omega!=null && source.Sweeps==24 && source.CoarseGroups!=null && source.AdditionalBlockCells==null
                && !source.DiscardPortStoreFloorTrial && !source.AllowCertifiedExtendedBacktrack,"initial coarse passive two-port scope");
            if(policy==GuardedPortBlock.SeedPolicy.HighInitialCoarse)
            {
                // Use the stricter ordinary seed path whenever it suffices.
                try { GuardedPortBlock.RequireAffineSeed(source,true); }
                catch(GuardedPortBlock.SeedEnvelopeException) { high=true; }
                Need(!high || (source.PressureLimitPa==GuardedPortBlock.MaxPa && source.FlowLimitQ==40d),"high seed working envelope");
            }
            return true;
        }
#if RW17
        // Only the Immediate projection may inspect this detached four-port
        // seed. A bounded continuation must start from a working store.
        // Never forward the permission to SOR initialization.
        internal static bool SelectImmediateSeed(GuardedPortBlock.Input a, DynamicOperatorEpoch.Topology t,
            GuardedPortBlock.SeedPolicy policy)
        {
            if(policy!=GuardedPortBlock.SeedPolicy.DetachedFourPort)
                return SelectInitialCoarse(a,t,policy,out _);
            Need(t!=null && t.GrilleComponents?.Length==4 && t.GrilleOpen?.Length==4 &&
                t.GrilleComponents[0]>=0 && a.Ports.Length==4 && a.CoarseGroups!=null && a.CoarseGroups.Length>0 &&
                a.PressureLimitPa==GuardedPortBlock.MaxPa && a.FlowLimitQ==20d &&
                a.Sweeps==24 && a.Omega!=null && a.AdditionalBlockCells==null &&
                !a.AllowCertifiedExtendedBacktrack && !a.DiscardPortStoreFloorTrial,"four-port detached scope");
            for(int g=0;g<4;g++)
                Need(t.GrilleOpen[g] && t.GrilleComponents[g]==t.GrilleComponents[0] && a.F0[g]==0d &&
                    Array.IndexOf(a.Ports,a.Ports[g])==g,"four-port detached topology");
            return GuardedPortBlock.RequireAffineSeed(a,true)==GuardedPortBlock.SeedDisposition.CoarseSeedOnly;
        }

        // Check the full prepared graph before compaction and the represented
        // ports again on entry. Keep unsupported layouts on strict rejection.
        internal static bool PassiveFloorEligible(GuardedPortBlock.Input a, int[] ports,
            bool[] open, int[] components, GuardedPortBlock.SeedPolicy entry)
        {
            return FloorLayoutEligible(a,ports,open,components,entry,20d,2,false);
        }

        // Only an authenticated powered dispatch can select this policy. Check the
        // original graph and then the active rows produced by AffinePortLayout.
        internal static bool PoweredFloorEligible(GuardedPortBlock.Input a, int[] ports,
            bool[] open, int[] components, GuardedPortBlock.SeedPolicy entry, bool compact)
        {
            return FloorLayoutEligible(a,ports,open,components,entry,40d,compact ? 3 : 4,!compact);
        }

        private static bool FloorLayoutEligible(GuardedPortBlock.Input a, int[] ports,
            bool[] open, int[] components, GuardedPortBlock.SeedPolicy entry,
            double flowLimit, int minPorts, bool allowOneClosed)
        {
            if(entry!=GuardedPortBlock.SeedPolicy.WorkingOnly || a.PressureLimitPa!=GuardedPortBlock.MaxPa ||
                a.FlowLimitQ!=flowLimit || a.AdditionalBlockCells!=null || a.AllowCertifiedExtendedBacktrack ||
                a.CoarseGroups==null || a.CoarseGroups.Length==0 || a.Width<=0 || a.Height<=0 ||
                ports==null || ports.Length<minPorts || ports.Length>4 || open?.Length!=ports.Length ||
                components?.Length!=ports.Length || components[0]<0) return false;
            int closed=0;
            for(int i=0;i<ports.Length;i++)
            {
                int cell=ports[i];
                if(!open[i] && (!allowOneClosed || ++closed>1))return false;
                if(components[i]!=components[0] || cell<0 || cell>=(long)a.Width*a.Height) return false;
                for(int j=0;j<i;j++)
                    if(!GuardedPortBlock.SeparatedPorts(cell,ports[j],a.Width)) return false;
            }
            return true;
        }

        internal static void RequireVentFloorScope(GuardedPortBlock.Input a, DynamicOperatorEpoch.Topology t,
            GuardedPortBlock.SeedPolicy entry)
        {
            Need(entry==GuardedPortBlock.SeedPolicy.WorkingOnly && a.Width==250 && a.Height==250 &&
                a.PressureLimitPa==GuardedPortBlock.MaxPa && a.FlowLimitQ==40d && a.CoarseGroups?.Length>0 &&
                a.Ports?.Length==4 && a.Ports[0]==2346 && a.Ports[1]==2355 && a.Ports[2]==4846 && a.Ports[3]==7346 &&
                t?.GrilleOpen?.Length==4 && t.GrilleComponents?.Length==4 && t.GrilleComponents[0]>=0,
                "Immediate port floor requires B v4 VentCycle");
            for(int i=0;i<4;i++)
                Need(t.GrilleOpen[i] && t.GrilleComponents[i]==t.GrilleComponents[0],"Immediate port floor topology");
        }

        // Source-linked integration only. No dispatch or Record authority.
        internal static Result RunImmediate(GuardedPortBlock.Input source, DynamicOperatorEpoch.Topology topology,
            Action<Update> update, Action<float[],double[]> evaluate, Fault fault=Fault.None,Action<int,long> timing=null,
            GuardedPortBlock.SeedPolicy entry=GuardedPortBlock.SeedPolicy.WorkingOnly,bool captureInputs=false,bool poweredFloor=false)
        {
            Need(source!=null && source.CertifyCombinedDominance && source.Omega!=null &&
                source.Sweeps==24 && source.JacobiWeight==1f && source.AdditionalBlockCells==null &&
                !source.AllowCertifiedExtendedBacktrack &&
                update!=null && evaluate!=null,"immediate requires ordinary affine SOR seed");
            GuardedPortBlock.RequireAffineResourceBudget(source);
            if(poweredFloor)
                Need(source.DiscardPortStoreFloorTrial && PoweredFloorEligible(source,source.Ports,
                    topology?.GrilleOpen,topology?.GrilleComponents,entry,compact:true),"Immediate powered floor scope");
            else if(source.DiscardPortStoreFloorTrial)
            {
                if(source.FlowLimitQ==40d) RequireVentFloorScope(source,topology,entry);
                else Need(PassiveFloorEligible(source,source.Ports,topology?.GrilleOpen,topology?.GrilleComponents,entry),
                    "Immediate passive port floor scope");
            }
            if(entry!=GuardedPortBlock.SeedPolicy.WorkingOnly && !SelectImmediateSeed(source,topology,entry))
                entry=GuardedPortBlock.SeedPolicy.WorkingOnly;
            return RunCore(source,topology,update,evaluate,fault,true,timing,schedule:NumericalSchedule.ImmediateGmres,entry:entry,captureImmediateInputs:captureInputs);
        }
#endif
        private static Result RunCore(GuardedPortBlock.Input source, DynamicOperatorEpoch.Topology topology,
            Action<Update> update, Action<float[],double[]> evaluate, Fault fault,bool affine,Action<int,long> timing=null,bool initializeCoarse=false,bool detachedHighSeed=false,bool captureWindows=false,
            NumericalSchedule schedule=NumericalSchedule.ExistingMap,GuardedPortBlock.SeedPolicy entry=GuardedPortBlock.SeedPolicy.WorkingOnly,bool captureImmediateInputs=false,
            ScopedStep scopedUpdate=null)
        {
            Need(source!=null && topology!=null,"missing input");
            Need(!detachedHighSeed || (affine && initializeCoarse && source.Sweeps==24 && source.FlowLimitQ==40d && source.PressureLimitPa==GuardedPortBlock.MaxPa),"detached high seed schedule scope");
            Need(source.Sweeps==23 || source.Sweeps==24,"bounded sweep budget");
            Need(source.Evaluate==null,"Native evaluator not supported");
            Need(Enum.IsDefined(typeof(Fault),fault),"unknown fault");
            if(affine && entry==GuardedPortBlock.SeedPolicy.WorkingOnly)GuardedPortBlock.RequireAffineSeed(source,initializeCoarse,detachedHighSeed);
            Need(!captureWindows || (affine && source.Width==250 && source.Height==250 && source.Sweeps==24
                && source.Omega!=null && source.Ports.Length==2 && (source.CoarseGroups==null
#if RW17
                    || schedule==InteriorSchedule
#endif
                ) && source.AdditionalBlockCells==null && !initializeCoarse && !detachedHighSeed),"window witness scope");
#if RW17
            Need(!captureImmediateInputs || ((schedule==NumericalSchedule.ImmediateGmres
                ) && source.Width==250 && source.Height==250),
                "Immediate input capture scope");
#else
            Need(!captureImmediateInputs,"Immediate input capture unavailable");
#endif
            var a=Detach(source);
            bool staged=schedule==NumericalSchedule.DetachedNoCoarse192Then100;
#if RW17
            bool immediate=schedule==NumericalSchedule.ImmediateGmres;
#if RW17
            bool mic=schedule==InteriorSchedule;
            var coupled=mic?new GuardedPortBlock.InteriorCache(boundary:true):null;
#else
            const bool mic=false;
#endif
            GridOnlyGmres factor=null;
            GridOnlyGmres.Scratch scratch=null;
            Need(immediate || mic || staged || schedule==NumericalSchedule.ExistingMap,"unknown numerical schedule");
#else
            const bool mic=false;
            Need(staged || schedule==NumericalSchedule.ExistingMap,"unknown numerical schedule");
#endif
            if(staged)
                for(int i=0;i<a.Omega.Length;i++)a.Omega[i]=1.92f;
            var t=new DynamicOperatorEpoch.Topology {
                AirStamp=topology.AirStamp,DuctPrepareSerial=topology.DuctPrepareSerial,
                GrilleComponents=Copy(topology.GrilleComponents),GrilleOpen=Copy(topology.GrilleOpen)
            };
            var epoch=new DynamicOperatorEpoch();
            epoch.Observe(a,t);
            var result=new Result {Schedule=schedule};
            int total=a.Sweeps,done=0;
            while(done<total)
            {
                int end=done+1;
                while(end<total && !UpdateAt(end,total) && !CoarseAt(end,total))end++;
                bool coarse=a.CoarseGroups!=null && CoarseAt(end,total);
                int length=end-done;
                Need(length>0 && length<=4,"window schedule");
                var lease=epoch.Current;
#if RW17
                // Immediate validates on factor creation and at Correct entry.
                // No external code can run between acquiring this lease and those checks.
                // InteriorCache also validates at entry, before any sweep.
                if(!immediate && !mic)
#endif
                epoch.RequireCurrent(lease,a,t);
                float[] immediateEntryPressure=null,immediateProjectedPressure=null;
                double[] immediateEntryFlow=null,immediateProjectedFlow=null;
                int immediateKrylovSteps=0;
                int immediateFactorBuilds=0;
#if RW17
                if(immediate || (mic && done==0 && entry!=GuardedPortBlock.SeedPolicy.WorkingOnly))
                {
                    if(captureImmediateInputs) { immediateEntryPressure=Copy(a.Pressure); immediateEntryFlow=Copy(a.InitialFlow); }
                    if(factor==null)
                    {
                        if(scratch==null) scratch=new GridOnlyGmres.Scratch(a.Mask.Length);
                        factor=GridOnlyGmres.Create(a,epoch,lease,t,reusableScratch:scratch
                            );
#if RW17
                        if(mic) result.SeedFactorBuilds++;
                        else
#endif
                            result.FactorBuilds++;
                    }
                    var corrected=factor.Correct(a,t,result.Windows.Count<5 ? 6 : 3,entry:done==0 ? entry : GuardedPortBlock.SeedPolicy.WorkingOnly);
                    immediateKrylovSteps=corrected.Checkpoints.Count==0 ? 0 : corrected.Checkpoints[corrected.Checkpoints.Count-1].KrylovSteps;
                    result.KrylovSteps+=immediateKrylovSteps;
                    if(captureImmediateInputs) { immediateProjectedPressure=Copy(corrected.Pressure); immediateProjectedFlow=Copy(corrected.Flow); }
                    immediateFactorBuilds=result.FactorBuilds;
                    var independent=new double[a.Ports.Length];
                    for(int g=0;g<independent.Length;g++) independent[g]=double.NaN;
                    evaluate(Copy(a.Pressure),independent);
                    for(int g=0;g<independent.Length;g++)
                        Need(independent[g]==a.InitialFlow[g],"immediate affine flow mismatch");
                    result.FullProducts+=corrected.MatrixProducts;
                    result.GridSolves+=corrected.PreconditionerApplications;
                    result.ProjectionProducts+=corrected.ProjectionProducts;
                    epoch.RequireCurrent(lease,a,t);
                    if(immediate) length=1;
                    else
                    {
                        Need(corrected.Checkpoints.Count==1, "detached projection did not store");
                        GuardedPortBlock.RequireAffineSeed(a,false);
                        factor=null;
                        scratch=null;
                    }
                }
#endif
                // C applies coarse at its own final sweep when groups are supplied.
                // Windows <=4 cannot hit its internal modulo-8 correction. Thus
                // exactly global 8/16/final, with no extra correction at updates.
                // Each call assembles its own represented block/factor and (when
                // scheduled) projected matrix; none survive an epoch change.
                bool initialCoarse=initializeCoarse && done==0;
                Need(!initialCoarse || (affine && a.Omega!=null && total==24 && end==4 && !coarse),"initial coarse scope");
                var input=WindowInput(a,length,coarse || initialCoarse,evaluate);
                var captured=captureWindows && !mic?Detach(input):null;
                GuardedPortBlock.Result solved;
                try
                {
#if RW17
                    if(mic)
                    {
                        var current=WindowInput(a,total,true,evaluate);
                        if(captureWindows)captured=Detach(current);
                        solved=coupled.Run(current,epoch,lease,t,length,capture:captureWindows,timing:timing);
                        result.FactorBuilds=immediateFactorBuilds=coupled.Builds;
                        result.MicSteps+=coupled.LastSteps;
                        result.MicCapped+=coupled.LastCapped;
                        result.MicReuses+=coupled.LastReuses;
#if RW17
                        if(coupled.Nonzeros==0)
#endif
                            result.MicRows=Math.Max(result.MicRows,coupled.Rows);
#if RW17
                        if(coupled.Nonzeros>0)
                        {
                            result.BoundedRows=Math.Max(result.BoundedRows,coupled.Rows);
                            result.BoundedBuilds=coupled.Builds;
                            result.BoundedNonzeros=Math.Max(result.BoundedNonzeros,coupled.Nonzeros);
                            result.BoundedWork+=coupled.BuildWork;
                            result.TriangularVisits+=coupled.TriangularVisits;
                            result.LiftVisits+=coupled.LiftVisits;
                        }
#endif
                        coarse=false;
                    }
                    else
#endif
                    solved=initialCoarse?GuardedPortBlock.SolveAffineWithInitialCoarse(input,timing,detachedHighSeed):
                        affine?GuardedPortBlock.SolveAffine(input,timing:timing):GuardedPortBlock.Solve(input);
                }
                catch(InvalidOperationException ex) when(ex.Data[GuardedPortBlock.BlockEnergyWitnessKey] is GuardedPortBlock.BlockEnergyWitness)
                {
                    var witness=(GuardedPortBlock.BlockEnergyWitness)ex.Data[GuardedPortBlock.BlockEnergyWitnessKey];
                    witness.Window=result.Windows.Count+1;
                    witness.Generation=t.DuctPrepareSerial;
                    witness.Epoch=lease.Version;
                    witness.Components=t.GrilleComponents;
                    throw;
                }
                epoch.RequireCurrent(lease,a,t);
                Need(solved.Frames.Count==length,"window sweep count");
                for(int i=0;i<length;i++)
                    Need((solved.Frames[i].CoarseRows!=null)==(coarse && i==length-1),"coarse cadence mismatch");
                // done/end remain reference boundaries. Window sweep numbers count actual work.
                int first=result.Windows.Count==0 ? 1 : result.Windows[result.Windows.Count-1].LastSweep+1;
                result.Windows.Add(new Window {FirstSweep=first,LastSweep=first+length-1,Epoch=lease.Version,Solve=solved,CapturedInput=captured,
                    EntryPressure=immediateEntryPressure,EntryFlow=immediateEntryFlow,
                    ProjectedPressure=immediateProjectedPressure,ProjectedFlow=immediateProjectedFlow,
#if RW17
                    FactorEpoch=coupled?.FactorEpoch??0,BoundedBuilds=result.BoundedBuilds,BoundedNonzeros=coupled?.Nonzeros??0,BoundedWork=coupled?.BuildWork??0,
                    MicSteps=coupled?.LastSteps??0,MicCapped=coupled?.LastCapped??0,MicReuses=coupled?.LastReuses??0,
#endif
                    KrylovSteps=immediateKrylovSteps,FactorBuilds=immediateFactorBuilds});
                a.Pressure=solved.Pressure; a.InitialFlow=solved.Flow;
                done=end;
                if(fault==Fault.AfterWindow && done>=8)throw new InvalidOperationException("DynamicGuardedSolve: injected after window");
                if(done<total && UpdateAt(done,total))
                {
                    int completed=first+length-1;
                    bool final=done==total-1;
#if RW17
                    if (scopedUpdate!=null)
                        scopedUpdate(new ScopedUpdate(completed,final,a.Pressure,a.X,a.Z,a.Beta,a.Rhs));
                    else
#endif
                    {
                        // A callback receiving arrays may retain them. Never
                        // install those arrays into the next operator.
                        var u=new Update(a,completed,final);
                        update?.Invoke(u);
#if RW17
                        if (mic)
                        {
                            Array.Copy(u.X,a.X,a.X.Length);
                            Array.Copy(u.Z,a.Z,a.Z.Length);
                            Array.Copy(u.Beta,a.Beta,a.Beta.Length);
                            Array.Copy(u.Rhs,a.Rhs,a.Rhs.Length);
                        }
                        else
#endif
                        {
                            a.X=Copy(u.X); a.Z=Copy(u.Z); a.Beta=Copy(u.Beta); a.Rhs=Copy(u.Rhs);
                        }
                    }
                    if(fault==Fault.AfterUpdate)throw new InvalidOperationException("DynamicGuardedSolve: injected after update");
                    // Install a NEW owned map before observing a relaxation change.
                    // Never mutate an array belonging to an accepted epoch/lease.
                    bool finalRelaxation=staged && final;
                    if(finalRelaxation)
                    {
                        a.Omega=new float[a.Omega.Length];
                        for(int i=0;i<a.Omega.Length;i++)a.Omega[i]=1f;
                    }
                    var change=epoch.Observe(a,t);
#if RW17
                    if(change!=DynamicOperatorEpoch.Change.None) factor=null;
#endif
                    var allowed=DynamicOperatorEpoch.Change.Atmosphere|DynamicOperatorEpoch.Change.Rhs;
                    if(finalRelaxation)allowed|=DynamicOperatorEpoch.Change.Relaxation;
                    Need((change & ~allowed)==0 &&
                        ((change & DynamicOperatorEpoch.Change.Relaxation)!=0)==finalRelaxation,"unsupported update domain");
                    result.Transitions.Add(new Transition {CompletedSweeps=completed,IsFinal=final,
                        BeforeEpoch=lease.Version,AfterEpoch=epoch.Current.Version,Change=change});
                    // Pressure and Y/F0/ports are unchanged here, so exact affine
                    // flow from the preceding solve remains valid. The next
                    // window independently checks it and recomputes residual.
                }
            }
            var finalLease=epoch.Current;
            epoch.RequireCurrent(finalLease,a,t);
            var last=result.Windows[result.Windows.Count-1];
            int expectedSweeps=total;
#if RW17
            if(immediate) expectedSweeps=7;
#endif
            Need(last.LastSweep==expectedSweeps && last.Epoch==finalLease.Version && result.Transitions.Count==6
                && result.Transitions[result.Transitions.Count-1].IsFinal,"final epoch/cadence mismatch");
            if(fault==Fault.BeforeReturn)throw new InvalidOperationException("DynamicGuardedSolve: injected before return");
#if RW17
            // Scoped refreshes cannot retain the solver's private rows. Only
            // pressure and flow still alias a window retained in the result.
            if (mic && scopedUpdate!=null && !captureWindows)
            {
                a.Pressure=Copy(a.Pressure);
                a.InitialFlow=Copy(a.InitialFlow);
                result.Final=a;
            }
            else
#endif
                result.Final=Detach(a);
            result.FinalEpoch=finalLease.Version;
#if RW17
            if(immediate)result.Final.Sweeps=expectedSweeps;
#endif
            return result;
        }
    }
}
