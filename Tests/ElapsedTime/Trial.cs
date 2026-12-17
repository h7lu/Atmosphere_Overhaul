using System;
using System.Linq;
using System.Text.Json;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.Simulation.Patches;

sealed partial class Trial
{
    const int W=11, H=5, N=W*H;
    const float Ambient=100000f;
    // Four roofed, mutually isolated single cells. A straight common duct
    // crosses a fan between the middle ports. Only the middle wall conducts.
    readonly int[] ports={24,26,28,30};
    readonly float[] p=new float[N], t=new float[N], mask=new float[N], zero=new float[N];
    readonly float[] pending=new float[N];
    readonly double[] volume=new double[4], gross=new double[4], accepted=new double[4];
    readonly DuctNetwork net;
    double peak, peakQ, maxResidual, wallHeat, consumed, proposed, maxBalance;
    int steps, krylov, products, factors, discards, tick, firstOutward;
    long allocated;
    double pressureErrorBound, maxRecordQ, maxContentRounding;
    readonly float[][] history=new float[17][];
    static void Check(bool ok,string reason) { if(!ok) throw new Exception(reason); }

    Trial()
    {
        net=new DuctNetwork(W,H,Enumerable.Range(24,7).ToArray(),
            ports.Select(c=>new DuctNetwork.GrilleSpec{Port=c,Duct=c,Floor=true,Id=c}).ToArray(),
            new[]{new DuctNetwork.FanSpec{Cell=27,DirX=1,Id=27}});
        Check(net.FanChain[0]>=0 && net.ComponentCount==1,"fan graph");
        net.FanSpeed[0]=1;
        net.GrilleRoomResistance=new double[4];
        foreach(int c in ports) { mask[c]=1; t[c]=c<27?22:18; }
        p[24]=200;
    }

