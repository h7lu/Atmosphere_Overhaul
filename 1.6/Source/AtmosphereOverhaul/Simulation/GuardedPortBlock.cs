using System;
using System.Collections.Generic;
#if RW17
using System.Numerics;
#endif
using System.Globalization;

namespace AtmosphereOverhaul.Simulation
{
    // Managed guarded port block solve used by Recovery. No Unity/native state writes.
    // A is the native float-rounded diagonal and shared face coefficients.
    // A block is grouped by cell, not grille. No lagged RHS or coarse basis.
    internal static partial class GuardedPortBlock
    {
        internal static bool SeparatedPorts(int a,int b,int width)
        {
            long distance=Math.Abs((long)a-b);
            return distance>1 && distance!=width;
        }

        internal const int MaxPorts = 16, MaxCells = 262144, MaxBlockCells = 64;
        // Groups raised from 16 to 96;
        // the cell cap and the selection rule are unchanged.
        internal const int MaxCoarseGroups = 96, MaxCoarseCells = 4096;
        internal const double MaxPa = 2000d, MaxQ = 200d;
        internal sealed class Input
        {
            internal int Width, Height, Sweeps;
            internal float[] Pressure, Mask, Alpha, Beta, Pn, Rhs, X, Z, Omega;
            // Independent of Omega: nonunit Jacobi relaxation is opt-in.
            internal float JacobiWeight = 1f;
            internal int[] Ports;
            // Optional extra atmospheric rows, affine entry only. Port incidence remains unchanged.
            internal int[] AdditionalBlockCells;
            internal double[,] Y;
            internal double[] F0, InitialFlow;
            internal double PaPerUnit, FPerQ;
            internal double PressureLimitPa = MaxPa, FlowLimitQ = MaxQ;
            // Optional per-cell screen domain for the pressure
            // envelope. Null screens every cell. Cells outside are still
            // finite-checked and solved, only not compared with the limit.
            internal bool[] PressureGuardCells;
            // R14: certify the combined represented operator instead of
            // requiring Y alone to have an exactly nonnegative rounded row sum.
            internal bool CertifyCombinedDominance;
            // Opt-in only for the paced FanLong numerical recovery.
            internal bool DiscardPortStoreFloorTrial;
            // Independent Jet only: a bounded alternate rounded scratch proposal.
            internal bool AllowCertifiedExtendedBacktrack;
            // Optional existing native closed-component basis; only bounded R14 replay uses it.
            internal int[][] CoarseGroups;
            // Native EvaluateFlows is observational (writes only the supplied output).
            internal Action<float[], double[]> Evaluate;
        }
        internal sealed class Frame
        {
            internal double[] Before, After, Neighbours, Flow;
            internal double MaxPressurePa, MaxFlowQ, EnergyUpper;
#if RW17
            internal bool InteriorCoordinate;
#endif
#if RW17
            // The rejected simultaneous store is never published. The retry
            // has its own sum of certified scalar energy changes.
            internal bool InteriorCertifiedRetry;
            internal double InteriorRejectedEnergyUpper;
            internal int InteriorRetainedRows;
#endif
            // Extended affine block only: a discarded near-store-floor trial
            // contributes exactly zero update, not an accepted uphill step.
            internal bool BlockSkippedEnergy;
            internal double BlockDampingFactor; // zero unless a strictly descending alternative was accepted
            internal double BlockSkippedEnergyUpper, BlockSkipResidualBefore, BlockSkipResidualTrial, BlockSkipResidualFloor;
            internal double[][] CoarseRows;
            internal double[] CoarseShift, CoarseFlow, CoarsePorts;
            internal double CoarseEnergyUpper;
            // An optional affine coarse trial may be rejected without rejecting
            // the already valid fine/block sweep. Never label it accepted energy.
            internal bool CoarseSkippedEnergy;
            internal double CoarseSkippedEnergyUpper;
            // Near-symmetric correction only: energy fields are NaN, not
            // certificates. These are local raw residual norms (solver units).
            internal bool ResidualGuardUsed;
            internal double BlockResidualBefore, BlockResidualAfter, BlockResidualLimit;
            internal double CoarseResidualBefore, CoarseResidualAfter, CoarseResidualLimit;
        }
        // Failure-only detached operands. The original rejection is mandatory;
        // no diagnostic trial may publish or change the stored-energy rule.
        internal sealed class BlockEnergyWitness
        {
            internal int Sweep, Width, Window;
            internal long Generation, Epoch;
            internal int[] Components;
            internal double[] RowResidualBefore, RowResidualTrial, RowScaleBefore, RowScaleTrial;
            internal int[] Ports;
            internal double[][] Rows;
            internal double[] Before, After, Neighbours, F0;
            internal double[,] Y;
            internal double Lower, Upper;
        }
        internal const string BlockEnergyWitnessKey = "AO.AffineBlockEnergyWitness";
        internal sealed class Result
        {
            internal float[] Pressure;
            internal double[] Flow;
            internal int[] Cells;
            internal double[][] Rows;
            internal double InitialMaxPa, InitialMaxQ;
            internal double InitialCoarseEnergyUpper;
            internal bool InitialCoarseResidualGuard;
            internal double InitialCoarseResidualBefore, InitialCoarseResidualAfter, InitialCoarseResidualLimit;
            internal bool InitialCoarseApplied;
            internal double SeedMaxPa, SeedMaxQ;
            internal double[] InitialResidual, FinalResidual;
            internal readonly List<Frame> Frames = new List<Frame>();
        }
        private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        private static void Need(bool condition, string message)
        { if (!condition) throw new InvalidOperationException("GuardedPortBlock: " + message); }

