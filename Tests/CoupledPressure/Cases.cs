using System;
using System.Collections.Generic;
using System.Linq;
namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private static void Check(bool ok, string msg) { if(!ok) throw new Exception(msg); }
        private static void Near(double a,double b,double tol=1e-9) => Check(double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<=tol,$"{a:R} != {b:R} (tol {tol})");
        private static LocalAtmosphereEngine Fixture(params int[][] groups)
        {
            var e=new LocalAtmosphereEngine(); int n=e.Size;
            e.ObstacleMask=new float[n]; e.compAlpha=new float[n]; e.compBeta=new float[n]; e.compPn=new float[n]; e.compRhs=new float[n]; e.FaceOpenX=new float[n]; e.FaceOpenZ=new float[n];
            e.airMoverComponents=new int[n]; e.airMoverComponentStart=new List<int>{0}; e.airMoverComponentCount=new List<int>{0}; e.airMoverOpenComponents=new List<bool>{true};
            var cells=new List<int>();
            for(int g=0;g<groups.Length;g++) { e.airMoverComponentStart.Add(cells.Count); e.airMoverComponentCount.Add(groups[g].Length); e.airMoverOpenComponents.Add(false); foreach(int c in groups[g]) { cells.Add(c); e.airMoverComponents[c]=g+1; e.ObstacleMask[c]=1; e.compAlpha[c]=.25f; } }
            e.airMoverComponentCells=cells.ToArray(); e.Pressure=new Buffers{Read=new float[n],Write=new float[n]}; return e;
        }
        private DuctNetwork Net(int[] ports,int[][] blocks,double[] ys) => DuctNetwork.Make(Width,Height,ports,blocks,ys);
        private static double[] Conductance(params double[] g) { double sum=g.Sum(); return g.SelectMany((v,i)=>g.Select((w,j)=>(i==j?v:0)-v*w/sum)).ToArray(); }
        // Independent dense full-cell operator, then explicit projection. This
        // intentionally does not use GroupOf or native boundary accumulation.
        private void VerifyProjection(DuctNetwork d,CoupledCoarseSystem s)
        {
            var B=new double[Size,Size];
            for(int i=0;i<Size;i++) B[i,i]=compAlpha[i]+compBeta[i];
            void Edge(int a,int c,double v) { B[a,a]+=v; B[c,c]+=v; B[a,c]-=v; B[c,a]-=v; }
            for(int i=0;i<Size;i++) { if(i%Width<Width-1) Edge(i,i+1,FaceOpenX[i]); if(i+Width<Size) Edge(i,i+Width,FaceOpenZ[i]); }
            for(int k=0;k<d.ComponentCount;k++) for(int i=0;i<d.ComponentGrilleCount[k];i++) for(int j=0;j<d.ComponentGrilleCount[k];j++) {
                int row=d.ComponentGrilles[d.ComponentGrilleStart[k]+i], col=d.ComponentGrilles[d.ComponentGrilleStart[k]+j]; B[d.Grilles[row].Port,d.Grilles[col].Port]+=d.Ys[d.ComponentYOffset[k]+i*d.ComponentGrilleCount[k]+j]; }
            for(int i=0;i<s.Groups.Length;i++) {
                for(int j=0;j<s.Groups.Length;j++) { double v=0; foreach(int a in s.Groups[i].Cells) foreach(int c in s.Groups[j].Cells) v+=B[a,c]; Near(s.Matrix[i,j],v); }
            }
        }
        private static void SingleAndMultiple()
        {
            var e=Fixture(new[]{7,8},new[]{9,10}); var p=e.Pressure.Read;
            p[7]=10;p[8]=9;p[9]=2;p[10]=3;p[13]=1;
            e.FaceOpenX[7]=.5f;e.FaceOpenX[8]=.125f;e.FaceOpenX[9]=.75f;e.FaceOpenZ[7]=.0625f;e.compBeta[8]=.125f;
            e.compPn[7]=1;e.compRhs[9]=.25f;
            var d=e.Net(new[]{7,7,8,9,13},new[]{new[]{3,0,4,1,2}},Conductance(.2,.3,.1,.4,.5));
            var s=e.BuildCoupledCoarseSystem(d,p,out _); Check(s.Groups.Length==2,"two groups"); e.VerifyProjection(d,s); Check(s.Matrix[0,1]<0,"off-diagonal");
            e=Fixture(new[]{7,8}); p=e.Pressure.Read;p[7]=10;p[8]=10;d=e.Net(new[]{7,13},new[]{new[]{0,1}},Conductance(.2,.3));
            s=e.BuildCoupledCoarseSystem(d,p,out _); Check(s.Groups.Length==1,"one group"); e.VerifyProjection(d,s);
        }
        private static void SelectionAndDisconnected()
        {
            var e=Fixture(new[]{7,8},new[]{9,10},new[]{13,14}); e.airMoverOpenComponents[3]=true;
            var d=e.Net(new[]{7,9,13,8},new[]{new[]{0},new[]{1,2}},new[]{0d,.2,-.2,-.2,.2}); d.Open[0]=false;d.Open[3]=false;
            var s=e.BuildCoupledCoarseSystem(d,e.Pressure.Read,out _); Check(s.Groups.Length==2,"closed port remains candidate; open excluded"); Near(s.Matrix[0,1],0); e.VerifyProjection(d,s);
            Check(s.PortGroup[2]==-1,"open group fixed"); Check(s.PortGroup[3]==0,"disconnected port candidate");
            e.nozzlePumps.Add(new Pump{Inlet=13,Outlet=9,InletCells=new[]{8}}); // no Rate field: deliberately zero/no forcing
            Check(e.BuildCoupledCoarseSystem(d,e.Pressure.Read,out var reason)==null && reason=="no_eligible_closed_duct_component","nozzle footprint/outlet excluded");
        }
        private static void MultiAggregate()
        {
            var e=Fixture(new[]{7,8,9},new[]{10});
            e.aggregateOf=new int[e.Size];
            e.aggregateCells=new[]{7,8,9,10};
            e.aggregateStart=new List<int>{0,0,1,2,3};
            e.aggregateCount=new List<int>{0,1,1,1,1};
            for(int i=0;i<4;i++) e.aggregateOf[7+i]=i+1;
            e.FaceOpenX[7]=e.FaceOpenX[8]=.01f;
            e.FaceOpenX[9]=.1f;
            var d=e.Net(new[]{9,10,13,9},new[]{new[]{0,1,2,3}},Conductance(.2,.3,.4,.1));
            var p=e.Pressure.Read; p[7]=-10;p[9]=10;p[13]=1;
            var s=e.BuildCoupledCoarseSystem(d,p,out _);
            Check(s.Groups.Length==2 && s.Groups[0].Aggregate==0 && s.Groups[1].Aggregate==0,
                "native aggregates keep the component basis");
        }
        public static int Main()
        {
            Action[] tests={SingleAndMultiple,SelectionAndDisconnected,MultiAggregate};
            int failed=0;foreach(var t in tests) { try { t();Console.WriteLine("PASS "+t.Method.Name); } catch(Exception ex) { failed++;Console.Error.WriteLine("FAIL "+t.Method.Name+": "+ex); } }
            Console.WriteLine($"{tests.Length-failed}/{tests.Length} test groups passed (native partials with test stubs)");return failed==0?0:1;
        }
    }
}
