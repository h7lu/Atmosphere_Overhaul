using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using Response = AtmosphereOverhaul.Simulation.DuctPreparationIdentity.Response;
using Input = AtmosphereOverhaul.Simulation.GuardedPortBlock.Input;

internal static partial class Cases
{
#if RW17
    private static void CertifiedInteriorRetryCases()
    {
        var a = new Input { Width=5, Height=5, Pressure=new float[25],
            X=new float[25], Z=new float[25], Alpha=new float[25], Beta=new float[25],
            Rhs=new float[25], Pn=new float[25], Ports=new int[0], F0=new double[0],
            Y=new double[0,0], PaPerUnit=1, PressureLimitPa=2000 };
        int[][] row = { new[]{6} };
        var p = a.Pressure;
        a.Alpha[6]=2; a.Rhs[6]=2;
        double down=GuardedPortBlock.CertifiedInteriorCoordinate(a,row,p,1f,out bool retained);
        Check(down<0 && !retained && p[6]==1f,"certified scalar descent");
        float uphill=MathF.BitIncrement(1f);
        Check(GuardedPortBlock.CertifiedInteriorCoordinate(a,row,p,uphill,out retained)==0 &&
            retained && p[6]==1f,"near-floor uphill trial retained exactly");
        p[6]=0;
        Reject(()=>GuardedPortBlock.CertifiedInteriorCoordinate(a,row,p,-1f,out _),"interior retry unresolved cell");
        Check(p[6]==0,"material ascent not stored");
        Reject(()=>GuardedPortBlock.CertifiedInteriorCoordinate(a,row,p,0f,out _),"interior retry unresolved cell");
        Check(p[6]==0,"material no-op not admitted");
        Reject(()=>GuardedPortBlock.CertifiedInteriorCoordinate(a,row,p,float.NaN,out _),"interior retry pressure");
        Check(p[6]==0,"invalid coordinate not stored");
        Console.WriteLine("PASS certified interior scalar retry guards");
    }

