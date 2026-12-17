using System;
using System.Linq;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        // Only the explicitly requested dynamic guarded path owns these tokens.
        // Existing engineLock serializes callers; no transport ownership change.
        private DuctPreparationIdentity dynamicPreparation;
        private DuctPreparationIdentity.Lease dynamicPreparationLease;
        private DuctPreparationIdentity.Receipt dynamicPreparationReceipt;

        internal enum AffineBackend { Existing = 0, BoundedInterior = 1 }

        // Freeze the selected affine route and backend for this launch.
        // Numerical and publication gates still run under the same ownership.
        // Null preserves the ordinary selector (including non-affine probes).
        internal sealed class AffineDispatch
        {
            internal readonly bool RequiresPreparation, JointBasis;
            internal readonly int Mode;
            internal readonly AffineBackend Backend;
            internal readonly AffineCycleAdmission.MapKind MapOwner;
            internal readonly bool IndependentPassive, SkyCandidate, FanCandidate, JetCandidate;
            internal readonly DuctNetwork Graph;
            internal readonly AffineCycleAdmission.PoweredCommand Powered;
            internal readonly AffineCycleAdmission.DeviceCommands GeneralCommands;
            // Freeze the actual coupled subset at admission. The command itself
            // remains unchanged when a connected receiver is temporarily blocked.
            private readonly bool[] generalOpen;
            internal bool GeneralPortOpen(int g) => generalOpen[g];
            internal bool GeneralHasCoupling => generalOpen!=null && Array.Exists(generalOpen,v=>v);
            internal readonly GuardedPortBlock.SeedPolicy SeedPolicy;
            internal readonly int IsolatedSeedPa;
            internal readonly double PressureLimitPa, ScratchLimitQ, RecordLimitQ;
            private readonly object engine;
            internal AffineDispatch(object engine,int mode,double pressure,double scratch,double record,
                DuctNetwork graph,bool skyCandidate=false,bool fanCandidate=false,bool jetCandidate=false,
                GuardedPortBlock.SeedPolicy seedPolicy=GuardedPortBlock.SeedPolicy.WorkingOnly,
                AffineCycleAdmission.PoweredCommand powered=default,AffineBackend backend=AffineBackend.Existing,
                AffineCycleAdmission.MapKind mapOwner=AffineCycleAdmission.MapKind.Off,int isolatedSeedPa=0,
                AffineCycleAdmission.DeviceCommands generalCommands=null,bool[] generalOpen=null)
            {
                PreparationNeed(powered.Policy!=AffineCycleAdmission.PoweredPolicy.StagedFan ||
                    mapOwner==AffineCycleAdmission.MapKind.StagedFan, "staged fan requires map ownership");
                PreparationNeed(mapOwner==AffineCycleAdmission.MapKind.Off ||
                    (backend==AffineBackend.BoundedInterior &&
                    (mapOwner==AffineCycleAdmission.MapKind.PassivePair && !fanCandidate && !powered.Active ||
                     fanCandidate && AffineCycleAdmission.MapFanCommand(mapOwner,powered) ||
                     mapOwner==AffineCycleAdmission.MapKind.GeneralDuct && graph!=null && generalCommands!=null &&
                         !powered.Active && !skyCandidate && !jetCandidate)),
                    "map ownership domain mismatch");
                PreparationNeed((mapOwner==AffineCycleAdmission.MapKind.GeneralDuct)==(generalCommands!=null),
                    "general command authority mismatch");
                PreparationNeed(generalCommands==null ? generalOpen==null :
                    generalOpen!=null && generalOpen.Length==graph.Grilles.Length,"general coupled subset mismatch");
                GeneralCommands=generalCommands;
                this.generalOpen=generalOpen==null?null:(bool[])generalOpen.Clone();
                MapOwner=mapOwner;
                IsolatedSeedPa=isolatedSeedPa;
                PreparationNeed(isolatedSeedPa==0 || (backend==AffineBackend.BoundedInterior &&
                    mapOwner==AffineCycleAdmission.MapKind.Off && !fanCandidate && !powered.Active &&
                    ((isolatedSeedPa==600 || isolatedSeedPa==1600) && seedPolicy==GuardedPortBlock.SeedPolicy.InitialCoarse ||
                     isolatedSeedPa==4000 && seedPolicy==GuardedPortBlock.SeedPolicy.HighInitialCoarse)),
                    "invalid isolated seed authority");
                PreparationNeed(powered.Policy!=AffineCycleAdmission.PoweredPolicy.EndpointFan || backend==AffineBackend.BoundedInterior,
                    "endpoint fan requires bounded backend");
                if(backend!=AffineBackend.Existing)
                {
                    PreparationNeed(backend==AffineBackend.BoundedInterior,"unknown affine backend");
#if RW17
                    PreparationNeed(mode==(int)ExperimentalDuctSolverMode.RhsOnly
                        && !skyCandidate && !jetCandidate && (seedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly || isolatedSeedPa!=0),
                        "bounded backend requires an unobserved WorkingOnly RhsOnly passive or fan dispatch");
                    double workingLimit=fanCandidate || isolatedSeedPa==4000 ? 40d : 20d;
                    double recordLimit=fanCandidate ? 4d : isolatedSeedPa==4000 ? 40d : isolatedSeedPa==1600 ? 20d : 6d;
                    PreparationNeed(pressure==GuardedPortBlock.MaxPa && scratch==workingLimit && record==recordLimit
                        && !powered.RampCycle.HasValue
                        && (powered.Policy==AffineCycleAdmission.PoweredPolicy.None || fanCandidate && powered.BoundedEligible),
                        "bounded backend envelope");
#else
                    PreparationNeed(false,"bounded affine backend unavailable in this build");
#endif
                }
                Backend=backend;
                Powered=powered;
                this.engine=engine; Mode=mode; IndependentPassive=true; SkyCandidate=skyCandidate; FanCandidate=fanCandidate; JetCandidate=jetCandidate;
                RequiresPreparation=JointBasis=true; Graph=graph;
                PressureLimitPa=pressure; ScratchLimitQ=scratch; RecordLimitQ=record; SeedPolicy=seedPolicy;
            }
            internal bool BelongsTo(object owner) => ReferenceEquals(engine,owner);
            internal bool Matches(AffineDispatch other) => ReferenceEquals(this,other);
        }
        // The caller must be the map's explicit admission owner. This route
        // does not derive authority from diagnostic sessions or process flags.
        internal AffineDispatch CaptureIndependentPassiveDispatch(AffineCycleAdmission.TopologyDecision decision,
            int mode,double pressure,double scratch,double record,
            GuardedPortBlock.SeedPolicy seedPolicy=GuardedPortBlock.SeedPolicy.WorkingOnly,
            AffineBackend backend=AffineBackend.Existing,AffineCycleAdmission.MapKind mapOwner=AffineCycleAdmission.MapKind.Off,int isolatedSeedPa=0)
        {
            PreparationNeed(decision.SelectedRoute==AffineCycleAdmission.Route.AffineCandidate
                && decision.Eligibility==AffineCycleAdmission.Eligibility.Supported
                && (decision.Reason==AffineCycleAdmission.TopologyReason.PassiveCandidate
                    || decision.Reason==AffineCycleAdmission.TopologyReason.SkyCandidate
                    || decision.Reason==AffineCycleAdmission.TopologyReason.FanCandidate
                    || decision.Reason==AffineCycleAdmission.TopologyReason.JetCandidate),
                "independent passive topology not admitted");
            PreparationNeed(pressure>0 && pressure<=GuardedPortBlock.MaxPa && scratch>0 && scratch<=GuardedPortBlock.MaxQ
                && record>0 && record<=scratch,"invalid independent candidate envelope");
            PreparationNeed(seedPolicy==GuardedPortBlock.SeedPolicy.WorkingOnly || (decision.Reason==AffineCycleAdmission.TopologyReason.PassiveCandidate
                && (seedPolicy==GuardedPortBlock.SeedPolicy.InitialCoarse || seedPolicy==GuardedPortBlock.SeedPolicy.HighInitialCoarse)),
                "initial seed authority requires independent passive candidate");
            PreparationNeed(!decision.Powered.Active || (decision.Reason==AffineCycleAdmission.TopologyReason.FanCandidate
                && pressure==GuardedPortBlock.MaxPa && scratch==40d && record==4d),
                "powered dispatch envelope");
            return new AffineDispatch(this,mode,pressure,scratch,record,null,decision.Reason==AffineCycleAdmission.TopologyReason.SkyCandidate,
                decision.Reason==AffineCycleAdmission.TopologyReason.FanCandidate,decision.Reason==AffineCycleAdmission.TopologyReason.JetCandidate,seedPolicy,decision.Powered,backend,mapOwner,isolatedSeedPa);
        }
        internal AffineDispatch BindIndependentPassiveGraph(AffineDispatch selected,
            AffineCycleAdmission.TopologyDecision decision,DuctNetwork graph)
        {
            PreparationNeed(selected!=null && selected.IndependentPassive && selected.BelongsTo(this)
                && selected.Powered.Matches(decision.Powered)
                && selected.Graph==null && decision.SelectedRoute==AffineCycleAdmission.Route.AffineCandidate
                && decision.Eligibility==AffineCycleAdmission.Eligibility.Supported
                && decision.Reason==(selected.JetCandidate?AffineCycleAdmission.TopologyReason.JetCandidate:selected.FanCandidate?AffineCycleAdmission.TopologyReason.FanCandidate:selected.SkyCandidate?AffineCycleAdmission.TopologyReason.SkyCandidate:AffineCycleAdmission.TopologyReason.PassiveCandidate) && graph!=null,
                "independent passive graph not admitted");
            return new AffineDispatch(this,selected.Mode,selected.PressureLimitPa,selected.ScratchLimitQ,
                selected.RecordLimitQ,graph,selected.SkyCandidate,selected.FanCandidate,selected.JetCandidate,selected.SeedPolicy,selected.Powered,selected.Backend,selected.MapOwner,selected.IsolatedSeedPa);
        }