        // Resource admission is a necessary, not sufficient, condition. These
        // existing caps describe the current algorithm, not a physical domain.
        internal enum ResourceKind { GridCells, FullGrilles, CompactPorts, BlockCells, CoarseGroups, CoarseCells }
        internal sealed class ResourceLimitException : InvalidOperationException
        {
            internal readonly ResourceKind Kind;
            internal readonly long Actual, Limit;
            internal ResourceLimitException(ResourceKind kind,long actual,long limit)
                : base("Affine resource cap: " + kind + " " + actual + " > " + limit)
            { Kind=kind; Actual=actual; Limit=limit; }
        }
        private static void Resource(ResourceKind kind,long actual,long limit)
        { if(actual>limit)throw new ResourceLimitException(kind,actual,limit); }
        internal static void RequireAffineGridBudget(int width,int height)
        {
            Need(width>=3 && height>=3,"grid bounds");
            Resource(ResourceKind.GridCells,(long)width*height,MaxCells);
        }
        internal static void RequireFullPortBudget(int count)
        { Resource(ResourceKind.FullGrilles,count,MaxPorts); }
        internal static void RequirePackedResponseBudget(int count,int order,int packed)
        {
            RequireFullPortBudget(count);
            // A valid component partition contains each grille at most once;
            // sum(count_c^2) <= count^2 (or one empty-response sentinel).
            Need(count>0 && order<=count && packed<=Math.Max(1,count*count),"response packing bounds");
        }
        internal static void RequireCoarseBudget(int groups,long cells)
        {
            Resource(ResourceKind.CoarseGroups,groups,MaxCoarseGroups);
            Resource(ResourceKind.CoarseCells,cells,MaxCoarseCells);
        }
        // Before Detach/epoch copies. Check exact storage shape and actual
        // support sizes. Never omit a group or substitute a different operator.
        internal static void RequireAffineResourceBudget(Input a)
        {
            Need(a!=null,"missing input");
            RequireAffineGridBudget(a.Width,a.Height);
            int size=a.Width*a.Height, n=a.Ports==null?0:a.Ports.Length;
            Resource(ResourceKind.CompactPorts,n,MaxPorts);
            Need(n>0,"port bounds");
            foreach(var arr in new[]{a.Pressure,a.Mask,a.Alpha,a.Beta,a.Pn,a.Rhs,a.X,a.Z})
                Need(arr!=null && arr.Length==size,"grid shape");
            Need(a.Omega==null || a.Omega.Length==size,"omega shape");
            Need(a.Y!=null && a.Y.GetLength(0)==n && a.Y.GetLength(1)==n &&
                a.F0!=null && a.F0.Length==n && a.InitialFlow!=null && a.InitialFlow.Length==n,"response shape");
            if(a.AdditionalBlockCells!=null)
            {
                Resource(ResourceKind.BlockCells,a.AdditionalBlockCells.Length,MaxBlockCells);
                Need(a.AdditionalBlockCells.Length>0,"additional block support policy");
                var cells=new HashSet<int>(a.Ports);
                foreach(int c in a.AdditionalBlockCells)
                    Need(cells.Add(c),"invalid additional block cell");
                Resource(ResourceKind.BlockCells,cells.Count,MaxBlockCells);
            }
            if(a.CoarseGroups!=null)
            {
                RequireCoarseBudget(a.CoarseGroups.Length,0);
                Need(a.CoarseGroups.Length>0,"coarse group count");
                long total=0;
                foreach(var cells in a.CoarseGroups)
                {
                    Need(cells!=null && cells.Length>0,"empty coarse group");
                    total+=cells.Length;
                    RequireCoarseBudget(a.CoarseGroups.Length,total);
                }
            }
        }
        // Outward binary64 interval operations. Inputs are exact represented
        // float/double values. No tolerance may turn an uncertain ascent into PASS.
        private struct I
        {
            internal double Lo, Hi;
            internal I(double lo, double hi) { Lo = lo; Hi = hi; }
            internal I(double x) : this(x,x) { }
            private static double Up(double x)
            {
                Need(Finite(x), "interval overflow");
                if (x == 0d) return double.Epsilon;
                return BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(x) + (x > 0 ? 1 : -1));
            }
            private static double Down(double x) => -Up(-x);
            internal static I Add(I a, I b)
            {
                if (a.Lo == 0 && a.Hi == 0) return b;
                if (b.Lo == 0 && b.Hi == 0) return a;
                if(a.Lo==a.Hi&&b.Lo==b.Hi)
                {
                    double v=a.Lo+b.Lo,z=v-a.Lo;
                    double err=(a.Lo-(v-z))+(b.Lo-z);
                    if(Finite(v)&&err==0d)return new I(v);
                }
                return new I(Down(a.Lo+b.Lo), Up(a.Hi+b.Hi));
            }
            internal static I Neg(I a) => new I(-a.Hi,-a.Lo);
            internal static I Mul(I a, I b)
            {
                if ((a.Lo == 0 && a.Hi == 0) || (b.Lo == 0 && b.Hi == 0)) return new I(0);
                double x=a.Lo*b.Lo,y=a.Lo*b.Hi,z=a.Hi*b.Lo,w=a.Hi*b.Hi;
                return new I(Down(Math.Min(Math.Min(x,y),Math.Min(z,w))), Up(Math.Max(Math.Max(x,y),Math.Max(z,w))));
            }
        }
#if RW17
        // The same error-free transform as I.Add. Nonnegative finite single
        // precision faces cannot overflow a double. On any rounding, replay
        // the interval additions, including their outward rounding.
        private static bool ExactFaceAdd(double x,double y,out double sum)
        {
            sum=x+y;
            double z=sum-x;
            return (x-(sum-z))+(y-z)==0d;
        }
        private static I FaceSum(float left,float right,float down,float up)
        {
            Need(float.IsFinite(left)&&left>=0 && float.IsFinite(right)&&right>=0 &&
                 float.IsFinite(down)&&down>=0 && float.IsFinite(up)&&up>=0,"invalid face");
            if(ExactFaceAdd(left,right,out double lr) && ExactFaceAdd(lr,down,out double lrd) &&
               ExactFaceAdd(lrd,up,out double total) && total!=0d) return new I(total);
            I sum=I.Add(new I(0),new I(left));
            sum=I.Add(sum,new I(right));
            sum=I.Add(sum,new I(down));
            return I.Add(sum,new I(up));
        }
#endif
        private static float Diag(Input a,int c)
            => a.X[c-1]+a.X[c]+a.Z[c-a.Width]+a.Z[c]+a.Alpha[c]+a.Beta[c];
        internal static bool InteriorBoundaryCovered(double cross, float diagonal) => 2d * cross > diagonal;
        private static int Neighbour(int c,int w,int k) => k==0?c-1:k==1?c+1:k==2?c-w:c+w;
        private static float Face(Input a,int c,int k) => k==0?a.X[c-1]:k==1?a.X[c]:k==2?a.Z[c-a.Width]:a.Z[c];
        private static double[] Affine(Input a,float[] p)
        {
            int n=a.Ports.Length; var f=new double[n];
            for(int g=0;g<n;g++) { double v=a.F0[g]; for(int h=0;h<n;h++) v+=a.Y[g,h]*p[a.Ports[h]]; f[g]=v; }
            return f;
        }
        // The seed flow RequireAffineSeed screens (native and affine
        // terminal flow, Q), read-only. NaN when any value is not finite.
        internal static double SeedFlowPeak(Input a)
        {
            double peak=0;
            var f=Affine(a,a.Pressure);
            for(int g=0;g<f.Length;g++)
            {
                double q=Math.Max(Math.Abs(a.InitialFlow[g]),Math.Abs(f[g]))/a.FPerQ;
                if(!Finite(q))return double.NaN;
                peak=Math.Max(peak,q);
            }
            return peak;
        }
        private static void ObservationLimits(Input a,bool inspectSeed,bool detachedHighSeed,out double paLimit,out double qLimit)
        {
            // The explicitly authorized witness can inspect a larger unaccepted seed only.
            // Every adopted iterate uses the ordinary configured envelope.
            Need(!detachedHighSeed || inspectSeed,"detached high seed observation scope");
            qLimit=inspectSeed?(detachedHighSeed?400d:MaxQ):a.FlowLimitQ;
            paLimit=inspectSeed && detachedHighSeed?4500d:a.PressureLimitPa;
        }
        internal enum SeedPolicy { WorkingOnly, InitialCoarse, HighInitialCoarse, DetachedFourPort }
        internal enum SeedDisposition { Working, CoarseSeedOnly }
        internal enum SeedQuantity { PressurePa, FlowQ }
        internal sealed class SeedEnvelopeException : InvalidOperationException
        {
            internal readonly SeedQuantity Quantity;
            internal readonly int Index;
            internal readonly double Actual, Limit;
            internal SeedEnvelopeException(SeedQuantity quantity,int index,double actual,double limit)
                : base("Affine initial " + (quantity==SeedQuantity.PressurePa?"pressure envelope cell=":"working flow envelope port=")
                    + index + " actual=" + actual.ToString("R",CultureInfo.InvariantCulture)
                    + " limit=" + limit.ToString("R",CultureInfo.InvariantCulture))
            { Quantity=quantity; Index=index; Actual=actual; Limit=limit; }
        }
        // Called after the full resource/shape preflight, under the existing
        // owner, before Detach. Classify actual represented pressure and both
        // supplied and affine seed flows, not fixture name or solve ordinal.
        // initializeCoarse is caller authority, NOT inferred from magnitude.
        // The native evaluator, exact equality, row/factor and energy guards
        // remain mandatory in SolveCore. No scratch mutation or callback here.
        internal static SeedDisposition RequireAffineSeed(Input a,bool initializeCoarse,bool detachedHighSeed=false)
#if RW17
            => RequireAffineSeed(a,initializeCoarse,detachedHighSeed,out _);

