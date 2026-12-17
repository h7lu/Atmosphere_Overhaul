using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;
using Input = AtmosphereOverhaul.Simulation.GuardedPortBlock.Input;
using Response = AtmosphereOverhaul.Simulation.DuctPreparationIdentity.Response;
using Topology = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Topology;

internal static partial class Cases
{
    private static void Check(bool ok,string reason) { if(!ok) throw new Exception(reason); }
    private static void Reject(Action act,string reason)
    {
        try { act(); } catch(InvalidOperationException e) { Check(e.Message.Contains(reason),e.Message); return; }
        throw new Exception("unexpected acceptance: "+reason);
    }
    // Five connected grilles, one unbound. Component 0 has two active
    // grilles sharing cell 6 and one closed grille at a fixed border cell.
    // Component 1 couples cell 7 to 8. Native component order is not global.
    private static Response Fixture() => new Response {
        AirStamp=2, PortIds=new[]{10,11,12,13,14,15}, PortCells=new[]{6,7,0,6,8,24},
        Components=new[]{0,1,0,0,1,-1}, Open=new[]{true,true,false,true,true,false},
        Order=new[]{0,2,3,1,4}, Counts=new[]{3,2,0}, Starts=new[]{0,3,5}, Offsets=new[]{0,9,13},
        Y=new double[]{1,0,-1,0,0,0,-1,0,1,2,-2,-2,2},
        F0=new double[]{.25,.5,0,-.125,-.5,0}, PaPerUnit=1,FPerQ=1
    };
    private static double[] NativeFlows(Response s,float[] p)
    {
        // Independently evaluate each packed native row in full grille order.
        var f=new double[s.PortCells.Length];
        for(int g=0;g<f.Length;g++)
        {
            int c=s.Components[g]; if(c<0)continue;
            int first=s.Starts[c],n=s.Counts[c],i=Array.IndexOf(s.Order,g,first,n)-first;
            double v=s.F0[g];
            for(int j=0;j<n;j++) { double y=s.Y[s.Offsets[c]+i*n+j]; if(y!=0d)v+=y*p[s.PortCells[s.Order[first+j]]]; }
            f[g]=v;
        }
        return f;
    }
    private static Input Grid(Response s,AffinePortLayout l,bool sor=false)
    {
        var a=new Input {Width=5,Height=5,Sweeps=1,Pressure=new float[25],Mask=new float[25],X=new float[25],Z=new float[25],
            Alpha=new float[25],Beta=new float[25],Pn=new float[25],Rhs=new float[25],Omega=sor?new float[25]:null,
            Ports=l.Ports,Y=l.Y,F0=l.F0,PaPerUnit=l.PaPerUnit,FPerQ=l.FPerQ,CertifyCombinedDominance=true};
        foreach(int c in new[]{6,7,8,11}) { a.Mask[c]=1; a.Alpha[c]=2; if(sor)a.Omega[c]=1f; }
        a.X[6]=1;a.X[7]=1;a.Z[6]=1;
        a.Rhs[6]=3.125f;a.Rhs[7]=-2f;a.Rhs[8]=1f;a.Rhs[11]=1f;
        a.InitialFlow=l.ProjectFlows(NativeFlows(s,a.Pressure));
        return a;
    }
    // Independent global assembly using full native component arrays. No
    // compact-layout matrix, block factor, residual or energy implementation.
    private static readonly int[] Cells={6,7,8,11};
    private static double[,] Matrix(Input a,Response s)
    {
        var b=new double[4,4];
        for(int i=0;i<4;i++)
        {
            int c=Cells[i];float d=a.X[c-1]+a.X[c]+a.Z[c-5]+a.Z[c]+a.Alpha[c]+a.Beta[c];b[i,i]=d;
            foreach(int j in Enumerable.Range(i+1,3-i))
            {
                int v=Cells[j];double f=v==c+1?a.X[c]:v==c+5?a.Z[c]:0;
                b[i,j]-=f;b[j,i]-=f;
            }
        }
        for(int c=0;c<s.Counts.Length;c++)for(int i=0;i<s.Counts[c];i++)for(int j=0;j<s.Counts[c];j++)
        {
            double y=s.Y[s.Offsets[c]+i*s.Counts[c]+j]; if(y==0)continue;
            int g=s.Order[s.Starts[c]+i],h=s.Order[s.Starts[c]+j];
            b[Array.IndexOf(Cells,s.PortCells[g]),Array.IndexOf(Cells,s.PortCells[h])]+=y;
        }
        return b;
    }
    private static double[] Residual(Input a,Response s,double[,] b,double[] p)
    {
        var r=Cells.Select(c=>(double)a.Rhs[c]+(double)a.Alpha[c]*a.Pn[c]).ToArray();
        for(int g=0;g<s.F0.Length;g++)if(s.F0[g]!=0)r[Array.IndexOf(Cells,s.PortCells[g])]-=s.F0[g];
        for(int i=0;i<4;i++)for(int j=0;j<4;j++)r[i]-=b[i,j]*p[j];return r;
    }
    private static double[] Dense(double[,] b,double[] r)
    {
        b=(double[,])b.Clone();r=(double[])r.Clone();int n=r.Length;
        for(int k=0;k<n;k++)
        {
            int pivot=k;for(int i=k+1;i<n;i++)if(Math.Abs(b[i,k])>Math.Abs(b[pivot,k]))pivot=i;
            Check(Math.Abs(b[pivot,k])>1e-12,"reference singular");
            for(int j=k;j<n;j++){double t=b[k,j];b[k,j]=b[pivot,j];b[pivot,j]=t;}
            {double t=r[k];r[k]=r[pivot];r[pivot]=t;}
            for(int i=k+1;i<n;i++){double m=b[i,k]/b[k,k];for(int j=k;j<n;j++)b[i,j]-=m*b[k,j];r[i]-=m*r[k];}
        }
        for(int i=n-1;i>=0;i--){for(int j=i+1;j<n;j++)r[i]-=b[i,j]*r[j];r[i]/=b[i,i];}return r;
    }
    private static void Near(double a,double b,string reason) => Check(Math.Abs(a-b)<=1e-10*Math.Max(1,Math.Abs(b)),reason+": "+a+" / "+b);
    private static void Layout()
    {
        var s=Fixture();var l=AffinePortLayout.Build(s,25);
        Check(l.ActiveGrilles.SequenceEqual(new[]{0,3,1,4}) && l.Ports.SequenceEqual(new[]{6,6,7,8}),"ordered compact ports");
        Check(l.Components.SequenceEqual(new[]{0,0,1,1}),"component order");
        var p=new float[25];p[6]=.75f;p[7]=-.25f;p[8]=.5f;
        var f=NativeFlows(s,p);Check(l.ExpandFlows(l.ProjectFlows(f)).SequenceEqual(f),"full Record ordering");
        s.F0[0]=99;Check(l.F0[0]==.25,"detached response");
        f[2]=1;Reject(()=>l.ProjectFlows(f),"inactive/full flow");
    }
    private static void VerifySolve(bool sor,bool coarse)
    {
        var s=Fixture();var l=AffinePortLayout.Build(s,25);var a=Grid(s,l,sor);
        if(coarse)a.CoarseGroups=new[]{new[]{6,11},new[]{7,8}};
        a.Evaluate=(p,f)=>Array.Copy(l.ProjectFlows(NativeFlows(s,p)),f,f.Length);
        var before=(float[])a.Pressure.Clone();var oldFlow=(double[])a.InitialFlow.Clone();
        var v=GuardedPortBlock.SolveAffine(a);var frame=v.Frames.Single();var b=Matrix(a,s);
        Check(v.Cells.SequenceEqual(new[]{6,7,8}),"unique block cells");
        // One nonport smoother row, p11 = rhs11/(alpha11+face) = 1/3.
        var p0=new double[]{0,0,0,(float)(1f/3f)};
        var r=Residual(a,s,b,p0);var bp=new double[3,3];for(int i=0;i<3;i++)for(int j=0;j<3;j++)bp[i,j]=b[i,j];
        var d=Dense(bp,r.Take(3).ToArray());
        for(int i=0;i<3;i++){Check(frame.Before[i]==p0[i] && frame.After[i]==(float)(p0[i]+d[i]),"rounded independent block");p0[i]=frame.After[i];}
        Check(frame.EnergyUpper<=0,"stored block descent");
        if(coarse)
        {
            r=Residual(a,s,b,p0);int[][] groups={new[]{0,3},new[]{1,2}};var h=new double[2,2];var q=new double[2];
            for(int i=0;i<2;i++)foreach(int c in groups[i]){q[i]+=r[c];for(int j=0;j<2;j++)foreach(int k in groups[j])h[i,j]+=b[c,k];}
            var ds=Dense(h,q);Check(ds.Any(x=>Math.Abs(x)>1e-5),"nonzero coarse correction");
            for(int i=0;i<2;i++){Near(frame.CoarseShift[i],ds[i],"coarse shift");foreach(int c in groups[i])p0[c]=(float)(p0[c]+ds[i]);}
            Check(frame.CoarseEnergyUpper<=0,"stored coarse descent");
        }
        for(int i=0;i<4;i++)Check(v.Pressure[Cells[i]]==(float)p0[i],"final independent pressure");
        Check(l.ExpandFlows(v.Flow).SequenceEqual(NativeFlows(s,v.Pressure)),"exact full final Record flow");
        Check(a.Pressure.SequenceEqual(before)&&a.InitialFlow.SequenceEqual(oldFlow),"caller unchanged");
        // Full residual diagnostic includes F0, scaled by native atmospheric diagonal.
        r=Residual(a,s,b,p0);var diag=new[]{4d,4d,3d,3d};var scaled=r.Select((x,i)=>Math.Abs(x)/diag[i]).ToArray();
        Near(v.FinalResidual[1],Math.Sqrt(scaled.Select(x=>x*x).Average()),"full residual RMS");Near(v.FinalResidual[2],scaled.Max(),"full residual max");
    }
    private static void ChangedLayout()
    {
        var s=Fixture();var l=AffinePortLayout.Build(s,25);var a=Grid(s,l);var t=new Topology {AirStamp=2,DuctPrepareSerial=1,GrilleComponents=l.Components,GrilleOpen=new[]{true,true,true,true}};
        var e=new DynamicOperatorEpoch();e.Observe(a,t);var old=e.Current;
        // Reordered component membership and moved one duplicate to a different
        // active cell; same port count and array sizes, distinct preparation.
        s.Order=new[]{3,2,0,4,1};s.PortCells[3]=7;
        var next=AffinePortLayout.Build(s,25);var b=Grid(s,next);t.DuctPrepareSerial=2;t.GrilleComponents=next.Components;
        b.CoarseGroups=new[]{new[]{6,7,8,11}};
        Reject(()=>e.RequireCurrent(old,b,t),"unobserved operator change");
        var change=e.Observe(b,t);Check((change & (DynamicOperatorEpoch.Change.Topology|DynamicOperatorEpoch.Change.Response|DynamicOperatorEpoch.Change.Support))==(DynamicOperatorEpoch.Change.Topology|DynamicOperatorEpoch.Change.Response|DynamicOperatorEpoch.Change.Support),"response/support epoch");
        Reject(()=>e.RequireCurrent(old,b,t),"stale lease");e.RequireCurrent(e.Current,b,t);
        var v=GuardedPortBlock.SolveAffine(b);Check(next.ExpandFlows(v.Flow).SequenceEqual(NativeFlows(s,v.Pressure)),"new mapping exact flow");
    }
    private static void Closed()
    {
        var s=Fixture();s.Open[1]=s.Open[4]=false;s.F0[1]=s.F0[4]=0;for(int i=9;i<13;i++)s.Y[i]=0;
        var l=AffinePortLayout.Build(s,25);Check(l.Ports.SequenceEqual(new[]{6,6}),"closed component removed");
        s.Open[0]=s.Open[3]=false;s.F0[0]=s.F0[3]=0;Array.Clear(s.Y,0,s.Y.Length);
        l=AffinePortLayout.Build(s,25);Check(l.Ports.Length==0 && l.ExpandFlows(new double[0]).All(x=>x==0),"inactive classification, not solve");
    }
    private static void Malformed()
    {
        var s=Fixture();s.Y[1]=1;Reject(()=>AffinePortLayout.Build(s,25),"inactive response");
        s=Fixture();s.F0[5]=1;Reject(()=>AffinePortLayout.Build(s,25),"inactive affine");
        s=Fixture();s.Offsets[1]=8;Reject(()=>AffinePortLayout.Build(s,25),"packing");
        s=Fixture();s.Order[2]=0;Reject(()=>AffinePortLayout.Build(s,25),"membership");
        s=Fixture();s.Open[5]=true;Reject(()=>AffinePortLayout.Build(s,25),"open disconnected");
        s=Fixture();s.PortIds[2]=s.PortIds[0];Reject(()=>AffinePortLayout.Build(s,25),"duplicate grille ID");
    }
    private static void Guards()
    {
        var s=Fixture();var l=AffinePortLayout.Build(s,25);var a=Grid(s,l);
        Reject(()=>GuardedPortBlock.Solve(a),"nonpassive affine source");
        a.CertifyCombinedDominance=false;Reject(()=>GuardedPortBlock.SolveAffine(a),"combined dominance required");a.CertifyCombinedDominance=true;
        a.F0[0]=double.NaN;Reject(()=>GuardedPortBlock.SolveAffine(a),"nonfinite affine source");a.F0[0]=.25;
        a.Y[0,1]=-2;Reject(()=>GuardedPortBlock.SolveAffine(a),"asymmetric");a.Y[0,1]=-1;
        a.Y[0,1]=a.Y[1,0]=-100;Reject(()=>GuardedPortBlock.SolveAffine(a),"combined operator not certified");a.Y[0,1]=a.Y[1,0]=-1;
        a.FlowLimitQ=.01;Reject(()=>GuardedPortBlock.SolveAffine(a),"working flow envelope");
        a.FlowLimitQ=GuardedPortBlock.MaxQ;var p=(float[])a.Pressure.Clone();var f=(double[])a.InitialFlow.Clone();
        Reject(()=>GuardedPortBlock.SolveAffine(a,1),"injected rejection");Check(a.Pressure.SequenceEqual(p)&&a.InitialFlow.SequenceEqual(f),"rejection detached");
    }
    private static void RejectResource(Action action,GuardedPortBlock.ResourceKind kind,long actual,long limit)
    {
        try { action(); }
        catch(GuardedPortBlock.ResourceLimitException e)
        { Check(e.Kind==kind && e.Actual==actual && e.Limit==limit,"typed resource rejection"); return; }
        throw new Exception("resource cap accepted: "+kind);
    }
    private static void AffineResourceBounds()
    {
        GuardedPortBlock.RequireAffineGridBudget(512,512);
        RejectResource(()=>GuardedPortBlock.RequireAffineGridBudget(int.MaxValue,int.MaxValue),
            GuardedPortBlock.ResourceKind.GridCells,(long)int.MaxValue*int.MaxValue,GuardedPortBlock.MaxCells);
        GuardedPortBlock.RequirePackedResponseBudget(16,16,256);
        RejectResource(()=>GuardedPortBlock.RequireFullPortBudget(17),GuardedPortBlock.ResourceKind.FullGrilles,17,16);
        Reject(()=>GuardedPortBlock.RequirePackedResponseBudget(16,17,256),"response packing bounds");
        Reject(()=>GuardedPortBlock.RequirePackedResponseBudget(16,16,257),"response packing bounds");
        var s=Fixture(); s.PortCells=new int[17];
        RejectResource(()=>AffinePortLayout.Build(s,25),GuardedPortBlock.ResourceKind.FullGrilles,17,16);
        s=Fixture(); var prep=new Preparation(s);var input=DynamicGrid(s,true,false);
        var p=(float[])input.Pressure.Clone();int updates=0,evaluations=0;
        Action run=()=>prep.Run(input,u=>updates++,(pressure,flow)=>{evaluations++;prep.Evaluate(pressure,flow);});
        input.CoarseGroups=Enumerable.Range(0,GuardedPortBlock.MaxCoarseGroups+1).Select(i=>new[]{6}).ToArray();
        RejectResource(run,GuardedPortBlock.ResourceKind.CoarseGroups,GuardedPortBlock.MaxCoarseGroups+1,GuardedPortBlock.MaxCoarseGroups);
        input.CoarseGroups=new[]{new int[4096],new[]{6}};
        RejectResource(run,GuardedPortBlock.ResourceKind.CoarseCells,4097,4096);
        input.CoarseGroups=null;input.AdditionalBlockCells=Enumerable.Range(100,62).ToArray();
        RejectResource(run,GuardedPortBlock.ResourceKind.BlockCells,65,64);
        input.AdditionalBlockCells=null;
        Check(updates==0 && evaluations==0 && p.SequenceEqual(input.Pressure),"resource rejection before sweep/evaluator");
        prep.Require();prep.Owner.Reject(prep.Lease);
        // Budget only, not an operator certificate: exact boundary counts.
        var b=new Input {Width=70,Height=70,Ports=Enumerable.Range(71,16).ToArray(),Y=new double[16,16],F0=new double[16],InitialFlow=new double[16]};
        b.Pressure=b.Mask=b.Alpha=b.Beta=b.Pn=b.Rhs=b.X=b.Z=new float[4900];
        b.AdditionalBlockCells=Enumerable.Range(100,48).ToArray();
        int groupCells=GuardedPortBlock.MaxCoarseCells/GuardedPortBlock.MaxCoarseGroups;
        b.CoarseGroups=Enumerable.Range(0,GuardedPortBlock.MaxCoarseGroups).Select(i=>Enumerable.Range(i*groupCells,groupCells).ToArray()).ToArray();
        GuardedPortBlock.RequireAffineResourceBudget(b);
        b.CoarseGroups=Enumerable.Range(0,16).Select(i=>Enumerable.Range(i*256,256).ToArray()).ToArray();
        GuardedPortBlock.RequireAffineResourceBudget(b);
        b.Ports=new int[17];
        RejectResource(()=>GuardedPortBlock.RequireAffineResourceBudget(b),GuardedPortBlock.ResourceKind.CompactPorts,17,16);
    }
    private static void RejectSeed(Action action,GuardedPortBlock.SeedQuantity quantity,int index,double actual,double limit)
    {
        try { action(); }
        catch(GuardedPortBlock.SeedEnvelopeException e)
        { Check(e.Quantity==quantity && e.Index==index && e.Actual==actual && e.Limit==limit,"typed initial envelope rejection"); return; }
        throw new Exception("seed envelope accepted: "+quantity);
    }
    private static void AffineSeedAdmission()
    {
        var s=Fixture();var a=Grid(s,AffinePortLayout.Build(s,25),true);
        a.PressureLimitPa=2000;a.FlowLimitQ=40;
        // Exact envelope boundaries; budget test, not an SPD certificate.
        a.Y=new double[4,4];a.F0=new double[4];a.InitialFlow=new double[4];
        a.Pressure[6]=2000;a.F0[0]=a.InitialFlow[0]=40;
        Check(GuardedPortBlock.RequireAffineSeed(a,false)==GuardedPortBlock.SeedDisposition.Working,"working seed boundary");
        // An invalid tail must not hide the first ordered envelope witness.
        a.Pressure[24]=float.NaN;
        a.Pressure[6]=-2001;
        RejectSeed(()=>GuardedPortBlock.RequireAffineSeed(a,false),GuardedPortBlock.SeedQuantity.PressurePa,6,2001,2000);
        a.Pressure[6]=0;
        Reject(()=>GuardedPortBlock.RequireAffineSeed(a,false),"nonfinite initial pressure");
        a.Pressure[24]=-2001;
        RejectSeed(()=>GuardedPortBlock.RequireAffineSeed(a,false),GuardedPortBlock.SeedQuantity.PressurePa,24,2001,2000);
        a.Pressure[24]=0;
        a.Pressure[6]=100;a.F0[0]=a.InitialFlow[0]=100;
        RejectSeed(()=>GuardedPortBlock.RequireAffineSeed(a,false),GuardedPortBlock.SeedQuantity.FlowQ,0,100,40);
        Check(GuardedPortBlock.RequireAffineSeed(a,true)==GuardedPortBlock.SeedDisposition.CoarseSeedOnly,"authorized coarse-only seed");
        a.InitialFlow[0]=201;
        RejectSeed(()=>GuardedPortBlock.RequireAffineSeed(a,true),GuardedPortBlock.SeedQuantity.FlowQ,0,201,200);
        a.InitialFlow[0]=0;a.F0[0]=201;
        RejectSeed(()=>GuardedPortBlock.RequireAffineSeed(a,true),GuardedPortBlock.SeedQuantity.FlowQ,0,201,200);
        a.Pressure[6]=4000;a.F0[0]=a.InitialFlow[0]=231;
        RejectSeed(()=>GuardedPortBlock.RequireAffineSeed(a,true),GuardedPortBlock.SeedQuantity.PressurePa,6,4000,2000);
        Reject(()=>GuardedPortBlock.RequireAffineSeed(a,false,true),"detached high seed observation scope");
        Check(GuardedPortBlock.RequireAffineSeed(a,true,true)==GuardedPortBlock.SeedDisposition.CoarseSeedOnly,"authorized high seed observation only");
        a.Pressure[6]=4501;
        RejectSeed(()=>GuardedPortBlock.RequireAffineSeed(a,true,true),GuardedPortBlock.SeedQuantity.PressurePa,6,4501,4500);
        a.Pressure[6]=4500;a.F0[0]=a.InitialFlow[0]=401;
        RejectSeed(()=>GuardedPortBlock.RequireAffineSeed(a,true,true),GuardedPortBlock.SeedQuantity.FlowQ,0,401,400);
        a.F0[0]=a.InitialFlow[0]=400;
        Check(GuardedPortBlock.RequireAffineSeed(a,true,true)==GuardedPortBlock.SeedDisposition.CoarseSeedOnly,"high seed exact limits");
        a.Pressure[6]=float.NaN;Reject(()=>GuardedPortBlock.RequireAffineSeed(a,true,true),"nonfinite initial pressure");
        a.Pressure[6]=0;a.InitialFlow[0]=double.NaN;Reject(()=>GuardedPortBlock.RequireAffineSeed(a,true,true),"nonfinite initial flow");
        a.InitialFlow[0]=0;a.FPerQ=0;Reject(()=>GuardedPortBlock.RequireAffineSeed(a,false),"scales");
        // Actual adapter rejects before evaluator/update and retains the lease.
        var prep=new Preparation(s);var input=DynamicGrid(s,true,false);
        int evaluations=0,updates=0;
        Action run=()=>prep.Run(input,u=>updates++,(pressure,flow)=>{evaluations++;prep.Evaluate(pressure,flow);});
        input.Pressure[11]=2001;var before=(float[])input.Pressure.Clone();
        RejectSeed(run,GuardedPortBlock.SeedQuantity.PressurePa,11,2001,2000);
        Check(before.SequenceEqual(input.Pressure),"seed rejection changed pressure");
        input.Pressure[11]=0;input.FlowLimitQ=.1;
        RejectSeed(run,GuardedPortBlock.SeedQuantity.FlowQ,0,.25,.1);
        Check(updates==0&&evaluations==0,"seed rejection called evaluator or update");
        prep.Require();prep.Owner.Reject(prep.Lease);
    }
    private static void StateSelectedInitialCoarse()
    {
        var s=Fixture();var a=Grid(s,AffinePortLayout.Build(s,25),true);
        a.Ports=new[]{6,7};a.Y=new double[2,2];a.F0=new double[2];a.InitialFlow=new double[2];
        a.PressureLimitPa=2000;a.FlowLimitQ=40;a.Sweeps=24;a.CoarseGroups=new[]{new[]{6,7}};
        var topology=new DynamicOperatorEpoch.Topology {GrilleComponents=new[]{0,0},GrilleOpen=new[]{true,true}};
        bool high;
        Check(!DynamicGuardedSolve.SelectInitialCoarse(a,topology,GuardedPortBlock.SeedPolicy.InitialCoarse,out high) && !high,"working state no init");
        a.InitialFlow[0]=100;
        Check(DynamicGuardedSolve.SelectInitialCoarse(a,topology,GuardedPortBlock.SeedPolicy.InitialCoarse,out high) && !high,"ordinary coarse-only state");
        a.F0[0]=.01;
        Reject(()=>DynamicGuardedSolve.SelectInitialCoarse(a,topology,GuardedPortBlock.SeedPolicy.InitialCoarse,out _),"initial coarse passive two-port scope");
        a.F0[0]=0;a.Pressure[6]=4000;a.InitialFlow[0]=231;
        RejectSeed(()=>DynamicGuardedSolve.SelectInitialCoarse(a,topology,GuardedPortBlock.SeedPolicy.InitialCoarse,out _),GuardedPortBlock.SeedQuantity.PressurePa,6,4000,2000);
        Check(DynamicGuardedSolve.SelectInitialCoarse(a,topology,GuardedPortBlock.SeedPolicy.HighInitialCoarse,out high) && high,"high coarse-only state");
        a.Pressure[6]=100;a.InitialFlow[0]=0;
        Check(!DynamicGuardedSolve.SelectInitialCoarse(a,topology,GuardedPortBlock.SeedPolicy.HighInitialCoarse,out high) && !high,"return to working state");
    }
    private static void JointResourcePreflight()
    {
        var empty=new int[0][];var none=new int[0][][];
        // Oversized singleton membership is intentionally malformed: resource
        // rejection must happen before constructing/checking its membership set.
        var big=new int[GuardedPortBlock.MaxCoarseCells+1];
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(5000,new[]{big},new[]{new[]{big}},empty,none),"aggregate cell cap");
        var parts=new int[GuardedPortBlock.MaxCoarseGroups+1][];
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(32,new[]{new[]{1}},new[]{parts},empty,none),"aggregate group cap");
        // Across the two support families, not just per-family counts.
        var cells=Enumerable.Range(0,4096).ToArray();
        Reject(()=>AffineDynamicSolve.BuildJointAggregateBasis(5000,new[]{cells},new[]{new[]{cells}},new[]{new[]{4096}},new[]{new[]{new[]{4096}}}),"aggregate cell cap");
    }
    private static void AffineRecordEnvelope()
    {
        var p=new AffineDynamicSolve.RecordPolicy(2,true);
        p.RequirePublish(new[]{2d,-2d,0d},1);p.RequirePublish(new[]{4d,-4d},2);
        foreach(var limit in new[]{0d,-1d,double.NaN,double.PositiveInfinity,GuardedPortBlock.MaxQ+1})
            Reject(()=>new AffineDynamicSolve.RecordPolicy(limit,true).RequirePublish(new[]{0d},1),"Record envelope");
        foreach(var scale in new[]{0d,-1d,double.NaN,double.PositiveInfinity})
            Reject(()=>p.RequirePublish(new[]{0d},scale),"Record envelope");
        foreach(var flow in new[]{2.01,-2.01,double.NaN,double.PositiveInfinity})
            Reject(()=>p.RequirePublish(new[]{flow},1),"transport screen");
        var detached=new AffineDynamicSolve.RecordPolicy(2,false);
        detached.RequireLimit(new[]{2d},1);
        Reject(()=>detached.RequirePublish(new[]{0d},1),"not authorized");
        Reject(()=>default(AffineDynamicSolve.RecordPolicy).RequirePublish(new[]{0d},1),"not authorized");
    }
    private static void PassiveCandidateKernel()
    {
        var s=Fixture();
        // Remove the unbound grille; retain a closed connected grille, two
        // components and duplicate incidence at cell 6.
        s.PortIds=s.PortIds.Take(5).ToArray(); s.PortCells=s.PortCells.Take(5).ToArray();
        s.Components=s.Components.Take(5).ToArray(); s.Open=s.Open.Take(5).ToArray();
        s.F0=new[]{.25,.5,0d,-.25,-.5};
        AffineDynamicSolve.RequirePassiveResponse(s,25);
        var a=DynamicGrid(s,true,true); var prep=new Preparation(s);
        var before=(float[])a.Pressure.Clone(); int updates=0,evaluations=0;
        Action<DynamicGuardedSolve.Update> update=u=>updates++;
        Action<float[],double[]> evaluate=(p,f)=>{ evaluations++; prep.Evaluate(p,f); };
        Func<AffineDynamicSolve.Result> run=()=>AffineDynamicSolve.RunPassiveCandidate(a,prep.Lease.Generation,
            ()=>prep.Response,prep.Require,NativeFlows(s,a.Pressure),update,evaluate);
        a.Sweeps=23; Reject(()=>run(),"numerical policy"); a.Sweeps=24;
        var groups=a.CoarseGroups; a.CoarseGroups=null; Reject(()=>run(),"numerical policy"); a.CoarseGroups=groups;
        a.AdditionalBlockCells=new[]{11}; Reject(()=>run(),"numerical policy"); a.AdditionalBlockCells=null;
        a.AdditionalBlockCells=new[]{11};
        Reject(()=>AffineDynamicSolve.RunPassiveCandidate(a,prep.Lease.Generation,()=>prep.Response,
            prep.Require,NativeFlows(s,a.Pressure),update,evaluate,allowOpenBlock:true),"numerical policy");
        a.AdditionalBlockCells=null;
        Reject(()=>AffineDynamicSolve.RunPassiveCandidate(a,prep.Lease.Generation,()=>prep.Response,
            prep.Require,NativeFlows(s,a.Pressure),update,evaluate,skyComponents:new[]{s.Components[0]},allowOpenBlock:true),"numerical policy");
        Reject(()=>AffineDynamicSolve.RunPassiveCandidate(a,prep.Lease.Generation,()=>prep.Response,
            prep.Require,NativeFlows(s,a.Pressure),update,evaluate,allowJetBlock:true),"numerical policy");
        a.AdditionalBlockCells=new[]{11};
        Reject(()=>AffineDynamicSolve.RunPassiveCandidate(a,prep.Lease.Generation,()=>prep.Response,
            prep.Require,NativeFlows(s,a.Pressure),update,evaluate,skyComponents:new[]{s.Components[0]},allowJetBlock:true),"numerical policy");
        a.AdditionalBlockCells=null;
        a.DiscardPortStoreFloorTrial=true; Reject(()=>run(),"numerical policy"); a.DiscardPortStoreFloorTrial=false;
        Check(updates==0 && evaluations==0,"rejected candidate entered kernel");
        var result=run();
        Check(updates==6 && result.Solve.Windows.Count==7 && result.Solve.Final.Sweeps==24,"passive candidate cadence");
        Check(result.FullFlow.SequenceEqual(NativeFlows(s,result.Solve.Final.Pressure)) && before.SequenceEqual(a.Pressure),
            "passive candidate exact terminal / detached pressure");
        Check(result.Solve.Windows.SelectMany(w=>w.Solve.Frames).Count(f=>f.CoarseRows!=null)==3,"passive candidate coarse cadence");
        prep.Require(); prep.Owner.Reject(prep.Lease);
        var owner=new Preparation(s);
        int immediateUpdates=0;
        Func<bool,AffineDynamicSolve.Result> predict=staged=>AffineDynamicSolve.RunPassiveCandidate(a,owner.Lease.Generation,
            ()=>owner.Response,owner.Require,NativeFlows(s,a.Pressure),u=>immediateUpdates++,owner.Evaluate,
            allowNoCoarse:true,stagedNoCoarse:staged,immediate:true);
        foreach(bool coarse in new[]{true,false})
        {
            a.CoarseGroups=coarse?groups:null;
            immediateUpdates=0;
            if(!coarse) Reject(()=>predict(true),"immediate schedule conflict");
            var predicted=predict(false);
            Check(immediateUpdates==6 && predicted.Solve.Final.Sweeps==7 &&
                predicted.Solve.Schedule==DynamicGuardedSolve.NumericalSchedule.ImmediateGmres &&
                predicted.Solve.FactorBuilds>0 && predicted.Solve.KrylovSteps>0,"immediate work");
            Check(predicted.FullFlow.SequenceEqual(NativeFlows(s,predicted.Solve.Final.Pressure)) &&
                before.SequenceEqual(a.Pressure),"immediate terminal flow and detached pressure");
        }
        owner.Require(); owner.Owner.Reject(owner.Lease);
        var noCoarse=new Preparation(s); a.CoarseGroups=null; int baseUpdates=0;
        var baseResult=AffineDynamicSolve.RunPassiveCandidate(a,noCoarse.Lease.Generation,()=>noCoarse.Response,
            noCoarse.Require,NativeFlows(s,a.Pressure),u=>baseUpdates++,noCoarse.Evaluate,allowNoCoarse:true);
        Check(baseUpdates==6 && baseResult.Solve.Final.Sweeps==24 && baseResult.Solve.Windows.SelectMany(w=>w.Solve.Frames).All(f=>f.CoarseRows==null),"qualified no-coarse cadence");
        Check(baseResult.FullFlow.SequenceEqual(NativeFlows(s,baseResult.Solve.Final.Pressure)) && before.SequenceEqual(a.Pressure),"no-coarse exact terminal and detached pressure");
        Reject(()=>AffineDynamicSolve.RunPassiveCandidate(a,noCoarse.Lease.Generation,()=>noCoarse.Response,
            noCoarse.Require,NativeFlows(s,a.Pressure),u=>{},noCoarse.Evaluate,seedPolicy:GuardedPortBlock.SeedPolicy.InitialCoarse,allowNoCoarse:true),"numerical policy");
        noCoarse.Require(); noCoarse.Owner.Reject(noCoarse.Lease); a.CoarseGroups=groups;
        // Global cancellation is insufficient when separate components do not balance.
        s.F0[0]+=.125; s.F0[1]-=.125;
        Reject(()=>AffineDynamicSolve.RequirePassiveResponse(s,25),"unbalanced component intercept");
        var invalid=new Preparation(s); int rejectedUpdates=0,rejectedEvaluations=0;
        Reject(()=>AffineDynamicSolve.RunPassiveCandidate(a,invalid.Lease.Generation,()=>invalid.Response,
            invalid.Require,NativeFlows(s,a.Pressure),u=>rejectedUpdates++,(p,f)=>rejectedEvaluations++),
            "unbalanced component intercept");
        Check(rejectedUpdates==0 && rejectedEvaluations==0,"unbalanced candidate entered kernel");
        invalid.Require(); invalid.Owner.Reject(invalid.Lease);
        // Only the explicitly identified sky component may have nonzero
        // aggregate intercept. Another closed component remains guarded.
        Reject(()=>AffineDynamicSolve.RequirePassiveResponse(s,25,new[]{s.Components[0]}),"unbalanced component intercept");
        s.F0[1]+=.125;
        AffineDynamicSolve.RequirePassiveResponse(s,25,new[]{s.Components[0]});
        Reject(()=>AffineDynamicSolve.RequirePassiveResponse(s,25,new[]{999}),"invalid prepared sky component");
        Reject(()=>AffineDynamicSolve.RequirePassiveResponse(s,25,new[]{s.Components[0],s.Components[0]}),"invalid prepared sky component");
        s=Fixture(); Reject(()=>AffineDynamicSolve.RequirePassiveResponse(s,25),"disconnected grille");
    }
