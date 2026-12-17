using System;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Debugging;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        // Read the existing complete-enclosure duct membership from the
        // native aggregate cache. No new eligibility or geometry predicate.
#if RW17
        internal readonly RecoveryWarmup RecoveryWarmup = new RecoveryWarmup();
        internal readonly RecoveryPressureWarmup RecoveryPressureWarmup = new RecoveryPressureWarmup();
        internal readonly RecoveryFlowWarmup RecoveryFlowWarmup = new RecoveryFlowWarmup();

        // Read-only pre-activation check of the inherited pressure
        // against the solver entry envelope (GuardedPortBlock.RequireAffineSeed,
        // |p| x PaPerUnit <= MaxPa). Same scale as PrepareDuctsCore. Returns
        // null when within, else the worst cell. Changes no simulation state.
        // With a duct network only non-finite pressure is refused
        // here; a duct-coupled domain above the envelope arms the pressure
        // warm-up at activation instead (ArmRecoveryPressureWarmup).
        internal string RecoverySeedRefusal(LocalAtmosphereSettings settings, DuctNetwork net = null)
        {
            float[] p = Pressure?.Read;
            if (p == null || settings == null) return null;
            bool envelope = net == null;
            float dt = Math.Max(1e-4f, settings.TimeStep);
            float acceleration = Math.Max(1e-4f, settings.PressureAccelerationScale);
            double paPerUnit = acceleration * AirDensity * CellMetres / dt;
            int worst = -1; double max = 0;
            for (int i = 0; i < p.Length; i++)
            {
                double pa = Math.Abs((double)p[i]) * paPerUnit;
                if (double.IsNaN(pa) || double.IsInfinity(pa)) return "inherited pressure cell=" + i + " is not finite";
                if (!envelope) continue;
                if (pa > max) { max = pa; worst = i; }
            }
            return max > GuardedPortBlock.MaxPa
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "inherited pressure cell={0} ({1},{2}) actual={3:0.#} Pa limit={4:R} Pa",
                    worst, worst % Width, worst / Width, max, GuardedPortBlock.MaxPa)
                : null;
        }