        internal static SeedDisposition RequireAffineSeed(Input a,bool initializeCoarse,bool detachedHighSeed,out double peak)
#endif
        {
            Need(Finite(a.PaPerUnit)&&a.PaPerUnit>0&&Finite(a.FPerQ)&&a.FPerQ>0,"scales");
            Need(Finite(a.PressureLimitPa)&&a.PressureLimitPa>0&&a.PressureLimitPa<=MaxPa
                &&Finite(a.FlowLimitQ)&&a.FlowLimitQ>0&&a.FlowLimitQ<=MaxQ,"guard envelope configuration");
            ObservationLimits(a,initializeCoarse,detachedHighSeed,out double paLimit,out double qLimit);
            bool working=true;
            Need(a.PressureGuardCells==null || a.PressureGuardCells.Length==a.Pressure.Length,"pressure guard domain shape");
#if RW17
            peak=0;
            // With a guard domain the fast path skips unguarded cells above the
            // limit; the peak covers every other cell.
            if(TryObserveMaximum(a.Pressure,a.PaPerUnit,paLimit,ref peak,a.PressureGuardCells))
                working=peak<=a.PressureLimitPa;
            else
#endif
            for(int i=0;i<a.Pressure.Length;i++)
            {
                double pa=Math.Abs((double)a.Pressure[i])*a.PaPerUnit;
                Need(Finite(pa),"nonfinite initial pressure");
                if(!Guarded(a,i))continue;
                if(pa>paLimit)throw new SeedEnvelopeException(SeedQuantity.PressurePa,i,pa,paLimit);
#if RW17
                peak=Math.Max(peak,pa);
#endif
                if(pa>a.PressureLimitPa)working=false;
            }
            foreach(int c in a.Ports)Need(c>=0 && c<a.Pressure.Length,"invalid port cell");
            var f=Affine(a,a.Pressure);
            for(int g=0;g<f.Length;g++)
            {
                double nativeQ=Math.Abs(a.InitialFlow[g])/a.FPerQ, affineQ=Math.Abs(f[g])/a.FPerQ;
                Need(Finite(nativeQ)&&Finite(affineQ),"nonfinite initial flow");
                double q=Math.Max(nativeQ,affineQ);
                if(q>qLimit)throw new SeedEnvelopeException(SeedQuantity.FlowQ,g,q,qLimit);
                if(q>a.FlowLimitQ)working=false;
            }
            return working?SeedDisposition.Working:SeedDisposition.CoarseSeedOnly;
        }
#if RW17
        // With positive finite scaling the largest magnitude has the largest
        // converted pressure. Check finiteness before Max can hide a NaN.
        // Fall back to the ordered scan on any violation for the exact witness.
        // A cell outside the guard domain above the limit (a sealed
        // room) no longer drops every observation to the scalar
        // loop. Only its vector is checked per cell; it is left out of the
        // peak, as in the scalar loop. Any guarded cell above the limit still
        // returns false, so the scalar loop reports it.
        private static bool TryObserveMaximum(float[] p,double scale,double limit,ref double maxPa,bool[] guard=null)
        {
            if(!Vector.IsHardwareAccelerated || !Finite(scale) || scale<=0) return false;
            var largest=Vector<float>.Zero;
            var finite=new Vector<float>(float.MaxValue);
            float units=(float)(limit/scale);
            var within=new Vector<float>(guard==null || !(units<float.MaxValue) ? float.MaxValue : units);
            double peak=0;
            int i=0;
            for(;i<=p.Length-Vector<float>.Count;i+=Vector<float>.Count)
            {
                var magnitude=Vector.Abs(new Vector<float>(p,i));
                if(!Vector.LessThanOrEqualAll(magnitude,finite)) return false;
                if(Vector.LessThanOrEqualAll(magnitude,within)) { largest=Vector.Max(largest,magnitude); continue; }
                for(int k=i;k<i+Vector<float>.Count;k++)
                {
                    double m=Math.Abs((double)p[k]);
                    if(m*scale>limit && !guard[k]) continue;
                    peak=Math.Max(peak,m);
                }
            }
            for(int j=0;j<Vector<float>.Count;j++) peak=Math.Max(peak,largest[j]);
            for(;i<p.Length;i++)
            {
                double m=Math.Abs((double)p[i]);
                if(guard!=null && m*scale>limit && !guard[i]) continue;
                peak=Math.Max(peak,m);
            }
            double pa=peak*scale;
            if(!Finite(pa)||pa>limit) return false;
            maxPa=Math.Max(maxPa,pa);
            return true;
        }
#endif
        internal static bool Guarded(Input a,int cell) => a.PressureGuardCells==null || a.PressureGuardCells[cell];
        private static double[] Observe(Input a,float[] p,ref double maxPa,ref double maxQ,bool inspectSeed=false,bool detachedHighSeed=false)
        {
            ObservationLimits(a,inspectSeed,detachedHighSeed,out double paLimit,out double qLimit);
#if RW17
            if(!TryObserveMaximum(p,a.PaPerUnit,paLimit,ref maxPa,a.PressureGuardCells))
#endif
            for(int i=0;i<p.Length;i++)
            {
                double pa=Math.Abs((double)p[i])*a.PaPerUnit;
                if(!Finite(pa))Need(false,"pressure envelope cell="+i+" Pa="+pa.ToString("R",CultureInfo.InvariantCulture));
                if(!Guarded(a,i))continue;
                if(pa>paLimit)Need(false,"pressure envelope cell="+i+" Pa="+pa.ToString("R",CultureInfo.InvariantCulture));
                maxPa=Math.Max(maxPa,pa);
            }
            var f=Affine(a,p); var native=new double[f.Length];
            if(a.Evaluate!=null) a.Evaluate(p,native); else Array.Copy(f,native,f.Length);
            for(int g=0;g<f.Length;g++)
            {
                double q=Math.Abs(native[g])/a.FPerQ;
                if(!Finite(q)||q>qLimit||!Finite(f[g])||Math.Abs(f[g])/a.FPerQ>qLimit)
                    Need(false,"working flow envelope port="+g+" Q="+q.ToString("R",CultureInfo.InvariantCulture));
                Need(Math.Abs(native[g]-f[g])<=1e-12*Math.Max(1d,Math.Abs(f[g])),"native affine disagreement");
                maxQ=Math.Max(maxQ,Math.Max(q,Math.Abs(f[g])/a.FPerQ));
            }
            return native;
        }
        // Full interior active-row residual in diagonal-scaled Pa units. This
        // is a native diagnostic, not the pressure error or a mass ledger.
#if RW17
        private static double[] Residual(Input a,float[] p,double[] flow,int[] slot)
        {
            // The block slot map already covers all port cells. Sum duplicate
            // ports in grille order only on those rows, without a dense buffer.
#else
        private static double[] Residual(Input a,float[] p,double[] flow)
        {
            var portFlow=new double[p.Length];
            for(int g=0;g<a.Ports.Length;g++)portFlow[a.Ports[g]]+=flow[g];
#endif
            double sum=0,max=0;int count=0;
            for(int z=1;z<a.Height-1;z++)for(int x=1;x<a.Width-1;x++)
            {
                int c=z*a.Width+x;if(a.Mask[c]<=0)continue;
#if RW17
                double portFlow=0;
                if(slot[c]>=0)
                    for(int g=0;g<a.Ports.Length;g++) if(a.Ports[g]==c) portFlow+=flow[g];
                double d=Diag(a,c), r=(double)a.Rhs[c]+(double)a.Alpha[c]*a.Pn[c]-d*p[c]-portFlow;
                r+=(double)a.X[c-1]*p[c-1];
                r+=(double)a.X[c]*p[c+1];
                r+=(double)a.Z[c-a.Width]*p[c-a.Width];
                r+=(double)a.Z[c]*p[c+a.Width];
#else
                double d=Diag(a,c), r=(double)a.Rhs[c]+(double)a.Alpha[c]*a.Pn[c]-d*p[c]-portFlow[c];
                for(int k=0;k<4;k++)r+=(double)Face(a,c,k)*p[Neighbour(c,a.Width,k)];
#endif
                double v=Math.Abs(r/d)*a.PaPerUnit;
                Need(Finite(v),"nonfinite full-row residual");sum+=v*v;max=Math.Max(max,v);count++;
            }
            Need(count>0&&Finite(sum),"invalid full-row residual");
            return new[]{(double)count,Math.Sqrt(sum/count),max};
        }
        // Limited roundoff compatibility, not a general nonsymmetric solver.
        // Adjacent binary64 values have adjacent bit patterns for equal signs.
        private static bool NearSymmetricPair(double x,double y)
        {
            if(!Finite(x)||!Finite(y)||x>0||y>0)return false;
            if(x==y)return true;
            if(x==0||y==0)return false; // preserve structural zeros
            long a=BitConverter.DoubleToInt64Bits(x),b=BitConverter.DoubleToInt64Bits(y);
            return Math.Abs(a-b)<=4;
        }
        private static void SymmetricPreconditioner(double[,] b)
        {
            int n=b.GetLength(0);
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                // Only the small factorization matrix is changed. Raw Y/F0
                // remain the source of residual, flow and terminal Record.
                double v=.5*b[i,j]+.5*b[j,i];
                Need(Finite(v),"preconditioner overflow");b[i,j]=b[j,i]=v;
            }
        }
        // Evaluate raw local equations on the actual float stores. For coarse
        // use the projected residual, not the full field norm. The scale is the
        // sum of absolute terms in each projected row, including affine forcing.
        private static double LocalResidual(Input a,float[] p,int[][] groups,out double scale,
            double[] rowResiduals=null,double[] rowScales=null)
        {
            double max=0;scale=0;
            for(int i=0;i<groups.Length;i++)
            {
                var group=groups[i];
                double sum=0,magnitude=0;
                foreach(int c in group)
                {
                    double rhs=a.Rhs[c],storage=(double)a.Alpha[c]*a.Pn[c],diag=(double)Diag(a,c)*p[c];
                    double r=rhs+storage-diag;
                    magnitude+=Math.Abs(rhs)+Math.Abs(storage)+Math.Abs(diag);
                    for(int k=0;k<4;k++)
                    {
                        double v=(double)Face(a,c,k)*p[Neighbour(c,a.Width,k)];r+=v;magnitude+=Math.Abs(v);
                    }
                    for(int g=0;g<a.Ports.Length;g++)if(a.Ports[g]==c)
                    {
                        r-=a.F0[g];magnitude+=Math.Abs(a.F0[g]);
                        for(int h=0;h<a.Ports.Length;h++)
                        {
                            double v=a.Y[g,h]*p[a.Ports[h]];r-=v;magnitude+=Math.Abs(v);
                        }
                    }
                    sum+=r;
                }
                Need(Finite(sum)&&Finite(magnitude),"nonfinite local raw residual");
                double residual=Math.Abs(sum);
                if(rowResiduals!=null)rowResiduals[i]=residual;
                if(rowScales!=null)rowScales[i]=magnitude;
                max=Math.Max(max,residual);scale=Math.Max(scale,magnitude);
            }
            return max;
        }
        private static void CheckStoredResidual(Input a,int[][] groups,float[] old,float[] p,
            out double before,out double after,out double limit)
        {
            double s0,s1;
            before=LocalResidual(a,old,groups,out s0);after=LocalResidual(a,p,groups,out s1);
            // A local direct correction should substantially reduce its raw
            // residual unless it is already at the float32 store floor.
            // Eight binary32 unit roundoffs times the row term scale are a
            // trial screen, not a physical tolerance or an energy proof.
            limit=Math.Max(.5*before, (8d/16777216d)*Math.Max(s0,s1));
            Need(Finite(limit)&&after<=limit,"stored raw local residual did not contract");
        }
        private static double[,] Factor(double[,] b)
        {
            int n=b.GetLength(0); var l=new double[n,n]; double scale=0;
            for(int i=0;i<n;i++) scale=Math.Max(scale,b[i,i]);
            for(int i=0;i<n;i++) for(int j=0;j<=i;j++)
            {
                double v=b[i,j]; for(int k=0;k<j;k++) v-=l[i,k]*l[j,k];
                if(i==j) { Need(Finite(v)&&v>1e-10*scale,"singular or weak port pivot"); l[i,j]=Math.Sqrt(v); }
                else { l[i,j]=v/l[j,j]; Need(Finite(l[i,j]),"factor overflow"); }
            }
            return l;
        }
        private static double[,] CheckedPortFactor(double[,] b)
        {
            int m=b.GetLength(0);
            var l=Factor(b);
            // Small, bounded block: estimate infinity condition via inverse columns.
            double bn=0,invn=0; var sums=new double[m];
            for(int i=0;i<m;i++) { double s=0;for(int j=0;j<m;j++)s+=Math.Abs(b[i,j]);bn=Math.Max(bn,s); var unit=new double[m];unit[i]=1;var inv=SolveFactor(l,unit);for(int j=0;j<m;j++)sums[j]+=Math.Abs(inv[j]); }
            foreach(double s in sums)invn=Math.Max(invn,s);
            Need(Finite(bn*invn)&&bn*invn<=1e10,"ill-conditioned port block");
            return l;
        }
        private static double[] SolveFactor(double[,] l,double[] r)
        {
            int n=r.Length; var x=(double[])r.Clone();
            for(int i=0;i<n;i++) { for(int j=0;j<i;j++) x[i]-=l[i,j]*x[j]; x[i]/=l[i,i]; }
            for(int i=n-1;i>=0;i--) { for(int j=i+1;j<n;j++) x[i]-=l[j,i]*x[j]; x[i]/=l[i,i]; }
            return x;
        }
        // Real Jet only: evaluate the local free pressure and compliance
        // of the common inlet distribution. This never accepts/stores a pressure
        // proposal. The ordinary affine block still owns every pressure write.
        internal static void SharedInletResponse(Input a,int[] inlet,float[] weights,out double free,out double resistance)
        {
            var set=new SortedSet<int>(a.Ports);foreach(int c in a.AdditionalBlockCells)Need(set.Add(c),"shared inlet duplicate block cell");
            Need(set.Count>0 && set.Count<=MaxBlockCells && inlet.Length==weights.Length,"shared inlet shape");
            var cells=new int[set.Count];set.CopyTo(cells);int n=cells.Length;
            var b=new double[n,n];var r=new double[n];var w=new double[n];
            for(int i=0;i<n;i++)
            {
                int c=cells[i];Need(c%a.Width>0 && c%a.Width<a.Width-1 && c/a.Width>0 && c/a.Width<a.Height-1 && a.Mask[c]>0,"shared inlet cell");
                b[i,i]=Diag(a,c);r[i]=(double)a.Rhs[c]+(double)a.Alpha[c]*a.Pn[c];
                for(int k=0;k<4;k++)
                {
                    int nb=Neighbour(c,a.Width,k),j=Array.BinarySearch(cells,nb);double f=Face(a,c,k);
                    if(j>=0)b[i,j]-=f;else r[i]+=f*a.Pressure[nb];
                }
            }
            for(int g=0;g<a.Ports.Length;g++)
            {
                int i=Array.BinarySearch(cells,a.Ports[g]);r[i]-=a.F0[g];
                for(int h=0;h<a.Ports.Length;h++)b[i,Array.BinarySearch(cells,a.Ports[h])]+=a.Y[g,h];
            }
            for(int i=0;i<n;i++)
            {
                I margin=new I(b[i,i]);
                for(int j=0;j<n;j++)if(i!=j)
                { Need(Finite(b[i,j]) && b[i,j]<=0d && NearSymmetricPair(b[i,j],b[j,i]),"shared inlet symmetry");margin=I.Add(margin,new I(b[i,j])); }
                Need(margin.Lo>0 && Finite(r[i]),"shared inlet row margin");
            }
            SymmetricPreconditioner(b);
            for(int j=0;j<inlet.Length;j++)
            {
                int i=Array.BinarySearch(cells,inlet[j]);Need(i>=0 && Finite(weights[j]) && weights[j]>0f,"shared inlet weight");w[i]+=weights[j];
            }
            var l=Factor(b);var p0=SolveFactor(l,r);var p1=SolveFactor(l,w);
            free=0d;resistance=0d;for(int i=0;i<n;i++){free+=w[i]*p0[i];resistance+=w[i]*p1[i];}
            Need(Finite(free) && Finite(resistance) && resistance>0d,"shared inlet response");
        }
        internal static bool ValidJacobiWeight(Input a) => a.JacobiWeight>0f && a.JacobiWeight<=1f
            && (a.Omega==null || a.JacobiWeight==1f);
        private static void Smooth(Input a,float[] read,float[] write,int[] slot,int color)
        {
            int w=a.Width;
#if RW17
            int stride=color<0?1:2;
            for(int z=1;z<a.Height-1;z++) for(int x=color<0?1:1+((1+z+color)&1);x<w-1;x+=stride)
            {
                int c=z*w+x;
                if(slot[c]>=0) continue;
#else
            for(int z=1;z<a.Height-1;z++) for(int x=1;x<w-1;x++)
            {
                int c=z*w+x;
                if(color>=0 && ((x+z)&1)!=color || slot[c]>=0) continue;
#endif
                if(a.Mask[c]<=0f) { write[c]=0; continue; }
                float d=Diag(a,c);
                float gs=(a.Rhs[c]+a.Alpha[c]*a.Pn[c]+read[c-1]*a.X[c-1]+read[c+1]*a.X[c]
                          +read[c-w]*a.Z[c-w]+read[c+w]*a.Z[c])/d;
                // Preserve the original direct store for unit Jacobi and the SOR path.
                write[c]=color<0?(a.JacobiWeight==1f?gs:read[c]+a.JacobiWeight*(gs-read[c]))
                    :read[c]+a.Omega[c]*(gs-read[c]);
            }
        }
        // Build the Galerkin matrix for the same represented operator as the
        // implicit port block. Reuse native group membership, not the legacy
        // alpha+beta diagonal identity (float32 diagonal rounding matters).
        private sealed class Coarse
        {
            internal int[] Group;
            internal int[][] Cells;
            internal double[,] Factor;
        }
        private static Coarse BuildCoarse(Input a,bool approximate)
        {
            if(a.CoarseGroups==null)return null;
            int n=a.CoarseGroups.Length, size=a.Pressure.Length, total=0;
            Need(n>0&&n<=MaxCoarseGroups,"coarse group count");
            var c=new Coarse{Group=new int[size],Cells=a.CoarseGroups};
            for(int i=0;i<size;i++)c.Group[i]=-1;
            for(int g=0;g<n;g++)
            {
                Need(c.Cells[g]!=null&&c.Cells[g].Length>0,"empty coarse group");
                total+=c.Cells[g].Length;Need(total<=MaxCoarseCells,"coarse evidence cell cap");
                foreach(int i in c.Cells[g])
                {
                    Need(i>=0&&i<size&&i%a.Width>0&&i%a.Width<a.Width-1&&i/a.Width>0&&i/a.Width<a.Height-1&&a.Mask[i]>0&&c.Group[i]<0,"invalid coarse membership");
                    c.Group[i]=g;
                }
            }
            var mat=new double[n,n];
            for(int g=0;g<n;g++)foreach(int i in c.Cells[g])
            {
                double diag=Diag(a,i);
                for(int k=0;k<4;k++)
                {
                    int j=c.Group[Neighbour(i,a.Width,k)];double f=Face(a,i,k);
                    if(j==g)diag-=f;
                    else if(j>=0&&(approximate||j>g))mat[g,j]-=f;
                }
                mat[g,g]+=diag;
            }
            for(int g=0;g<a.Ports.Length;g++)for(int h=0;h<a.Ports.Length;h++)
            {
                int i=c.Group[a.Ports[g]],j=c.Group[a.Ports[h]];
                if(i>=0&&j>=0&&(approximate||j>=i))mat[i,j]+=a.Y[g,h];
            }
            if(approximate)SymmetricPreconditioner(mat);
            else for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)mat[j,i]=mat[i,j];
            c.Factor=Factor(mat);return c;
        }
        private static double[] ApplyCoarse(Input a,Coarse c,float[] p,double[] flow,Frame frame,bool affine)
        {
            int n=c.Cells.Length;
            var projected=new double[n];var old=(float[])p.Clone();var delta=new I[p.Length];
            var rows=new List<double[]>();var residual=new List<I>();
            for(int g=0;g<n;g++)foreach(int i in c.Cells[g])
            {
                double d=Diag(a,i),v=old[i];
                I r=I.Add(new I(a.Rhs[i]),I.Mul(new I(a.Alpha[i]),new I(a.Pn[i])));
                r=I.Add(r,I.Neg(I.Mul(new I(d),new I(v))));
                double sum=(double)a.Rhs[i]+(double)a.Alpha[i]*a.Pn[i]-d*v;
                var row=new double[]{i,g,d,a.Rhs[i],a.Alpha[i],a.Pn[i],a.Beta[i],Face(a,i,0),Face(a,i,1),Face(a,i,2),Face(a,i,3),v,0,0,0,0,0};
                for(int k=0;k<4;k++)
                {
                    double f=Face(a,i,k),near=old[Neighbour(i,a.Width,k)];row[13+k]=near;
                    sum+=f*near;r=I.Add(r,I.Mul(new I(f),new I(near)));
                }
                for(int j=0;j<a.Ports.Length;j++)if(a.Ports[j]==i)
                {
                    sum-=flow[j];r=I.Add(r,new I(-a.F0[j]));
                    for(int h=0;h<a.Ports.Length;h++)r=I.Add(r,I.Neg(I.Mul(new I(a.Y[j,h]),new I(old[a.Ports[h]]))));
                }
                projected[g]+=sum;rows.Add(row);residual.Add(r);
            }
            var shift=SolveFactor(c.Factor,projected);
            foreach(var row in rows)
            {
                int i=(int)row[0],g=(int)row[1];float v=(float)(old[i]+shift[g]);
                Need(Finite(v),"nonfinite coarse store");p[i]=v;row[12]=v;
                delta[i]=v==old[i]?new I(0):I.Add(new I(v),new I(-old[i]));
            }
            I energy=new I(0);
            if(!frame.ResidualGuardUsed)for(int k=0;k<rows.Count;k++)
            {
                var row=rows[k];int i=(int)row[0];I bd=I.Mul(new I(row[2]),delta[i]);
                for(int j=0;j<4;j++)bd=I.Add(bd,I.Mul(new I(-Face(a,i,j)),delta[Neighbour(i,a.Width,j)]));
                for(int j=0;j<a.Ports.Length;j++)if(a.Ports[j]==i)
                    for(int h=0;h<a.Ports.Length;h++)bd=I.Add(bd,I.Mul(new I(a.Y[j,h]),delta[a.Ports[h]]));
                energy=I.Add(energy,I.Mul(delta[i],I.Add(I.Neg(residual[k]),I.Mul(new I(.5),bd))));
            }
            if(frame.ResidualGuardUsed)
            {
                CheckStoredResidual(a,c.Cells,old,p,out frame.CoarseResidualBefore,out frame.CoarseResidualAfter,out frame.CoarseResidualLimit);
                frame.CoarseEnergyUpper=double.NaN;
            }
            else
            {
                Need(Finite(energy.Hi),"nonfinite stored coarse energy");
                if(affine && energy.Hi>0)
                {
                    // No relaxation of the energy criterion: discard the
                    // entire finite trial. Observe even the rejected scratch
                    // first so pressure/flow bounds and affine agreement remain
                    // hard failures. Retain the completed fine/block sweep.
                    Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                    Array.Copy(old,p,p.Length);
                    foreach(var row in rows) row[12]=row[11];
                    Array.Clear(shift,0,shift.Length);
                    frame.CoarseSkippedEnergy=true;
                    frame.CoarseSkippedEnergyUpper=energy.Hi;
                    frame.CoarseEnergyUpper=double.NaN;
                }
                else
                {
                    Need(energy.Hi<=0,"uncertified stored coarse energy");
                    frame.CoarseEnergyUpper=energy.Hi;
                }
            }
            frame.CoarseRows=rows.ToArray();frame.CoarseShift=shift;
            frame.CoarsePorts=new double[a.Ports.Length];for(int g=0;g<a.Ports.Length;g++)frame.CoarsePorts[g]=p[a.Ports[g]];
            frame.CoarseFlow=Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
            return frame.CoarseFlow;
        }
        internal static Result Solve(Input a,int rejectAfter=0)
            => SolveCore(a,rejectAfter,false);