#if RW17
    private static void BoundedDispatch(bool powered)
    {
        // Keep the connected closed grille and duplicate atmospheric cell.
        // The powered input uses a balanced intercept in each component.
        var s=Fixture();
        s.PortIds=s.PortIds.Take(5).ToArray();s.PortCells=s.PortCells.Take(5).ToArray();
        s.Components=s.Components.Take(5).ToArray();s.Open=s.Open.Take(5).ToArray();
        s.F0=powered?new[]{.25,.5,0d,-.25,-.5}:new double[5];
        if(powered)s.Order=new[]{3,2,0,4,1};
        int[] expectedOrder=powered?new[]{3,0,4,1}:new[]{0,3,1,4};
        var prep=new Preparation(s);
        var a=DynamicGrid(s,true,powered);
        var reference=DynamicGrid(s,true,powered);
        a.Z[6]=reference.Z[6]=1f; // Nonport cell 11 couples to the port block.
        // Stages -1 through 5 keep the manufactured solution in the 4 Q Record envelope.
        TargetRhs(a,s,-1);
        a.FlowLimitQ=40;
        float[][] InputRows() => new[]{a.Pressure,a.Mask,a.X,a.Z,a.Alpha,a.Beta,a.Pn,a.Rhs,a.Omega};
        var seed=InputRows().Select(row=>(float[])row.Clone()).ToArray();
        var seedGroups=a.CoarseGroups?.Select(row=>(int[])row.Clone()).ToArray();
        var initialFlow=NativeFlows(s,seed[0]);
        int updates=0,fullCalls=0,portCalls=0,observations=0;
        bool failUpdate=false,failFull=false,failClosed=false;
        void Unchanged()
        {
            Check(InputRows().Zip(seed,(row,prior)=>row.SequenceEqual(prior)).All(same=>same) &&
                (seedGroups==null ? a.CoarseGroups==null : a.CoarseGroups!=null && a.CoarseGroups.Length==seedGroups.Length &&
                    a.CoarseGroups.Zip(seedGroups,(row,prior)=>row.SequenceEqual(prior)).All(same=>same)) &&
                a.Ports==null && a.Y==null && a.F0==null && a.InitialFlow==null &&
                initialFlow.SequenceEqual(NativeFlows(s,seed[0])),"bounded caller changed");
            prep.Require();
        }
        void ChangeRhs(int completedSweeps,bool isFinal,Span<float> rhs)
        {
            updates++;
            Check(completedSweeps==(updates==6?23:4*updates) && isFinal==(updates==6),"bounded callback cadence");
            TargetRhs(reference,s,updates-1);
            Check(!rhs.SequenceEqual(reference.Rhs),"manufactured callback must change RHS");
            reference.Rhs.AsSpan().CopyTo(rhs);
        }
        void Update(DynamicGuardedSolve.Update u)
        {
            ChangeRhs(u.CompletedSweeps,u.IsFinal,u.Rhs);
            if(failUpdate)throw new InvalidOperationException("bounded injected update failure");
        }
        Response Capture() { observations++; return prep.Response; }
        void RequireCurrent() { observations++; prep.Require(); }
        void EvaluateFull(float[] p,double[] f)
        {
            fullCalls++;
            Check(p.Length==a.Pressure.Length && ReferenceEquals(p,a.Pressure)==false,"bounded detached full evaluator");
            prep.Evaluate(p,f);
            if(failFull) f[2]=1d;
        }
        void EvaluatePorts(float[] p,double[] f)
        {
            portCalls++;
            Check(p.Length==s.PortCells.Length && p[0]==p[3] && p[2]==0f,"ordered full port evaluator layout");
            var field=new float[a.Pressure.Length];
            for(int g=0;g<p.Length;g++)field[s.PortCells[g]]=p[g];
            prep.Evaluate(field,f);
            if(failClosed)f[2]=1d;
        }
        var portEvaluator=powered?new Action<float[],double[]>(EvaluatePorts):null;
        AffineDynamicSolve.Result Run(bool poweredFloor=false) => AffineDynamicSolve.RunPassiveCandidate(a,
            prep.Lease.Generation,Capture,RequireCurrent,initialFlow,Update,EvaluateFull,
            allowNoCoarse:!powered,poweredFloor:poweredFloor,interiorMic:true,
            evaluatePortUnits:portEvaluator);
        void ResetCalls(){updates=fullCalls=portCalls=observations=0;}

        var result=Run();var solve=result.Solve;
        Check(result.Generation==prep.Lease.Generation && solve.Schedule==DynamicGuardedSolve.InteriorSchedule &&
            solve.Final.Sweeps==24 && updates==6 && solve.Windows.Count==7 && solve.Transitions.Count==6 && solve.FinalEpoch==7,
            "bounded trace-free schedule");
        Check(solve.FactorBuilds==7 && solve.BoundedBuilds==7 && solve.BoundedRows==4 && solve.BoundedNonzeros==1 &&
            solve.BoundedWork==0 && solve.MicRows==0 && solve.MicSteps==0 && solve.TriangularVisits==45 && solve.LiftVisits==72,
            "bounded direct work for one nonport row and three distinct port cells");
        Check(solve.Final.Ports.SequenceEqual(expectedOrder.Select(g=>s.PortCells[g])),"bounded compact response order");
        for(int i=0;i<solve.Windows.Count;i++)
        {
            var window=solve.Windows[i];var expected=Target(i-1);
            Check(window.Epoch==i+1 && window.FactorEpoch==window.Epoch && window.FactorBuilds==i+1 &&
                window.CapturedInput==null && window.Solve.Cells==null,"bounded factor or trace-free ownership");
            Check(Cells.Select(c=>(double)window.Solve.Pressure[c]).SequenceEqual(expected),"bounded manufactured pressure");
            var f=NativeFlows(s,window.Solve.Pressure);
            Check(window.Solve.Frames.All(frame=>frame.Before==null && frame.After==null && frame.CoarseRows==null &&
                !frame.BlockSkippedEnergy && !frame.ResidualGuardUsed && double.IsFinite(frame.EnergyUpper) &&
                frame.EnergyUpper<=0 && frame.MaxPressurePa<=a.PressureLimitPa && frame.MaxFlowQ<=a.FlowLimitQ &&
                frame.Flow.SequenceEqual(expectedOrder.Select(g=>f[g]))),"bounded stored pressure, energy and raw flow guards");
        }
        Check(result.PortUnits.SequenceEqual(s.PortCells.Select(c=>(double)solve.Final.Pressure[c])) &&
            result.FullFlow.SequenceEqual(NativeFlows(s,solve.Final.Pressure)) && result.FullFlow[2]==0,
            "bounded ordered terminal flow and closed grille");
        Check(powered?fullCalls==1 && portCalls>0:fullCalls>1 && portCalls==0,"bounded independent full terminal evaluator");
        new AffineDynamicSolve.RecordPolicy(4d,true).RequireLimit(result.FullFlow,s.FPerQ);
        Unchanged();

        var detachedCalls=(fullCalls,portCalls);
        int failScopedAt=0;
        void ScopedUpdate(DynamicGuardedSolve.ScopedUpdate u)
        {
            Check(u.Pressure.SequenceEqual(solve.Windows[updates].Solve.Pressure) &&
                u.X.SequenceEqual(a.X) && u.Z.SequenceEqual(a.Z) && u.Beta.SequenceEqual(a.Beta),
                "scoped callback sees the detached window and represented coefficients");
            ChangeRhs(u.CompletedSweeps,u.IsFinal,u.Rhs);
            if(updates!=failScopedAt)return;
            u.X[6]+=.25f;
            u.Z[6]+=.25f;
            u.Beta[6]+=.25f;
            throw new InvalidOperationException("bounded injected scoped update failure");
        }
        AffineDynamicSolve.Result RunScoped(Action<DynamicGuardedSolve.Update> update=null) =>
            AffineDynamicSolve.RunPassiveCandidate(a,prep.Lease.Generation,Capture,RequireCurrent,initialFlow,
                update,EvaluateFull,allowNoCoarse:!powered,interiorMic:true,evaluatePortUnits:portEvaluator,scopedUpdate:ScopedUpdate);

        ResetCalls();
        var scoped=RunScoped();var scopedSolve=scoped.Solve;
        Check(updates==6 && detachedCalls==(fullCalls,portCalls) && scoped.Generation==result.Generation &&
            scopedSolve.Schedule==solve.Schedule && scopedSolve.Final.Sweeps==solve.Final.Sweeps &&
            scopedSolve.FinalEpoch==solve.FinalEpoch && scopedSolve.Final.Pressure.SequenceEqual(solve.Final.Pressure) &&
            scopedSolve.Final.Rhs.SequenceEqual(solve.Final.Rhs) && scoped.PortUnits.SequenceEqual(result.PortUnits) &&
            scoped.FullFlow.SequenceEqual(result.FullFlow),"scoped terminal and evaluator equivalence");
        Check((scopedSolve.FactorBuilds,scopedSolve.BoundedBuilds,scopedSolve.BoundedRows,scopedSolve.BoundedNonzeros,
            scopedSolve.BoundedWork,scopedSolve.MicRows,scopedSolve.MicSteps,scopedSolve.MicCapped,scopedSolve.MicReuses,
            scopedSolve.TriangularVisits,scopedSolve.LiftVisits)==
            (solve.FactorBuilds,solve.BoundedBuilds,solve.BoundedRows,solve.BoundedNonzeros,solve.BoundedWork,
            solve.MicRows,solve.MicSteps,solve.MicCapped,solve.MicReuses,solve.TriangularVisits,solve.LiftVisits),"scoped work equivalence");
        Check(scopedSolve.Windows.Count==solve.Windows.Count && scopedSolve.Transitions.Count==solve.Transitions.Count,
            "scoped window and transition coverage");
        for(int i=0;i<solve.Transitions.Count;i++)
        {
            var before=solve.Transitions[i];var after=scopedSolve.Transitions[i];
            Check(after.Change==DynamicOperatorEpoch.Change.Rhs && before.Change==after.Change &&
                after.AfterEpoch==after.BeforeEpoch+1 &&
                (after.CompletedSweeps,after.IsFinal,after.BeforeEpoch,after.AfterEpoch)==
                (before.CompletedSweeps,before.IsFinal,before.BeforeEpoch,before.AfterEpoch),"scoped RHS epoch transition");
        }
        for(int i=0;i<solve.Windows.Count;i++)
        {
            var before=solve.Windows[i];var after=scopedSolve.Windows[i];
            Check((after.FirstSweep,after.LastSweep,after.Epoch,after.FactorEpoch,after.FactorBuilds)==
                (before.FirstSweep,before.LastSweep,before.Epoch,before.FactorEpoch,before.FactorBuilds) &&
                after.Solve.Pressure.SequenceEqual(before.Solve.Pressure) && after.Solve.Flow.SequenceEqual(before.Solve.Flow) &&
                after.CapturedInput==null && after.Solve.Cells==null && after.Solve.Frames.Count==before.Solve.Frames.Count,
                "scoped epoch window equivalence");
            for(int j=0;j<before.Solve.Frames.Count;j++)
            {
                var previous=before.Solve.Frames[j];var current=after.Solve.Frames[j];
                Check(current.EnergyUpper==previous.EnergyUpper && current.MaxPressurePa==previous.MaxPressurePa &&
                    current.MaxFlowQ==previous.MaxFlowQ && current.Flow.SequenceEqual(previous.Flow) &&
                    current.Before==null && current.After==null && current.CoarseRows==null,"scoped frame equivalence");
            }
        }
        Unchanged();

        ResetCalls();
        var stageTicks=new long[6];
        AffineDynamicSolve.Result Packed(Action<int,long> timing=null,DynamicGuardedSolve.ScopedStep change=null) =>
            AffineDynamicSolve.RunPassiveCandidate(a,prep.Lease.Generation,Capture,RequireCurrent,initialFlow,
                null,EvaluateFull,timing:timing,allowNoCoarse:!powered,interiorMic:true,
                scopedUpdate:change??ScopedUpdate,packedScratch:true,packedTiming:stageTicks);
        var packed=Packed();
        Check(updates==6 && observations==34 && fullCalls==1 && portCalls==0 &&
            packed.FullFlow.SequenceEqual(result.FullFlow) && packed.PortUnits.SequenceEqual(result.PortUnits) &&
            packed.Solve.Windows.Count==7 && packed.Solve.FinalEpoch==solve.FinalEpoch,
            "packed boundaries and terminal native evaluation");
        for(int i=0;i<7;i++)
        {
            var x=solve.Windows[i];var y=packed.Solve.Windows[i];
            Check(x.Epoch==y.Epoch && x.FactorEpoch==y.FactorEpoch &&
                x.Solve.Pressure.SequenceEqual(y.Solve.Pressure) && x.Solve.Flow.SequenceEqual(y.Solve.Flow) &&
                x.Solve.InitialResidual.SequenceEqual(y.Solve.InitialResidual) &&
                x.Solve.FinalResidual.SequenceEqual(y.Solve.FinalResidual) &&
                x.Solve.Frames.Count==y.Solve.Frames.Count,"packed window endpoints");
            for(int j=0;j<x.Solve.Frames.Count;j++)
            {
                var f=x.Solve.Frames[j];var g=y.Solve.Frames[j];
                Check(f.Flow.SequenceEqual(g.Flow) && f.MaxFlowQ==g.MaxFlowQ &&
                    f.MaxPressurePa==g.MaxPressurePa && f.EnergyUpper==g.EnergyUpper &&
                    f.InteriorCoordinate==g.InteriorCoordinate,"packed frame witness");
            }
        }
        var terminal=packed.Solve.Final;
        terminal.X[0]=terminal.Beta[0]=terminal.Rhs[0]=float.NaN;
        if(terminal.CoarseGroups!=null) terminal.CoarseGroups[0][0]=-1;
        Unchanged();
        ResetCalls();
        Reject(()=>Packed((slot,ticks)=>{}),"packed scratch ownership");
        Check(observations==0 && fullCalls==0,"untrusted timing reached packed path");
        Reject(()=>Packed(change:u=>{ScopedUpdate(u);if(updates==3)prep.Response.F0[0]+=1;}),"response changed");
        prep.Response.F0[0]-=1;
        Check(updates==3 && fullCalls==0,"changed live response crossed the update boundary");
        Unchanged();
        ResetCalls();
        failFull=true;
        Reject(()=>Packed(),"inactive/full flow");
        Check(updates==6 && fullCalls==1 && portCalls==0,"packed final evaluator bypass");
        failFull=false;
        Unchanged();

        ResetCalls();
        Reject(()=>RunScoped(Update),"scoped update conflict");
        Check(updates==0 && observations==0 && fullCalls==0 && portCalls==0,"conflicting callbacks observed the solve");
        Unchanged();

        ResetCalls();
        failScopedAt=3;
        Reject(()=>RunScoped(),"bounded injected scoped update failure");
        Check(updates==3 && observations>0 && (powered ? portCalls : fullCalls)>0,"scoped failure did not follow earlier windows");
        Unchanged();
        ResetCalls();

        if(powered)
        {
            ResetCalls();
            Reject(()=>Run(poweredFloor:true),"powered floor full layout");
            Check(updates==0 && fullCalls==0 && portCalls==0,"bounded incompatible floor entered solve");
            Unchanged();
            failClosed=true;
            Reject(()=>Run(),"inactive/full flow");
            Check(updates==0 && fullCalls==0 && portCalls==1,"bounded closed grille did not reject at entry");
            Unchanged();
            failClosed=false;failFull=true;ResetCalls();
            Reject(()=>Run(),"inactive/full flow");
            Check(updates==6 && fullCalls==1 && portCalls>0,"bounded final full-grid guard was bypassed");
        }
        else
        {
            failUpdate=true;ResetCalls();
            Reject(()=>Run(),"bounded injected update failure");
            Check(updates==1 && fullCalls>0,"bounded fault did not follow first window");
        }
        Unchanged();prep.Owner.Reject(prep.Lease);
    }
