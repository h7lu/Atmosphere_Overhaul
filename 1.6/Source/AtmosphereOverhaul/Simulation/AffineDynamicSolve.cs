using System;

namespace AtmosphereOverhaul.Simulation
{
    // Runs one Recovery solve on an immutable preparation (copied arrays).
    // Callers supply a live lease check and response capture under engine ownership.
    // This returns Record inputs only; no pressure write, Record, Finish or fallback.
    internal static class AffineDynamicSolve
    {
        internal sealed class Result
        {
            internal DynamicGuardedSolve.Result Solve;
            internal long Generation;
            internal double[] FullFlow, PortUnits;
        }
        // Record is a separate envelope from scratch. This policy is supplied
        // by the authenticated caller, never inferred from a successful solve.
        // It is not an authority token or a whole-step recovery certificate.
        internal readonly struct RecordPolicy
        {
            private readonly double limitQ;
            private readonly bool canPublish;
            internal RecordPolicy(double limitQ,bool canPublish)
            { this.limitQ=limitQ; this.canPublish=canPublish; }
            internal double LimitQ => limitQ;
            internal void RequireLimit(double[] exact,double fPerQ)
            {
                Need(limitQ>0 && limitQ<=GuardedPortBlock.MaxQ && fPerQ>0 && !double.IsInfinity(fPerQ)
                    && exact!=null && exact.Length>0,"invalid Record envelope");
                foreach(double f in exact)
                    Need(Math.Abs(f)/fPerQ<=limitQ,"terminal flow exceeds transport screen");
            }
            internal void RequirePublish(double[] exact,double fPerQ)
            {
                Need(canPublish,"Record not authorized");
                RequireLimit(exact,fPerQ);
            }
        }
        private static void Need(bool ok,string reason)
        { if(!ok) throw new InvalidOperationException("AffineDynamicSolve: " + reason); }

        // Assemble complete disjoint native aggregate indicators for already
        // eligible atmospheric enclosures. The native classifier still owns all
        // physical/roof/storage/port/nozzle eligibility, and the operator owns
        // row validity. No new geometry, pressure writes, or partial fallback.
        // Preserve native ordering and return detached arrays. Empty output is
        // normalized to null by the caller (no coarse correction).
        internal static int[][] BuildAggregateBasis(int size,int[][] ductGroups,
            int[][] enclosures,int[][][] partitions)
        {
            Need(size>0 && size<=GuardedPortBlock.MaxCells && ductGroups!=null &&
                enclosures!=null && partitions!=null && enclosures.Length==partitions.Length,
                "aggregate basis input");
            var joined=new System.Collections.Generic.List<int[]>();
            var owned=new System.Collections.Generic.HashSet<int>();
            Action<int[]> add=cells=>{
                Need(cells!=null && cells.Length>0,"empty aggregate group");
                Need(joined.Count<GuardedPortBlock.MaxCoarseGroups,"aggregate group cap");
                Need(cells.Length<=GuardedPortBlock.MaxCoarseCells-owned.Count,"aggregate cell cap");
                foreach(int c in cells)
                    Need(c>=0 && c<size && owned.Add(c),"invalid or overlapping aggregate cell");
                joined.Add((int[])cells.Clone());
            };
            foreach(var cells in ductGroups)add(cells);
            for(int e=0;e<enclosures.Length;e++)
            {
                var cells=enclosures[e];var partition=partitions[e];
                Need(cells!=null && cells.Length>0 && partition!=null && partition.Length>0,
                    "empty enclosure partition");
                Need(cells.Length<=GuardedPortBlock.MaxCoarseCells-owned.Count,"aggregate cell cap");
                var remaining=new System.Collections.Generic.HashSet<int>();
                foreach(int c in cells)
                    Need(c>=0 && c<size && !owned.Contains(c) && remaining.Add(c),
                        "invalid or overlapping enclosure cell");
                foreach(var group in partition)
                {
                    Need(group!=null && group.Length>0,"empty aggregate group");
                    foreach(int c in group)Need(remaining.Remove(c),"aggregate outside enclosure or duplicate");
                    add(group);
                }
                Need(remaining.Count==0,"incomplete aggregate partition");
            }
            return joined.ToArray();
        }