        // Explicit affine entry. Existing callers retain the passive
        // gate; no affine opt-in is stored on the shared Input object.
        internal static Result SolveAffine(Input a,int rejectAfter=0,Action<int,long> timing=null)
            => SolveCore(a,rejectAfter,true,timing);

        // Optional detached timing sink: sequential, non-overlapping windows only.
        // Stage indices are owned by the bounded timing observer.
        private static long TimingStamp(Action<int,long> timing)
            => timing==null?0L:System.Diagnostics.Stopwatch.GetTimestamp();
        private static long TimingMark(Action<int,long> timing,long start,int stage)
        {
            if(timing==null)return 0L;
            long end=System.Diagnostics.Stopwatch.GetTimestamp();
            timing(stage,end-start);
            return System.Diagnostics.Stopwatch.GetTimestamp();
        }
        internal static Result SolveAffineWithInitialCoarse(Input a,Action<int,long> timing=null,bool detachedHighSeed=false)
            => SolveCore(a,0,true,timing,initializeCoarse:true,detachedHighSeed:detachedHighSeed);
        private static Result ValidateRows(Input a,bool affine,bool initializeCoarse,bool detachedHighSeed,out int[] slot,out bool rawSkew)
        {
            Need(a!=null&&a.Width>=3&&a.Height>=3&&(long)a.Width*a.Height<=MaxCells,"grid bounds");
            Need(!detachedHighSeed || (affine && initializeCoarse && a.Sweeps==4 && a.PressureLimitPa==MaxPa && a.FlowLimitQ==40d && !a.DiscardPortStoreFloorTrial),"detached high seed core scope");
            Need(!affine || a.CertifyCombinedDominance,"combined dominance required for affine source");
            Need(!a.DiscardPortStoreFloorTrial || (affine && a.AdditionalBlockCells==null),"port store-floor policy");
            Need(!a.AllowCertifiedExtendedBacktrack || (affine && a.AdditionalBlockCells!=null && a.Omega!=null
                && !initializeCoarse && !detachedHighSeed && !a.DiscardPortStoreFloorTrial),"extended backtrack policy");
            int size=a.Width*a.Height,n=a.Ports==null?0:a.Ports.Length;
            Need(n>0&&n<=MaxPorts&&a.Sweeps>0&&a.Sweeps<=64,"port/sweep bounds");
            Need(Finite(a.PaPerUnit)&&a.PaPerUnit>0&&Finite(a.FPerQ)&&a.FPerQ>0,"scales");
            Need(Finite(a.PressureLimitPa)&&a.PressureLimitPa>0&&a.PressureLimitPa<=MaxPa
                &&Finite(a.FlowLimitQ)&&a.FlowLimitQ>0&&a.FlowLimitQ<=MaxQ,"guard envelope configuration");
            foreach(var arr in new[]{a.Pressure,a.Mask,a.Alpha,a.Beta,a.Pn,a.Rhs,a.X,a.Z})
                Need(arr!=null&&arr.Length==size,"grid shape");
            Need(a.Omega==null||a.Omega.Length==size,"omega shape");
            Need(ValidJacobiWeight(a),"invalid Jacobi weight");
            Need(a.Y!=null&&a.Y.GetLength(0)==n&&a.Y.GetLength(1)==n&&a.F0!=null&&a.F0.Length==n&&a.InitialFlow!=null&&a.InitialFlow.Length==n,"response shape");
            var cells=new SortedSet<int>();
            foreach(int c in a.Ports) { Need(c>=0&&c<size&&c%a.Width>0&&c%a.Width<a.Width-1&&c/a.Width>0&&c/a.Width<a.Height-1&&a.Mask[c]>0,"invalid port cell"); cells.Add(c); }
            if(a.AdditionalBlockCells!=null)
            {
                Need(affine && a.AdditionalBlockCells.Length>0 && a.AdditionalBlockCells.Length<=MaxBlockCells,"additional block support policy");
                foreach(int c in a.AdditionalBlockCells)
                    Need(c>=0&&c<size&&c%a.Width>0&&c%a.Width<a.Width-1&&c/a.Width>0&&c/a.Width<a.Height-1&&a.Mask[c]>0&&cells.Add(c),"invalid additional block cell");
                Need(cells.Count<=MaxBlockCells,"block cell cap");
            }
            var result=new Result {Cells=new int[cells.Count]}; cells.CopyTo(result.Cells);
            slot=new int[size]; for(int c=0;c<size;c++) slot[c]=-1;
            int m=result.Cells.Length;
            for(int i=0;i<m;i++) slot[result.Cells[i]]=i;
            // Passive entry is unchanged. Explicit affine entry permits only
            // near-roundoff pair differences, not changed signs or zero edges.
            rawSkew=false;
            for(int g=0;g<n;g++)
            {
                if(affine) Need(Finite(a.F0[g]),"nonfinite affine source");
                else Need(a.F0[g]==0d,"nonpassive affine source");
                // Exact row sum via a lower bound, with exact pair cancellation
                // allowed for the common two-port null mode.
                double diag=a.Y[g,g]; Need(Finite(diag)&&diag>=0,"response diagonal");
                I sum=new I(0); int offCount=0; double only=0;
                for(int h=0;h<n;h++) if(g!=h)
                {
                    double y=a.Y[g,h],other=a.Y[h,g];
                    Need(Finite(y)&&y<=0&&(y==other||(affine&&NearSymmetricPair(y,other))),"asymmetric/nonpassive response");
                    if(y!=other)rawSkew=true;
                    if(y!=0) {offCount++;only=y;sum=I.Add(sum,new I(-y));}
                }
                if(!a.CertifyCombinedDominance)
                    Need(offCount==0||(offCount==1?diag>=-only:diag>=sum.Hi),"response not certified PSD");
            }
            // Check all active native rows, not just the measured 79-cell patch.
#if RW17
            for(int z=0;z<a.Height;z++) for(int x=0;x<a.Width;x++)
            {
                int c=z*a.Width+x;
                Need(float.IsFinite(a.Mask[c])&&float.IsFinite(a.Pressure[c]),"invalid initial field");
#else
            for(int c=0;c<size;c++)
            {
                Need(Finite(a.Mask[c])&&Finite(a.Pressure[c]),"invalid initial field");
                int x=c%a.Width,z=c/a.Width;
#endif
                if(x==0||x==a.Width-1||z==0||z==a.Height-1||a.Mask[c]<=0)
                { Need(a.Pressure[c]==0f,"nonzero fixed cell"); continue; }
#if RW17
                Need(float.IsFinite(a.Alpha[c])&&a.Alpha[c]>0&&float.IsFinite(a.Beta[c])&&a.Beta[c]>=0&&
                     float.IsFinite(a.Pn[c])&&float.IsFinite(a.Rhs[c]),"invalid atmospheric coefficients");
                I sum=FaceSum(a.X[c-1],a.X[c],a.Z[c-a.Width],a.Z[c]);
                float diagonal=Diag(a,c);
                Need(float.IsFinite(diagonal)&&diagonal>sum.Hi,"nonpositive native row storage");
#else
                Need(Finite(a.Alpha[c])&&a.Alpha[c]>0&&Finite(a.Beta[c])&&a.Beta[c]>=0&&Finite(a.Pn[c])&&Finite(a.Rhs[c]),"invalid atmospheric coefficients");
                I sum=new I(0);
                for(int k=0;k<4;k++) { float f=Face(a,c,k); Need(Finite(f)&&f>=0,"invalid face"); sum=I.Add(sum,new I(f)); }
                Need(Finite(Diag(a,c))&&Diag(a,c)>sum.Hi,"nonpositive native row storage");
#endif
                if(a.CertifyCombinedDominance&&slot[c]>=0)
                {
                    // All cross-cell coefficients are nonpositive. With exact
                    // symmetry, positive combined row sums certify SPD even
                    // if Y has a negative rounding-sized row-sum defect.
                    I margin=I.Add(new I(Diag(a,c)),I.Neg(sum));
                    for(int g=0;g<n;g++)if(a.Ports[g]==c)
                        for(int h=0;h<n;h++)margin=I.Add(margin,new I(a.Y[g,h]));
                    Need(margin.Lo>0,"combined operator not certified SPD");
                    // Positive raw column margins as well as row margins
                    // imply positive symmetric-part margins. No skew interval
                    // energy machinery is needed for this input screen.
                    if(rawSkew)
                    {
                        I column=I.Add(new I(Diag(a,c)),I.Neg(sum));
                        for(int g=0;g<n;g++)if(a.Ports[g]==c)
                            for(int h=0;h<n;h++)column=I.Add(column,new I(a.Y[h,g]));
                        Need(column.Lo>0,"combined column margin not certified");
                    }
                }
                Need(a.Omega==null||Finite(a.Omega[c])&&a.Omega[c]>0&&a.Omega[c]<2,"invalid omega");
            }
            return result;
        }
        private static Result SolveCore(Input a,int rejectAfter,bool affine,Action<int,long> timing=null,bool initializeCoarse=false,bool detachedHighSeed=false)
        {
            long stamp=TimingStamp(timing);
            var result=ValidateRows(a,affine,initializeCoarse,detachedHighSeed,out var slot,out bool rawSkew);
            int size=a.Width*a.Height,n=a.Ports.Length,m=result.Cells.Length;
            stamp=TimingMark(timing,stamp,0);
            var b=new double[m,m]; result.Rows=new double[m][];
            for(int i=0;i<m;i++)
            {
                int c=result.Cells[i]; b[i,i]=Diag(a,c);
                result.Rows[i]=new double[]{c,Diag(a,c),a.Rhs[c],a.Alpha[c],a.Pn[c],a.Beta[c],Face(a,c,0),Face(a,c,1),Face(a,c,2),Face(a,c,3)};
                for(int k=0;k<4;k++) { int j=slot[Neighbour(c,a.Width,k)]; if(j>=0) b[i,j]-=Face(a,c,k); }
            }
            for(int g=0;g<n;g++) for(int h=0;h<n;h++) b[slot[a.Ports[g]],slot[a.Ports[h]]]+=a.Y[g,h];
            bool approximate=rawSkew;
            for(int i=0;i<m;i++) for(int j=0;j<m;j++)
            {
                Need(Finite(b[i,j])&&(affine||b[i,j]==b[j,i]),"assembled block symmetry");
                if(b[i,j]!=b[j,i])approximate=true;
            }
            if(approximate)SymmetricPreconditioner(b);
            var l=CheckedPortFactor(b);
            stamp=TimingMark(timing,stamp,1);
            var coarse=BuildCoarse(a,approximate);
            int[][] blockGroups=approximate?Array.ConvertAll(result.Cells,c=>new[]{c}):null;
            stamp=TimingMark(timing,stamp,2);
            var p=(float[])a.Pressure.Clone();
            double seedPa=0,seedQ=0;
            var flow=initializeCoarse?Observe(a,p,ref seedPa,ref seedQ,inspectSeed:true,detachedHighSeed:detachedHighSeed):Observe(a,p,ref result.InitialMaxPa,ref result.InitialMaxQ);
            for(int g=0;g<n;g++) Need(a.InitialFlow[g]==flow[g],"initial native flow mismatch");
            if(initializeCoarse)
            {
                Need(affine && a.Sweeps==4 && coarse!=null && a.Evaluate!=null,"initial coarse first-window basis/evaluator");
                Need((!approximate || detachedHighSeed) && a.Omega!=null && a.F0.Length==2 && a.F0[0]==0 && a.F0[1]==0,"initial coarse exact passive SOR scope");
                var initialFrame=new Frame {ResidualGuardUsed=approximate};
                // Exact path requires strict interval descent; bounded roundoff path uses raw residual contraction.
                // Neither initial correction may use the affine skip-on-uncertain-energy path.
                flow=ApplyCoarse(a,coarse,p,flow,initialFrame,false);
                result.InitialCoarseApplied=true;
                result.SeedMaxPa=seedPa; result.SeedMaxQ=seedQ;
                result.InitialCoarseEnergyUpper=initialFrame.CoarseEnergyUpper;
                result.InitialCoarseResidualGuard=initialFrame.ResidualGuardUsed;
                result.InitialCoarseResidualBefore=initialFrame.CoarseResidualBefore;
                result.InitialCoarseResidualAfter=initialFrame.CoarseResidualAfter;
                result.InitialCoarseResidualLimit=initialFrame.CoarseResidualLimit;
                if(approximate) Need(initialFrame.ResidualGuardUsed && double.IsNaN(result.InitialCoarseEnergyUpper) && Finite(initialFrame.CoarseResidualBefore) && Finite(initialFrame.CoarseResidualAfter) && Finite(initialFrame.CoarseResidualLimit) && initialFrame.CoarseResidualAfter<=initialFrame.CoarseResidualLimit,"initial coarse raw residual");
                else Need(Finite(result.InitialCoarseEnergyUpper)&&result.InitialCoarseEnergyUpper<=0,"initial coarse initial energy");
                flow=Observe(a,p,ref result.InitialMaxPa,ref result.InitialMaxQ);
                coarse=null; // initialization-only basis in first window
            }
            stamp=TimingMark(timing,stamp,3);
#if RW17
            result.InitialResidual=Residual(a,p,flow,slot);
#else
            result.InitialResidual=Residual(a,p,flow);
#endif
            stamp=TimingMark(timing,stamp,4);
            for(int sweep=1;sweep<=a.Sweeps;sweep++)
            {
                stamp=TimingStamp(timing);
                var frame=new Frame {Before=new double[m],After=new double[m],Neighbours=new double[m*4],ResidualGuardUsed=approximate};
                if(a.Omega==null) { var q=(float[])p.Clone(); Smooth(a,p,q,slot,-1);p=q; }
                else
                {
                    Smooth(a,p,p,slot,0); stamp=TimingMark(timing,stamp,5);
                    Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ); stamp=TimingMark(timing,stamp,6);
                    Smooth(a,p,p,slot,1);
                }
                stamp=TimingMark(timing,stamp,5);
                flow=Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                stamp=TimingMark(timing,stamp,6);
                var oldBlock=approximate?(float[])p.Clone():null;
                var residual=new double[m]; var exactR=new I[m];
                for(int i=0;i<m;i++)
                {
                    int c=result.Cells[i]; double old=p[c];frame.Before[i]=old;
                    double r=(double)a.Rhs[c]+(double)a.Alpha[c]*a.Pn[c]-(double)Diag(a,c)*old;
                    I ri=I.Add(new I(a.Rhs[c]), I.Mul(new I(a.Alpha[c]),new I(a.Pn[c])));
                    ri=I.Add(ri,I.Neg(I.Mul(new I(Diag(a,c)),new I(old))));
                    for(int k=0;k<4;k++) { double v=p[Neighbour(c,a.Width,k)],f=Face(a,c,k); frame.Neighbours[i*4+k]=v; r+=f*v;ri=I.Add(ri,I.Mul(new I(f),new I(v))); }
                    for(int g=0;g<n;g++) if(slot[a.Ports[g]]==i)
                    {
                        r-=flow[g];ri=I.Add(ri,new I(-a.F0[g]));
                        for(int h=0;h<n;h++)ri=I.Add(ri,I.Neg(I.Mul(new I(a.Y[g,h]),new I(p[a.Ports[h]]))));
                    }
                    residual[i]=r;exactR[i]=ri;
                }
                var delta=SolveFactor(l,residual);var d=new I[m];
                for(int i=0;i<m;i++)
                {
                    float q=(float)(frame.Before[i]+delta[i]);Need(Finite(q),"nonfinite port store"); frame.After[i]=q;
                    d[i]=q==frame.Before[i]?new I(0):I.Add(new I(q),new I(-frame.Before[i]));
                }
                I StoredEnergy(I[] change)
                {
                    I energy=new I(0);
                    for(int i=0;i<m;i++)
                    {
                        int c=result.Cells[i];I v=I.Mul(new I(Diag(a,c)),change[i]);
                        for(int k=0;k<4;k++) {int j=slot[Neighbour(c,a.Width,k)];if(j>=0)v=I.Add(v,I.Mul(new I(-Face(a,c,k)),change[j]));}
                        for(int g=0;g<n;g++)if(slot[a.Ports[g]]==i)for(int h=0;h<n;h++)v=I.Add(v,I.Mul(new I(a.Y[g,h]),change[slot[a.Ports[h]]]));
                        energy=I.Add(energy,I.Mul(change[i],I.Add(I.Neg(exactR[i]),I.Mul(new I(.5),v))));
                    }
                    return energy;
                }
                I e=approximate?new I(0):StoredEnergy(d);
                if(!approximate)
                {
                    Need(Finite(e.Hi),"nonfinite stored block energy");
                    if(e.Hi>0 && (a.AdditionalBlockCells!=null || a.DiscardPortStoreFloorTrial))
                    {
                        // Only discard a finite explicitly eligible block proposal if BOTH
                        // old and proposed local rows are already at the existing
                        // binary32 storage floor. Do not publish an ascent or
                        // silently skip a material unresolved block residual.
                        var groups=Array.ConvertAll(result.Cells,c=>new[]{c});
                        // Keep residual and term scale paired for each singleton block row.
                        // Global maxima remain diagnostics only, never the discard predicate.
                        var r0=new double[m];var r1=new double[m];
                        var scale0=new double[m];var scale1=new double[m];
                        double s0,s1;
                        double before=LocalResidual(a,p,groups,out s0,r0,scale0);
                        double trial;
                        try
                        {
                            for(int i=0;i<m;i++)p[result.Cells[i]]=(float)frame.After[i];
                            Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                            trial=LocalResidual(a,p,groups,out s1,r1,scale1);
                        }
                        finally
                        {
                            for(int i=0;i<m;i++)p[result.Cells[i]]=(float)frame.Before[i];
                        }
                        double floor=(8d/16777216d)*Math.Max(s0,s1);
                        bool atFloor=true;
                        for(int i=0;i<m;i++)
                        {
                            double rowFloor=(8d/16777216d)*Math.Max(scale0[i],scale1[i]);
                            if(!Finite(rowFloor)||r0[i]>rowFloor||r1[i]>rowFloor)atFloor=false;
                        }
                        // The whole-block no-op remains subject to the original row floor.
                        // A smaller *nonzero* stored step is a different proposal, not a waiver:
                        // certify the actual rounded delta and protect every unresolved row.
                        if(!atFloor && a.AllowCertifiedExtendedBacktrack)
                        {
                            var proposed=new double[m]; var change=new I[m];
                            var rTry=new double[m]; var scaleTry=new double[m];
                            for(int attempt=1;attempt<=8;attempt++)
                            {
                                double factor=1d/(1<<attempt);
                                for(int i=0;i<m;i++)
                                {
                                    float q=(float)(frame.Before[i]+factor*delta[i]);
                                    Need(Finite(q),"nonfinite extended backtrack store"); proposed[i]=q;
                                    change[i]=q==frame.Before[i]?new I(0):I.Add(new I(q),new I(-frame.Before[i]));
                                }
                                I energy=StoredEnergy(change);
                                if(!Finite(energy.Hi) || energy.Hi>=0d)continue;
                                bool rowsOk=true; double unused;
                                try
                                {
                                    for(int i=0;i<m;i++)p[result.Cells[i]]=(float)proposed[i];
                                    LocalResidual(a,p,groups,out unused,rTry,scaleTry);
                                    for(int i=0;i<m;i++)
                                    {
                                        double rowFloor=(8d/16777216d)*Math.Max(scale0[i],scaleTry[i]);
                                        if(!Finite(rowFloor) || (rTry[i]>rowFloor && !(rTry[i]<r0[i])))rowsOk=false;
                                    }
                                    if(rowsOk)Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                                }
                                finally { for(int i=0;i<m;i++)p[result.Cells[i]]=(float)frame.Before[i]; }
                                if(!rowsOk)continue;
                                Array.Copy(proposed,frame.After,m); e=energy; frame.BlockDampingFactor=factor; break;
                            }
                        }
                        if(a.AdditionalBlockCells!=null && !atFloor && frame.BlockDampingFactor==0d)
                        {
                            var rejection=new InvalidOperationException("GuardedPortBlock: uncertified stored extended block energy: windowSweep="+sweep+" cells="+m
                                +" energyUpper="+e.Hi.ToString("R",CultureInfo.InvariantCulture)
                                +" residualBefore="+before.ToString("R",CultureInfo.InvariantCulture)
                                +" residualTrial="+trial.ToString("R",CultureInfo.InvariantCulture)
                                +" storeFloor="+floor.ToString("R",CultureInfo.InvariantCulture));
                            rejection.Data[BlockEnergyWitnessKey]=new BlockEnergyWitness {
                                Sweep=sweep, Width=a.Width, Ports=a.Ports, Rows=result.Rows, Before=frame.Before,
                                After=frame.After, Neighbours=frame.Neighbours, F0=a.F0, Y=a.Y, Lower=e.Lo, Upper=e.Hi,
                                RowResidualBefore=r0, RowResidualTrial=r1, RowScaleBefore=scale0, RowScaleTrial=scale1
                            };
                            throw rejection;
                        }
                        if(atFloor)
                        {
                            for(int i=0;i<m;i++)frame.After[i]=frame.Before[i];
                            frame.BlockSkippedEnergy=true;
                            frame.BlockSkippedEnergyUpper=e.Hi;
                            frame.BlockSkipResidualBefore=before;
                            frame.BlockSkipResidualTrial=trial;
                            frame.BlockSkipResidualFloor=floor;
                            frame.EnergyUpper=0d; // exact unchanged store
                        }
                    }
                    if(!frame.BlockSkippedEnergy)
                    {
                        if(affine && e.Hi>0)
                        {
                            var rejection=new InvalidOperationException("GuardedPortBlock: uncertified stored block energy");
                            // These detached solver operands are never changed after
                            // throwing. Capture only on rejection, not each sweep.
                            rejection.Data[BlockEnergyWitnessKey]=new BlockEnergyWitness {
                                Sweep=sweep, Width=a.Width, Ports=a.Ports, Rows=result.Rows, Before=frame.Before,
                                After=frame.After, Neighbours=frame.Neighbours, F0=a.F0, Y=a.Y,
                                Lower=e.Lo, Upper=e.Hi
                            };
                            throw rejection;
                        }
                        Need(e.Hi<=0,"uncertified stored block energy");
                        frame.EnergyUpper=e.Hi;
                    }
                }
                for(int i=0;i<m;i++)p[result.Cells[i]]=(float)frame.After[i];
                if(approximate)
                {
                    CheckStoredResidual(a,blockGroups,oldBlock,p,out frame.BlockResidualBefore,out frame.BlockResidualAfter,out frame.BlockResidualLimit);
                    frame.EnergyUpper=double.NaN;
                }
                stamp=TimingMark(timing,stamp,7);
                frame.Flow=Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                if(frame.BlockSkippedEnergy && a.DiscardPortStoreFloorTrial)
                    for(int g=0;g<flow.Length;g++)
                        Need(frame.Flow[g]==flow[g],"discard changed retained flow");
                stamp=TimingMark(timing,stamp,8);
                flow=frame.Flow;
                if(coarse!=null&&(sweep%8==0||sweep==a.Sweeps))
                {
                    stamp=TimingStamp(timing);
                    try { flow=ApplyCoarse(a,coarse,p,flow,frame,affine); }
                    catch(InvalidOperationException ex) { throw new InvalidOperationException("GuardedPortBlock: coarse at sweep "+sweep+": "+ex.Message,ex); }
                    stamp=TimingMark(timing,stamp,9);
                }
                result.Frames.Add(frame);
                Need(rejectAfter!=sweep,"injected rejection after scratch sweep");
            }
            result.Pressure=p;result.Flow=flow;
            stamp=TimingStamp(timing);
#if RW17
            result.FinalResidual=Residual(a,p,flow,slot);
#else
            result.FinalResidual=Residual(a,p,flow);
#endif
            TimingMark(timing,stamp,10);return result;
        }
    }
}