    // Actual source-linked DuctNetwork response and bounded kernel. A frozen
    // atmospheric operator isolates graph generality; not a live map admission.
    private static void GeneralDuctPreparedResponse()
    {
        CertifiedInteriorRetryCases();
        int totalRetries=0;
        bool nonzeroPublishedFlow=false;
        const int w = 20, h = 10, size = w*h;
        const float ambient = 101325f;
        var ports = new[] {43,46,49,83,86,89};
        var nodes = Enumerable.Range(43,7).Concat(Enumerable.Range(83,7)).ToArray();
        int[][] groups = new[] {new[]{43,63,83},new[]{46,66,86},new[]{49,69,89}};
        var active = groups.SelectMany(g=>g).OrderBy(c=>c).ToArray();
        foreach (int fixture in new[]{0,1,2,3})
        {
            // Passive pair; independent powered networks; two fans in one
            // network plus a separate passive network. Distinct fan targets.
            var fans = fixture == 0 ? new DuctNetwork.FanSpec[0] : new[] {
                new DuctNetwork.FanSpec { Cell=44, DirX=1, Id=101 },
                new DuctNetwork.FanSpec { Cell=fixture==1?88:48, DirX=1, Id=102 } };
            if (fixture==3) fans=fans.Concat(new[]{new DuctNetwork.FanSpec{Id=103,Cell=130,DirX=1}}).ToArray();
            var net = new DuctNetwork(w,h,fixture==3?nodes.Concat(new[]{130}).ToArray():nodes,ports.Select(c=>new DuctNetwork.GrilleSpec {
                Id=c, Port=c, Duct=fixture==3 && c==89?129:c, Floor=true }).ToArray(),fans);
            Check(net.ComponentCount==2 && net.GrilleComponent[0]!=net.GrilleComponent[3],"real duct components");
            var stored=new float[size]; var zero=new float[size];
            var temp=Enumerable.Repeat(20f,size).ToArray();
            var mask=new float[size]; foreach(int c in active) mask[c]=1;
            for(int cut=0;cut<5;cut++)
            {
                Array.Fill(net.GrilleOpening,1f);
                net.GrilleOpening[1]=.35f;
                if(cut==1) net.GrilleOpening[4]=0f;
                if(cut==2) for(int g=3;g<6;g++) net.GrilleOpening[g]=0f;
                if(cut==3) Array.Fill(net.GrilleOpening,0f);
                if(fans.Length!=0) { net.FanSpeed[0]=cut==2?0f:.25f; net.FanSpeed[1]=cut==1?0f:.75f; }
                if (fixture==3) net.FanSpeed[2]=.5f;
                net.PrepareStep(stored,ambient,temp,zero,zero,mask,.2,8,.2);
                Check(net.PreparedFanCommandsValid(fans.Length!=0,fixture==3) && !net.PreparedFanCommandsValid(fans.Length==0),"prepared fan set");
                if (fixture==3) Check(net.GrilleComponent[5]==-1 && !net.GrilleIsOpen(5) && net.FanChain[2]==-1 &&
                    !net.PreparedFanCommandsValid(true),"disconnected device does not grant historical fan authority");
                if(fans.Length!=0)
                {
                    int chain=net.FanChain[1]; float speed=net.FanSpeed[1];
                    net.FanSpeed[1]=float.NaN;
                    Check(!net.PreparedFanCommandsValid(true,fixture==3),"invalid second fan target"); net.FanSpeed[1]=speed;
                    // Fixture 3 already has an intentionally disconnected third fan.
                    // Corrupt only fan 2 while permitting that valid -1.
                    net.FanChain[1]=fixture==3?net.ChainCount:-1;
                    Check(!net.PreparedFanCommandsValid(true,fixture==3),"invalid second fan chain");
                    net.FanChain[1]=chain;
                }
                Response Capture() => new Response {
                    AirStamp=1, PortIds=net.Grilles.Select(g=>g.Id).ToArray(), PortCells=ports,
                    Components=net.GrilleComponent, Open=Enumerable.Range(0,ports.Length).Select(net.GrilleIsOpen).ToArray(),
                    Order=net.ComponentGrilles, Counts=net.ComponentGrilleCount, Starts=net.ComponentGrilleStart,
                    Offsets=net.ComponentYOffset,Y=net.Ys,F0=net.F0s,PaPerUnit=net.PaPerUnit,FPerQ=net.FPerQ };
                var snapshot=Capture().Capture();
                var layout=AffinePortLayout.Build(snapshot,size);
                int expectedPorts=(cut==1?5:cut==2?3:cut==3?0:6)-(fixture==3 && cut!=2 && cut!=3?1:0);
                Check(layout.Ports.Length==expectedPorts,"partial/closed compact mapping");
                if(cut==3)
                {
                    var p=stored.Select(v=>v/8).ToArray();
                    var fullClosed=new double[ports.Length]; net.EvaluateFlows(p,fullClosed,null);
                    Check(fullClosed.All(v=>v==0d) && net.Ys.All(v=>v==0d) && net.F0s.All(v=>v==0d),
                        "closed graph exact zero atmospheric response");
                    var leaseClosed=new DuctPreparationIdentity();
                    var closedAttempt=leaseClosed.Begin(net);
                    var closedLease=leaseClosed.Publish(closedAttempt,net,Capture());
                    leaseClosed.AcquireSolve(closedLease,net,Capture());
                    net.Record(fullClosed,ports.Select(c=>(double)p[c]).ToArray());
                    var closedReceipt=leaseClosed.MarkRecorded(closedLease,net,Capture());
                    leaseClosed.ConsumeFinish(closedReceipt,net,Capture()); net.FinishStep(ambient);
                    Check(!net.Prepared && net.GrilleQ.All(v=>v==0d) &&
                        net.NodePressureAbs.All(v=>v>0 && double.IsFinite(v)),"closed graph Finish and zero grille transport");
                    if(fans.Length!=0) Check(Enumerable.Range(0,fans.Length).All(f=>net.FanSpin(f)>0),
                        "closed graph retains running fans");
                    Console.WriteLine($"PASS general fully closed fixture {fixture}: zero response and retained graph Finish");
                    continue;
                }
                if (fixture==3) Reject(()=>AffineDynamicSolve.RequirePassiveResponse(snapshot,size),"passive candidate disconnected grille");
                AffineDynamicSolve.RequirePassiveResponse(snapshot,size,allowDisconnected:fixture==3);
                var a=new Input {Width=w,Height=h,Sweeps=24,Pressure=new float[size],Mask=mask,
                    X=new float[size],Z=new float[size],Alpha=new float[size],Beta=new float[size],
                    Pn=new float[size],Rhs=new float[size],Omega=new float[size],CoarseGroups=groups,
                    PressureLimitPa=2000,FlowLimitQ=40};
                foreach(int c in active) { a.Alpha[c]=2; a.Omega[c]=1; a.Rhs[c]=(c%w-6)*.125f; }
                foreach(var group in groups) { a.Z[group[0]]=.25f; a.Z[group[1]]=.25f; }
                // Assemble a dense reference by probing the full native response
                // directly; do not use the candidate's compact matrix or factor.
                var f0=new double[ports.Length]; net.EvaluateFlows(zero,f0,null);
                var matrix=new double[active.Length,active.Length];
                var rhs=active.Select(c=>(double)a.Rhs[c]).ToArray();
                for(int i=0;i<active.Length;i++)
                {
                    int c=active[i]; matrix[i,i]=a.Alpha[c]+a.Z[c-w]+a.Z[c];
                    for(int j=0;j<active.Length;j++)
                    {
                        if(active[j]==c+w) matrix[i,j]-=a.Z[c];
                        if(active[j]==c-w) matrix[i,j]-=a.Z[c-w];
                    }
                }
                for(int g=0;g<ports.Length;g++) rhs[Array.IndexOf(active,ports[g])]-=f0[g];
                for(int j=0;j<active.Length;j++)
                {
                    var unit=new float[size]; unit[active[j]]=1;
                    var f=new double[ports.Length]; net.EvaluateFlows(unit,f,null);
                    for(int g=0;g<ports.Length;g++) matrix[Array.IndexOf(active,ports[g]),j]+=f[g]-f0[g];
                }
                var exact=Dense(matrix,rhs);
                var leaseOwner=new DuctPreparationIdentity();
                var attempt=leaseOwner.Begin(net);
                var lease=leaseOwner.Publish(attempt,net,Capture());
                leaseOwner.AcquireSolve(lease,net,Capture());
                void Require() => leaseOwner.RequireSolve(lease,net,Capture());
                int updates=0;
                var result=AffineDynamicSolve.RunPassiveCandidate(a,lease.Generation,Capture,Require,f0,
                    u=>updates++,(pressure,flow)=>net.EvaluateFlows(pressure,flow,null),interiorMic:true,allowDisconnected:fixture==3);
                Check(updates==6 && result.Solve.Final.Sweeps==24,"bounded schedule with fixed coefficients");
                var retries=result.Solve.Windows.SelectMany(window=>window.Solve.Frames)
                    .Where(frame=>frame.InteriorCertifiedRetry).ToArray();
                Check(retries.All(frame=>frame.InteriorRejectedEnergyUpper>0 && frame.EnergyUpper<=0),
                    "retry replaces rather than admits rejected energy");
                totalRetries+=retries.Length;
                Console.WriteLine($"general retry fixture {fixture}, cut {cut}: {retries.Length} retries, {retries.Sum(f=>f.InteriorRetainedRows)} retained rows");
                var pressureFinal=result.Solve.Final.Pressure;
                double maxError=0;
                for(int i=0;i<active.Length;i++) maxError=Math.Max(maxError,Math.Abs(exact[i]-pressureFinal[active[i]]));
                Check(maxError<=.0002,"dense reference pressure error: "+maxError);
                var full=new double[ports.Length]; net.EvaluateFlows(pressureFinal,full,null);
                Check(full.SequenceEqual(result.FullFlow) && full.All(v=>Math.Abs(v)<=4),"exact full terminal flow and record envelope");
                for(int c=0;c<net.ComponentCount;c++)
                    Check(Math.Abs(full.Where((v,g)=>net.GrilleComponent[g]==c).Sum())<1e-9,"component balance");
                Check(full.Where((v,g)=>!net.GrilleIsOpen(g)).All(v=>v==0),"closed port flow");
                Require(); net.Record(result.FullFlow,result.PortUnits);
                var receipt=leaseOwner.MarkRecorded(lease,net,Capture());
                leaseOwner.ConsumeFinish(receipt,net,Capture()); net.FinishStep(ambient);
                Check(!net.Prepared && net.NodePressureAbs.All(v=>v>0 && double.IsFinite(v)),"finished real graph");
                for(int g=0;g<ports.Length;g++)
                {
                    Check(net.GrilleQ[g]==full[g]/net.FPerQ,"Finish published independent terminal flow");
                    nonzeroPublishedFlow |= net.GrilleQ[g]!=0d;
                }
                for(int i=0;i<size;i++) stored[i]=8*pressureFinal[i];
                Console.WriteLine($"PASS general prepared response fixture {fixture}, cut {cut}, {layout.Ports.Length} active ports, max error {maxError:R}");
            }
        }
        Check(nonzeroPublishedFlow,"no nonzero Finish publication exercised");
        Check(totalRetries>0,"original G-0003 positive-upper path was not exercised");
        Console.WriteLine($"PASS general prepared response sixteen active and four fully closed cuts, {totalRetries} certified retries");
    }
#endif
}
