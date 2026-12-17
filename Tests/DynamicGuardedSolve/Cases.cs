using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using Input = AtmosphereOverhaul.Simulation.GuardedPortBlock.Input;
using Topology = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Topology;
using Change = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Change;
using Update = AtmosphereOverhaul.Simulation.DynamicGuardedSolve.Update;
using Fault = AtmosphereOverhaul.Simulation.DynamicGuardedSolve.Fault;

internal static class Cases
{
    private static void Check(bool ok,string reason) { if(!ok)throw new Exception(reason); }
    private static void Reject(Action action,string reason)
    {
        try {action();} catch(InvalidOperationException ex){Check(ex.Message.Contains(reason),ex.Message);return;}
        throw new Exception("unexpected acceptance: "+reason);
    }
    private static Input Grid(bool sor,bool coarse)
    {
        var a=new Input {Width=5,Height=5,Sweeps=sor?24:23,Pressure=new float[25],Mask=new float[25],
            X=new float[25],Z=new float[25],Alpha=new float[25],Beta=new float[25],Pn=new float[25],Rhs=new float[25],
            Omega=sor?new float[25]:null,Ports=new[]{6,7},Y=new double[,]{{1,-1},{-1,1}},F0=new double[2],
            InitialFlow=new double[2],PaPerUnit=12,FPerQ=1,
            CoarseGroups=coarse?new[]{new[]{6,7},new[]{16}}:null};
        foreach(int c in new[]{6,7,16}) {a.Mask[c]=1;a.Alpha[c]=2;if(sor)a.Omega[c]=.5f;}
        a.X[6]=1;a.Rhs[6]=3;a.Rhs[7]=-3;a.Rhs[16]=1;
        return a;
    }
    private static Topology Meta()=>new Topology {AirStamp=3,DuctPrepareSerial=1,
        GrilleComponents=new[]{0,0},GrilleOpen=new[]{true,true}};
    private static void Same(float[] a,float[] b,string message)
    {
        Check(a.Length==b.Length && a.Select(BitConverter.SingleToInt32Bits).SequenceEqual(b.Select(BitConverter.SingleToInt32Bits)),message);
    }
    private static void Same(double[] a,double[] b,string message)
    {
        Check(a.Length==b.Length && a.Select(BitConverter.DoubleToInt64Bits).SequenceEqual(b.Select(BitConverter.DoubleToInt64Bits)),message);
    }
    private static void Untouched(Input a,Topology t,DynamicOperatorEpoch epoch,DynamicOperatorEpoch.Lease lease,float[] p,double[] f)
    {
        epoch.RequireCurrent(lease,a,t);Same(a.Pressure,p,"caller pressure changed");Same(a.InitialFlow,f,"caller flow changed");
    }
    private static void CheckSchedule(DynamicGuardedSolve.Result result,int total,bool coarse)
    {
        int done=0;
        var actual=new System.Collections.Generic.List<int>();
        foreach(var w in result.Windows)
        {
            Check(w.FirstSweep==done+1 && w.LastSweep==done+w.Solve.Frames.Count,"window coverage");
            foreach(var f in w.Solve.Frames){done++;if(f.CoarseRows!=null)actual.Add(done);}
        }
        Check(done==total,"sweep budget");
        Check(actual.SequenceEqual(coarse?new[]{8,16,total}:new int[0]),"global coarse cadence");
        Check(result.Transitions.Select(x=>x.CompletedSweeps).SequenceEqual(new[]{4,8,12,16,20,total-1}),"choke cadence");
        Check(result.Transitions.Count(x=>x.IsFinal)==1 && result.Transitions.Last().IsFinal,"final update placement");
    }
    private static void Frozen(bool sor,bool coarse)
    {
        var a=Grid(sor,coarse);var t=Meta();var c=GuardedPortBlock.Solve(a);
        var b=DynamicGuardedSolve.Run(a,t,null);CheckSchedule(b,a.Sweeps,coarse);
        Same(c.Pressure,b.Final.Pressure,"frozen final pressure");Same(c.Flow,b.Final.InitialFlow,"frozen final flow");
        Same(c.FinalResidual,b.Windows.Last().Solve.FinalResidual,"frozen residual");
        var frames=b.Windows.SelectMany(w=>w.Solve.Frames).ToArray();
        for(int i=0;i<frames.Length;i++)
        {
            var x=c.Frames[i];var y=frames[i];Same(x.Before,y.Before,"frozen before");Same(x.After,y.After,"frozen block");
            Same(x.Neighbours,y.Neighbours,"frozen neighbours");Same(x.Flow,y.Flow,"frozen flow");
            Check(x.EnergyUpper==y.EnergyUpper,"frozen block energy");
            Check((x.CoarseRows==null)==(y.CoarseRows==null),"frozen coarse presence");
            if(x.CoarseRows!=null){Same(x.CoarseShift,y.CoarseShift,"frozen coarse shift");Same(x.CoarseFlow,y.CoarseFlow,"frozen coarse flow");Check(x.CoarseEnergyUpper==y.CoarseEnergyUpper,"frozen coarse energy");}
        }
        Check(b.FinalEpoch==1 && b.Transitions.All(x=>x.Change==Change.None),"unchanged epoch");
        Console.WriteLine("frozen "+(sor?"SOR24":"Jacobi23")+" coarse="+coarse+" PASS");
    }
    // Exact two-port reference: storage 2, symmetric duct [[1,-1],[-1,1]],
    // shared face x and equal sky beta. For antisymmetric rhs +/-b, pressure
    // is +/-b/(2+beta+2*x+2). The third active row is independent; its
    // weighted Jacobi/SOR store and scheduled coarse store can be computed
    // analytically. No production factor, residual or energy helper is used.
    private static void Dynamic(bool sor,bool coarse)
    {
        var a=Grid(sor,coarse);var t=Meta();var e=new DynamicOperatorEpoch();e.Observe(a,t);var lease=e.Current;
        var p=(float[])a.Pressure.Clone();var f=(double[])a.InitialFlow.Clone();Update retained=null;
        var b=DynamicGuardedSolve.Run(a,t,u=> {
            if(u.CompletedSweeps==4)
            {
                Check(u.PressureAt(6)==.5f,"update pressure reference");
                float df=.5f-1f;u.X[6]=.5f;u.Rhs[6]-=df*(-3.5f);u.Rhs[7]+=df*(-3.5f);
                retained=u;
            }
            else if(u.CompletedSweeps==8)
            {
                Check(u.PressureAt(16)==(sor && !coarse ? .498046875f : .5f),"update after scheduled coarse");
                retained.X[6]=999;retained.Rhs[6]=999;
            }
            if(u.IsFinal){Check(u.PressureAt(6)==.25f,"pre-final pressure reference");u.Beta[6]=u.Beta[7]=3;}
        });
        Untouched(a,t,e,lease,p,f);CheckSchedule(b,a.Sweeps,coarse);
        Check(b.Transitions[0].Change==(Change.Atmosphere|Change.Rhs) && b.Transitions.Last().Change==Change.Atmosphere,"change domains");
        Check(b.Transitions.Skip(1).Take(4).All(x=>x.Change==Change.None),"no-op update");
        Check(b.Transitions.Select(x=>x.AfterEpoch).SequenceEqual(new long[]{2,2,2,2,2,3}) && b.FinalEpoch==3,"epoch sequence");
        float other=0;
        foreach(var w in b.Windows)
        {
            for(int i=0;i<w.Solve.Frames.Count;i++)
            {
                int sweep=w.FirstSweep+i;var frame=w.Solve.Frames[i];
                float x=sweep<=4?1f:.5f,beta=sweep==a.Sweeps?3f:0f,rhs=sweep<=4?3f:1.25f;
                float expected=rhs/(2+beta+2*x+2);
                Check(w.Epoch==(sweep<=4?1:sweep==a.Sweeps?3:2),"frame epoch");
                Check(w.Solve.Rows[0][1]==2+x+beta && w.Solve.Rows[0][2]==rhs,"represented new row");
                Same(frame.After,new double[]{expected,-expected},"exact block reference");
                Same(frame.Flow,new double[]{2*expected,-2*expected},"affine reference");
                Check(frame.EnergyUpper<=0,"guarded block descent");
                other=sor?other+.5f*(.5f-other):.5f;
                if(frame.CoarseRows!=null)
                {
                    Check(frame.CoarseRows.Single(r=>r[0]==16)[11]==other,"coarse pre-store");
                    Check(frame.CoarseRows.Single(r=>r[0]==16)[12]==.5,"coarse reference store");
                    Check(frame.CoarseEnergyUpper<=0,"coarse descent");other=.5f;
                }
            }
            Check(w.Solve.Pressure[16]==other,"independent nonport store");
        }
        Check(b.Final.Pressure[6]==.15625f && b.Final.Pressure[7]==-.15625f,"final pressure on epoch 3");
        Same(b.Final.InitialFlow,new[]{.3125,-.3125},"final exact flow");
        Check(b.Final.X[6]==.5f && b.Final.Rhs[6]==1.25f && b.Final.Beta[6]==3,"final coefficient publication");
        retained.X[6]=0;Check(b.Final.X[6]==.5f,"retained callback alias");
        Console.WriteLine("dynamic "+(sor?"SOR24":"Jacobi23")+" coarse="+coarse+" epochs=3 PASS");
    }
    private static void FaultCase(Fault fault,string reason)
    {
        var a=Grid(true,true);var t=Meta();var e=new DynamicOperatorEpoch();e.Observe(a,t);var lease=e.Current;
        var p=(float[])a.Pressure.Clone();var f=(double[])a.InitialFlow.Clone();
        Reject(()=>DynamicGuardedSolve.Run(a,t,u=>{u.Beta[6]=2;u.Beta[7]=2;},fault),reason);
        Untouched(a,t,e,lease,p,f);Console.WriteLine("fault "+fault+" PASS");
    }
    private static void InvalidUpdate()
    {
        var a=Grid(false,true);var t=Meta();var e=new DynamicOperatorEpoch();e.Observe(a,t);var lease=e.Current;
        var p=(float[])a.Pressure.Clone();var f=(double[])a.InitialFlow.Clone();
        Reject(()=>DynamicGuardedSolve.Run(a,t,u=>u.X[6]=float.NaN),"nonfinite");
        Untouched(a,t,e,lease,p,f);
        Reject(()=>DynamicGuardedSolve.Run(a,t,u=>u.Beta[6]=-1),"invalid atmospheric coefficients");
        Untouched(a,t,e,lease,p,f);
        Reject(()=>DynamicGuardedSolve.Run(a,t,u=>{throw new InvalidOperationException("callback fault");}),"callback fault");
        Untouched(a,t,e,lease,p,f);
        a.F0[0]=.125;Reject(()=>DynamicGuardedSolve.Run(a,t,null),"nonpassive affine source");a.F0[0]=0;
        a.Evaluate=(pressure,flow)=>{};Reject(()=>DynamicGuardedSolve.Run(a,t,null),"Native evaluator not supported");a.Evaluate=null;
        Untouched(a,t,e,lease,p,f);Console.WriteLine("invalid update PASS");
    }
    private static void Weighted(bool coarse)
    {
        var a=Grid(false,coarse);a.JacobiWeight=2f/3f;
        var t=Meta();var e=new DynamicOperatorEpoch();e.Observe(a,t);var lease=e.Current;
        var p=(float[])a.Pressure.Clone();var f=(double[])a.InitialFlow.Clone();
        var b=DynamicGuardedSolve.Run(a,t,u=>{
            if(u.CompletedSweeps==4)u.X[6]=.5f;
            if(u.IsFinal)u.Beta[6]=u.Beta[7]=3f;
        });
        Untouched(a,t,e,lease,p,f);CheckSchedule(b,23,coarse);
        Check(b.Final.JacobiWeight==a.JacobiWeight&&b.FinalEpoch==3,"weighted epoch identity");
        float other=0f;
        foreach(var w in b.Windows)
        {
            foreach(var frame in w.Solve.Frames)
            {
                other=other+a.JacobiWeight*(.5f-other);
                if(frame.CoarseRows!=null)
                {
                    Check(frame.CoarseRows.Single(r=>r[0]==16)[11]==other,"weighted coarse pre-store");
                    other=.5f;
                }
                Check(frame.EnergyUpper<=0,"weighted block energy");
            }
            Check(w.Solve.Pressure[16]==other,"weighted nonport store");
        }
        Check(b.Final.Pressure[6]==.375f&&b.Final.Pressure[7]==-.375f,"undamped exact port block");
        Console.WriteLine("weighted Jacobi23 coarse="+coarse+" PASS");
    }
    private static void WeightIdentity()
    {
        var a=Grid(false,false);var t=Meta();var e=new DynamicOperatorEpoch();e.Observe(a,t);var lease=e.Current;
        a.JacobiWeight=2f/3f;
        Reject(()=>e.RequireCurrent(lease,a,t),"unobserved operator change");
        Check(e.Observe(a,t)==Change.Relaxation,"weight change domain");
        lease=e.Current;
        foreach(float v in new[]{0f,-1f,1.01f,float.NaN,float.PositiveInfinity})
        {
            a.JacobiWeight=v;
            Reject(()=>e.Observe(a,t),"invalid Jacobi weight");
            Reject(()=>GuardedPortBlock.Solve(a),"invalid Jacobi weight");
        }
        a.JacobiWeight=2f/3f;e.RequireCurrent(lease,a,t);
        var sor=Grid(true,false);sor.JacobiWeight=a.JacobiWeight;
        Reject(()=>DynamicGuardedSolve.Run(sor,t,null),"invalid Jacobi weight");
        Console.WriteLine("Jacobi weight identity/rejection PASS");
    }
    public static void Main()
    {
        int count=0;
        foreach(bool sor in new[]{false,true})foreach(bool coarse in new[]{false,true}){Frozen(sor,coarse);count++;Dynamic(sor,coarse);count++;}
        FaultCase(Fault.AfterUpdate,"injected after update");count++;
        FaultCase(Fault.AfterWindow,"injected after window");count++;
        FaultCase(Fault.BeforeReturn,"injected before return");count++;
        InvalidUpdate();count++;
        Weighted(false);count++;Weighted(true);count++;
        WeightIdentity();count++;
        Console.WriteLine(count+"/15 B03a dynamic schedule cases passed");
    }
}
