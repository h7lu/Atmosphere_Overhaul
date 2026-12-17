using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;

// These are managed-core tests, not a substitute for executing the adapter in RimWorld.
internal static class Cases
{
    private static void Check(bool ok,string msg) { if(!ok)throw new Exception(msg); }
    private static GuardedPortBlock.Input Grid(bool sor, bool duplicate=false)
    {
        const int w=5, h=5, n=w*h;
        var a=new GuardedPortBlock.Input { Width=w,Height=h,Sweeps=sor?24:23,
            Pressure=new float[n],Mask=new float[n],Alpha=new float[n],Beta=new float[n],
            Pn=new float[n],Rhs=new float[n],X=new float[n],Z=new float[n],Omega=sor?new float[n]:null,
            Ports=duplicate?new[]{7,7,8}:new[]{7,8},PaPerUnit=12,FPerQ=1 };
        for(int z=1;z<h-1;z++)for(int x=1;x<w-1;x++)
        {
            int c=z*w+x; a.Mask[c]=a.Alpha[c]=1f; if(a.Omega!=null)a.Omega[c]=1.4f;
            if(x<w-2)a.X[c]=1; if(z<h-2)a.Z[c]=1;
        }
        a.Beta[13]=.5f;
        a.Pressure[7]=.25f;a.Pressure[8]=-.25f;a.Pressure[12]=.125f;
        a.Y=duplicate?new double[,]{{64,-32,-32},{-32,64,-32},{-32,-32,64}}:new double[,]{{128,-128},{-128,128}};
        a.F0=new double[a.Ports.Length];a.InitialFlow=new double[a.Ports.Length];
        for(int g=0;g<a.Ports.Length;g++)for(int j=0;j<a.Ports.Length;j++)a.InitialFlow[g]+=a.Y[g,j]*a.Pressure[a.Ports[j]];
        return a;
    }
    private static void Accepted(bool sor,bool duplicate=false)
    {
        var a=Grid(sor,duplicate);var p=(float[])a.Pressure.Clone();var f=(double[])a.InitialFlow.Clone();
        var v=GuardedPortBlock.Solve(a);
        Check(v.Cells.SequenceEqual(new[]{7,8}),"unique adjacent port cells");
        Check(v.Frames.Count==a.Sweeps&&v.Frames.All(k=>k.EnergyUpper<=0&&k.MaxPressurePa<=GuardedPortBlock.MaxPa&&k.MaxFlowQ<=GuardedPortBlock.MaxQ),"per-stage guards");
        Check(v.Frames.Any(k=>k.EnergyUpper<0),"actual stored descent");
        Check(v.Pressure.Max(x=>Math.Abs(x))<p.Max(x=>Math.Abs(x)),"bounded manufactured solution improves");
        for(int g=0;g<a.Ports.Length;g++) { double exact=0;for(int j=0;j<a.Ports.Length;j++)exact+=a.Y[g,j]*v.Pressure[a.Ports[j]];Check(v.Flow[g]==exact,"exact final flow"); }
        Check(a.Pressure.SequenceEqual(p)&&a.InitialFlow.SequenceEqual(f),"detached native input contract");
    }
    private static void Reject(Action<GuardedPortBlock.Input> alter,string reason,int fault=0)
    {
        var a=Grid(true);alter(a);var p=(float[])a.Pressure.Clone();var f=(double[])a.InitialFlow.Clone();
        try { GuardedPortBlock.Solve(a,fault);throw new Exception("invalid input accepted: "+reason); }
        catch(InvalidOperationException ex) { Check(ex.Message.Contains(reason),"unexpected rejection: "+ex.Message); }
        Check(a.Pressure.SequenceEqual(p)&&a.InitialFlow.SequenceEqual(f),"rejection altered caller state");
    }
    private static void FourPortCombined()
    {
        var a=Grid(false);a.Sweeps=1;a.Ports=new[]{7,8,12,13};a.Y=new double[4,4];
        a.F0=new double[4];a.InitialFlow=new double[4];a.CertifyCombinedDominance=true;
        for(int i=0;i<4;i++)for(int j=0;j<4;j++)a.Y[i,j]=i==j?95.999999999: -32;
        for(int g=0;g<4;g++)for(int j=0;j<4;j++)a.InitialFlow[g]+=a.Y[g,j]*a.Pressure[a.Ports[j]];
        var v=GuardedPortBlock.Solve(a);
        Check(v.Cells.Length==4&&v.Frames.Count==1&&v.Frames[0].EnergyUpper<=0,"four-port combined SPD");
        Check(v.InitialResidual.Length==3&&v.FinalResidual.Length==3,"whole-row residual diagnostics");
    }
    private static void CoarseCadence()
    {
        var a=Grid(false);
        Array.Clear(a.Pressure,0,a.Pressure.Length);Array.Clear(a.InitialFlow,0,a.InitialFlow.Length);
        a.CoarseGroups=new[]{new[]{7,8,12},new[]{13}};
        var result=GuardedPortBlock.Solve(a);
        Check(result.Frames.Select((f,i)=>f.CoarseRows==null?0:i+1).Where(i=>i!=0).SequenceEqual(new[]{8,16,23}),"coarse cadence");
        Check(result.Frames.Where(f=>f.CoarseRows!=null).All(f=>f.CoarseEnergyUpper<=0),"coarse energy");
        Check(result.Flow.SequenceEqual(result.Frames.Last().CoarseFlow),"final flow after coarse");
    }
    private static void CoarseNonzero()
    {
        var a=Grid(false);a.Sweeps=1;a.CoarseGroups=new[]{new[]{7,8,12},new[]{13}};
        var p=(float[])a.Pressure.Clone();var f=(double[])a.InitialFlow.Clone();
        var result=GuardedPortBlock.Solve(a);
        Check(result.Frames[0].CoarseRows.Length==4&&result.Frames[0].CoarseEnergyUpper<0,"nonzero stored coarse descent");
        Check(a.Pressure.SequenceEqual(p)&&a.InitialFlow.SequenceEqual(f),"coarse scratch ownership");
    }
    // C closure: assemble the FULL nine-row system independently of the
    // production block assembly/factorization, then solve it by pivoted elimination.
    private static double[] DenseReference(double[,] matrix,double[] rhs)
    {
        var m=(double[,])matrix.Clone();var b=(double[])rhs.Clone();int n=b.Length;
        for(int k=0;k<n;k++)
        {
            int pivot=k;for(int i=k+1;i<n;i++)if(Math.Abs(m[i,k])>Math.Abs(m[pivot,k]))pivot=i;
            Check(Math.Abs(m[pivot,k])>1e-10,"reference singular");
            for(int j=k;j<n;j++){double t=m[k,j];m[k,j]=m[pivot,j];m[pivot,j]=t;}
            double r=b[k];b[k]=b[pivot];b[pivot]=r;
            for(int i=k+1;i<n;i++){double q=m[i,k]/m[k,k];for(int j=k;j<n;j++)m[i,j]-=q*m[k,j];b[i]-=q*b[k];}
        }
        for(int i=n-1;i>=0;i--){for(int j=i+1;j<n;j++)b[i]-=m[i,j]*b[j];b[i]/=m[i,i];}
        return b;
    }
    private static double ReferenceEnergy(double[,] b,double[] p,double[] exact)
    {
        double e=0;for(int i=0;i<p.Length;i++)for(int j=0;j<p.Length;j++)e+=(p[i]-exact[i])*b[i,j]*(p[j]-exact[j]);return e;
    }
    private static void ClosureReference(bool sor,int variant)
    {
        // Exactly represented dyadic coefficients; nonzero signed sources;
        // no coarse basis whatsoever. A reservoir-like one-port diagonal and
        // sky-like beta are manufactured coefficients, not native sky integration.
        var a=Grid(sor);int[] cells={6,7,8,11,12,13,16,17,18};
        Array.Clear(a.Pressure,0,a.Pressure.Length);Array.Clear(a.Beta,0,a.Beta.Length);
        for(int i=0;i<cells.Length;i++)
        {
            int c=cells[i];a.Alpha[c]=.25f;a.Pressure[c]=(i%3-1)*.0625f+(i/3)*.03125f;
            if(sor)a.Omega[c]=1.25f;
        }
        a.Rhs[12]=.03125f;a.Rhs[18]=-.015625f;
        if(variant==0){a.Ports=new[]{7};a.Y=new double[,]{{.75}};a.Beta[13]=.5f;}
        else if(variant==1){a.Ports=new[]{7,8};a.Y=new double[,]{{128,-128},{-128,128}};}
        else if(variant==2){a.Ports=new[]{7,7,8};a.Y=new double[,]{{64,-32,-32},{-32,64,-32},{-32,-32,64}};}
        else {a.Ports=new[]{6,8,16,18};a.Y=new double[,]{{96,-96,0,0},{-96,96,0,0},{0,0,64,-64},{0,0,-64,64}};a.Beta[13]=.5f;}
        a.F0=new double[a.Ports.Length];a.InitialFlow=new double[a.Ports.Length];
        for(int i=0;i<a.Ports.Length;i++)for(int j=0;j<a.Ports.Length;j++)a.InitialFlow[i]+=a.Y[i,j]*a.Pressure[a.Ports[j]];
        a.CoarseGroups=null;
        int n=cells.Length;var b=new double[n,n];var rhs=new double[n];
        for(int i=0;i<n;i++)
        {
            b[i,i]+=a.Alpha[cells[i]]+a.Beta[cells[i]];rhs[i]=a.Rhs[cells[i]];
            for(int j=i+1;j<n;j++)
            {
                int c=cells[i],d=cells[j];
                double w=d==c+1&&d/5==c/5?a.X[c]:d==c+5?a.Z[c]:0;
                b[i,i]+=w;b[j,j]+=w;b[i,j]-=w;b[j,i]-=w;
            }
        }
        for(int i=0;i<a.Ports.Length;i++)for(int j=0;j<a.Ports.Length;j++)b[Array.IndexOf(cells,a.Ports[i]),Array.IndexOf(cells,a.Ports[j])]+=a.Y[i,j];
        var exact=DenseReference(b,rhs);
        for(int i=0;i<n;i++){double r=-rhs[i];for(int j=0;j<n;j++)r+=b[i,j]*exact[j];Check(Math.Abs(r)<=1e-10,"reference backward residual");}
        var initial=cells.Select(c=>(double)a.Pressure[c]).ToArray();
        var old=(float[])a.Pressure.Clone();var oldFlow=(double[])a.InitialFlow.Clone();
        var result=GuardedPortBlock.Solve(a);
        var final=cells.Select(c=>(double)result.Pressure[c]).ToArray();
        double e0=ReferenceEnergy(b,initial,exact),e1=ReferenceEnergy(b,final,exact),error=0,residual=0;
        for(int i=0;i<n;i++)
        {
            error=Math.Max(error,Math.Abs(final[i]-exact[i]));
            double r=-rhs[i];for(int j=0;j<n;j++)r+=b[i,j]*final[j];
            residual=Math.Max(residual,Math.Abs(r));
        }
        Check(e0>0&&e1>=0&&e1/e0<=.01,"full reference energy error ratio");
        Check(error<=.005&&residual<=.005,"full reference pressure/residual error");
        Check(result.Frames.Count==a.Sweeps&&result.Frames.All(f=>f.CoarseRows==null&&f.EnergyUpper<=0&&f.MaxPressurePa<=a.PressureLimitPa&&f.MaxFlowQ<=a.FlowLimitQ),"no-coarse bounds and descent");
        for(int g=0;g<a.Ports.Length;g++)
        {
            double q=0;for(int h=0;h<a.Ports.Length;h++)q+=a.Y[g,h]*result.Pressure[a.Ports[h]];
            Check(result.Flow[g]==q,"no-coarse final affine recording");
        }
        Check(a.Pressure.SequenceEqual(old)&&a.InitialFlow.SequenceEqual(oldFlow),"no-coarse detached state");
        Console.WriteLine("C closure variant="+variant+" solver="+(sor?"SOR24":"Jacobi23")+" energyRatio="+(e1/e0).ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" maxError="+error.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" residual="+residual.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
    }
    public static int Main()
    {
        Action[] tests={
            ()=>ClosureReference(false,0),()=>ClosureReference(true,0),
            ()=>ClosureReference(false,1),()=>ClosureReference(true,1),
            ()=>ClosureReference(false,2),()=>ClosureReference(true,2),
            ()=>ClosureReference(false,3),()=>ClosureReference(true,3),
            ()=>Accepted(true),()=>Accepted(false),()=>Accepted(true,true),()=>Accepted(false,true),()=>FourPortCombined(),()=>CoarseCadence(),()=>CoarseNonzero(),
            ()=>Reject(a=>a.CoarseGroups=new[]{new[]{7},new[]{7}},"invalid coarse membership"),
            ()=>Reject(a=>{a.CertifyCombinedDominance=true;a.Y[0,0]=0;},"combined operator"),
            ()=>Reject(a=>a.PressureLimitPa=1,"pressure envelope"),
            ()=>Reject(a=>a.FlowLimitQ=1,"working flow envelope"),
            ()=>Reject(a=>a.Y[0,1]=-127,"asymmetric"),
            ()=>Reject(a=>a.Y[0,0]=0,"PSD"),
            ()=>Reject(a=>a.Pressure[7]=float.NaN,"initial field"),
            ()=>Reject(a=>a.Pressure[7]=1000,"pressure envelope"),
            ()=>Reject(a=>a.FPerQ=.001,"working flow envelope"),
            ()=>Reject(a=>a.InitialFlow[0]+=1,"initial native flow mismatch"),
            ()=>Reject(a=>a.Omega[7]=2,"invalid omega"),
            ()=>Reject(a=>{},"injected rejection after scratch sweep",2),
            ()=>Reject(a=>a.Ports=Array.Empty<int>(),"port/sweep bounds"),
            ()=>Reject(a=>a.Evaluate=(p,f)=>{f[0]=0;f[1]=0;},"native affine disagreement")
        };
        int passed=0;for(int i=0;i<tests.Length;i++)try {tests[i]();passed++;Console.WriteLine("PASS "+(i+1));}
        catch(Exception ex){Console.Error.WriteLine("FAIL "+(i+1)+": "+ex);}
        Console.WriteLine(passed+"/"+tests.Length+" managed guarded-port cases passed");return passed==tests.Length?0:1;
    }
}