        // Generic ordering policy for already admitted complete enclosure
        // supports. Keep unsplit duct indicators in their original order, then
        // split duct indicators in native aggregate order, then atmospheric
        // indicators. Partition eligibility is still a Native caller decision.
        // This helper cannot silently omit groups to fit the existing caps.
        internal static int[][] BuildJointAggregateBasis(int size,int[][] ductEnclosures,
            int[][][] ductPartitions,int[][] atmosphericEnclosures,int[][][] atmosphericPartitions)
        {
            Need(ductEnclosures!=null && ductPartitions!=null && ductEnclosures.Length==ductPartitions.Length &&
                atmosphericEnclosures!=null && atmosphericPartitions!=null &&
                atmosphericEnclosures.Length==atmosphericPartitions.Length,"joint aggregate input");
            // Both native support families must fit as one complete basis.
            // Check declared sizes before allocating the singleton membership
            // sets below. These are necessary resource bounds, not eligibility.
            long groupCount=0,cellCount=0;
            for(int family=0;family<2;family++)
            {
                var members=family==0?ductEnclosures:atmosphericEnclosures;
                var proposed=family==0?ductPartitions:atmosphericPartitions;
                for(int e=0;e<members.Length;e++)
                {
                    var cells=members[e];var parts=proposed[e];
                    Need(cells!=null && cells.Length>0 && parts!=null && parts.Length>0,
                        family==0?"empty duct partition":"empty enclosure partition");
                    groupCount+=parts.Length;cellCount+=cells.Length;
                    Need(groupCount<=GuardedPortBlock.MaxCoarseGroups,"aggregate group cap");
                    Need(cellCount<=GuardedPortBlock.MaxCoarseCells,"aggregate cell cap");
                }
            }
            var fixedGroups=new System.Collections.Generic.List<int[]>();
            var enclosures=new System.Collections.Generic.List<int[]>();
            var partitions=new System.Collections.Generic.List<int[][]>();
            for(int e=0;e<ductEnclosures.Length;e++)
            {
                int[] cells=ductEnclosures[e]; int[][] parts=ductPartitions[e];
                Need(cells!=null && cells.Length>0 && parts!=null && parts.Length>0,"empty duct partition");
                if(parts.Length==1)
                {
                    var remaining=new System.Collections.Generic.HashSet<int>(cells);
                    Need(remaining.Count==cells.Length && parts[0]!=null && parts[0].Length==cells.Length,
                        "invalid singleton duct partition");
                    foreach(int c in parts[0]) Need(remaining.Remove(c),"invalid singleton duct partition");
                    Need(remaining.Count==0,"invalid singleton duct partition");
                    fixedGroups.Add(cells);
                }
                else { enclosures.Add(cells); partitions.Add(parts); }
            }
            enclosures.AddRange(atmosphericEnclosures); partitions.AddRange(atmosphericPartitions);
            return BuildAggregateBasis(size,fixedGroups.ToArray(),enclosures.ToArray(),partitions.ToArray());
        }

