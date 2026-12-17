using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using Input = AtmosphereOverhaul.Simulation.GuardedPortBlock.Input;
using Response = AtmosphereOverhaul.Simulation.DuctPreparationIdentity.Response;
using Fault = AtmosphereOverhaul.Simulation.DynamicGuardedSolve.Fault;

internal static partial class Cases
{
    // Actual B04d-control-v1 response, synthetic atmospheric rows. See 54 doc
    // for run ID / solve. Deliberately do not reproduce the old native A.
    private static Response ObservedSkew()=>new Response {
        AirStamp=2,PortIds=new[]{10,11,12,13},PortCells=new[]{6,7,8,11},
        Components=new[]{0,0,0,0},Open=new[]{true,true,true,true},
        Order=new[]{0,1,2,3},Counts=new[]{4},Starts=new[]{0},Offsets=new[]{0},
        Y=new double[]{0.12762218320416766d,-0.0018157933124098749d,-0.0629031949458789d,-0.0629031949458789d,-0.0018157933124098742d,0.005447379937229592d,-0.0018157933124098742d,-0.0018157933124098742d,-0.0629031949458789d,-0.0018157933124098749d,0.12762218320416766d,-0.0629031949458789d,-0.0629031949458789d,-0.0018157933124098749d,-0.0629031949458789d,0.12762218320416766d},F0=new double[]{0.04154302912131251d,-0.12413609773473282d,0.04157026817553274d,0.04102280043788756d},PaPerUnit=12,FPerQ=.101325
    };
    private static void RawReference(Input a,Response s,float[] p)
    {
        var b=Matrix(a,s);var r=Residual(a,s,b,new double[4]);var expected=Dense(b,r);
        for(int i=0;i<4;i++)Check(Math.Abs(expected[i]-p[Cells[i]])<=2e-6*Math.Max(1,Math.Abs(expected[i])),"raw dense reference");
    }
    private static void CheckSkewFrame(GuardedPortBlock.Frame f)
    {
        Check(f.ResidualGuardUsed&&double.IsNaN(f.EnergyUpper)&&f.BlockResidualAfter<=f.BlockResidualLimit,"raw block screen");
        if(f.CoarseRows!=null)Check(double.IsNaN(f.CoarseEnergyUpper)&&f.CoarseResidualAfter<=f.CoarseResidualLimit,"raw coarse screen");
    }
    private static void ObservedWindows(bool sor,bool coarse)
    {
        var s=ObservedSkew();var layout=AffinePortLayout.Build(s,25);var a=Grid(s,layout,sor);
        a.Sweeps=sor?24:23;a.JacobiWeight=sor?1f:2f/3f;
        a.CoarseGroups=coarse?new[]{new[]{6,7},new[]{8,11}}:null;
        a.Ports=null;a.Y=null;a.F0=null;a.InitialFlow=null;
        var prep=new Preparation(s);var raw=(double[])s.Y.Clone();var old=(float[])a.Pressure.Clone();var model=Grid(s,layout,sor);
        int updates=0;
        var result=prep.Run(a,u=>{
            updates++; model.X[6]=updates%2==1?.5f:1f;model.Beta[8]=updates*.125f;model.Rhs[6]=3.125f+updates*.25f;
            Array.Copy(model.X,u.X,25);Array.Copy(model.Beta,u.Beta,25);Array.Copy(model.Rhs,u.Rhs,25);
        });
        Check(updates==6&&result.Solve.Windows.Count==7&&result.Solve.FinalEpoch==7,"window schedule");
        int done=0,corrections=0;
        foreach(var window in result.Solve.Windows)foreach(var frame in window.Solve.Frames)
        {
            done++;CheckSkewFrame(frame);if(frame.CoarseRows!=null){corrections++;Check(done==8||done==16||done==a.Sweeps,"coarse cadence");}
        }
        Check(done==a.Sweeps&&corrections==(coarse?3:0),"sweep count");
        RawReference(model,s,result.Solve.Final.Pressure);
        Check(result.FullFlow.SequenceEqual(NativeFlows(s,result.Solve.Final.Pressure)),"exact full flow");
        Check(s.Y.SequenceEqual(raw)&&a.Pressure.SequenceEqual(old),"detached raw response");prep.Consume();
    }
    private static void SkewDuplicate()
    {
        var s=Fixture();s.Y[2]=BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(-1d)+3);
        var l=AffinePortLayout.Build(s,25);var a=Grid(s,l,true);
        a.CoarseGroups=new[]{new[]{6,11},new[]{7,8}};var y=(double[,])a.Y.Clone();
        var v=GuardedPortBlock.SolveAffine(a);CheckSkewFrame(v.Frames.Single());
        Check(v.Cells.SequenceEqual(new[]{6,7,8})&&l.ExpandFlows(v.Flow).SequenceEqual(NativeFlows(s,v.Pressure)),"duplicate and closed port order");
        Check(a.Y.Cast<double>().SequenceEqual(y.Cast<double>()),"raw Y changed");
    }
    private static void SkewRejections()
    {
        var s=ObservedSkew();var l=AffinePortLayout.Build(s,25);var a=Grid(s,l);
        var y=a.Y[1,0];a.Y[0,1]=BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(y)+5);
        Reject(()=>GuardedPortBlock.SolveAffine(a),"asymmetric");
        a.Y[0,1]=0;Reject(()=>GuardedPortBlock.SolveAffine(a),"asymmetric");
        a.Y[0,1]=Math.Abs(y);Reject(()=>GuardedPortBlock.SolveAffine(a),"asymmetric");
        a.Y[0,1]=BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(y)+4);
        GuardedPortBlock.SolveAffine(a); // exact trial boundary
        Array.Clear(a.F0,0,a.F0.Length);Array.Clear(a.InitialFlow,0,a.InitialFlow.Length);
        Reject(()=>GuardedPortBlock.Solve(a),"asymmetric");
        // Native evaluator discrepancy small enough for the old absolute
        // agreement tolerance, but it must not create a spurious correction
        // when the raw local equation is already exactly at zero.
        var bad=Grid(s,l);Array.Clear(bad.F0,0,bad.F0.Length);Array.Clear(bad.Rhs,0,bad.Rhs.Length);
        bad.InitialFlow=new double[4];bad.InitialFlow[0]=5e-13;
        bad.Evaluate=(p,f)=>{
            for(int i=0;i<f.Length;i++){f[i]=bad.F0[i];for(int j=0;j<f.Length;j++)f[i]+=bad.Y[i,j]*p[bad.Ports[j]];}
            f[0]+=5e-13;
        };
        Reject(()=>GuardedPortBlock.SolveAffine(bad),"stored raw local residual did not contract");
        Check(bad.Pressure.All(p=>p==0),"residual rejection changed caller pressure");
        var prep=new Preparation(s);a=Grid(s,l,true);a.Sweeps=24;a.Ports=null;a.Y=null;a.F0=null;a.InitialFlow=null;
        var old=(float[])a.Pressure.Clone();Reject(()=>prep.Run(a,null,null,Fault.AfterWindow),"injected");
        Check(a.Pressure.SequenceEqual(old),"failed scratch changed pressure");prep.Owner.Reject(prep.Lease);
    }
    // Two isolated atmospheric cells have a continuous constant correction
    // of 2^-23. Float32 stores move only the 1.0 cell; the 2.0 cell is at
    // a tie rounded to even. With face=1 and alpha=2^-10 the actual stored
    // energy increases. The affine trial must be discarded; passive still fails.
    private static void CoarseStoreSkip()
    {
        var a=new Input {Width=5,Height=5,Sweeps=1,Pressure=new float[25],Mask=new float[25],
            Alpha=new float[25],Beta=new float[25],Pn=new float[25],Rhs=new float[25],X=new float[25],Z=new float[25],Omega=new float[25],
            Ports=new[]{18},Y=new double[1,1],F0=new double[1],InitialFlow=new double[1],PaPerUnit=1,FPerQ=1,CertifyCombinedDominance=true};
        foreach(int c in new[]{6,7,18}) { a.Mask[c]=1; a.Alpha[c]=1f/1024f; a.Omega[c]=1f/1024f; }
        a.X[6]=1; a.Pressure[6]=1; a.Pressure[7]=2;
        a.Pn[6]=1f+1f/4194304f; a.Pn[7]=2; a.Rhs[6]=-1; a.Rhs[7]=1;
        var fine=GuardedPortBlock.SolveAffine(a);
        a.CoarseGroups=new[]{new[]{6,7}};
        Reject(()=>GuardedPortBlock.Solve(a),"uncertified stored coarse energy");
        var v=GuardedPortBlock.SolveAffine(a);var f=v.Frames.Single();
        Check(f.CoarseSkippedEnergy && f.CoarseSkippedEnergyUpper>0 && double.IsNaN(f.CoarseEnergyUpper),"explicit rejected coarse trial");
        Check(f.CoarseRows.Length==2 && f.CoarseRows.All(r=>r[11]==r[12]) && f.CoarseShift.All(x=>x==0),"discarded store");
        Check(v.Pressure.SequenceEqual(fine.Pressure) && v.Flow.SequenceEqual(fine.Flow) && f.Flow.SequenceEqual(f.CoarseFlow),"exact fine-only result");
        Check(a.Pressure[6]==1f&&a.Pressure[7]==2f,"caller pressure unchanged");
        // Rejection is not a way around the pressure envelope. The rejected
        // 1.0-cell trial is below 2 Pa; make the 2.0-cell initial state invalid.
        a.PressureLimitPa=1.99;Reject(()=>GuardedPortBlock.SolveAffine(a),"pressure envelope");
        // Isolate the rejected trial: the fine state is inside the bound,
        // the rounded positive-energy coarse proposal moves cell 6 above it.
        float ulp=1f/8388608f;
        a.Pressure[6]=1f+ulp; a.Pressure[7]=1f;
        a.Pn[6]=1f+2*ulp; a.Pn[7]=1f; a.Rhs[6]=-ulp; a.Rhs[7]=ulp;
        a.PressureLimitPa=1f+ulp; a.CoarseGroups=null;
        var boundedFine=GuardedPortBlock.SolveAffine(a);
        Check(boundedFine.Pressure.SequenceEqual(a.Pressure),"fine-only pressure unchanged in trial test");
        a.CoarseGroups=new[]{new[]{6,7}};
        a.PressureLimitPa=2; var discarded=GuardedPortBlock.SolveAffine(a);
        Check(discarded.Frames.Single().CoarseSkippedEnergy,"trial-only positive energy discard");
        a.PressureLimitPa=1f+ulp;
        Reject(()=>GuardedPortBlock.SolveAffine(a),"pressure envelope");
        Console.WriteLine("PR4 trial-only coarse pressure envelope PASS");
    }
    private static void SkewCases()
    {
        ObservedWindows(true,false);ObservedWindows(true,true);Console.WriteLine("K01 PASS");
        ObservedWindows(false,false);ObservedWindows(false,true);Console.WriteLine("K02 PASS");
        SkewDuplicate();Console.WriteLine("K03 PASS");
        SkewRejections();Console.WriteLine("K04 PASS");
        Console.WriteLine("4/4 B04d bounded skew cases passed");
        CoarseStoreSkip();Console.WriteLine("1/1 B04d coarse store skip cases passed");
    }
}
