using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using Input = AtmosphereOverhaul.Simulation.GuardedPortBlock.Input;
using Response = AtmosphereOverhaul.Simulation.DuctPreparationIdentity.Response;
using Topology = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Topology;
using Fault = AtmosphereOverhaul.Simulation.DynamicGuardedSolve.Fault;
using Change = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Change;

internal static partial class Cases
{
    // Independent exact-dyadic targets for three coupled port cells and one
    // independent smoother row. The port RHS is formed by the existing dense
    // full-packed reference, never by the compact adapter or its factors.
    private static double[] Target(int stage) => new[]{.5+stage*.125,-.25-stage*.0625,.75+stage*.125,.5};
    private static void TargetRhs(Input a,Response s,int stage)
    {
        var b=Matrix(a,s);var t=Target(stage);
        for(int i=0;i<Cells.Length;i++)
        {
            double v=0;for(int j=0;j<Cells.Length;j++)v+=b[i,j]*t[j];
            for(int g=0;g<s.F0.Length;g++)if(s.PortCells[g]==Cells[i])v+=s.F0[g];
            a.Rhs[Cells[i]]=(float)v;
            Check(a.Rhs[Cells[i]]==v,"manufactured RHS not exact");
        }
    }
    private static Input DynamicGrid(Response s,bool sor,bool coarse)
    {
        var a=Grid(s,AffinePortLayout.Build(s,25),sor);
        a.Sweeps=sor?24:23;a.JacobiWeight=sor?1f:2f/3f;
        if(sor)a.Omega[11]=.5f;
        a.Z[6]=0; // independent smoother row, exact target .5
        if(coarse)a.CoarseGroups=new[]{new[]{6,7,8},new[]{11}};
        TargetRhs(a,s,0);
        a.Ports=null;a.Y=null;a.F0=null;a.InitialFlow=null;
        return a;
    }
    private sealed class Preparation
    {
        internal readonly object Graph=new object();
        internal readonly DuctPreparationIdentity Owner=new DuctPreparationIdentity();
        internal Response Response;
        internal DuctPreparationIdentity.Lease Lease;
        internal Preparation(Response s) { Publish(s); }
        internal void Publish(Response s)
        {
            Response=s;Lease=Owner.Publish(Owner.Begin(Graph),Graph,s);Owner.AcquireSolve(Lease,Graph,s);
        }
        internal void Require()=>Owner.RequireSolve(Lease,Graph,Response);
        internal void Evaluate(float[] p,double[] f)=>Array.Copy(NativeFlows(Response,p),f,f.Length);
        internal AffineDynamicSolve.Result Run(Input a,Action<DynamicGuardedSolve.Update> update=null,
            Action<float[],double[]> evaluator=null,Fault fault=Fault.None,Action<float[],double[]> portEvaluator=null)
            => AffineDynamicSolve.Run(a,Lease.Generation,()=>Response,Require,NativeFlows(Response,a.Pressure),update,
                evaluator??new Action<float[],double[]>(Evaluate),fault,evaluatePortUnits:portEvaluator);
        internal void Consume()
        {
            var receipt=Owner.MarkRecorded(Lease,Graph,Response);Owner.ConsumeFinish(receipt,Graph,Response);
        }
    }
    private static Input ImmediateInput(Response response)
    {
        var input=Grid(response,AffinePortLayout.Build(response,25),true);
        input.Sweeps=24;input.JacobiWeight=1f;
        input.PressureLimitPa=GuardedPortBlock.MaxPa;input.FlowLimitQ=20;
        input.Ports=null;input.Y=null;input.F0=null;input.InitialFlow=null;
        return input;
    }
    private static void VerifyWindows(bool sor,bool coarse,bool change,Preparation prep,Input a)
    {
        var s=prep.Response;var total=a.Sweeps;var oldP=(float[])a.Pressure.Clone();var oldX=(float[])a.X.Clone();var oldZ=(float[])a.Z.Clone();var oldB=(float[])a.Beta.Clone();var oldR=(float[])a.Rhs.Clone();
        var model=DynamicGrid(s,sor,coarse);int updateCount=0;
        var result=prep.Run(a,u=>{
            updateCount++;
            Check(u.CompletedSweeps==(updateCount==6?total-1:4*updateCount),"update cadence");
            Check(u.IsFinal==(updateCount==6),"final update before last sweep");
            if(!change)return;
            model.X[6]=updateCount%2==1?.5f:1f;
            model.Z[7]=updateCount%2==1?.25f:0f;
            model.Beta[8]=updateCount%2==1?.25f:.5f;
            TargetRhs(model,s,updateCount);
            Array.Copy(model.X,u.X,25);Array.Copy(model.Z,u.Z,25);Array.Copy(model.Beta,u.Beta,25);Array.Copy(model.Rhs,u.Rhs,25);
        });
        var solve=result.Solve;
        Check(result.Generation==prep.Lease.Generation && solve.Windows.Count==7 && updateCount==6,"generation/windows");
        Check(solve.FinalEpoch==(change?7:1),"terminal epoch");
        for(int k=0;k<6;k++)
        {
            var t=solve.Transitions[k];Check(t.CompletedSweeps==(k==5?total-1:4*(k+1)),"transition position");
            Check(t.Change==(change?Change.Atmosphere|Change.Rhs:Change.None),"transition kind");
            Check(t.BeforeEpoch==(change?k+1:1) && t.AfterEpoch==(change?k+2:1),"transition lease");
        }
        int done=0,coarseCount=0;float smooth=0;double[] last= new double[4];
        for(int k=0;k<solve.Windows.Count;k++)
        {
            var w=solve.Windows[k];var stage=change?k:0;var expected=Target(stage);
            Check(w.FirstSweep==done+1 && w.Epoch==(change?k+1:1),"window start/epoch");
            Check(w.Solve.Cells.SequenceEqual(new[]{6,7,8}),"unique block cells");
            foreach(var frame in w.Solve.Frames)
            {
                done++;
                // All active port cells are solved simultaneously. With the
                // disconnected smoother row, exact target is independent of it.
                for(int i=0;i<3;i++)
                {
                    Check(frame.Before[i]==last[i],"independent preblock pressure");
                    Check(frame.After[i]==expected[i],"exact dyadic block target");
                    last[i]=expected[i];
                }
                smooth=smooth+(sor?.5f:2f/3f)*(.5f-smooth);
                var p=new float[25];for(int i=0;i<3;i++)p[Cells[i]]=(float)last[i];p[11]=smooth;
                var layout=AffinePortLayout.Build(s,25);
                Check(layout.ExpandFlows(frame.Flow).SequenceEqual(NativeFlows(s,p)),"independent full frame flow");
                Check(frame.EnergyUpper<=0,"stored block energy");
                bool scheduled=coarse&&(done==8||done==16||done==total);
                Check((frame.CoarseRows!=null)==scheduled,"coarse cadence");
                if(scheduled)
                {
                    coarseCount++;Near(frame.CoarseShift[0],0,"port coarse no-op");Near(frame.CoarseShift[1],.5-smooth,"independent smoother coarse shift");
                    Check(frame.CoarseEnergyUpper<=0,"stored coarse energy");smooth=.5f;
                    p[11]=smooth;Check(layout.ExpandFlows(frame.CoarseFlow).SequenceEqual(NativeFlows(s,p)),"independent coarse full flow");
                }
            }
            Check(w.LastSweep==done && w.Solve.Pressure[11]==smooth,"window endpoint");
            for(int i=0;i<3;i++)Check(w.Solve.Pressure[Cells[i]]==expected[i],"window port endpoint");
            // Only the independent row has residual, measured in Pa/diag.
            double residual=Math.Abs(.5-smooth)*s.PaPerUnit;
            Near(w.Solve.FinalResidual[0],4,"active rows");Near(w.Solve.FinalResidual[1],residual/2,"independent RMS");Near(w.Solve.FinalResidual[2],residual,"independent max");
        }
        Check(done==total && coarseCount==(coarse?3:0),"total sweep/coarse count");
        Check(result.FullFlow.SequenceEqual(NativeFlows(s,solve.Final.Pressure)),"full terminal flow");
        for(int g=0;g<s.PortCells.Length;g++)Check(result.PortUnits[g]==solve.Final.Pressure[s.PortCells[g]],"original Record pressure order");
        Check(a.Pressure.SequenceEqual(oldP)&&a.X.SequenceEqual(oldX)&&a.Z.SequenceEqual(oldZ)&&a.Beta.SequenceEqual(oldB)&&a.Rhs.SequenceEqual(oldR),"caller arrays unchanged");
        prep.Require(); // adapter has not consumed actual Record or Finish
        if(!change)
        {
            var layout=AffinePortLayout.Build(s,25);var fixedInput=DynamicGrid(s,sor,coarse);
            fixedInput.Ports=layout.Ports;fixedInput.Y=layout.Y;fixedInput.F0=layout.F0;fixedInput.InitialFlow=layout.ProjectFlows(NativeFlows(s,fixedInput.Pressure));
            var fixedResult=GuardedPortBlock.SolveAffine(fixedInput);
            Check(fixedResult.Pressure.SequenceEqual(solve.Final.Pressure)&&fixedResult.Flow.SequenceEqual(solve.Final.InitialFlow),"fixed affine equivalence");
        }
    }
    private static void DynamicWindows(bool sor,bool coarse,bool change=true)
    {
        var prep=new Preparation(Fixture());VerifyWindows(sor,coarse,change,prep,DynamicGrid(prep.Response,sor,coarse));prep.Consume();
    }
    private static void DynamicReprepare()
    {
        var prep=new Preparation(Fixture());var old=prep.Lease;
        VerifyWindows(true,true,true,prep,DynamicGrid(prep.Response,true,true));prep.Consume();
        var next=Fixture();next.Order=new[]{3,2,0,4,1};next.PortCells[3]=7;next.AirStamp++;
        prep.Publish(next);Check(prep.Lease.Generation==old.Generation+1,"new preparation generation");
        Reject(()=>prep.Owner.RequireSolve(old,prep.Graph,next),"stale lease");
        VerifyWindows(false,true,true,prep,DynamicGrid(next,false,true));prep.Consume();
        // Closing a duplicate retains the atmospheric block cell and removes
        // the inactive grille response. Coarse selection is external.
        next=Fixture();next.Open[3]=false;next.F0[3]=0;next.Y[0]=next.Y[2]=next.Y[6]=next.Y[8]=0;
        prep.Publish(next);var closed=DynamicGrid(next,true,false);
        VerifyWindows(true,false,true,prep,closed);prep.Consume();
        prep.Publish(Fixture());Check(prep.Lease.Generation==4,"reopened generation");
        VerifyWindows(false,false,true,prep,DynamicGrid(prep.Response,false,false));prep.Consume();
    }
    private static void DynamicFaults()
    {
        foreach(var fault in new[]{Fault.AfterUpdate,Fault.AfterWindow,Fault.BeforeReturn})
        {
            var prep=new Preparation(Fixture());var a=DynamicGrid(prep.Response,true,true);
            var old=(float[])a.Pressure.Clone();var rhs=(float[])a.Rhs.Clone();
            Reject(()=>prep.Run(a,u=>{},null,fault),"injected");
            Check(a.Pressure.SequenceEqual(old)&&a.Rhs.SequenceEqual(rhs),"scratch rejection mutated caller");
            prep.Require();prep.Owner.Reject(prep.Lease);
        }
    }
    private static void DynamicEvaluatorGuards()
    {
        var prep=new Preparation(Fixture());var a=DynamicGrid(prep.Response,false,false);
        Reject(()=>prep.Run(a,u=>prep.Response.F0[0]+=1),"response changed");prep.Response.F0[0]-=1;
        Reject(()=>prep.Run(a,null,(p,f)=>{prep.Evaluate(p,f);f[2]=1;}),"inactive/full flow");
        Reject(()=>prep.Run(a,null,(p,f)=>{var v=NativeFlows(prep.Response,p);Array.Copy(v,f,f.Length-1);}),"inactive/full flow");
        Reject(()=>prep.Run(a,null,(p,f)=>{prep.Evaluate(p,f);p[6]+=1;}),"evaluator changed pressure");
        // 7 initial evaluations + 2 per Jacobi sweep + independent terminal.
        int calls=0;
        Reject(()=>prep.Run(a,null,(p,f)=>{prep.Evaluate(p,f);if(++calls==54)f[0]+=.125;}),"terminal full flow mismatch");
        Check(calls==54,"terminal evaluation count");prep.Owner.Reject(prep.Lease);
    }
    private static void DynamicPortUnitEvaluator()
    {
        var s=Fixture();
        s.PortCells[2]=11; // Closed grille on the independent nonzero pressure row.
        var prep=new Preparation(s);
        var a=DynamicGrid(s,false,false);
        a.Pressure[11]=.5f;
        var before=(float[])a.Pressure.Clone();
        int fullCalls=0, portCalls=0, terminalCalls=0;
        var baseline=prep.Run(a,evaluator:(p,f)=>{fullCalls++;prep.Evaluate(p,f);});
        Action<float[],double[]> portEvaluator=(units,f)=>{
            portCalls++;
            Check(units.Length==s.PortCells.Length && units[0]==units[3] && units[2]==.5f && units[5]==0f,
                "detached all-grille pressure ordering");
            var grid=new float[before.Length];
            for(int g=0;g<units.Length;g++)grid[s.PortCells[g]]=units[g];
            prep.Evaluate(grid,f);
        };
        var compact=prep.Run(a,evaluator:(p,f)=>{terminalCalls++;prep.Evaluate(p,f);},portEvaluator:portEvaluator);
        Check(portCalls==fullCalls-1 && terminalCalls==1,"port evaluation must retain the independent terminal check");
        Check(baseline.Solve.Final.Pressure.SequenceEqual(compact.Solve.Final.Pressure)
            && baseline.FullFlow.SequenceEqual(compact.FullFlow) && baseline.PortUnits.SequenceEqual(compact.PortUnits),
            "port evaluation changed stored results");
        foreach(int grille in new[]{2,3,5})
            Reject(()=>prep.Run(a,portEvaluator:(p,f)=>{portEvaluator(p,f);p[grille]+=1f;}),"evaluator changed port units");
        Reject(()=>prep.Run(a,portEvaluator:(p,f)=>{portEvaluator(p,f);f[5]=double.NaN;}),"inactive/full flow");
        Reject(()=>prep.Run(a,portEvaluator:(p,f)=>{portEvaluator(p,f);s.PortCells[2]=12;}),"response changed");
        s.PortCells[2]=11;
        Reject(()=>prep.Run(a,evaluator:(p,f)=>{prep.Evaluate(p,f);f[0]+=.125;},portEvaluator:portEvaluator),"terminal full flow mismatch");
        Check(before.SequenceEqual(a.Pressure),"port evaluator changed caller pressure");
        prep.Require();prep.Owner.Reject(prep.Lease);
    }
    private static void DynamicPolicy()
    {
        var s=Fixture();var prep=new Preparation(s);var a=DynamicGrid(s,false,false);
        a.JacobiWeight=1;Reject(()=>prep.Run(a),"unsupported affine sweep method");
        a.JacobiWeight=2f/3f;a.Sweeps=24;Reject(()=>prep.Run(a),"unsupported affine sweep method");
        var l=AffinePortLayout.Build(s,25);var passive=Grid(s,l,true);passive.Sweeps=24;
        var t=new Topology{AirStamp=s.AirStamp,DuctPrepareSerial=prep.Lease.Generation,GrilleComponents=l.Components,GrilleOpen=new[]{true,true,true,true}};
        Reject(()=>DynamicGuardedSolve.Run(passive,t,null),"nonpassive affine source");
        prep.Owner.Reject(prep.Lease);
        s=Fixture();Array.Clear(s.Open,0,s.Open.Length);Array.Clear(s.Y,0,s.Y.Length);Array.Clear(s.F0,0,s.F0.Length);
        prep.Publish(s);a=DynamicGrid(s,true,false);Reject(()=>prep.Run(a),"inactive preparation");prep.Owner.Reject(prep.Lease);
    }
    private static Input DetachedFourPortInput()
    {
        var a=new Input {Width=5,Height=5,Sweeps=24,Pressure=new float[25],Mask=new float[25],
            X=new float[25],Z=new float[25],Alpha=new float[25],Beta=new float[25],Pn=new float[25],Rhs=new float[25],
            Omega=new float[25],Ports=new[]{6,7,8,11},Y=new double[4,4],F0=new double[4],InitialFlow=new double[4],
            PaPerUnit=1,FPerQ=1,PressureLimitPa=GuardedPortBlock.MaxPa,FlowLimitQ=20,
            JacobiWeight=1f,CertifyCombinedDominance=true,CoarseGroups=new[]{new[]{6,7,8,11}}};
        for(int i=0;i<4;i++) { a.Mask[a.Ports[i]]=1f;a.Alpha[a.Ports[i]]=1f;a.Omega[a.Ports[i]]=1f;a.Y[i,i]=1d; }
        return a;
    }
    private static Topology DetachedFourPortTopology() => new Topology {
        GrilleComponents=new[]{3,3,3,3},GrilleOpen=new[]{true,true,true,true}
    };
    private static void DetachedFourPortSeedPolicy()
    {
        var a=DetachedFourPortInput();var t=DetachedFourPortTopology();
        for(int i=0;i<4;i++) { a.Pressure[a.Ports[i]]=40f;a.InitialFlow[i]=40d; }
        var pressure=(float[])a.Pressure.Clone();var flow=(double[])a.InitialFlow.Clone();
        int updates=0,evaluations=0;
        Action runWorking=()=>DynamicGuardedSolve.RunImmediate(a,t,u=>updates++, (p,f)=>evaluations++,entry:GuardedPortBlock.SeedPolicy.WorkingOnly);
        RejectSeed(runWorking,GuardedPortBlock.SeedQuantity.FlowQ,0,40,20);
        Check(updates==0&&evaluations==0&&pressure.SequenceEqual(a.Pressure)&&flow.SequenceEqual(a.InitialFlow),
            "working-only high seed rejected before callbacks or mutation");

        var high=DetachedFourPortInput();var highTopology=DetachedFourPortTopology();
        for(int i=0;i<4;i++) { high.Pressure[high.Ports[i]]=201f;high.InitialFlow[i]=201d; }
        var highPressure=(float[])high.Pressure.Clone();var highFlow=(double[])high.InitialFlow.Clone();
        RejectSeed(()=>DynamicGuardedSolve.RunImmediate(high,highTopology,u=>updates++, (p,f)=>evaluations++,entry:GuardedPortBlock.SeedPolicy.DetachedFourPort),
            GuardedPortBlock.SeedQuantity.FlowQ,0,201,200);
        Check(updates==0&&evaluations==0&&highPressure.SequenceEqual(high.Pressure)&&highFlow.SequenceEqual(high.InitialFlow),
            "detached four-port upper seed rejected before callbacks or mutation");

        var malformed=new[]{
            new Topology {GrilleComponents=new[]{3,3,3,3},GrilleOpen=new[]{true,true,true,false}},
            new Topology {GrilleComponents=new[]{3,3,4,3},GrilleOpen=new[]{true,true,true,true}},
            new Topology {GrilleComponents=new[]{-1,-1,-1,-1},GrilleOpen=new[]{true,true,true,true}}
        };
        foreach(var bad in malformed)
        {
            Reject(()=>DynamicGuardedSolve.RunImmediate(a,bad,u=>updates++, (p,f)=>evaluations++,entry:GuardedPortBlock.SeedPolicy.DetachedFourPort),
                "four-port detached");
            Check(updates==0&&evaluations==0&&pressure.SequenceEqual(a.Pressure)&&flow.SequenceEqual(a.InitialFlow),
                "malformed detached topology rejected before callbacks or mutation");
        }
        var duplicate=DetachedFourPortInput();duplicate.Ports[3]=duplicate.Ports[2];
        Reject(()=>DynamicGuardedSolve.RunImmediate(duplicate,t,u=>updates++, (p,f)=>evaluations++,entry:GuardedPortBlock.SeedPolicy.DetachedFourPort),
            "four-port detached topology");
        Check(updates==0&&evaluations==0,"duplicate port rejected before callbacks");

        bool sawCorrectedPressure=false;
        Reject(()=>DynamicGuardedSolve.RunImmediate(a,t,u=>updates++, (p,f)=>{
            evaluations++;for(int i=0;i<4;i++)if(p[a.Ports[i]]!=pressure[a.Ports[i]])sawCorrectedPressure=true;
            for(int i=0;i<4;i++)f[i]=p[a.Ports[i]];
        },Fault.BeforeReturn,entry:GuardedPortBlock.SeedPolicy.DetachedFourPort),"injected before return");
        Check(updates==6&&evaluations>0&&sawCorrectedPressure,"post-correction injected failure reached detached solve");
        Check(pressure.SequenceEqual(a.Pressure)&&flow.SequenceEqual(a.InitialFlow),"post-correction failure mutated caller seed");
#if RW17
        updates=evaluations=0;
        DynamicGuardedSolve.Result Replay(Input source,Topology topology,GuardedPortBlock.SeedPolicy policy,Fault fault=Fault.None)
            => DynamicGuardedSolve.RunAffine(source,topology,u=>updates++, (p,f)=>{
                evaluations++;
                for(int i=0;i<4;i++)f[i]=p[source.Ports[i]];
            },fault,seedPolicy:policy,interiorMic:true);
        var detached=GuardedPortBlock.SeedPolicy.DetachedFourPort;
        RejectSeed(()=>Replay(a,t,GuardedPortBlock.SeedPolicy.WorkingOnly),GuardedPortBlock.SeedQuantity.FlowQ,0,40,20);
        RejectSeed(()=>Replay(high,highTopology,detached),GuardedPortBlock.SeedQuantity.FlowQ,0,201,200);
        foreach(var bad in malformed) Reject(()=>Replay(a,bad,detached),"four-port detached");
        Reject(()=>Replay(duplicate,t,detached),"four-port detached topology");
        Reject(()=>Replay(a,t,GuardedPortBlock.SeedPolicy.HighInitialCoarse),"interior detached entry");
        Check(updates==0 && evaluations==0,"bounded seed rejection before callbacks");
        Reject(()=>DynamicGuardedSolve.RunAffine(a,t,u=>updates++, (p,f)=>{
            evaluations++;
            for(int i=0;i<4;i++)f[i]=p[a.Ports[i]];
            f[0]+=1;
        },seedPolicy:detached,interiorMic:true),"immediate affine flow mismatch");
        Check(updates==0 && evaluations==1 && pressure.SequenceEqual(a.Pressure) && flow.SequenceEqual(a.InitialFlow),
            "bounded detached evaluator mismatch reached continuation or mutated caller");
        var proof=Replay(a,t,detached);
        Check(proof.SeedFactorBuilds==1 && proof.FactorBuilds==1 && proof.Windows.Count==7 &&
            proof.Windows[0].Solve.InitialMaxQ<=20 && proof.FullProducts>0 && proof.ProjectionProducts>0 &&
            proof.GridSolves>0 && proof.Windows.Skip(1).All(w=>w.KrylovSteps==0) &&
            proof.Windows.Sum(w=>w.Solve.Frames.Count)==24 && updates==6 && evaluations>0,
            "bounded first store and ordinary continuation");
        Reject(()=>Replay(a,t,detached,Fault.BeforeReturn),"injected before return");
        Check(updates==12 && pressure.SequenceEqual(a.Pressure) && flow.SequenceEqual(a.InitialFlow),
            "bounded detached failure mutated caller seed");
#endif
    }
    private static Response R08Response(bool split,int stamp)
    {
        int[] components=split?new[]{0,0,1,1}:new[]{0,0,0,0};
        int[][] groups=split?new[]{new[]{0,1},new[]{2,3}}:new[]{new[]{0,1,2,3}};
        int[] order=split?new[]{1,0,3,2}:new[]{2,0,3,1};
        var y=new double[4,4];
        for(int edge=0;edge<3;edge++)
        {
            if(split&&edge==1)continue;
            y[edge,edge]+=1;y[edge+1,edge+1]+=1;y[edge,edge+1]-=1;y[edge+1,edge]-=1;
        }
        var packed=new double[split?8:16];var starts=new int[groups.Length];var counts=new int[groups.Length];var offsets=new int[groups.Length];
        int cursor=0;
        for(int c=0;c<groups.Length;c++)
        {
            var members=groups[c];starts[c]=cursor;counts[c]=members.Length;offsets[c]=cursor*members.Length;
            var sorted=members.Select(g=>Array.IndexOf(order,g)).OrderBy(i=>i).Select(i=>order[i]).ToArray();
            for(int i=0;i<sorted.Length;i++)for(int j=0;j<sorted.Length;j++)
                packed[offsets[c]+i*sorted.Length+j]=y[sorted[i],sorted[j]];
            cursor+=members.Length;
        }
        return new Response {AirStamp=stamp,PortIds=new[]{20,21,22,23},PortCells=new[]{6,7,8,11},
            Components=components,Open=new[]{true,true,true,true},Order=order,Counts=counts,Starts=starts,Offsets=offsets,
            Y=packed,F0=new double[4],PaPerUnit=1,FPerQ=1};
    }
    private static void ImmediateSpecialBoundaryExclusions()
    {
        var response=R08Response(false,1);
        var a=Grid(response,AffinePortLayout.Build(response,25),true);
        a.Sweeps=24; a.JacobiWeight=1f; a.PressureLimitPa=GuardedPortBlock.MaxPa; a.FlowLimitQ=40;
        var topology=new Topology {AirStamp=response.AirStamp,DuctPrepareSerial=1,
            GrilleComponents=(int[])response.Components.Clone(),GrilleOpen=(bool[])response.Open.Clone()};
        var p=(float[])a.Pressure.Clone();
        var q=(double[])a.InitialFlow.Clone();
        int calls=0;
        void RejectSpecial()
        {
            Reject(()=>DynamicGuardedSolve.RunImmediate(a,topology,u=>calls++,(v,f)=>calls++),
                   "immediate requires ordinary affine SOR seed");
            Check(calls==0 && p.SequenceEqual(a.Pressure) && q.SequenceEqual(a.InitialFlow),
                  "special block reached Immediate callbacks or changed caller state");
        }
        a.AdditionalBlockCells=new[]{11};
        RejectSpecial();
        a.AllowCertifiedExtendedBacktrack=true;
        RejectSpecial();
        a.AdditionalBlockCells=null;
        RejectSpecial();
        // The same ordinary inputs must advance through the entry guard.
        a.AllowCertifiedExtendedBacktrack=false;
        DynamicGuardedSolve.RunImmediate(a,topology,u=>calls++,(v,f)=>
            Array.Copy(AffinePortLayout.Build(response,25).ProjectFlows(NativeFlows(response,v)),f,f.Length));
        Check(calls==6,"ordinary control did not complete");
    }