    void Step(int ticks,int wallTicks)
    {
        steps++; tick+=ticks;
        float dt=ticks/30f, alpha=1.2f/(dt*dt)/Ambient, scale=2*1.2f/dt;
        Array.Fill(net.GrilleRoomResistance,.5*dt*DuctNetwork.Pstd/5);
        net.PrepareStep(p,Ambient,t,zero,zero,mask,dt,scale,DuctNetwork.Pstd/Ambient/10);
        Check(net.Prepared && !net.Recorded,"preparation");
        var a=new GuardedPortBlock.Input {
            Width=W,Height=H,Sweeps=24,Pressure=new float[N],Mask=mask,X=new float[N],Z=new float[N],
            Alpha=new float[N],Beta=new float[N],Pn=new float[N],Rhs=new float[N],Omega=new float[N],
            Ports=ports,Y=new double[4,4],F0=net.F0s,InitialFlow=new double[4],PaPerUnit=net.PaPerUnit,
            FPerQ=net.FPerQ,PressureLimitPa=2000,FlowLimitQ=40,CertifyCombinedDominance=true,
            DiscardPortStoreFloorTrial=true,CoarseGroups=ports.Select(c=>new[]{c}).ToArray()
        };
        for(int i=0;i<4;i++)
        {
            int c=ports[i];
            Check(net.GrilleIsOpen(i) && net.ComponentGrilles[i]==i,"port order");
            a.Alpha[c]=alpha; a.Omega[c]=1;
            a.Pressure[c]=a.Pn[c]=p[c]*(dt/2.4f);
            a.Rhs[c]=pending[c]/(dt*2);
            consumed+=Math.Abs(pending[c]); pending[c]=0;
            for(int j=0;j<4;j++) a.Y[i,j]=net.Ys[4*i+j];
        }
        net.EvaluateFlows(a.Pressure,a.InitialFlow,null);
        var topology=new DynamicOperatorEpoch.Topology{AirStamp=1,DuctPrepareSerial=steps,
            GrilleComponents=net.GrilleComponent,GrilleOpen=new[]{true,true,true,true}};
#if RW17
        var result=BoundedStep(a,topology);
#else
        var result=DynamicGuardedSolve.RunImmediate(a,topology,u=>{},(v,f)=>net.EvaluateFlows(v,f,null),poweredFloor:true);
#endif
        var final=result.Final;
        krylov+=result.KrylovSteps; products+=result.FullProducts; factors+=result.FactorBuilds;
        Check(result.KrylovSteps<=36 && result.FactorBuilds==1,"work budget");
        var flows=new double[4];
        net.EvaluateFlows(final.Pressure,flows,null);
        Check(result.Windows.Count==7 && flows.SequenceEqual(final.InitialFlow),"terminal flow");
        foreach(var window in result.Windows)
        foreach(var frame in window.Solve.Frames)
        {
            if(frame.BlockSkippedEnergy) discards++;
            peak=Math.Max(peak,frame.MaxPressurePa);
            peakQ=Math.Max(peakQ,frame.MaxFlowQ);
        }
        // Independent bound for the represented four-row system. For strictly
        // row-dominant M, ||error||inf <= ||residual||inf / min row margin.
        double margin=double.PositiveInfinity, residualNorm=0;
        var units=ports.Select(c=>(double)final.Pressure[c]).ToArray();
        for(int i=0;i<4;i++)
        {
            int c=ports[i];
            Check(Math.Abs(flows[i]/net.FPerQ)<=4,"Record limit");
            maxRecordQ=Math.Max(maxRecordQ,Math.Abs(flows[i]/net.FPerQ));
            double residual=alpha*(units[i]-a.Pn[c])+a.F0[i]-a.Rhs[c];
            double row=alpha+a.Y[i,i];
            for(int j=0;j<4;j++)
            {
                residual+=a.Y[i,j]*units[j];
                if(i!=j) row-=Math.Abs(a.Y[i,j]);
            }
            margin=Math.Min(margin,row);
            residualNorm=Math.Max(residualNorm,Math.Abs(residual));
            maxResidual=Math.Max(maxResidual,Math.Abs(residual)*scale);
            p[c]=final.Pressure[c]*scale;
        }
        Check(margin>0,"pressure margin");
        pressureErrorBound=Math.Max(pressureErrorBound,residualNorm*scale/margin);
        history[tick/6]=(float[])p.Clone();
        net.Record(flows,units);

        // WallLeak and NoteThermalExpansion, unit heat conductance, no air
        // leakage. The post-projection source enters the NEXT projection.
        float change=(t[28]-t[26])*Math.Min(.25f,1.7e-4f*wallTicks);
        wallHeat+=change;
        foreach(int c in new[]{26,28})
        {
            float d=c==26?change:-change;
            pending[c]=d/(t[c]+273.15f)*((Ambient+p[c])/Ambient);
            proposed+=Math.Abs(pending[c]); t[c]+=d;
        }
        net.FinishStep(Ambient);
        if(net.GrilleQ[1]>0 && firstOutward==0) firstOutward=tick;
        var output=new double[4];
        net.Advect(new[]{net.NodeT},1,new[]{ports.Select(c=>(double)t[c]).ToArray()},new[]{output},
            net.ChainQ,net.GrilleQ,net.NodeAmount,dt,net.Substeps(net.ChainQ,net.GrilleQ,net.NodeAmount,dt));
        maxBalance=Math.Max(maxBalance,Math.Abs(net.GrilleQ.Sum()*dt));
        for(int i=0;i<4;i++)
        {
            int c=ports[i];
            Check(net.GrilleQ[i]==flows[i]/net.FPerQ,"Finish");
            double v=net.GrilleQ[i]*dt;
            volume[i]+=v; gross[i]+=Math.Abs(v);
            double weight=5*(double)(Ambient+p[c])/DuctNetwork.Pstd;
            Check(Math.Abs(v)<weight,"local capacity");
            if(v>=0) continue;
            float before=t[c];
            double content=(-v)*(output[i]/(-v)-before);
            if(Math.Abs(content)<=1e-12) continue;
            t[c]=(float)(before+content/weight);
            double actual=weight*(t[c]-before);
            accepted[i]+=actual;
            maxContentRounding=Math.Max(maxContentRounding,Math.Abs(actual-content));
        }
    }