        // Candidate-only passive response contract. The live caller separately
        // owns topology, actual native support, and the preparation lease.
        // Balanced F0 is checked per component, not assumed zero or globally
        // cancelled across unrelated networks. This is a numerical screen.
        internal static void RequirePassiveResponse(DuctPreparationIdentity.Response response,int size,int[] skyComponents=null,bool allowDisconnected=false)
        {
            RequirePassiveLayout(response,AffinePortLayout.Build(response,size),skyComponents,allowDisconnected);
        }
        private static void RequirePassiveLayout(DuctPreparationIdentity.Response response,AffinePortLayout layout,int[] skyComponents=null,bool allowDisconnected=false)
        {
            Need(layout.Ports.Length>0,"passive candidate has no active ports");
            Need(!allowDisconnected || skyComponents==null,"disconnected general response cannot own sky");
            // AffinePortLayout already rejects open disconnected ports and nonzero inactive F0.
            if(!allowDisconnected) foreach(int c in response.Components) Need(c>=0,"passive candidate disconnected grille");
            if(skyComponents!=null) for(int i=0;i<skyComponents.Length;i++)
                Need(skyComponents[i]>=0 && Array.IndexOf(layout.Components,skyComponents[i])>=0
                    && Array.IndexOf(skyComponents,skyComponents[i])==i,"invalid prepared sky component");
            for(int i=0;i<layout.Components.Length;i++)
            {
                int c=layout.Components[i];
                // An actual open exterior branch exchanges volume; the closed
                // component intercept balance does not apply to that component.
                if(skyComponents!=null && Array.IndexOf(skyComponents,c)>=0)continue;
                double sum=0d,scale=1d;
                for(int j=0;j<layout.Components.Length;j++) if(layout.Components[j]==c)
                { sum+=layout.F0[j]; scale=Math.Max(scale,Math.Abs(layout.F0[j])); }
                Need(Math.Abs(sum)<=1e-10*scale,"passive candidate unbalanced component intercept");
            }
        }

#if RW17
        // This private response has already passed AffinePortLayout.Build.
        // Mirror Native component order and zero skips independently of the
        // compact Y used by the solver. No live graph access or callbacks.
        private static double[] PackedFlows(DuctPreparationIdentity.Response s,float[] pressure)
        {
            var full=new double[s.PortCells.Length];
            for(int c=0;c<s.Counts.Length;c++)
            {
                int count=s.Counts[c], first=s.Starts[c];
                for(int i=0;i<count;i++)
                {
                    int g=s.Order[first+i], row=s.Offsets[c]+i*count;
                    double sum=s.F0[g];
                    for(int j=0;j<count;j++)
                    {
                        double y=s.Y[row+j];
                        if(y!=0d) sum+=y*pressure[s.PortCells[s.Order[first+j]]];
                    }
                    full[g]=sum;
                }
            }
            return full;
        }
#endif
        // The same guarded kernel and initial-state checks as the existing
        // affine path. The caller may admit a complete open-boundary block;
        // the only Immediate floor trial is checked against compact ports below.
        internal static Result RunPassiveCandidate(GuardedPortBlock.Input atmosphere,long generation,
            Func<DuctPreparationIdentity.Response> capture,Action requireCurrent,double[] initialFullFlow,
            Action<DynamicGuardedSolve.Update> update,Action<float[],double[]> evaluateFull,
            Action<int,long> timing=null,Action<int,long> evaluationTiming=null,int[] skyComponents=null,bool allowOpenBlock=false,bool allowJetBlock=false,
            GuardedPortBlock.SeedPolicy seedPolicy=GuardedPortBlock.SeedPolicy.WorkingOnly,bool allowNoCoarse=false,bool captureWindows=false,bool stagedNoCoarse=false,bool immediate=false,bool poweredFloor=false,bool interiorMic=false,
            Action<float[],double[]> evaluatePortUnits=null,DynamicGuardedSolve.ScopedStep scopedUpdate=null,
            bool packedScratch=false,long[] packedTiming=null,bool allowDisconnected=false)
        {
            Need(!allowDisconnected || (interiorMic && skyComponents==null && !allowOpenBlock && !allowJetBlock),
                "disconnected response requires bounded closed-domain policy");
            Need(atmosphere!=null && atmosphere.Sweeps==24 && atmosphere.Omega!=null
                && atmosphere.JacobiWeight==1f && (!atmosphere.DiscardPortStoreFloorTrial ||
                    (immediate && !allowOpenBlock && !allowJetBlock && skyComponents==null &&
                     !stagedNoCoarse && seedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly))
                && (!atmosphere.AllowCertifiedExtendedBacktrack || allowJetBlock)
                && !(allowOpenBlock && allowJetBlock)
                && (allowOpenBlock || allowJetBlock
                    ? (allowOpenBlock ? skyComponents!=null && skyComponents.Length==1 : skyComponents==null)
                    && atmosphere.AdditionalBlockCells!=null && atmosphere.AdditionalBlockCells.Length>0
                    && (atmosphere.CoarseGroups==null || atmosphere.CoarseGroups.Length>0)
                    : (atmosphere.CoarseGroups!=null && atmosphere.CoarseGroups.Length>0
                        || allowNoCoarse && atmosphere.CoarseGroups==null && skyComponents==null
                            && seedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly) && atmosphere.AdditionalBlockCells==null),
                "unsupported passive candidate numerical policy");
            Need(!stagedNoCoarse || (allowNoCoarse && atmosphere.CoarseGroups==null && !allowOpenBlock && !allowJetBlock && skyComponents==null && seedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly),"staged passive scope");
            GuardedPortBlock.RequireAffineGridBudget(atmosphere.Width,atmosphere.Height);
            Need(capture!=null && requireCurrent!=null && (update!=null || scopedUpdate!=null),"missing passive candidate owner");
            Need(evaluatePortUnits==null || interiorMic,"port-unit evaluator requires InteriorMic");
            Need(seedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly || (!allowOpenBlock && !allowJetBlock && skyComponents==null),
                "initial seed policy requires passive closed response");
            return Run(atmosphere,generation,capture,requireCurrent,initialFullFlow,update,evaluateFull,
                timing:timing,evaluationTiming:evaluationTiming,requirePassive:true,skyComponents:skyComponents,seedPolicy:seedPolicy,captureWindows:captureWindows,stagedNoCoarse:stagedNoCoarse,immediate:immediate,poweredFloor:poweredFloor,interiorMic:interiorMic,evaluatePortUnits:evaluatePortUnits,scopedUpdate:scopedUpdate,packedScratch:packedScratch,packedTiming:packedTiming,allowDisconnected:allowDisconnected);
        }