#endif

        private int[][] ReadPreparedDuctPartition(int[] cells)
        {
            PreparationNeed(cells!=null && cells.Length>0 && cells.Length<=GuardedPortBlock.MaxCoarseCells &&
                enclosureOf!=null && enclosureOf.Length==Size && aggregateOf!=null && aggregateOf.Length==Size &&
                aggregateCells!=null && aggregateStart.Count==aggregateCount.Count,
                "native aggregate cache");
            PreparationNeed(cells[0]>=0 && cells[0]<Size,"native duct support cell");
            int enclosure=enclosureOf[cells[0]];
            PreparationNeed(enclosure>0 && enclosure<enclosureCount.Count && enclosureCount[enclosure]==cells.Length,
                "native complete duct enclosure");
            var ids=new SortedSet<int>();
            foreach(int cell in cells)
            {
                PreparationNeed(cell>=0 && cell<Size && enclosureOf[cell]==enclosure &&
                    aggregateOf[cell]>0 && aggregateOf[cell]<aggregateCount.Count,"native aggregate owner");
                ids.Add(aggregateOf[cell]);
            }
            var parts=new List<int[]>();
            foreach(int id in ids)
            {
                int start=aggregateStart[id],count=aggregateCount[id];
                PreparationNeed(start>=0 && count>0 && count<=cells.Length && start<=aggregateCells.Length-count,
                    "native aggregate range");
                var members=new int[count]; Array.Copy(aggregateCells,start,members,0,count); Array.Sort(members);
                foreach(int cell in members)
                    PreparationNeed(cell>=0 && cell<Size && aggregateOf[cell]==id && enclosureOf[cell]==enclosure,
                        "native reverse aggregate owner");
                parts.Add(members);
            }
            return parts.ToArray();
        }
        // A's existing strict support selector owns eligibility; no new region
        // predicate and no second independent correction on the same cells.
        private RestrictedAtmosphericSupport.Decision[] PreparedAtmosphericBasis(float[] physicalX,float[] physicalZ,
            CoupledCoarseSystem basis,RestrictedAtmosphericSupport.Scratch supportScratch=null)
        {
            var groups = new List<RestrictedAtmosphericSupport.Decision>();
            foreach(var d in ClassifyAtmosphericSupports(physicalX,physicalZ,basis,supportScratch))
                if(d.Eligible) groups.Add(d);
            return groups.ToArray();
        }
        // Actual native eligibility supplies the complete basis. No fixture
        // coordinates, fixed group count or optional omission to fit caps.
        private int[][] BuildPreparedPassiveGroups(CoupledCoarseSystem basis,
            RestrictedAtmosphericSupport.Decision[] atmospheric)
        {
            PreparationNeed(atmospheric!=null && (basis==null || basis.Groups.Length>0),
                "invalid prepared candidate support");
            var duct=basis==null?new int[0][]:Array.ConvertAll(basis.Groups,g=>g.Cells);
            var parts=Array.ConvertAll(duct,ReadPreparedDuctPartition);
            return AffineDynamicSolve.BuildJointAggregateBasis(Size,duct,parts,
                Array.ConvertAll(atmospheric,d=>d.Cells),Array.ConvertAll(atmospheric,d=>d.Aggregates));
        }

        // Resolve actual prepared sky ownership, not an arbitrary exemption
        // from closed-component balance. Each active exterior branch owns its
        // closed cowl grille and a component with an open atmospheric port.
        private int[] PreparedPassiveSkyComponents(DuctNetwork net,bool allowSky)
        {
            PreparationNeed(net!=null && net.Prepared && (allowSky || net.Skies.Length==0),"unexpected prepared sky branch");
            if(net.Skies.Length==0)return null;
            PreparationNeed(net.Skies.Length<=net.Grilles.Length,"prepared sky branch count");
            var components=new SortedSet<int>(); var grilles=new HashSet<int>();
            for(int k=0;k<net.Skies.Length;k++)
            {
                int g=net.SkyGrille[k];
                PreparationNeed(net.SkyActive(k) && net.SkyOpen[k]>.5f && net.SkyKey[k]>=0
                    && g>=0 && g<net.Grilles.Length && grilles.Add(g) && !net.GrilleIsOpen(g)
                    && net.Grilles[g].Floor && net.Grilles[g].Port==net.Skies[k].Duct
                    && net.Grilles[g].Duct==net.Skies[k].Duct && net.GrilleComponent[g]>=0
                    && net.SkyKey[k]<net.KeyCount && net.KeyComponent[net.SkyKey[k]]==net.GrilleComponent[g],
                    "invalid prepared sky ownership");
                int component=net.GrilleComponent[g]; bool open=false;
                for(int p=0;p<net.Grilles.Length;p++)
                    if(net.GrilleComponent[p]==component && net.GrilleIsOpen(p))open=true;
                PreparationNeed(open,"prepared sky component without atmospheric port");
                components.Add(component);
            }
            var result=new int[components.Count]; components.CopyTo(result); return result;
        }

        // Only the explicitly admitted single exterior branch with no eligible
        // closed duct support may use the open-enclosure implicit block. The
        // existing native component/enclosure maps determine all membership.
        private int[] PreparedOpenBoundaryBlock(DuctNetwork net,int[][] groups)
        {
            PreparationNeed(net.Skies.Length==1 && net.Fans.Length==0 && net.ComponentCount==1,
                "unsupported open boundary configuration");
            var exterior=PreparedPassiveSkyComponents(net,true);
            PreparationNeed(exterior!=null && exterior.Length==1,"open boundary sky ownership");
            int port=-1,closed=net.SkyGrille[0];
            for(int g=0;g<net.Grilles.Length;g++) if(net.GrilleIsOpen(g))
            {
                PreparationNeed(port<0 && net.GrilleComponent[g]==exterior[0],"open boundary requires one active port");
                port=net.Grilles[g].Port;
            }
            PreparationNeed(port>=0 && port<Size,"open boundary port");
            int id=enclosureOf[port], component=airMoverComponents[port];
            PreparationNeed(id>0 && component>0 && !IsSealedComponent(component),"open boundary enclosure");
            var cells=new List<int>(); bool crossing=false;
            for(int c=0;c<Size;c++) if(enclosureOf[c]==id)
            {
                PreparationNeed(c%Width>0 && c%Width<Width-1 && c/Width>0 && c/Width<Height-1
                    && ObstacleMask[c]>0f && RoofMask[c]>.5f && airMoverComponents[c]==component
                    && c!=net.Grilles[closed].Port,"open boundary membership");
                if(groups!=null) foreach(var group in groups)
                    PreparationNeed(Array.IndexOf(group,c)<0,"open boundary overlaps coarse support");
                if(c!=port)cells.Add(c);
                PreparationNeed(cells.Count<GuardedPortBlock.MaxBlockCells,"open boundary block cap");
                crossing |= (enclosureOf[c-1]!=id && FaceOpenX[c-1]>0f) || (enclosureOf[c+1]!=id && FaceOpenX[c]>0f)
                    || (enclosureOf[c-Width]!=id && FaceOpenZ[c-Width]>0f) || (enclosureOf[c+Width]!=id && FaceOpenZ[c]>0f);
            }
            PreparationNeed(cells.Count>0 && crossing && id<enclosureCount.Count
                && cells.Count+1==enclosureCount[id],"open boundary complete crossing enclosure");
            return cells.ToArray();
        }

        // Actual shared-inlet, unpinned source group. The existing small local
        // block covers the complete inlet enclosure, not a fixture coordinate
        // or fixed 35-cell count. The 39-pump limit is the bounded Jet witness
        // budget, not a production physical threshold.
        private int[] PreparedJetBlock(DuctNetwork net,NozzlePump[] pumps,int[][] groups)
        {
            PreparationNeed(net!=null && net.Prepared && !net.Recorded && net.Fans.Length==0
                && net.Skies.Length==0 && net.ComponentCount==1 && net.Grilles.Length==2
                && pumps!=null && pumps.Length>1 && pumps.Length<=39 && pumps.Length==nozzlePumps.Count,
                "unsupported prepared jet topology");
            var first=pumps[0];
            PreparationNeed(first.Inlet>=0 && first.Inlet<Size && first.InletCells!=null
                && first.InletWeights!=null && first.InletCells.Length>0
                && first.InletCells.Length<=GuardedPortBlock.MaxBlockCells
                && first.InletWeights.Length==first.InletCells.Length,"prepared jet footprint dimensions");
            int id=enclosureOf[first.Inlet], component=airMoverComponents[first.Inlet];
            PreparationNeed(id>0 && id<enclosureCount.Count && component>0 && IsSealedComponent(component),"prepared jet inlet enclosure");
            int inside=-1,outside=-1;
            for(int g=0;g<net.Grilles.Length;g++)
            {
                int c=net.Grilles[g].Port;
                PreparationNeed(net.GrilleIsOpen(g) && net.Grilles[g].Floor && net.GrilleComponent[g]==0
                    && c>=0 && c<Size && ObstacleMask[c]>0f,"prepared jet port");
                if(enclosureOf[c]==id && airMoverComponents[c]==component)inside=c;
                else outside=c;
            }
            PreparationNeed(inside>=0 && outside>=0 && airMoverComponents[outside]>0
                && airMoverComponents[outside]!=component && !IsSealedComponent(airMoverComponents[outside]),"prepared jet port components");
            var footprint=new HashSet<int>(); double weightSum=0d;
            for(int i=0;i<first.InletCells.Length;i++)
            {
                int c=first.InletCells[i]; float w=first.InletWeights[i];
                PreparationNeed(c>=0 && c<Size && footprint.Add(c) && enclosureOf[c]==id
                    && airMoverComponents[c]==component && ObstacleMask[c]>0f && w>0f && !float.IsInfinity(w),"prepared jet footprint membership");
                weightSum+=w;
            }
            PreparationNeed(footprint.Contains(first.Inlet) && Math.Abs(weightSum-1d)<=1e-6,"prepared jet footprint weights");
            var outlets=new HashSet<int>();
            for(int j=0;j<pumps.Length;j++)
            {
                var p=pumps[j];
                PreparationNeed(ReferenceEquals(p,nozzlePumps[j]) && p.Inlet==first.Inlet
                    && p.Outlet>=0 && p.Outlet<Size && outlets.Add(p.Outlet) && ObstacleMask[p.Outlet]>0f
                    && airMoverComponents[p.Outlet]==airMoverComponents[outside]
                    && !p.PinInlet && !p.PinOutlet && p.PinInletPressure==0f && p.PinOutletPressure==0f && p.Rate==0f
                    && p.Requested>0f && !float.IsInfinity(p.Requested) && p.Head>0f && !float.IsInfinity(p.Head)
                    && p.SweptPerPa>0f && !float.IsInfinity(p.SweptPerPa)
                    && DynamicStateCheckpoint.Equal(p.InletCells,first.InletCells)
                    && DynamicStateCheckpoint.Equal(p.InletWeights,first.InletWeights),"prepared jet pump identity/domain");
            }
            PreparationNeed(nozzlePaPerUnit>0f && !float.IsInfinity(nozzlePaPerUnit)
                && nozzleAmbientPa>0f && !float.IsInfinity(nozzleAmbientPa),"prepared jet pressure scales");
            var cells=new List<int>();
            for(int c=0;c<Size;c++) if(enclosureOf[c]==id)
            {
                PreparationNeed(c%Width>0 && c%Width<Width-1 && c/Width>0 && c/Width<Height-1
                    && ObstacleMask[c]>0f && RoofMask[c]>.5f && airMoverComponents[c]==component,"prepared jet enclosure membership");
                if(groups!=null)foreach(var group in groups)PreparationNeed(Array.IndexOf(group,c)<0,"prepared jet overlaps coarse support");
                if(c!=inside)cells.Add(c);
                PreparationNeed(cells.Count+2<=GuardedPortBlock.MaxBlockCells,"prepared jet block cap");
            }
            PreparationNeed(cells.Count>0 && cells.Count+1==enclosureCount[id],"prepared jet complete enclosure");
            return cells.ToArray();
        }

        // A connected internal fan is already represented by the native affine
        // response. It does not grant an external-flow F0 balance exemption.
        private void RequirePreparedCandidateFan(DuctNetwork net,bool allowFan)
        {
            PreparationNeed(net!=null && net.PreparedFanCommandsValid(allowFan,
                RequireAffineDispatch()?.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct),
                "invalid prepared fan ownership or command");
        }

        // This is a numerical candidate adapter, NOT an execution authority.
        // The caller owns the live preparation, immutable field checkpoint,
        // terminal validation, rollback and Record policy. Observers receive
        // no authority to select a different solver or publish a result.
        private AffineDynamicSolve.Result RunPreparedPassiveAffine(GuardedPortBlock.Input input,long serial,
            DuctNetwork net,LocalAtmosphereSettings settings,CoupledCoarseSystem basis,
            RestrictedAtmosphericSupport.Decision[] expectedAtmospheric,float[] physicalX,float[] physicalZ,float[] beta,float[] rhs,float h,float dt,float toSolver,float k,
            Action require,double[] initialFlow,Action beginEpoch,Action beforeChoke,
            Action<DynamicGuardedSolve.Update,float[]> beforeCopy,Action endEpoch,
            Action<int,long> timing,Action<int,long> evaluationTiming,bool allowSky=false,bool allowFan=false,
            NozzlePump[] jets=null,Func<float[],float[]> sourceRhs=null,
            GuardedPortBlock.SeedPolicy seedPolicy=GuardedPortBlock.SeedPolicy.WorkingOnly,bool allowNoCoarse=false,bool poweredFloor=false,bool bounded=false,
            RestrictedAtmosphericSupport.Scratch supportScratch=null)
        {
            PreparationNeed(ProductionAffineScheduleEligible(settings) && net!=null && net.Prepared && !net.Recorded
                && (allowFan || net.Fans.Length==0) && (allowSky || net.Skies.Length==0)
                && (jets==null ? nozzlePumps.Count==0 && sourceRhs==null : !allowFan && !allowSky && sourceRhs!=null)
                && (seedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly || (!allowFan && !allowSky && jets==null))
                && physicalX!=null && physicalZ!=null
                && (jets!=null || ReferenceEquals(input.Rhs,rhs)),"unsupported prepared passive candidate");
            foreach(var grille in net.Grilles) PreparationNeed(grille.Floor,"non-floor passive candidate");
            RequirePreparedCandidateFan(net,allowFan);
            var skyComponents=PreparedPassiveSkyComponents(net,allowSky);
            Action current=()=>{
                RequireDynamicPreparation(net);
                PreparationNeed(nozzlePumps.Count==(jets==null?0:jets.Length),"candidate source changed");
                require();
            };
            Action support=()=>{
                RequirePreparedCandidateFan(net,allowFan);
                var actualSky=PreparedPassiveSkyComponents(net,allowSky);
                PreparationNeed(skyComponents==null?actualSky==null:actualSky!=null && DynamicStateCheckpoint.Equal(skyComponents,actualSky),
                    "prepared sky component changed");
                var atmospheric=PreparedAtmosphericBasis(physicalX,physicalZ,basis,supportScratch);
                PreparationNeed(expectedAtmospheric!=null && atmospheric.Length==expectedAtmospheric.Length,
                    "passive candidate atmospheric count changed");
                for(int e=0;e<atmospheric.Length;e++)
                {
                    var actualSupport=atmospheric[e]; var expected=expectedAtmospheric[e];
                    PreparationNeed(actualSupport.Enclosure==expected.Enclosure
                        && DynamicStateCheckpoint.Equal(actualSupport.Cells,expected.Cells)
                        && actualSupport.Aggregates.Length==expected.Aggregates.Length,
                        "passive candidate atmospheric support changed");
                    for(int g=0;g<actualSupport.Aggregates.Length;g++)
                        PreparationNeed(DynamicStateCheckpoint.Equal(actualSupport.Aggregates[g],expected.Aggregates[g]),
                            "passive candidate atmospheric partition changed");
                }
                var actual=BuildPreparedPassiveGroups(basis,atmospheric);
                PreparationNeed(actual.Length==(input.CoarseGroups==null?0:input.CoarseGroups.Length),"passive candidate support count changed");
                for(int g=0;g<actual.Length;g++)
                    PreparationNeed(DynamicStateCheckpoint.Equal(actual[g],input.CoarseGroups[g]),
                        "passive candidate support changed");
                if(jets!=null)
                    PreparationNeed(DynamicStateCheckpoint.Equal(PreparedJetBlock(net,jets,input.CoarseGroups),input.AdditionalBlockCells),
                        "jet block membership changed");
                else if(input.AdditionalBlockCells!=null)
                    PreparationNeed(DynamicStateCheckpoint.Equal(PreparedOpenBoundaryBlock(net,input.CoarseGroups),input.AdditionalBlockCells),
                        "open boundary membership changed");
            };
            current(); support();
            float[] effectiveRhs=input.Rhs;
            Action<float[],double[]> evaluatePortUnits=null;
#if RW17
            bool interiorMic=bounded;
            if(interiorMic)evaluatePortUnits=net.EvaluateFlowsAtPortUnits;
#else
            const bool interiorMic=false;
#endif
            Action<DynamicGuardedSolve.Update> detached=null;
            DynamicGuardedSolve.ScopedStep scoped=null;
            void Advance(DynamicGuardedSolve.ScopedUpdate rows,DynamicGuardedSolve.Update snapshot)
            {
                beginEpoch?.Invoke();
                effectiveRhs=AdvancePreparedAffineRows(rows,beta,rhs,effectiveRhs,h,dt,toSolver,k,beforeChoke,
                    sourceRhs,snapshot,beforeCopy,support);
                endEpoch?.Invoke();
            }
#if RW17
            if(bounded && beforeCopy==null) scoped=rows=>Advance(rows,null);
            else
#endif
                detached=u=>Advance(u.Rows,u);
            bool packed=scoped!=null && timing==null && evaluationTiming==null;
            var result=AffineDynamicSolve.RunPassiveCandidate(input,serial,()=>CaptureDynamicResponse(net),current,
                initialFlow,detached,(p,f)=>net.EvaluateFlows(p,f,null),timing,evaluationTiming,skyComponents,allowOpenBlock:jets==null && input.AdditionalBlockCells!=null,allowJetBlock:jets!=null,seedPolicy:seedPolicy,allowNoCoarse:allowNoCoarse,
                    poweredFloor:poweredFloor,interiorMic:interiorMic,evaluatePortUnits:packed?null:evaluatePortUnits,scopedUpdate:scoped,
                    packedScratch:packed,
                    allowDisconnected:RequireAffineDispatch()?.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct);
            current(); support(); DynamicCheckChoke(beta);
            return result;
        }
        private DynamicStateCheckpoint CaptureAffinePressureCheckpoint(DuctNetwork net)
        {
            var checkpoint=new DynamicStateCheckpoint();
            checkpoint.ArraySlot(()=>Pressure.Read); checkpoint.ArraySlot(()=>Pressure.Write);
            checkpoint.ArraySlot(()=>net.Fs); checkpoint.ArraySlot(()=>net.FRecorded); checkpoint.ArraySlot(()=>net.PortEvalUnits);
            checkpoint.ArraySlot(()=>ductPort,v=>ductPort=v); checkpoint.ArraySlot(()=>ductEval,v=>ductEval=v); checkpoint.ArraySlot(()=>ductShift,v=>ductShift=v);
            checkpoint.Scalar(()=>net.Recorded,v=>net.Recorded=v); checkpoint.Scalar(()=>ductLastWasCoarse,v=>ductLastWasCoarse=v);
            checkpoint.Scalar(()=>LastSolveSweeps,v=>LastSolveSweeps=v);
            return checkpoint;
        }
        private void CaptureAffineFixedInputs(DynamicStateCheckpoint checkpoint,float[] alpha,float[] pn,float[] omega)
        {
            checkpoint.ArraySlot(()=>ObstacleMask); checkpoint.ArraySlot(()=>alpha); checkpoint.ArraySlot(()=>pn); checkpoint.ArraySlot(()=>omega);
            checkpoint.ArraySlot(()=>RoofMask); checkpoint.ArraySlot(()=>enclosureOf); checkpoint.ArraySlot(()=>enclosureHole);
            checkpoint.ArraySlot(()=>chokeBaseX); checkpoint.ArraySlot(()=>chokeBaseZ); checkpoint.ArraySlot(()=>chokeBaseSky);
            checkpoint.ArraySlot(()=>VelocityX.Read); checkpoint.ArraySlot(()=>VelocityZ.Read); checkpoint.ArraySlot(()=>Temperature.Read);
        }

        // Independent live transaction. One common numerical kernel and Record
        // owner; optional observers do not supply the numerical policy. A
        // failure restores only the owned solve-local fields, then escapes to
        // the cycle owner. There is no alternate solve or same-cycle replay.
        internal string LastIndependentSeedObservation { get; private set; }
        // Read only after an owned ordinary synchronization; no admission effect.
        internal int LastIndependentDuctGroups { get; private set; }
        internal int LastIndependentJointGroups { get; private set; }
        internal int LastIndependentCoarseCorrections { get; private set; }
        internal bool LastIndependentInitialCoarse { get; private set; }
        internal int LastIndependentJetBacktracks { get; private set; }
        internal double LastIndependentJetMaxBacktrackEnergy { get; private set; }
        internal double LastIndependentJetMinBacktrackFactor { get; private set; }
        private void SolvePreparedPassiveTransaction(AffineDispatch dispatch,int iterations,
            LocalAtmosphereSettings settings,float sky,float h,float dt,float toSolver,float k,
            float[] alpha,float[] beta,float[] pn,float[] rhs,float[] physicalX,float[] physicalZ)
        {
            var net=Ducts;
            DynamicStateCheckpoint pressureBefore=null, coefficientsBefore=null, immutable=null;
            bool recordStarted=false;
            try
            {
                Action authority=()=>PreparationNeed(dispatch!=null && dispatch.IndependentPassive
                    && ReferenceEquals(RequireAffineDispatch(),dispatch) && ReferenceEquals(dispatch.Graph,net)
                    && ReferenceEquals(Ducts,net) && ProductionAffineScheduleEligible(settings),
                    "independent affine authority changed");
                authority();
                bool general = dispatch.MapOwner == AffineCycleAdmission.MapKind.GeneralDuct;
                PreparationNeed(iterations==24 && dispatch.Mode==(int)ExperimentalDuctSolverMode.RhsOnly
                    && net!=null && net.Prepared && !net.Recorded && HasActiveDuctCoupling()
                    && (dispatch.FanCandidate ? (general ? net.Fans.Length>0 : net.Fans.Length==1) : net.Fans.Length==0)
                    && (dispatch.SkyCandidate==(net.Skies.Length>0))
                    && (dispatch.JetCandidate ? nozzlePumps.Count>1 : nozzlePumps.Count==0)
                    && physicalX!=null && physicalZ!=null,
                    "independent passive prepared domain");
                pressureBefore=CaptureAffinePressureCheckpoint(net);
                coefficientsBefore=DynamicChokeCheckpoint(beta,rhs);
                immutable=new DynamicStateCheckpoint();
                long serial=AcquireDynamicPreparation(net);
                var omega=EnsureSorOmegaMap(sky,settings.CompressibleSorOmega,Math.Max(0f,settings.CompressibleSorOmegaScale),iterations);
                CaptureAffineFixedInputs(immutable,alpha,pn,omega);
                NozzlePump[] jets=dispatch.JetCandidate?nozzlePumps.ToArray():null;
                if(jets!=null)
                {
                    // The numerical jet helpers are pure calculation
                    // and checkpoint functions; no test session is opened.
                    CapturePumpIdentity(immutable,pressureBefore,jets);
                    immutable.Scalar(()=>nozzlePaPerUnit,v=>nozzlePaPerUnit=v);
                    immutable.Scalar(()=>nozzleAmbientPa,v=>nozzleAmbientPa=v);
                }
                string skip;
                var basis=BuildCoupledCoarseSystem(net,Pressure.Read,out skip);
                bool openBoundary=basis==null && dispatch.SkyCandidate && skip=="no_eligible_closed_duct_component";
                bool jetBlock=jets!=null && basis==null && skip=="no_eligible_closed_duct_component";
                bool passiveNoDuctBasis=basis==null && skip=="no_eligible_closed_duct_component"
                    && !dispatch.SkyCandidate && (!dispatch.FanCandidate || general) && jets==null
                    && dispatch.SeedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly;
                PreparationNeed(jets!=null ? jetBlock : (basis!=null && skip==null) || openBoundary || passiveNoDuctBasis,"independent candidate duct support unavailable: "+skip);
                var supportScratch=dispatch.Backend==AffineBackend.BoundedInterior && Size<=GuardedPortBlock.MaxCells
                    ? new RestrictedAtmosphericSupport.Scratch(Size) : null;
                var atmospheric=PreparedAtmosphericBasis(physicalX,physicalZ,basis,supportScratch);
                var groups=BuildPreparedPassiveGroups(basis,atmospheric);
                if(groups.Length==0)groups=null;
                var powered=dispatch.Powered;
                bool bounded=dispatch.Backend==AffineBackend.BoundedInterior;
                if(dispatch.MapOwner!=AffineCycleAdmission.MapKind.Off)
                {
                    bool stopped = dispatch.MapOwner == AffineCycleAdmission.MapKind.StoppedFan;
                    int components = stopped ? net.StoppedComponentCount : net.ComponentCount;
                    PreparationNeed(bounded && (general
                        ? dispatch.GeneralCommands!=null &&
                          AffineCycleAdmission.GeneralSupportShape(net.Grilles.Length,basis?.Groups.Length??0) &&
                          (groups!=null || passiveNoDuctBasis)
                        : AffineCycleAdmission.MapSupports(dispatch.MapOwner,components,
                            net.Grilles.Length,basis?.Groups.Length??0,groups!=null,powered,stopped && components==2)), "prepared map domain mismatch");
                }
                // An isolated seed was admitted only for a detached observer.
                PreparationNeed(dispatch.IsolatedSeedPa==0, "isolated R01 observer or support");
                PreparationNeed(!bounded || (
                    !dispatch.SkyCandidate && jets==null && dispatch.SeedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly &&
                    (general || !dispatch.FanCandidate || net.FanSpeed[0]==powered.Target)), "bounded dispatch mismatch");
                PreparationNeed(bounded || (!powered.Active && !powered.RampCycle.HasValue),
                    "powered observation differs from dispatch");
                var extraBlock=jetBlock?PreparedJetBlock(net,jets,groups):openBoundary?PreparedOpenBoundaryBlock(net,groups):null;
                var input=BuildPreparedAffineInput(iterations,alpha,beta,pn,rhs,omega,groups,extraBlock,
                    dispatch.PressureLimitPa,dispatch.ScratchLimitQ,false);
                input.AllowCertifiedExtendedBacktrack=jets!=null;
                bool pressureWarmupCut=false;
                // GeneralDuct screens pressure only on the duct-coupled
                // domain. Every other owner keeps the whole-map envelope.
#if RW17
                if(general)
                {
                    bool[] domain=PressureGuardDomain(net);
                    // While the pressure warm-up is active the envelope
                    // is suspended on the domain; finite checks stay. The
                    // working-flow limit is MaxQ for those cuts, and the
                    // settling cut hands over to the flow warm-up.
                    if(RecoveryPressureWarmup.Active &&
                       RecoveryPressureWarmup.Suspend(DomainPressurePeak(domain,out _)))
                    {
                        domain=NoPressureGuard();
                        input.FlowLimitQ=GuardedPortBlock.MaxQ;
                        pressureWarmupCut=true;
                    }
                    else if(RecoveryPressureWarmup.TakeHandoff())
                        RecoveryWarmup.Arm();
                    input.PressureGuardCells=domain;
                }
#endif
                var response=CaptureDynamicResponse(net).Capture();
                if(bounded && powered.Active)
                    PreparationNeed(net.Grilles.Length==4 && net.Fans.Length==1 &&
                        powered.Layout.MatchesDevices(net.Fans[0].Id,net.Grilles[0].Id,net.Grilles[1].Id,
                            net.Grilles[2].Id,net.Grilles[3].Id),"powered command owner changed");
                if(powered.Active)
                    PreparationNeed(powered.MatchesPrepared(response.Open) &&
                        (!powered.RampCycle.HasValue || basis.Groups.Length==3),"powered opening or support changed");
                Action require=()=>{
                    authority(); RequireDynamicPreparation(net);
                    PreparationNeed(immutable.Matches(),"independent fixed inputs changed");
                };
                require();
                float[] rates=null, effectiveRhs=rhs; int rateProposals=0;
                Func<float[],float[]> sourceRhs=null;
                if(jets!=null)
                {
                    sourceRhs=p=>{
                        rates=ProposeJetRates(input,response,jets,p,rhs); rateProposals++;
                        return effectiveRhs=JetSourceRhs(rhs,jets,rates);
                    };
                    input.Rhs=sourceRhs(Pressure.Read);
                }
#if RW17
                // A fresh activation whose inherited seed flow is above
                // the working limit runs the entry flow warm-up (limits at MaxQ)
                // until it is within; the settling cut arms the flow warm-up.
                if(general && !pressureWarmupCut && RecoveryFlowWarmup.Active)
                {
                    if(RecoveryFlowWarmup.Relax(AffineDynamicSolve.EntrySeedFlowPeak(input,response,net.Fs),input.FlowLimitQ,out bool flowHandoff))
                    {
                        input.FlowLimitQ=GuardedPortBlock.MaxQ;
                        pressureWarmupCut=true;
                    }
                    else if(flowHandoff)
                        RecoveryWarmup.Arm();
                }
#endif
                var entry=dispatch.SeedPolicy;
#if RW17
                if(powered.Active && !bounded)
                {
                    // Independent of the stopped-fan opt-in. Both full and compact
                    // layouts must qualify before a powered trial can be discarded.
                    input.DiscardPortStoreFloorTrial=true;
                }
#endif
                var result=RunPreparedPassiveAffine(input,serial,net,settings,basis,atmospheric,physicalX,physicalZ,
                    beta,rhs,h,dt,toSolver,k,require,(double[])net.Fs.Clone(),null,null,null,null,null,null,dispatch.SkyCandidate,dispatch.FanCandidate,jets,sourceRhs,entry,passiveNoDuctBasis,
                    poweredFloor:powered.Active && !bounded,bounded:bounded,supportScratch:supportScratch);
                require();
                int recordSweeps=iterations;
#if RW17
                if(bounded)
                {
                    var work=result.Solve;
                    PreparationNeed(work.Schedule==DynamicGuardedSolve.InteriorSchedule &&
                        work.Windows.Count==7 && work.Transitions.Count==6 && work.Final.Sweeps==24 &&
                        work.FactorBuilds==work.FinalEpoch && work.FactorBuilds>=1 && work.FactorBuilds<=7 &&
                        work.MicSteps>=0 && work.MicSteps<=24*64 && work.MicCapped>=0 && work.MicCapped<=24 &&
                        work.SeedFactorBuilds==(entry!=GuardedPortBlock.SeedPolicy.WorkingOnly ? 1 : 0) &&
                        work.KrylovSteps==6*work.SeedFactorBuilds &&
                        (work.BoundedBuilds==0
                            ? work.BoundedRows==0 && work.BoundedNonzeros==0 && work.BoundedWork==0 &&
                              work.TriangularVisits==0 && work.LiftVisits==0 &&
                              work.MicRows>=1 && work.MicRows<=input.Pressure.Length
                            : work.BoundedBuilds==work.FactorBuilds && work.BoundedNonzeros>0 &&
                              work.BoundedRows>0 && work.BoundedRows<=input.Pressure.Length &&
                              work.MicRows==0 && work.MicSteps==0 && work.MicCapped==0 && work.MicReuses==0 &&
                              work.TriangularVisits>0 && work.LiftVisits>0) &&
                        !work.Final.DiscardPortStoreFloorTrial,
                        "interior schedule mismatch");
                    foreach(var window in work.Windows)
                        foreach(var frame in window.Solve.Frames)
                            PreparationNeed(!frame.BlockSkippedEnergy && !frame.CoarseSkippedEnergy &&
                                (frame.ResidualGuardUsed ? frame.BlockResidualAfter<=frame.BlockResidualLimit :
                                 double.IsFinite(frame.EnergyUpper) && frame.EnergyUpper<=0), "interior stored correction");
                }
                else
#endif
                PreparationNeed(result.Solve.Schedule==DynamicGuardedSolve.NumericalSchedule.ExistingMap,"independent schedule mismatch");
                var exact=RequirePreparedAffineTerminal(net,result,serial,pressureBefore,beta,effectiveRhs);
                Action publishRates=null;
                if(jets!=null)
                {
                    PreparationNeed(rateProposals==7 && rates!=null && rates.Length==jets.Length
                        && GuardedSame(result.Solve.Final.Rhs,JetSourceRhs(rhs,jets,rates)),"terminal jet RHS mismatch");
                    double inlet=NozzleLoadedInlet(jets[0],result.Solve.Final.Pressure);
                    for(int j=0;j<jets.Length;j++)
                        PreparationNeed(Math.Abs(JetRateLaw(jets[j],inlet,result.Solve.Final.Pressure[jets[j].Outlet])-rates[j])<=JetRateDefectLimit,
                            "terminal jet rate mismatch index="+j);
                    publishRates=()=>{ for(int j=0;j<jets.Length;j++)jets[j].Rate=rates[j]; };
                }
                int corrections=0;
                foreach(var window in result.Solve.Windows) foreach(var frame in window.Solve.Frames)
                {
                    if(frame.CoarseRows==null)continue;
                    PreparationNeed(groups!=null,"unexpected independent coarse correction");
                    int row=0;
                    for(int g=0;g<groups.Length;g++) foreach(int cell in groups[g])
                    {
                        PreparationNeed(row<frame.CoarseRows.Length && frame.CoarseRows[row][0]==cell
                            && frame.CoarseRows[row][1]==g,"independent coarse membership");
                        row++;
                    }
                    PreparationNeed(row==frame.CoarseRows.Length,"independent coarse coverage"); corrections++;
                }
#if RW17
                if(bounded)
                    PreparationNeed(corrections==0,"unexpected MIC coarse correction");
                else
#endif
                    PreparationNeed(corrections==(groups==null?0:3),"independent coarse cadence");
                authority();
                double recordLimitQ=dispatch.RecordLimitQ;
#if RW17
                // Only an armed fresh GeneralDuct activation changes the screen.
                if(dispatch.Backend==AffineBackend.BoundedInterior && dispatch.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct)
                {
                    double normalQ=dispatch.FanCandidate
                        ? RecoveryWarmup.FanRatedLimit(dispatch.RecordLimitQ,dispatch.ScratchLimitQ,net.Fans.Length)
                        : dispatch.RecordLimitQ;
                    RecoveryWarmup.NoteBasis(normalQ,dispatch.RecordLimitQ);
                    // A pressure warm-up cut (or an entry flow
                    // warm-up cut) records under MaxQ and leaves the
                    // flow warm-up unconsumed.
                    recordLimitQ=pressureWarmupCut ? GuardedPortBlock.MaxQ
                        : RecoveryWarmup.Limit(exact,net.GrilleQ,net.FPerQ,normalQ,dispatch.ScratchLimitQ);
                }
#endif
                var recordPolicy=new AffineDynamicSolve.RecordPolicy(recordLimitQ,true);
                try { PublishAffineRecord(net,result,exact,recordPolicy,recordSweeps,publishRates,ref recordStarted); }
                catch(InvalidOperationException error) when(passiveNoDuctBasis && !recordStarted)
                {
                    var culture=System.Globalization.CultureInfo.InvariantCulture;
                    var initial=result.Solve.Windows[0].Solve;
                    throw new InvalidOperationException(string.Format(culture,
                        "Passive no-duct-basis pre-Record rejection: {0}; ductGroups=0 jointGroups={1} corrections={2} initialCoarse={3} initialMaxPa={4:R} initialMaxQ={5:R} recordLimitQ={6:R} scratchLimitQ={7:R} terminalQ=[{8}]",
                        error.Message,groups==null?0:groups.Length,corrections,initial.InitialCoarseApplied,
                        initial.InitialMaxPa,initial.InitialMaxQ,dispatch.RecordLimitQ,dispatch.ScratchLimitQ,
                        string.Join(",",Array.ConvertAll(exact,f=>(f/net.FPerQ).ToString("R",culture)))),error);
                }
                LastIndependentDuctGroups=basis==null?0:basis.Groups.Length;
                LastIndependentJointGroups=groups==null?0:groups.Length;
                LastIndependentCoarseCorrections=corrections;
                LastIndependentInitialCoarse=result.Solve.Windows[0].Solve.InitialCoarseApplied;
                if(dispatch.SeedPolicy!=GuardedPortBlock.SeedPolicy.WorkingOnly)
                {
                    var first=result.Solve.Windows[0].Solve;
                    var culture=System.Globalization.CultureInfo.InvariantCulture;
                    LastIndependentSeedObservation=string.Join(",",new[]{
                        dispatch.SeedPolicy.ToString(),first.InitialCoarseApplied?"1":"0",
                        (first.InitialCoarseApplied?first.SeedMaxPa:first.InitialMaxPa).ToString("R",culture),
                        (first.InitialCoarseApplied?first.SeedMaxQ:first.InitialMaxQ).ToString("R",culture),
                        first.InitialMaxPa.ToString("R",culture),first.InitialMaxQ.ToString("R",culture),
                        dispatch.PressureLimitPa.ToString("R",culture),dispatch.ScratchLimitQ.ToString("R",culture),
                        dispatch.RecordLimitQ.ToString("R",culture),corrections.ToString(culture)
                    });
                }
                if(jets!=null)
                {
                    LastIndependentJetBacktracks=0; LastIndependentJetMaxBacktrackEnergy=double.NegativeInfinity;
                    LastIndependentJetMinBacktrackFactor=1d;
                    foreach(var window in result.Solve.Windows) foreach(var frame in window.Solve.Frames)
                        if(frame.BlockDampingFactor>0d)
                        {
                            LastIndependentJetBacktracks++;
                            LastIndependentJetMaxBacktrackEnergy=Math.Max(LastIndependentJetMaxBacktrackEnergy,frame.EnergyUpper);
                            LastIndependentJetMinBacktrackFactor=Math.Min(LastIndependentJetMinBacktrackFactor,frame.BlockDampingFactor);
                        }
                    if(LastIndependentJetBacktracks==0)LastIndependentJetMaxBacktrackEnergy=0d;
                }
            }
            catch(Exception ex)
            {
                var errors=new List<Exception>();
                try { coefficientsBefore?.Restore(); } catch(Exception e) { errors.Add(e); }
                try { pressureBefore?.Restore(); } catch(Exception e) { errors.Add(e); }
                try { AbandonDynamicPreparation(); } catch(Exception e) { errors.Add(e); }
                if((coefficientsBefore!=null && !coefficientsBefore.Matches()) || (pressureBefore!=null && !pressureBefore.Matches())
                    || (immutable!=null && !immutable.Matches())) errors.Add(new InvalidOperationException("independent solve-local restoration mismatch"));
                if(errors.Count!=0) { errors.Insert(0,ex); throw new AggregateException("independent affine solve-local containment",errors); }
                throw;
            }
        }
    }
}