#endif

    private static void CertifiedExtendedBacktrack()
    {
        var a=new Input { Width=5,Height=5,Sweeps=1,Pressure=new float[25],Mask=new float[25],
            X=new float[25],Z=new float[25],Alpha=new float[25],Beta=new float[25],Pn=new float[25],Rhs=new float[25],Omega=new float[25],
            Ports=new[]{6,7},AdditionalBlockCells=new[]{8},Y=new double[2,2],F0=new double[2],InitialFlow=new double[2],
            PaPerUnit=1900,FPerQ=1,CertifyCombinedDominance=true };
        foreach(int c in new[]{6,7,8}) { a.Mask[c]=1;a.Omega[c]=1; }
        a.X[6]=1; a.Alpha[6]=a.Alpha[7]=.001f;a.Alpha[8]=3e-10f;
        a.Pressure[6]=a.Pressure[7]=1f;
        a.Rhs[6]=.0010000778129324317f;a.Rhs[7]=.0010000159963965416f;a.Rhs[8]=1e-12f;
        var before=(float[])a.Pressure.Clone();
        bool rejected=false;
        try { GuardedPortBlock.SolveAffine(a); }
        catch(InvalidOperationException ex)
        {
            rejected=true; var w=ex.Data[GuardedPortBlock.BlockEnergyWitnessKey] as GuardedPortBlock.BlockEnergyWitness;
            Check(w!=null && w.Width==5 && w.Upper>0 && w.RowResidualBefore[2]>(8d/16777216d)*Math.Max(w.RowScaleBefore[2],w.RowScaleTrial[2]),"row witness retains material small row");
        }
        Check(rejected && before.SequenceEqual(a.Pressure),"original mixed scale rejection");
        a.AllowCertifiedExtendedBacktrack=true;
        var result=GuardedPortBlock.SolveAffine(a);var frame=result.Frames.Single();
        Check(frame.BlockDampingFactor==.5d && frame.EnergyUpper<0d && !frame.BlockSkippedEnergy,"certified rounded half-step");
        Check(result.Pressure[8]>0 && result.Pressure[8]<.003333334f && before.SequenceEqual(a.Pressure),"material row progressed without caller mutation");
        a.AdditionalBlockCells=null;
        Reject(()=>GuardedPortBlock.SolveAffine(a),"extended backtrack policy");
    }
    public static void Main()
    {
        CertifiedExtendedBacktrack();Console.WriteLine("certified extended backtrack PASS");
        PassiveCandidateKernel();Console.WriteLine("passive candidate kernel PASS");
        AffineResourceBounds();Console.WriteLine("affine resource bounds PASS");
        AffineSeedAdmission();Console.WriteLine("affine seed admission PASS");
        StateSelectedInitialCoarse();Console.WriteLine("state-selected initial coarse PASS");
        JointResourcePreflight();Console.WriteLine("joint support preflight PASS");
        AffineRecordEnvelope();Console.WriteLine("affine Record envelope PASS");
        RecoveryWarmupScreen();Console.WriteLine("fan-rated screen and warm-up PASS");
        PressureGuardDomain();Console.WriteLine("pressure guard domain PASS");
        RecoveryPressureWarmupBounds();Console.WriteLine("pressure warm-up bounds PASS");
        RecoveryFlowWarmupBounds();Console.WriteLine("entry flow warm-up bounds PASS");
#if RW17
        InteriorExactAdmission();Console.WriteLine("exact interior admission PASS");
#endif
        Layout();Console.WriteLine("A01 PASS");
        VerifySolve(false,false);Console.WriteLine("A02 PASS");
        VerifySolve(true,false);Console.WriteLine("A03 PASS");
        VerifySolve(false,true);Console.WriteLine("A04 PASS");
        VerifySolve(true,true);Console.WriteLine("A05 PASS");
        ChangedLayout();Console.WriteLine("A06 PASS");
        Closed();Console.WriteLine("A07 PASS");
        Malformed();Console.WriteLine("A08 PASS");
        Guards();Console.WriteLine("A09 PASS");
        Console.WriteLine("9/9 B04c affine reconstruction cases passed");
        DynamicCases();
        SkewCases();
#if RW17
        BoundedDispatch(false);BoundedDispatch(true);
        Console.WriteLine("bounded trace-free passive and powered dispatch, scoped equivalence and rejection PASS");
        GeneralDuctPreparedResponse();
#endif
    }
}