#if RW17
        // General maps bind the already settled registered graph directly. No
        // historical PoweredCommand projection or second graph construction.
        private bool GeneralPortSelected(DuctNetwork graph, AffineCycleAdmission.DeviceCommands commands, int g) =>
            graph.GrilleComponent[g] >= 0 && ObstacleMask[graph.Grilles[g].Port] > 0f &&
            commands.OpeningFor(graph.Grilles[g].Id) > .001f;

        internal AffineDispatch CaptureGeneralDuctDispatch(DuctNetwork graph, AffineCycleAdmission.DeviceCommands commands)
        {
            PreparationNeed(graph!=null && !graph.Prepared && graph.GeneralActiveHardware(GuardedPortBlock.MaxPorts) &&
                commands!=null && commands.MatchesDevices(
                    Array.ConvertAll(graph.Fans,f=>f.Id),Array.ConvertAll(graph.Grilles,g=>g.Id)),
                "general graph or commands not admitted");
            var open=new bool[graph.Grilles.Length];
            for (int g=0;g<open.Length;g++)
            {
                int c=graph.Grilles[g].Port;
                PreparationNeed(ObstacleMask!=null && ObstacleMask.Length==Size &&
                    AffineCycleAdmission.PoweredPortInBounds(c,Width,Height) &&
                    float.IsFinite(ObstacleMask[c]) && ObstacleMask[c]>=0f,"invalid general receiver mask");
                open[g]=GeneralPortSelected(graph,commands,g);
            }
            bool fan=graph.Fans.Length!=0;
            return new AffineDispatch(this,(int)ExperimentalDuctSolverMode.RhsOnly,GuardedPortBlock.MaxPa,
                fan?40d:20d,fan?4d:6d,graph,fanCandidate:fan,backend:AffineBackend.BoundedInterior,
                mapOwner:AffineCycleAdmission.MapKind.GeneralDuct,generalCommands:commands,generalOpen:open);
        }

        internal bool GeneralPortsMatch(AffineDispatch dispatch)
        {
            var graph=dispatch.Graph;
            if (dispatch.GeneralCommands==null || graph==null || ObstacleMask?.Length!=Size) return false;
            for (int g=0;g<graph.Grilles.Length;g++)
            {
                int c=graph.Grilles[g].Port;
                if (!AffineCycleAdmission.PoweredPortInBounds(c,Width,Height) ||
                    !float.IsFinite(ObstacleMask[c]) || ObstacleMask[c]<0f ||
                    dispatch.GeneralPortOpen(g)!=GeneralPortSelected(graph,dispatch.GeneralCommands,g)) return false;
            }
            return true;
        }

        // This is a separate *preselected* zero-coupling path, not a fallback
        // from a rejected active affine solve. The pressure solver sees no
        // duct at all; the same prepared graph keeps its lease and must still
        // Record and Finish so fan/pipe/transport history advances once.
        private T SolveGeneralClosedAtmosphere<T>(AffineDispatch dispatch, Func<T> solveAtmosphere)
        {
            var net=Ducts;
            PreparationNeed(dispatch!=null && dispatch.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct &&
                dispatch.GeneralCommands!=null && !dispatch.GeneralHasCoupling &&
                ReferenceEquals(RequireAffineDispatch(),dispatch) && ReferenceEquals(dispatch.Graph,net) &&
                net!=null && net.Prepared && !net.Recorded && solveAtmosphere!=null,
                "general closed authority");
            try
            {
                // Build validates every inactive row, column and offset as
                // exactly zero, as well as packed response geometry/scales.
                var layout=AffinePortLayout.Build(CaptureDynamicResponse(net),Size);
                PreparationNeed(layout.Ports.Length==0 && net.Fs.Length==net.Grilles.Length &&
                    Array.TrueForAll(net.Fs,v=>v==0d), "general closed response is not zero");
                AcquireDynamicPreparation(net);
                T result;
                Ducts=null;
                try
                {
                    result=solveAtmosphere();
                    PreparationNeed(Ducts==null,"general closed atmosphere attached a graph");
                }
                finally { Ducts=net; }
                RequireDynamicPreparation(net);
                PreparationNeed(Pressure.Read!=null && Pressure.Read.Length==Size &&
                    Array.TrueForAll(Pressure.Read,float.IsFinite) && Array.TrueForAll(net.Fs,v=>v==0d),
                    "general closed pressure or flow changed");
                for(int g=0;g<net.Grilles.Length;g++)
                    PreparationNeed(AmbientSurfacePressurePa!=0f || Pressure.Read[net.Grilles[g].Port]>=0f,
                        "general closed vacuum port pressure below storage floor");
                ductLastWasCoarse=false;
                DuctsEndSolve(Pressure.Read);
                PreparationNeed(net.Recorded && net.FRecorded.Length==net.Grilles.Length &&
                    Array.TrueForAll(net.FRecorded,v=>v==0d) && net.PortEvalUnits.Length==net.Grilles.Length,
                    "general closed Record mismatch");
                for(int g=0;g<net.Grilles.Length;g++)
                    PreparationNeed(net.PortEvalUnits[g]==Pressure.Read[net.Grilles[g].Port],
                        "general closed Record port pressure mismatch");
                MarkDynamicRecorded(net);
                return result;
            }
            catch { AbandonDynamicPreparation(); throw; }
        }