        // The seed flow (Q) that Run's solver screens for this
        // atmosphere, built from the same port layout and initial full flow
        // Run uses. Read-only; a non-finite flow throws (finite checks stay).
        internal static double EntrySeedFlowPeak(GuardedPortBlock.Input atmosphere,
            DuctPreparationIdentity.Response snapshot,double[] initialFullFlow)
        {
            Need(atmosphere!=null && snapshot!=null && initialFullFlow!=null,"missing entry seed input");
            var layout=AffinePortLayout.Build(snapshot,atmosphere.Width*atmosphere.Height);
            if(layout.Ports.Length==0) return 0;
            return GuardedPortBlock.SeedFlowPeak(new GuardedPortBlock.Input {
                Width=atmosphere.Width,Height=atmosphere.Height,Pressure=atmosphere.Pressure,
                Ports=layout.Ports,Y=layout.Y,F0=layout.F0,PaPerUnit=layout.PaPerUnit,FPerQ=layout.FPerQ,
                InitialFlow=layout.ProjectFlows(initialFullFlow)});
        }

        internal static Result Run(GuardedPortBlock.Input atmosphere,long generation,
            Func<DuctPreparationIdentity.Response> capture,Action requireCurrent,double[] initialFullFlow,
            Action<DynamicGuardedSolve.Update> update,Action<float[],double[]> evaluateFull,
            DynamicGuardedSolve.Fault fault=DynamicGuardedSolve.Fault.None,Action<int,long> timing=null,
            Action<int,long> evaluationTiming=null,bool initializeCoarse=false,bool detachedHighSeed=false,bool requirePassive=false,int[] skyComponents=null,
            GuardedPortBlock.SeedPolicy seedPolicy=GuardedPortBlock.SeedPolicy.WorkingOnly,bool captureWindows=false,bool stagedNoCoarse=false,bool immediate=false,bool captureImmediateInputs=false,bool poweredFloor=false,bool interiorMic=false,
            Action<float[],double[]> evaluatePortUnits=null,DynamicGuardedSolve.ScopedStep scopedUpdate=null,
            bool packedScratch=false,long[] packedTiming=null,bool allowDisconnected=false)
        {
            Need(!allowDisconnected || (interiorMic && requirePassive && skyComponents==null),"invalid disconnected response authority");
            Need(scopedUpdate==null || (interiorMic && update==null && !captureWindows),"scoped update conflict");
            Need(packedTiming==null || (packedScratch && packedTiming.Length==6),"packed timing shape");
#if RW17
            if(packedScratch)
            {
                Need(scopedUpdate!=null && requirePassive && evaluatePortUnits==null &&
                    timing==null && evaluationTiming==null,"packed scratch ownership");
                if(packedTiming!=null) timing=(slot,ticks)=>{ if((uint)slot<(uint)packedTiming.Length) packedTiming[slot]+=ticks; };
            }
#else
            Need(!packedScratch,"packed scratch unavailable");
#endif
            Need(atmosphere!=null,"missing input");
            GuardedPortBlock.RequireAffineGridBudget(atmosphere.Width,atmosphere.Height);
            Need(generation>0 && capture!=null && requireCurrent!=null && evaluateFull!=null,"missing preparation/evaluator");
            Need(atmosphere.Ports==null && atmosphere.Y==null && atmosphere.F0==null
                && atmosphere.InitialFlow==null && atmosphere.Evaluate==null,"ambiguous response input");
            requireCurrent();
            var response=capture();Need(response!=null,"missing response");
            AffinePortLayout.RequireResponseBudget(response);
            var snapshot=response.Capture();
            if(poweredFloor)
            {
#if RW17
                Need(immediate && atmosphere.DiscardPortStoreFloorTrial && snapshot.Counts.Length==1 &&
                    DynamicGuardedSolve.PoweredFloorEligible(atmosphere,snapshot.PortCells,snapshot.Open,
                        snapshot.Components,seedPolicy,compact:false),"powered floor full layout");
#else
                throw new InvalidOperationException("powered floor unavailable");
#endif
            }
            var layout=AffinePortLayout.Build(snapshot,atmosphere.Width*atmosphere.Height);
            Need(layout.Ports.Length>0,"inactive preparation must use separate dispatch");
            Need(!interiorMic || (!immediate && requirePassive && skyComponents==null && atmosphere.AdditionalBlockCells==null),
                "interior requires ordinary affine layout");
            Need(!immediate || (requirePassive && skyComponents==null && atmosphere.AdditionalBlockCells==null),"immediate requires closed passive layout");
            if(requirePassive) RequirePassiveLayout(snapshot,layout,skyComponents,allowDisconnected);
            Action require=()=>{
                requireCurrent();
                Need(snapshot.Matches(capture()),"response changed during solve");
            };
            // Nested attribution only: six exclusive spans per successful evaluation.
            // Do not change require/evaluator/pressure verification order or ownership.
            Func<long> stamp=()=>evaluationTiming==null?0L:System.Diagnostics.Stopwatch.GetTimestamp();
            Func<long,int,long> mark=(start,stage)=>{
                if(evaluationTiming==null)return 0L;
                long end=System.Diagnostics.Stopwatch.GetTimestamp();
                evaluationTiming(stage,end-start);
                return System.Diagnostics.Stopwatch.GetTimestamp();
            };
            double[] evaluate(float[] p, out double[] compact, bool terminal=false)
            {
#if RW17
                // Live access remains guarded on both sides of each Choke
                // update and of the full-grid evaluation at the final store.
                if(packedScratch && !terminal)
                {
                    var saved=PackedFlows(snapshot,p);
                    compact=layout.ProjectFlows(saved);
                    return saved;
                }
#endif
                long evalStamp=stamp();
                require(); evalStamp=mark(evalStamp,0);
                var portEvaluator=terminal?null:evaluatePortUnits;
                // Both evaluators supply full grille flows. Port units follow the
                // snapshot's grille order and include inactive and repeated cells.
                float[] observed;
                if(portEvaluator==null) observed=(float[])p.Clone();
                else
                {
                    observed=new float[layout.FullCount];
                    for(int g=0;g<observed.Length;g++)observed[g]=p[snapshot.PortCells[g]];
                }
                var full=new double[layout.FullCount];
                for(int g=0;g<full.Length;g++)full[g]=double.NaN;
                evalStamp=mark(evalStamp,1);
                (portEvaluator??evaluateFull)(observed,full); evalStamp=mark(evalStamp,2);
                if(portEvaluator==null)
                    for(int c=0;c<p.Length;c++)Need(observed[c]==p[c],"evaluator changed pressure");
                else
                    for(int g=0;g<observed.Length;g++)
                        Need(BitConverter.SingleToInt32Bits(observed[g])==BitConverter.SingleToInt32Bits(p[snapshot.PortCells[g]]),
                            "evaluator changed port units");
                evalStamp=mark(evalStamp,3);
                require(); evalStamp=mark(evalStamp,4);
                compact=layout.ProjectFlows(full); // finite and exact inactive zeros
                mark(evalStamp,5);
                return full;
            }
            var source=new GuardedPortBlock.Input {
                Width=atmosphere.Width,Height=atmosphere.Height,Sweeps=atmosphere.Sweeps,
                Pressure=atmosphere.Pressure,Mask=atmosphere.Mask,X=atmosphere.X,Z=atmosphere.Z,
                Alpha=atmosphere.Alpha,Beta=atmosphere.Beta,Pn=atmosphere.Pn,Rhs=atmosphere.Rhs,
                Omega=atmosphere.Omega,JacobiWeight=atmosphere.JacobiWeight,
                CoarseGroups=atmosphere.CoarseGroups,AdditionalBlockCells=atmosphere.AdditionalBlockCells,PressureLimitPa=atmosphere.PressureLimitPa,PressureGuardCells=atmosphere.PressureGuardCells,
                FlowLimitQ=atmosphere.FlowLimitQ,Ports=layout.Ports,Y=layout.Y,F0=layout.F0,
                PaPerUnit=layout.PaPerUnit,FPerQ=layout.FPerQ,CertifyCombinedDominance=true,
                DiscardPortStoreFloorTrial=atmosphere.DiscardPortStoreFloorTrial,
                AllowCertifiedExtendedBacktrack=atmosphere.AllowCertifiedExtendedBacktrack,
                InitialFlow=layout.ProjectFlows(initialFullFlow)
            };
            var open=new bool[layout.Ports.Length];for(int i=0;i<open.Length;i++)open[i]=true;
            var topology=new DynamicOperatorEpoch.Topology {AirStamp=snapshot.AirStamp,
                DuctPrepareSerial=generation,GrilleComponents=layout.Components,GrilleOpen=open};
            require();
            Action<DynamicGuardedSolve.Update> detached=null;
            DynamicGuardedSolve.ScopedStep scoped=null;
            if(scopedUpdate==null) detached=u=>{ require();update?.Invoke(u);require(); };
            else scoped=u=>{ require();scopedUpdate(u);require(); };
            var result=DynamicGuardedSolve.RunAffine(source,topology,detached,
                (p,f)=>{ evaluate(p,out var compact); Array.Copy(compact,f,f.Length); },fault,timing,initializeCoarse,detachedHighSeed,seedPolicy,captureWindows,stagedNoCoarse,immediate,captureImmediateInputs,poweredFloor,interiorMic,scoped);
            var fullFinal=evaluate(result.Final.Pressure,out _,terminal:true);
            var expanded=layout.ExpandFlows(result.Final.InitialFlow);
            for(int g=0;g<expanded.Length;g++)Need(expanded[g]==fullFinal[g],"terminal full flow mismatch");
            var units=new double[layout.FullCount];
            for(int g=0;g<units.Length;g++)units[g]=result.Final.Pressure[snapshot.PortCells[g]];
            require();
            return new Result {Solve=result,Generation=generation,FullFlow=fullFinal,PortUnits=units};
        }
    }
}