    private static void ImmediateR08MappingAndStalePreparation()
    {
        var prep=new Preparation(R08Response(false,1));
        var priorLease=prep.Lease;
        var prior=Grid(prep.Response,AffinePortLayout.Build(prep.Response,25),true);
        prior.Sweeps=24;prior.JacobiWeight=1f;prior.PressureLimitPa=GuardedPortBlock.MaxPa;prior.FlowLimitQ=20;
        for(int i=0;i<4;i++)prior.Pressure[prior.Ports[i]]=(i-1)*.25f;
        prior.InitialFlow=AffinePortLayout.Build(prep.Response,25).ProjectFlows(NativeFlows(prep.Response,prior.Pressure));
        var priorPressure=(float[])prior.Pressure.Clone();var priorFlow=(double[])prior.InitialFlow.Clone();
        var staleTopology=new Topology {AirStamp=prep.Response.AirStamp,DuctPrepareSerial=priorLease.Generation,
            GrilleComponents=(int[])prep.Response.Components.Clone(),GrilleOpen=(bool[])prep.Response.Open.Clone()};
        int staleCallbacks=0;
        prep.Consume();
        var split=R08Response(true,2);prep.Publish(split);
        var staleImmediate=ImmediateInput(prep.Response);
        Reject(()=>AffineDynamicSolve.Run(staleImmediate,priorLease.Generation,()=>prep.Response,
            ()=>prep.Owner.RequireSolve(priorLease,prep.Graph,prep.Response),NativeFlows(prep.Response,staleImmediate.Pressure),
            _=>staleCallbacks++,(p,f)=>staleCallbacks++,immediate:true,requirePassive:true),"stale lease");
        Check(staleCallbacks==0,"Immediate adapter accepted a stale preparation lease");
        Reject(()=>{
            prep.Owner.RequireSolve(priorLease,prep.Graph,prep.Response);
            DynamicGuardedSolve.RunImmediate(prior,staleTopology,u=>staleCallbacks++, (p,f)=>staleCallbacks++);
        },"stale lease");
        Check(staleCallbacks==0&&priorPressure.SequenceEqual(prior.Pressure)&&priorFlow.SequenceEqual(prior.InitialFlow),
            "R08 stale preparation blocked Immediate without input mutation");

        prep.Consume();
        prep.Publish(R08Response(false,3));
        var currentImmediate=ImmediateInput(prep.Response);int currentCallbacks=0,currentEvaluations=0;
        var currentResult=AffineDynamicSolve.Run(currentImmediate,prep.Lease.Generation,()=>prep.Response,prep.Require,
            NativeFlows(prep.Response,currentImmediate.Pressure),_=>currentCallbacks++,
            (p,f)=>{currentEvaluations++;Array.Copy(NativeFlows(prep.Response,p),f,f.Length);},immediate:true,requirePassive:true);
        Check(currentCallbacks==6&&currentEvaluations>0&&currentResult.Solve.Windows.Count==7,
            "Immediate adapter rejected a current preparation lease");
        prep.Consume();

        void VerifyMapped(Response response)
        {
            if(response!=prep.Response)prep.Publish(response);
            var layout=AffinePortLayout.Build(response,25);
            var a=Grid(response,layout,true);a.Sweeps=24;a.JacobiWeight=1f;
            a.PressureLimitPa=GuardedPortBlock.MaxPa;a.FlowLimitQ=20;
            for(int i=0;i<4;i++)a.Pressure[a.Ports[i]]=(i-1)*.25f;
            a.InitialFlow=layout.ProjectFlows(NativeFlows(response,a.Pressure));
            var original=(float[])a.Pressure.Clone();int callbacks=0,evaluations=0;
            var topology=new Topology {AirStamp=response.AirStamp,DuctPrepareSerial=prep.Lease.Generation,
                GrilleComponents=layout.Components,GrilleOpen=(bool[])response.Open.Clone()};
            var result=DynamicGuardedSolve.RunImmediate(a,topology,u=>callbacks++,(p,f)=>{
                evaluations++;var exact=layout.ProjectFlows(NativeFlows(response,p));Array.Copy(exact,f,exact.Length);
            });
            Check(callbacks==6&&evaluations>0&&result.Windows.Count==7,"R08 Immediate mapped solve ran");
            Check(layout.ExpandFlows(result.Final.InitialFlow).SequenceEqual(NativeFlows(response,result.Final.Pressure)),
                "R08 Immediate native grille flow mapping");
            Check(original.SequenceEqual(a.Pressure),"R08 Immediate mapping mutated caller pressure");
            prep.Require();prep.Consume();
        }
        VerifyMapped(split);
        VerifyMapped(R08Response(false,3));
    }
    private static void AdditionalBlockSupport()
    {
        var s=Fixture();var prep=new Preparation(s);var a=DynamicGrid(s,true,false);
        a.Z[6]=1;TargetRhs(a,s,0);a.AdditionalBlockCells=new[]{11};
        var answer=prep.Run(a);var target=Target(0);
        foreach(var window in answer.Solve.Windows)
        {
            Check(window.Solve.Cells.SequenceEqual(Cells),"extended block lost in window");
            foreach(var frame in window.Solve.Frames)for(int i=0;i<Cells.Length;i++)
                Check(frame.After[i]==target[i],"extended block exact dyadic solution");
        }
        Check(answer.FullFlow.SequenceEqual(NativeFlows(s,answer.Solve.Final.Pressure)),"extended block exact Record");
        a.AdditionalBlockCells=new[]{6};Reject(()=>prep.Run(a),"invalid additional block cell");
        prep.Owner.Reject(prep.Lease);
        var layout=AffinePortLayout.Build(s,25);var input=Grid(s,layout,true);
        var t=new Topology {AirStamp=s.AirStamp,DuctPrepareSerial=1,GrilleComponents=layout.Components,GrilleOpen=new[]{true,true,true,true}};
        var epoch=new DynamicOperatorEpoch();epoch.Observe(input,t);var lease=epoch.Current;
        input.AdditionalBlockCells=new[]{11};Reject(()=>epoch.RequireCurrent(lease,input,t),"unobserved operator change");
        Check(epoch.Observe(input,t)==Change.Support,"extended block support epoch");
        Reject(()=>GuardedPortBlock.Solve(input),"additional block support policy");
    }
    // Actual binary32 stores of a symmetric 2-cell principal block can
    // increase energy at the representation floor. The ordinary port-only
    // default contract still rejects; explicitly opted-in ordinary affine or extended block may discard.
    private static void ExtendedBlockStoreFloor()
    {
        var a=new Input {Width=5,Height=5,Sweeps=1,Pressure=new float[25],Mask=new float[25],
            Alpha=new float[25],Beta=new float[25],Pn=new float[25],Rhs=new float[25],X=new float[25],Z=new float[25],
            Ports=new[]{6},AdditionalBlockCells=new[]{7},Y=new double[1,1],F0=new double[1],InitialFlow=new double[1],
            PaPerUnit=12,FPerQ=.101325,CertifyCombinedDominance=true};
        a.Pressure[6]=a.Pressure[7]=1f;a.Mask[6]=a.Mask[7]=1f;a.Alpha[6]=a.Alpha[7]=.001f;a.X[6]=1f;
        a.Rhs[6]=.0010000778129324317f;a.Rhs[7]=.0010000159963965416f;
        var answer=GuardedPortBlock.SolveAffine(a);var frame=answer.Frames[0];
        Check(frame.BlockSkippedEnergy&&frame.BlockSkippedEnergyUpper>0&&frame.EnergyUpper==0
            && frame.Before.SequenceEqual(frame.After)&&answer.Pressure.SequenceEqual(a.Pressure)
            && frame.BlockSkipResidualBefore<=frame.BlockSkipResidualFloor&&frame.BlockSkipResidualTrial<=frame.BlockSkipResidualFloor,
            "extended block store-floor no-op");
        a.AdditionalBlockCells=null;a.Ports=new[]{6,7};a.Y=new double[2,2];a.F0=new double[2];a.InitialFlow=new double[2];
        Reject(()=>GuardedPortBlock.SolveAffine(a),"uncertified stored block energy");
        a.DiscardPortStoreFloorTrial=true;
        var recovered=GuardedPortBlock.SolveAffine(a);var rf=recovered.Frames[0];
        Check(rf.BlockSkippedEnergy && rf.BlockSkippedEnergyUpper>0 && rf.EnergyUpper==0
            && rf.Before.SequenceEqual(rf.After) && recovered.Pressure.SequenceEqual(a.Pressure)
            && rf.BlockSkipResidualBefore<=rf.BlockSkipResidualFloor && rf.BlockSkipResidualTrial<=rf.BlockSkipResidualFloor,
            "opt-in ordinary port store-floor no-op");
        Reject(()=>GuardedPortBlock.Solve(a),"port store-floor policy");
        a.AdditionalBlockCells=new[]{11};Reject(()=>GuardedPortBlock.SolveAffine(a),"port store-floor policy");
        a.AdditionalBlockCells=null;
        var topology=new Topology{AirStamp=2,DuctPrepareSerial=1,GrilleComponents=new[]{0,0},GrilleOpen=new[]{true,true}};
        var epoch=new DynamicOperatorEpoch();epoch.Observe(a,topology);var lease=epoch.Current;
        a.DiscardPortStoreFloorTrial=false;
        Reject(()=>epoch.RequireCurrent(lease,a,topology),"unobserved operator change");
        Check(epoch.Observe(a,topology)==Change.Configuration,"port floor policy epoch");
        Console.WriteLine("ordinary port store-floor policy PASS");
    }
    // A large-scale row must not lend its float store tolerance to a small
    // independent row. A real positive rounded energy on the first two rows
    // masks a useful correction on cell 18 under the old global-floor test.
    private static void RowLocalStoreFloor()
    {
        foreach(bool extended in new[]{true,false})
        {
            int n=extended?1:3;
            var a=new Input {Width=5,Height=5,Sweeps=1,Pressure=new float[25],Mask=new float[25],
                Alpha=new float[25],Beta=new float[25],Pn=new float[25],Rhs=new float[25],X=new float[25],Z=new float[25],
                Ports=extended?new[]{6}:new[]{6,7,18},AdditionalBlockCells=extended?new[]{7,18}:null,
                Y=new double[n,n],F0=new double[n],InitialFlow=new double[n],
                PaPerUnit=1900,FPerQ=.101325,CertifyCombinedDominance=true,DiscardPortStoreFloorTrial=!extended};
            a.Pressure[6]=a.Pressure[7]=1f;a.Mask[6]=a.Mask[7]=a.Mask[18]=1f;
            a.Alpha[6]=a.Alpha[7]=.001f;a.X[6]=1f;a.Alpha[18]=3e-10f;
            a.Rhs[6]=.0010000778129324317f;a.Rhs[7]=.0010000159963965416f;
            // With cell 18 already solved, the legitimate existing discard still works.
            var solved=GuardedPortBlock.SolveAffine(a);
            Check(solved.Frames.Single().BlockSkippedEnergy && solved.Pressure.SequenceEqual(a.Pressure),
                "row-local solved-row control");
            a.Rhs[18]=1e-12f;
            var old=(float[])a.Pressure.Clone();
            Reject(()=>GuardedPortBlock.SolveAffine(a),extended?"uncertified stored extended block energy":"uncertified stored block energy");
            Check(a.Pressure.SequenceEqual(old),"rejected row-local trial changed caller stores");
        }
    }
    // Shared-inlet response: exact three-cell principal block with nonzero
    // affine forcing. B=[[5,-3,-1],[-3,4,0],[-1,0,2]], p0=[1,2,3].
    private static void SharedInletCompliance()
    {
        var a=new Input {Width=5,Height=5,Pressure=new float[25],Mask=new float[25],
            Alpha=new float[25],Beta=new float[25],Pn=new float[25],Rhs=new float[25],X=new float[25],Z=new float[25],
            Ports=new[]{6,7},AdditionalBlockCells=new[]{11},Y=new double[,]{{2,-2},{-2,2}},F0=new[]{.25,-.25}};
        foreach(int c in new[]{6,7,11})a.Mask[c]=a.Alpha[c]=1f;
        a.X[6]=a.Z[6]=1f;a.Rhs[6]=-3.75f;a.Rhs[7]=4.75f;a.Rhs[11]=5f;
        a.Pressure[6]=9f;var before=(float[])a.Pressure.Clone();
        double free,resistance;
        GuardedPortBlock.SharedInletResponse(a,new[]{6,11},new[]{.5f,.5f},out free,out resistance);
        Check(Math.Abs(free-2d)<1e-12 && Math.Abs(resistance-.375d)<1e-12,"shared inlet compliance reference");
        Check(before.SequenceEqual(a.Pressure),"shared inlet proposal altered pressure");
        a.Y[0,1]=-1;Reject(()=>{double u,v;GuardedPortBlock.SharedInletResponse(a,new[]{6,11},new[]{.5f,.5f},out u,out v);},"shared inlet symmetry");
    }
    private static void AggregateBasisPartition()
    {
        var duct=new[]{new[]{8,9}};
        var enclosure=new[]{new[]{1,2,3},new[]{4,5}};
        var partition=new[]{new[]{new[]{2,1},new[]{3}},new[]{new[]{4,5}}};
        var basis=AffineDynamicSolve.BuildAggregateBasis(32,duct,enclosure,partition);
        Check(basis.Length==4 && basis[0].SequenceEqual(duct[0]) &&
            basis[1].SequenceEqual(partition[0][0]) && basis[2].SequenceEqual(partition[0][1]) &&
            basis[3].SequenceEqual(partition[1][0]),"aggregate basis order");
        basis[0][0]=31;basis[1][0]=31;
        Check(duct[0][0]==8 && partition[0][0][0]==2,"detached aggregate basis");
        var empty=new int[0][];
        Check(AffineDynamicSolve.BuildAggregateBasis(32,empty,empty,new int[0][][]).Length==0,"empty basis");
        Check(AffineDynamicSolve.BuildAggregateBasis(32,empty,enclosure,partition).Length==3,"no duct group");
    }
    private static void AggregateBasisBounds()
    {
        var empty=new int[0][];var none=new int[0][][];
        int cap=GuardedPortBlock.MaxCoarseGroups;
        var atCap=Enumerable.Range(0,cap).Select(i=>new[]{i}).ToArray();
        Check(AffineDynamicSolve.BuildAggregateBasis(cap+8,atCap,empty,none).Length==cap,"group cap boundary");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(cap+8,atCap,new[]{new[]{cap}},new[]{new[]{new[]{cap}}}),"aggregate group cap");
        var full=Enumerable.Range(0,4096).ToArray();
        Check(AffineDynamicSolve.BuildAggregateBasis(5000,new[]{full},empty,none)[0].Length==4096,"cell cap boundary");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(5000,new[]{full},new[]{new[]{4096}},new[]{new[]{new[]{4096}}}),"aggregate cell cap");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,empty,new[]{new[]{1}},none),"aggregate basis input");
    }
    private static void AggregateBasisInvalid()
    {
        var empty=new int[0][];var none=new int[0][][];
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,new[]{new[]{1},new[]{1}},empty,none),"invalid or overlapping aggregate cell");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,new[]{new[]{32}},empty,none),"invalid or overlapping aggregate cell");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,new[]{new[]{1}},new[]{new[]{1,2}},new[]{new[]{new[]{1,2}}}),"invalid or overlapping enclosure cell");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,empty,new[]{new[]{1,1}},new[]{new[]{new[]{1}}}),"invalid or overlapping enclosure cell");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,empty,new[]{new[]{1,2}},new[]{new[]{new[]{1},new[]{1}}}),"aggregate outside enclosure or duplicate");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,empty,new[]{new[]{1,2}},new[]{new[]{new[]{1},new[]{3}}}),"aggregate outside enclosure or duplicate");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,empty,new[]{new[]{1,2}},new[]{new[]{new[]{1}}}),"incomplete aggregate partition");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,empty,new[]{new[]{1}},new[]{new[]{new int[0]}}),"empty aggregate group");
        Reject(()=>AffineDynamicSolve.BuildAggregateBasis(32,empty,new[]{new[]{1},new[]{1}},new[]{new[]{new[]{1}},new[]{new[]{1}}}),"invalid or overlapping enclosure cell");
    }
    private static void JointAggregatePolicy()
    {
        var duct=new[]{new[]{3,2,1},new[]{9,8},new[]{5,6,7}};
        var parts=new[]{new[]{new[]{1},new[]{2,3}},new[]{new[]{8,9}},new[]{new[]{5,6},new[]{7}}};
        var atmospheric=new[]{new[]{10,11,12},new[]{13}};
        var airParts=new[]{new[]{new[]{10,11},new[]{12}},new[]{new[]{13}}};
        var basis=AffineDynamicSolve.BuildJointAggregateBasis(32,duct,parts,atmospheric,airParts);
        var expected=new[]{duct[1],parts[0][0],parts[0][1],parts[2][0],parts[2][1],airParts[0][0],airParts[0][1],airParts[1][0]};
        Check(basis.Length==expected.Length && basis.Zip(expected,(a,b)=>a.SequenceEqual(b)).All(v=>v),"mixed joint aggregate order");
        basis[0][0]=31;basis[1][0]=31;basis[5][0]=31;
        Check(duct[1][0]==9 && parts[0][0][0]==1 && airParts[0][0][0]==10,"joint detached output");
        var empty=new int[0][];var none=new int[0][][];
        Check(AffineDynamicSolve.BuildJointAggregateBasis(32,empty,none,empty,none).Length==0,"empty joint basis");
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(32,new[]{new[]{1,2}},new[]{new[]{new[]{1,3}}},empty,none),"invalid singleton duct partition");
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(32,new[]{new[]{1,2}},new[]{new[]{new[]{1,1}}},empty,none),"invalid singleton duct partition");
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(32,new[]{new[]{1,2,3}},new[]{new[]{new[]{1},new[]{2}}},empty,none),"incomplete aggregate partition");
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(32,new[]{new[]{1,2}},new[]{new[]{new[]{1},new[]{2}}},new[]{new[]{2}},new[]{new[]{new[]{2}}}),"invalid or overlapping enclosure cell");
        int cap=GuardedPortBlock.MaxCoarseGroups;
        var belowCap=Enumerable.Range(0,cap-1).Select(i=>new[]{i}).ToArray();
        var belowParts=belowCap.Select(c=>new[]{c}).ToArray();
        Check(AffineDynamicSolve.BuildJointAggregateBasis(cap+8,belowCap,belowParts,new[]{new[]{cap-1}},new[]{new[]{new[]{cap-1}}}).Length==cap,"joint exact group cap");
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(cap+8,belowCap,belowParts,new[]{new[]{cap-1,cap}},new[]{new[]{new[]{cap-1},new[]{cap}}}),"aggregate group cap");
        var full=Enumerable.Range(0,4096).ToArray();
        Check(AffineDynamicSolve.BuildJointAggregateBasis(5000,new[]{full},new[]{new[]{full}},empty,none)[0].Length==4096,"joint exact cell cap");
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(5000,new[]{full},new[]{new[]{full}},new[]{new[]{4096}},new[]{new[]{new[]{4096}}}),"aggregate cell cap");
    }
    // The hot finite scan must retain shape, nonfinite and lease guards.
    // The synthetic large arrays exercise epoch capture only, not a solve.
    private static void EpochFiniteScan()
    {
        var s=Fixture();var layout=AffinePortLayout.Build(s,25);
        var a=Grid(s,layout,true);
        var t=new Topology {AirStamp=s.AirStamp,DuctPrepareSerial=1,
            GrilleComponents=layout.Components,GrilleOpen=new[]{true,true,true,true}};
        var epoch=new DynamicOperatorEpoch();
        Check(epoch.Observe(a,t)==Change.Initial,"finite initial capture");
        var lease=epoch.Current;
        var arrays=new[]{a.Mask,a.X,a.Z,a.Alpha,a.Beta,a.Pn,a.Rhs,a.Omega};
        var names=new[]{"mask","X","Z","alpha","beta","pn","rhs","omega"};
        for(int k=0;k<arrays.Length;k++)
        {
            var values=arrays[k];int last=values.Length-1;float saved=values[last];
            foreach(float bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity})
            {
                values[last]=bad;
                Reject(()=>epoch.Observe(a,t),"DynamicOperatorEpoch: "+names[k]+" nonfinite");
                Reject(()=>epoch.RequireCurrent(lease,a,t),"DynamicOperatorEpoch: "+names[k]+" nonfinite");
                Check(ReferenceEquals(lease,epoch.Current),"invalid capture replaced lease");
            }
            values[last]=saved;
            epoch.RequireCurrent(lease,a,t);
            // A successful read-only check must not replace the retained
            // detached snapshot with a view of the live input.
            values[last]=saved==1f?2f:1f;
            Reject(()=>epoch.RequireCurrent(lease,a,t),"unobserved operator change");
            Check(ReferenceEquals(lease,epoch.Current),"read-only check replaced lease");
            values[last]=saved;
            epoch.RequireCurrent(lease,a,t);
        }
        // Earlier finite differences must not mask later invalid arrays.
        a.X[6]=.75f;a.Omega[24]=float.NaN;
        Reject(()=>epoch.RequireCurrent(lease,a,t),"DynamicOperatorEpoch: omega nonfinite");
        a.X[6]=1f;a.Omega[24]=0f;
        epoch.RequireCurrent(lease,a,t);
        var x=a.X;a.X=new float[24];
        Reject(()=>epoch.Observe(a,t),"DynamicOperatorEpoch: X shape");
        Reject(()=>epoch.RequireCurrent(lease,a,t),"DynamicOperatorEpoch: X shape");
        a.X=x;epoch.RequireCurrent(lease,a,t);
        a.X[6]=.5f;
        Reject(()=>epoch.RequireCurrent(lease,a,t),"unobserved operator change");
        Check(epoch.Observe(a,t)==Change.Atmosphere && epoch.Current.Version==2,"real change advances epoch");
        Reject(()=>epoch.RequireCurrent(lease,a,t),"stale lease");
        epoch.RequireCurrent(epoch.Current,a,t);

        // R10-size arrays, all finite, valid epoch shape. Observe retains
        // detached arrays; RequireCurrent borrows only for this call.
        // Managed allocation counter is thread-local; no timing threshold.
        const int n=250*250;
        a.Width=a.Height=250;
        a.Mask=new float[n];a.X=new float[n];a.Z=new float[n];a.Alpha=new float[n];
        a.Beta=new float[n];a.Pn=new float[n];a.Rhs=new float[n];a.Omega=new float[n];
        a.Pressure=new float[n];
        epoch=new DynamicOperatorEpoch();epoch.Observe(a,t);lease=epoch.Current;
        epoch.RequireCurrent(lease,a,t); // warm up the same code path
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<4;i++)epoch.RequireCurrent(lease,a,t);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine("epoch capture allocated bytes / 4 checks: "+bytes);
        Check(bytes<=1024L*1024,"epoch read-only check unexpectedly clones full arrays");
        // Confirm that a newly installed snapshot is detached even after
        // the read-only check path has run repeatedly.
        a.Rhs[n-1]=1f;
        Reject(()=>epoch.RequireCurrent(lease,a,t),"unobserved operator change");
        Check(epoch.Observe(a,t)==Change.Rhs,"changed rhs not observed");
        lease=epoch.Current;epoch.RequireCurrent(lease,a,t);
        a.Rhs[n-1]=2f;
        Reject(()=>epoch.RequireCurrent(lease,a,t),"unobserved operator change");
        a.Rhs[n-1]=1f;epoch.RequireCurrent(lease,a,t);
    }
    // Preserve the exact represented-coefficient guard and its failure order.
    private static void ChokeRepresentationAllocation()
    {
        const int n=250*250;
        var basis=new float[n];var multiplier=new float[n];var represented=new float[n];
        for(int i=0;i<n;i++)
        {
            basis[i]=(i%7)*.25f;multiplier[i]=(i%5)*.25f;
            represented[i]=basis[i]*multiplier[i];
        }
        DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<4;i++)DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine("choke representation allocated bytes / 4 checks: "+bytes);
        Check(bytes<=1024L*1024,"choke success path allocates indexed diagnostics");
        Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(null,multiplier,represented),"choke shape");
        Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,new float[n-1],represented),"choke shape");
        foreach(int index in new[]{0,n/2,n-1})
        {
            float r=represented[index];represented[index]=r+1f;
            Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented),"choke representation mismatch at "+index);
            represented[index]=r;
            foreach(float bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity})
            {
                foreach(var values in new[]{basis,multiplier,represented})
                {
                    float saved=values[index];values[index]=bad;
                    Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented),"choke coefficient");
                    values[index]=saved;
                }
            }
            float b=basis[index];basis[index]=-1f;
            Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented),"choke coefficient");
            basis[index]=b;
            float m=multiplier[index];
            foreach(float invalid in new[]{-.25f,1.25f})
            {
                multiplier[index]=invalid;
                Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented),"choke coefficient");
            }
            multiplier[index]=m;
        }
        // Check adjacent failures within a vector, across vectors and at the tail.
        int lanes=System.Numerics.Vector<float>.Count;
        var bRow=Enumerable.Repeat(.7f,2*lanes+1).ToArray();
        var mRow=Enumerable.Repeat(.3f,bRow.Length).ToArray();
        bRow[0]=float.MaxValue; mRow[0]=1f;
        bRow[1]=float.Epsilon; mRow[1]=.5f;
        bRow[2]=0f; mRow[2]=-0f;
        var rRow=bRow.Zip(mRow,(b,m)=>b*m).ToArray();
        rRow[1]=-rRow[1]; rRow[2]=-rRow[2]; // Opposite signed zeros are equal.
        DynamicOperatorEpoch.RequireChokeRepresentation(bRow,mRow,rRow);
        for(int k=0;k<rRow.Length;k++)
        {
            var bad=(float[])rRow.Clone();
            bad[k]=rRow[k]==0?float.Epsilon:0f;
            if(k+1<bad.Length) bad[k+1]=float.NaN;
            Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(bRow,mRow,bad),
                "choke representation mismatch at "+k);
            if(k>0)
            {
                bad[k-1]=float.PositiveInfinity;
                Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(bRow,mRow,bad),"choke coefficient");
            }
        }
        // A bad coefficient on the same row wins over a representation mismatch.
        multiplier[0]=float.NaN;represented[0]=1f;
        Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented),"choke coefficient");
        multiplier[0]=0f;represented[0]=0f;
        // An earlier mismatch must still win over a later bad coefficient.
        represented[0]=1f;basis[n-1]=float.NaN;
        Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented),"choke representation mismatch at 0");
        represented[0]=0f;basis[n-1]=((n-1)%7)*.25f;
        DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented);
    }
    private static void DynamicCases()
    {
        ImmediateSpecialBoundaryExclusions();Console.WriteLine("Immediate special boundary exclusions PASS");
        ImmediateR08MappingAndStalePreparation();Console.WriteLine("R08 Immediate split/reconnect mapping and stale lease PASS");
        DetachedFourPortSeedPolicy();Console.WriteLine("detached four-port seed policy PASS");
        DynamicWindows(false,false);Console.WriteLine("D01 PASS");
        DynamicWindows(false,true);Console.WriteLine("D02 PASS");
        DynamicWindows(true,false);Console.WriteLine("D03 PASS");
        DynamicWindows(true,true);Console.WriteLine("D04 PASS");
        DynamicWindows(false,true,false);DynamicWindows(true,true,false);Console.WriteLine("D05 PASS");
        DynamicReprepare();Console.WriteLine("D06 PASS");
        DynamicFaults();Console.WriteLine("D07 PASS");
        DynamicEvaluatorGuards();Console.WriteLine("D08 PASS");
        DynamicPolicy();Console.WriteLine("D09 PASS");
        Console.WriteLine("9/9 B04c affine dynamic cases passed");
        DynamicPortUnitEvaluator();Console.WriteLine("detached port evaluator equivalence and guards PASS");
        EpochFiniteScan();Console.WriteLine("epoch read-only capture and allocation PASS");
        ChokeRepresentationAllocation();Console.WriteLine("choke representation allocation and guards PASS");
        AdditionalBlockSupport();Console.WriteLine("extended block support PASS");
        ExtendedBlockStoreFloor();Console.WriteLine("extended block store-floor no-op PASS");
        ImmediateStoreWitness();Console.WriteLine("generation 35 four-port store rejection and exact no-op PASS");
        RowLocalStoreFloor();Console.WriteLine("PR4 row-local store-floor mixed-scale cases PASS");
        SharedInletCompliance();Console.WriteLine("shared inlet compliance PASS");
        AggregateBasisPartition();Console.WriteLine("aggregate partition PASS");
        AggregateBasisBounds();Console.WriteLine("aggregate caps PASS");
        AggregateBasisInvalid();Console.WriteLine("invalid aggregate rejection PASS");
        JointAggregatePolicy();Console.WriteLine("joint aggregate policy PASS");
    }
}