    static Trial Run(int gap,int cadence)
    {
        Check((gap==60 || gap==96) && (cadence==0 || cadence==6 || cadence==12),"unsupported timing probe");
        long start=GC.GetAllocatedBytesForCurrentThread();
        var x=new Trial();
        var schedule=TemporalPatchSubstepSchedule.Build(cadence==0?6:gap,cadence==0?6:cadence);
        TemporalPatchSubstepSchedule.Validate(cadence==0?6:gap,cadence==0?6:cadence,schedule);
        foreach(int ticks in schedule) x.Step(ticks,cadence==0?gap:ticks);
        Check(x.steps==(cadence==0?1:gap/cadence) && (cadence!=12 || x.steps<=8),"work cap");
        double spin=x.net.FanSpin(0);
        Check(Math.Abs(spin-(1-Math.Exp(-schedule.Sum()/60d)))<1e-7,"spin");
        double tail=x.pending.Sum(v=>Math.Abs((double)v));
        Check(Math.Abs(x.proposed-x.consumed-tail)<1e-12,"source ledger");
        x.allocated=GC.GetAllocatedBytesForCurrentThread()-start;
        // Detached regression checks only. These do not set live admission limits.
        Check(x.peak<=2000 && x.peakQ<=40 && x.maxBalance<1e-10 && x.pressureErrorBound<.01,"controlled probe");
        return x;
    }

    static void Report(int gap,int cadence,Trial x,Trial reference)
    {
        double pairedMax=0;
        foreach(int c in x.ports)
            for(int tick=12;tick<=gap;tick+=12)
                if(cadence==12) pairedMax=Math.Max(pairedMax,Math.Abs((double)x.history[tick/6][c]-reference.history[tick/6][c]));
        var report=new {gap,cadence,x.allocated,x.steps,x.krylov,x.products,x.factors,x.discards,x.firstOutward,
            x.pressureErrorBound,x.maxRecordQ,x.maxContentRounding,
            maxPaAtCommonTicks=cadence==12?(double?)pairedMax:null,
            spin=x.net.FanSpin(0),pressure=x.ports.Select(c=>x.p[c]),temperature=x.ports.Select(c=>x.t[c]),
            x.volume,x.gross,x.accepted,x.peak,x.peakQ,x.maxResidual,x.maxBalance,x.wallHeat,x.proposed,x.consumed,tail=x.pending.Sum(v=>Math.Abs((double)v))};
        Console.WriteLine(JsonSerializer.Serialize(report));
    }

    static void Main(string[] args)
    {
#if RW17
        Check(args.SequenceEqual(new[]{"--bounded-gap"}),"expected --bounded-gap");
        BoundedGap();
#else
        if(args.SequenceEqual(new[]{"--boundary"})) { BoundaryGas(); return; }
        Check(args.Length==0,"expected --boundary or no arguments");
        Run(60,0); // Warm up the managed path, then start each arm from scratch.
        foreach(int gap in new[]{60,96})
        {
            var reference=Run(gap,6);
            var current=Run(gap,0);
            var bounded=Run(gap,12);
            Check(current.consumed==0 && reference.consumed>0 && bounded.consumed>0,"source timing");
            Check(bounded.krylov*2==reference.krylov && bounded.steps*2==reference.steps,"relative work");
            Check(reference.firstOutward==12 && bounded.firstOutward==24 &&
                current.firstOutward==0,"second port reversal");
            Check(reference.ports.All(c=>Math.Abs(reference.p[c]-bounded.p[c]) <
                Math.Abs(reference.p[c]-current.p[c])),"terminal pressure comparison");
            Report(gap,0,current,reference);
            Report(gap,6,reference,reference);
            Report(gap,12,bounded,reference);
        }
#endif
    }
}
