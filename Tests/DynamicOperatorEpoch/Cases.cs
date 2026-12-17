using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using Change = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Change;
using Input = AtmosphereOverhaul.Simulation.GuardedPortBlock.Input;
using Topology = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Topology;

// only: independent dense checks against source-linked frozen C solves
// on either side of a synthetic update. Not a native dynamic scheduler test.
internal static class Cases
{
    private static readonly int[] Active = {6,7,8,11,12,13,16,17,18};
    private static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains(reason), ex.Message); return; }
        throw new Exception("unexpected acceptance: " + reason);
    }
    private static Input Grid(bool sor)
    {
        var a = new Input { Width=5, Height=5, Sweeps=1, Pressure=new float[25], Mask=new float[25],
            Alpha=new float[25], Beta=new float[25], Pn=new float[25], Rhs=new float[25], X=new float[25], Z=new float[25],
            Omega=sor?new float[25]:null, Ports=new[]{7,7,8,16,18}, Y=new double[5,5], F0=new double[5],
            PaPerUnit=12, FPerQ=1, CoarseGroups=new[]{new[]{6,7,11,12,16,17},new[]{8,13,18}} };
        foreach(int c in Active)
        {
            a.Mask[c]=1; a.Alpha[c]=.5f; a.Pn[c]=(c%3-1)*.125f; a.Rhs[c]=(c%4-2)*.0625f;
            a.Pressure[c]=(c%5-2)*.125f;
            if(a.Omega!=null)a.Omega[c]=1.25f;
            if(c%5<3)a.X[c]=1;
            if(c/5<3)a.Z[c]=1;
        }
        // Fixed boundary face contributes to diagonal, not an active column.
        a.X[5]=.5f;
        // Two independent networks; first has duplicate grille cells.
        for(int i=0;i<3;i++)for(int j=0;j<3;j++)a.Y[i,j]=i==j?8:-4;
        a.Y[3,3]=a.Y[4,4]=2; a.Y[3,4]=a.Y[4,3]=-2;
        RefreshFlow(a); return a;
    }
    private static Topology Metadata() => new Topology { AirStamp=3,DuctPrepareSerial=5,
        GrilleComponents=new[]{0,0,0,1,1},GrilleOpen=new[]{true,true,true,true,true} };
    private static void RefreshFlow(Input a) => a.InitialFlow=Flow(a,a.Pressure);
    private static double[] Flow(Input a,float[] p)
    {
        var result=(double[])a.F0.Clone();
        for(int i=0;i<result.Length;i++)for(int j=0;j<result.Length;j++)result[i]+=a.Y[i,j]*p[a.Ports[j]];
        return result;
    }
    // Independent global dense assembly, atmospheric edges inserted once;
    // the diagonal must still be the actual left-associated float32 row sum.
    private static double[,] Matrix(Input a)
    {
        var b=new double[9,9];
        for(int i=0;i<9;i++)
        {
            int c=Active[i]; float d=a.X[c-1];d+=a.X[c];d+=a.Z[c-5];d+=a.Z[c];d+=a.Alpha[c];d+=a.Beta[c];b[i,i]=d;
            foreach(int offset in new[]{1,5})
            {
                int j=Array.IndexOf(Active,c+offset);if(j<0)continue;
                double face=offset==1?a.X[c]:a.Z[c];b[i,j]-=face;b[j,i]-=face;
            }
        }
        for(int g=0;g<a.Ports.Length;g++)for(int h=0;h<a.Ports.Length;h++)
            b[Array.IndexOf(Active,a.Ports[g]),Array.IndexOf(Active,a.Ports[h])]+=a.Y[g,h];
        return b;
    }
    private static double[] Residual(Input a,double[,] b,double[] p)
    {
        var r=Active.Select(c=>(double)a.Rhs[c]+(double)a.Alpha[c]*a.Pn[c]).ToArray();
        for(int g=0;g<a.Ports.Length;g++)r[Array.IndexOf(Active,a.Ports[g])]-=a.F0[g];
        for(int i=0;i<9;i++)for(int j=0;j<9;j++)r[i]-=b[i,j]*p[j];
        return r;
    }
    private static double[] DenseSolve(double[,] b,double[] r)
    {
        b=(double[,])b.Clone();r=(double[])r.Clone();int n=r.Length;
        for(int k=0;k<n;k++)
        {
            int pivot=k;for(int i=k+1;i<n;i++)if(Math.Abs(b[i,k])>Math.Abs(b[pivot,k]))pivot=i;
            Check(Math.Abs(b[pivot,k])>1e-12,"reference singular");
            for(int j=k;j<n;j++){double temp=b[k,j];b[k,j]=b[pivot,j];b[pivot,j]=temp;}
            {double temp=r[k];r[k]=r[pivot];r[pivot]=temp;}
            for(int i=k+1;i<n;i++){double m=b[i,k]/b[k,k];for(int j=k;j<n;j++)b[i,j]-=m*b[k,j];r[i]-=m*r[k];}
        }
        for(int i=n-1;i>=0;i--){for(int j=i+1;j<n;j++)r[i]-=b[i,j]*r[j];r[i]/=b[i,i];}return r;
    }
    private static void Near(double actual,double expected,string reason)
    {
        Check(!double.IsNaN(actual)&&!double.IsInfinity(actual)&&Math.Abs(actual-expected)<=1e-10*Math.Max(1,Math.Abs(expected)),reason+": "+actual+" / "+expected);
    }
    private static GuardedPortBlock.Result VerifySolve(Input a)
    {
        var before=(float[])a.Pressure.Clone();var oldFlow=(double[])a.InitialFlow.Clone();
        var v=GuardedPortBlock.Solve(a);var f=v.Frames.Single();var b=Matrix(a);
        Check(f.CoarseRows.Length==9 && f.EnergyUpper<=0 && f.CoarseEnergyUpper<=0,"guard/coverage");
        // Coarse rows cover every active cell. Their before-pressure is the
        // post-block field; replace port cells with pre-block stores for B_PP.
        var p=new double[9];foreach(var row in f.CoarseRows)p[Array.IndexOf(Active,(int)row[0])]=row[11];
        int[] ports=v.Cells.Select(c=>Array.IndexOf(Active,c)).ToArray();
        for(int i=0;i<ports.Length;i++)p[ports[i]]=f.Before[i];
        var r=Residual(a,b,p);var block=new double[ports.Length,ports.Length];
        for(int i=0;i<ports.Length;i++)for(int j=0;j<ports.Length;j++)block[i,j]=b[ports[i],ports[j]];
        var shift=DenseSolve(block,ports.Select(i=>r[i]).ToArray());
        for(int i=0;i<ports.Length;i++)
        {
            Check(f.After[i]==(float)(p[ports[i]]+shift[i]),"rounded block reference");
            p[ports[i]]=f.After[i];
        }
        r=Residual(a,b,p);var groups=a.CoarseGroups.Select(g=>g.Select(c=>Array.IndexOf(Active,c)).ToArray()).ToArray();
        var coarse=new double[groups.Length,groups.Length];var projected=new double[groups.Length];
        for(int g=0;g<groups.Length;g++)foreach(int i in groups[g])
        {
            projected[g]+=r[i];for(int h=0;h<groups.Length;h++)foreach(int j in groups[h])coarse[g,h]+=b[i,j];
        }
        var ds=DenseSolve(coarse,projected);
        for(int g=0;g<groups.Length;g++)
        {
            Near(f.CoarseShift[g],ds[g],"coarse reference shift");
            foreach(int i in groups[g])Check(v.Pressure[Active[i]]==(float)(p[i]+ds[g]),"rounded coarse reference");
        }
        Check(v.Flow.SequenceEqual(Flow(a,v.Pressure)),"exact final flow");
        Check(a.Pressure.SequenceEqual(before)&&a.InitialFlow.SequenceEqual(oldFlow),"detached solve");
        return v;
    }
    private static void Transition(bool sor,bool sky)
    {
        var a=Grid(sor);var t=Metadata();var e=new DynamicOperatorEpoch();
        Check(e.Observe(a,t)==Change.Initial,"initial epoch");var first=e.Current;
        var v=VerifySolve(a);a.Pressure=v.Pressure;RefreshFlow(a);
        Check(e.Observe(a,t)==Change.None&&ReferenceEquals(first,e.Current),"pressure alone is not an epoch");
        var oldMatrix=Matrix(a);var p=Active.Select(c=>(double)a.Pressure[c]).ToArray();var oldResidual=Residual(a,oldMatrix,p);
        if(sky)a.Beta[7]=.375f;
        else
        {
            // Existing UpdateChoke convention: df=b*(next-old), then +/- df*ubar/h.
            const float basis=1,old=1,next=.25f,ubar=.5f,h=1;
            float df=basis*(next-old);a.X[7]=basis*next;a.Rhs[7]-=df*ubar/h;a.Rhs[8]+=df*ubar/h;
            Check(a.Rhs[7]+a.Rhs[8]==-.0625f,"signed face RHS exchange");
        }
        Reject(()=>e.RequireCurrent(first,a,t),"unobserved operator change");
        Check(e.Observe(a,t)==(sky?Change.Atmosphere:Change.Atmosphere|Change.Rhs),"transition flags");
        Check(e.Current.Version==2,"increment once");Reject(()=>e.RequireCurrent(first,a,t),"stale lease");
        e.RequireCurrent(e.Current,a,t);
        var newMatrix=Matrix(a);var newResidual=Residual(a,newMatrix,p);
        Check(!oldResidual.SequenceEqual(newResidual),"transition must change residual at held pressure");
        Check(!oldMatrix.Cast<double>().SequenceEqual(newMatrix.Cast<double>()),"transition must change matrix");
        var correct=DenseSolve(newMatrix,newResidual);var stale=DenseSolve(oldMatrix,newResidual);
        Check(correct.Zip(stale,(x,y)=>Math.Abs(x-y)).Max()>1e-6,"stale matrix negative control");
        // A final update without a following sweep still invalidates the old lease;
        // the native final scheduling policy is deliberately not implemented here.
        VerifySolve(a); // final update is captured and solved with NEW coefficients; no native cadence claim.
        Console.WriteLine("transition "+(sor?"SOR":"Jacobi")+" "+(sky?"sky":"face/RHS")+" epoch="+e.Current.Version);
    }
    private static void StampAndResponse()
    {
        var a=Grid(false);var t=Metadata();var e=new DynamicOperatorEpoch();e.Observe(a,t);
        var first=e.Current;t.AirStamp++;Check(e.Observe(a,t)==Change.Topology,"air stamp");
        t.DuctPrepareSerial++;Check(e.Observe(a,t)==Change.Topology,"reprepare with unchanged topology");
        t.GrilleOpen[0]=false;Check(e.Observe(a,t)==Change.Topology,"closed grille");
        t.GrilleComponents[0]=-1;Check(e.Observe(a,t)==Change.Topology,"component map");
        a.Y[0,0]+=1;Check(e.Observe(a,t)==Change.Response,"Y change");
        a.F0[0]=.125;Check(e.Observe(a,t)==Change.Response,"affine offset captured, not certified");
        a.CoarseGroups[0][0]=6;Check(e.Observe(a,t)==Change.None,"unchanged support");
        a.CoarseGroups=null;Check(e.Observe(a,t)==Change.Support,"empty support valid as epoch");
        a.Ports[0]=8;Check(e.Observe(a,t)==Change.Response,"port remapping");
        a.Omega=new float[25];Check(e.Observe(a,t)==Change.Relaxation,"method change");
        a.Pn[7]+=.25f;Check(e.Observe(a,t)==Change.Rhs,"pn change");
        a.PaPerUnit*=2;Check(e.Observe(a,t)==Change.Configuration,"scale change");
        Reject(()=>e.RequireCurrent(first,a,t),"stale lease");
        var other=new DynamicOperatorEpoch();other.Observe(a,t);Reject(()=>e.RequireCurrent(other.Current,a,t),"stale lease");
    }
    private static void ResetAndRejectedCapture()
    {
        var a=Grid(false);var t=Metadata();var e=new DynamicOperatorEpoch();e.Observe(a,t);var first=e.Current;
        var basis=new[]{1f,.5f};var m=new[]{.25f,.5f};var actual=new[]{.25f,.25f};
        DynamicOperatorEpoch.RequireChokeRepresentation(basis,m,actual);
        m[0]=m[1]=1; // reset without restoring represented faces or sky beta
        Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,m,actual),"choke representation mismatch");
        actual[0]=1;actual[1]=.5f;DynamicOperatorEpoch.RequireChokeRepresentation(basis,m,actual);
        var old=a.X[7];a.X[7]=float.NaN;
        Reject(()=>e.Observe(a,t),"nonfinite");Check(ReferenceEquals(first,e.Current),"failed capture published epoch");
        a.X[7]=old;e.RequireCurrent(first,a,t);
        var oldPressure=(float[])a.Pressure.Clone();var oldFlow=(double[])a.InitialFlow.Clone();
        Reject(()=>GuardedPortBlock.Solve(a,1),"injected rejection");
        Check(a.Pressure.SequenceEqual(oldPressure)&&a.InitialFlow.SequenceEqual(oldFlow),"scratch rejection changed inputs");
        e.RequireCurrent(first,a,t);
    }
    // The 25-element grid exercises full vectors and a partial tail. Check
    // every index, including fixed cells, independently of hardware width.
    private static void ValidateLiveRows()
    {
        var a=Grid(true);var t=Metadata();var e=new DynamicOperatorEpoch();
        e.Observe(a,t);var lease=e.Current;
        var other=new DynamicOperatorEpoch();other.Observe(a,t);
        Check(other.Current.Version==lease.Version,"foreign version control");
        Reject(()=>e.RequireCurrent(other.Current,a,t),"stale lease");
        foreach(var row in new[]{a.Mask,a.X,a.Z,a.Alpha,a.Beta,a.Pn,a.Rhs,a.Omega})
        {
            for(int i=0;i<row.Length;i++)
            {
                float original=row[i];
                if(original==0)
                {
                    row[i]=-0.0f;
                    e.RequireCurrent(lease,a,t);
                    Check(e.Observe(a,t)==Change.None,"signed zero advanced lease");
                }
                row[i]=MathF.BitIncrement(original);
                Reject(()=>e.RequireCurrent(lease,a,t),"unobserved operator change");
                foreach(float invalid in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity})
                {
                    row[i]=invalid;
                    Reject(()=>e.RequireCurrent(lease,a,t),"nonfinite");
                    Reject(()=>e.Observe(a,t),"nonfinite");
                }
                row[i]=original;
                e.RequireCurrent(lease,a,t);
            }
        }
        // A changed field must not short-circuit validation of later fields.
        a.Mask[0]=1;a.Omega[24]=float.NaN;
        Reject(()=>e.RequireCurrent(lease,a,t),"omega nonfinite");
        a.Omega[24]=0;
        Check(e.Observe(a,t)==Change.Atmosphere,"observed mask mutation");
        a.Mask[0]=0;
        Check(e.Observe(a,t)==Change.Atmosphere,"restored mask mutation");
        Reject(()=>e.RequireCurrent(lease,a,t),"stale lease");
        e.RequireCurrent(e.Current,a,t);
        // An accepted transition must own both the changed rows and the
        // unchanged rows carried through from the previous snapshot.
        a.X[5]=.75f;
        a.Rhs[6]+=.125f;
        Check(e.Observe(a,t)==(Change.Atmosphere|Change.Rhs),"mixed transition");
        var mixed=e.Current;
        foreach(var row in new[]{a.Mask,a.X,a.Z,a.Alpha,a.Beta,a.Pn,a.Rhs,a.Omega})
        {
            var saved=row[6];
            row[6]=MathF.BitIncrement(saved);
            Reject(()=>e.RequireCurrent(mixed,a,t),"unobserved operator change");
            row[6]=saved;
        }
        a.X[5]=1;
        a.Omega[24]=float.NaN;
        Reject(()=>e.Observe(a,t),"omega nonfinite");
        a.Omega[24]=0;
        Reject(()=>e.RequireCurrent(mixed,a,t),"unobserved operator change");
        a.X[5]=.75f;
        e.RequireCurrent(mixed,a,t);
        Console.WriteLine("Live epoch validation passed for all eight fields");
    }
    public static void Main()
    {
        int count=0;
        foreach(bool sor in new[]{false,true})foreach(bool sky in new[]{false,true}){Transition(sor,sky);count++;}
        StampAndResponse();count++;ResetAndRejectedCapture();count++;
        ValidateLiveRows();
        Console.WriteLine(count+"/6 B02 managed epoch cases passed");
    }
}