#endif
        internal void ValidateAffineDispatch(AffineDispatch expected)
        {
            // Every dispatch is an independent map-owned selection; null keeps
            // the ordinary selector.
            if(expected!=null)
                PreparationNeed(expected.BelongsTo(this),"foreign independent affine dispatch");
        }
        // Only the serialized map worker installs a scope. No worker writes
        // its launch snapshot. Scope disposal never reauthorizes a failed step.
        private AffineDispatchScope affineDispatchScope;
        internal sealed class AffineDispatchScope : IDisposable
        {
            private LocalAtmosphereEngine owner;
            internal readonly AffineDispatch Dispatch;
            internal AffineDispatchScope(LocalAtmosphereEngine owner,AffineDispatch dispatch)
            { this.owner=owner; Dispatch=dispatch; }
            public void Dispose()
            {
                var e=owner; if(e==null)return;
                if(ReferenceEquals(e.affineDispatchScope,this))e.affineDispatchScope=null;
                owner=null;
            }
        }
        internal AffineDispatchScope EnterAffineDispatch(AffineDispatch expected)
        {
            PreparationNeed(affineDispatchScope==null,"overlapping affine dispatch scope");
            ValidateAffineDispatch(expected);
            PreparationNeed(expected==null || !expected.IndependentPassive || expected.Graph!=null,
                "unbound independent affine graph");
            return affineDispatchScope=new AffineDispatchScope(this,expected);
        }
        private AffineDispatch RequireAffineDispatch()
        {
            // Direct engine callers outside the map worker keep the ordinary
            // selector; this is not production admission for them.
            if(affineDispatchScope==null)return null;
            ValidateAffineDispatch(affineDispatchScope.Dispatch);
            return affineDispatchScope.Dispatch;
        }

        private static void PreparationNeed(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException("NativeDuctPreparation: " + reason);
        }

        private DuctPreparationIdentity.Response CaptureDynamicResponse(DuctNetwork net)
        {
            PreparationNeed(net != null && net.Prepared && !airMoverConnectivityDirty
                && enclosureStamp >= 0 && enclosureStamp == airMoverConnectivityStamp,
                "missing prepared response or stale air topology");
            var dispatch = affineDispatchScope?.Dispatch;
            bool stoppedFan = dispatch?.MapOwner == AffineCycleAdmission.MapKind.StoppedFan;
            if (stoppedFan)
                PreparationNeed(ReferenceEquals(dispatch.Graph, net) && net.StoppedComponentCount > 0 &&
                    net.Grilles.Length == 4 && net.Fans.Length == 1 && net.Skies.Length == 0 &&
                    net.FanSpeed[0] == 0f && !net.HasFanMomentum, "prepared stopped fan changed");
#if RW17
            if (dispatch?.MapOwner == AffineCycleAdmission.MapKind.GeneralDuct)
            {
                PreparationNeed(ReferenceEquals(dispatch.Graph,net) && net.GeneralActiveHardware(GuardedPortBlock.MaxPorts) &&
                    dispatch.GeneralCommands != null && GeneralPortsMatch(dispatch), "prepared general graph changed");
                dispatch.GeneralCommands.RequireApplied(Array.ConvertAll(net.Fans,f=>f.Id),net.FanSpeed,
                    Array.ConvertAll(net.Grilles,g=>g.Id),net.GrilleOpening);
            }
#endif
            var ids = Array.ConvertAll(net.Grilles, g => g.Id);
            var cells = Array.ConvertAll(net.Grilles, g => g.Port);
            var open = new bool[cells.Length];
            for (int g = 0; g < open.Length; g++)
            {
                open[g] = net.GrilleIsOpen(g);
                if (stoppedFan) PreparationNeed(open[g] && net.Grilles[g].Floor, "prepared stopped fan grille changed");
#if RW17
                if (dispatch?.MapOwner == AffineCycleAdmission.MapKind.GeneralDuct)
                    PreparationNeed(open[g] == dispatch.GeneralPortOpen(g),
                        "prepared general grille opening changed");
#endif
            }
            return new DuctPreparationIdentity.Response {
                AirStamp = airMoverConnectivityStamp, PortIds = ids, PortCells = cells,
                AllowEmpty = dispatch?.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct && cells.Length==0,
                Components = net.GrilleComponent, Open = open, Order = net.ComponentGrilles,
                Counts = net.ComponentGrilleCount, Starts = net.ComponentGrilleStart,
                Offsets = net.ComponentYOffset, Y = net.Ys, F0 = net.F0s,
                PaPerUnit = net.PaPerUnit, FPerQ = net.FPerQ
            };
        }

        private bool PrepareDynamicDucts(DuctNetwork net, Func<bool> prepare, bool affineBudget)
        {
            if (dynamicPreparation == null) dynamicPreparation = new DuctPreparationIdentity();
            // If an active solve/receipt still exists, Begin rejects BEFORE Native writes.
            var attempt = dynamicPreparation.Begin(net);
            dynamicPreparationLease = null;
            dynamicPreparationReceipt = null;
            try
            {
                if (affineBudget && net != null
                    && compressibleActive && (net.HasGrilles || RequireAffineDispatch()?.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct) && StoredPressurePa != null)
                {
                    GuardedPortBlock.RequireAffineGridBudget(Width,Height);
                    GuardedPortBlock.RequireFullPortBudget(net.Grilles.Length);
                }
                bool prepared = prepare();
                if (!prepared)
                {
                    if (attempt != null) dynamicPreparation.Cancel(attempt);
                    return false;
                }
                PreparationNeed(attempt != null && ReferenceEquals(net, Ducts)
                    && net.Prepared && !net.Recorded, "invalid Native preparation publication");
                var response = CaptureDynamicResponse(net);
                if (affineBudget)
                    AffinePortLayout.RequireResponseBudget(response);
                RequireAffineDispatch();
                dynamicPreparationLease = dynamicPreparation.Publish(attempt, net, response);
                return true;
            }
            catch
            {
                if (dynamicPreparation.CurrentStage == DuctPreparationIdentity.Stage.Preparing)
                    dynamicPreparation.Cancel(attempt);
                AbandonDynamicPreparation();
                Ducts = null;
                throw;
            }
        }

        private long AcquireDynamicPreparation(DuctNetwork net)
        {
            PreparationNeed(dynamicPreparationLease != null && ReferenceEquals(net, Ducts)
                && net != null && !net.Recorded, "missing current solve lease");
            dynamicPreparation.AcquireSolve(dynamicPreparationLease, net, CaptureDynamicResponse(net));
            return dynamicPreparationLease.Generation;
        }

        private void RequireDynamicPreparation(DuctNetwork net)
        {
            PreparationNeed(dynamicPreparationLease != null && ReferenceEquals(net, Ducts)
                && net != null && !net.Recorded, "invalid solve owner");
            dynamicPreparation.RequireSolve(dynamicPreparationLease, net, CaptureDynamicResponse(net));
        }

        // Shared publication boundary. Caller owns the accepted operator,
        // terminal boundary law and outer checkpoint; this method owns no
        // test session, evidence, retry or rollback. All checks precede
        // the first write. Keep recordStarted true on any subsequent failure.
        private void PublishAffineRecord(DuctNetwork net,AffineDynamicSolve.Result result,
            double[] exact,AffineDynamicSolve.RecordPolicy policy,int iterations,
            Action publishBoundaryRates,ref bool recordStarted)
        {
            RequireDynamicPreparation(net);
            PreparationNeed(!recordStarted && result!=null && result.Generation==dynamicPreparationLease.Generation,
                "stale or repeated affine Record");
            var final=result.Solve?.Final;
            PreparationNeed(final!=null && final.Sweeps==iterations && final.Pressure!=null
                && final.Pressure.Length==Size && Pressure.Read.Length==Size && exact!=null
                && exact.Length==net.Grilles.Length && net.Fs.Length==exact.Length
                && result.PortUnits!=null && result.PortUnits.Length==exact.Length
                && GuardedSame(exact,result.FullFlow),"invalid affine Record operands");
            try { policy.RequirePublish(exact,net.FPerQ); }
            catch(InvalidOperationException error) when(error.Message.EndsWith("transport screen",StringComparison.Ordinal))
            {
                // Diagnostic only: name the terminals and the inherited flow. Nothing is written yet.
                var culture=System.Globalization.CultureInfo.InvariantCulture;
                var terminals=new System.Text.StringBuilder();
                for(int g=0;g<exact.Length;g++)
                    terminals.Append(string.Format(culture,"{0}{1}@{2}:{3:0.###}(prior {4:0.###})",g==0?"":", ",
                        net.Grilles[g].Id,net.Grilles[g].Port,exact[g]/net.FPerQ,
                        net.GrilleQ!=null && g<net.GrilleQ.Length ? net.GrilleQ[g] : double.NaN));
                var first=result.Solve.Windows.Count>0 ? result.Solve.Windows[0].Solve : null;
                throw new InvalidOperationException(string.Format(culture,
                    "{0}: limit {1:R} Q, terminal Q [{2}], fans [{3}], initialMaxQ={4}, initialMaxPa={5}",
                    error.Message,policy.LimitQ,terminals,
                    string.Join(",",Enumerable.Range(0,net.Fans.Length).Select(f=>net.Fans[f].Id.ToString(culture)+"="+
                        (net.FanSpeed!=null && f<net.FanSpeed.Length ? net.FanSpeed[f].ToString("R",culture) : "?"))),
                    first==null ? "n/a" : first.InitialMaxQ.ToString("R",culture),
                    first==null ? "n/a" : first.InitialMaxPa.ToString("R",culture)),error);
            }
            for(int g=0;g<exact.Length;g++)
            {
                PreparationNeed(result.PortUnits[g]==final.Pressure[net.Grilles[g].Port],"affine Record port pressure mismatch");
                PreparationNeed(AmbientSurfacePressurePa!=0f || result.PortUnits[g]>=0f,
                    "affine Record vacuum port pressure below storage floor");
            }
            recordStarted=true;
            publishBoundaryRates?.Invoke();
            Array.Copy(final.Pressure,Pressure.Read,Size); Array.Copy(exact,net.Fs,exact.Length);
            LastSolveSweeps=iterations; ductLastWasCoarse=false; DuctsEndSolve(Pressure.Read);
            PreparationNeed(net.Recorded && GuardedSame(net.FRecorded,exact) && GuardedSame(net.PortEvalUnits,result.PortUnits)
                && GuardedSame(Pressure.Read,final.Pressure),"Record mismatch");
            MarkDynamicRecorded(net);
        }

        private void MarkDynamicRecorded(DuctNetwork net)
        {
            PreparationNeed(dynamicPreparationLease != null && ReferenceEquals(net, Ducts)
                && net != null && net.Recorded, "missing Native Record");
            dynamicPreparationReceipt = dynamicPreparation.MarkRecorded(dynamicPreparationLease, net, CaptureDynamicResponse(net));
        }

        private void ConsumeDynamicFinish(DuctNetwork net)
        {
            AffineDispatch dispatch;
            try { dispatch=RequireAffineDispatch(); }
            catch { AbandonDynamicPreparation(); throw; }
            // No identity work on untouched Legacy / fixed-operator paths.
            if (dynamicPreparationLease == null)
            {
                PreparationNeed(dispatch==null || !dispatch.RequiresPreparation, "dynamic Finish without Record receipt");
                return;
            }
            try
            {
                PreparationNeed(dispatch==null || !dispatch.IndependentPassive || ReferenceEquals(dispatch.Graph,net),
                    "independent Finish graph changed");
                PreparationNeed(net != null && net.Recorded && dynamicPreparationReceipt != null,
                    "missing Native Finish receipt");
                dynamicPreparation.ConsumeFinish(dynamicPreparationReceipt, net, CaptureDynamicResponse(net));
                dynamicPreparationLease = null;
                dynamicPreparationReceipt = null;
            }
            catch { AbandonDynamicPreparation(); throw; }
        }

        private void AbandonDynamicPreparation()
        {
            if (dynamicPreparationLease != null) dynamicPreparation.Reject(dynamicPreparationLease);
            dynamicPreparationLease = null;
            dynamicPreparationReceipt = null;
        }
    }
}
