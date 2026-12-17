#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
#if RW17
using System.Numerics;
#endif

namespace AtmosphereOverhaul.Simulation
{
    // Local preconditioned correction. The raw operator still owns the residual and flow.
    internal static partial class GuardedPortBlock
    {
        private sealed partial class InteriorSystem
        {
            private Input a;
            private readonly int[] grid, ports, portSlot;
            private readonly double[] gridRhs, portRhs;
            internal readonly InteriorKrylov Sparse;
            internal int Capped;
            internal readonly int[] Exclude;
            internal readonly int[][] Rows;
            internal readonly bool Skew;
#if RW17
            internal int PortCount => ports.Length;
            internal int[] PortCells => ports;
#endif

            internal InteriorSystem(Input input, DynamicOperatorEpoch.Topology topology = null, int seed = 0, bool direct = false, bool boundary = false, bool? bounded = null)
            {
                a = input;
                RequireAffineResourceBudget(a);
                Need(a.Omega != null && a.AdditionalBlockCells == null && !a.AllowCertifiedExtendedBacktrack &&
                    !a.DiscardPortStoreFloorTrial, "interior ordinary affine only");
                ports = ValidateRows(a, true, false, false, out portSlot, out Skew).Cells;
                Need(seed == 0 && !direct && boundary, "interior runtime scope");
                RequireAffineSeed(a,false);
                if (a.CoarseGroups != null) BuildCoarse(a, Skew); // Validate the original partition and pivots.
                var cells = new List<int>();
                Exclude = (int[])portSlot.Clone();
                for (int z = 1; z < a.Height-1; z++)
                for (int x = 1; x < a.Width-1; x++)
                {
                    int c = z*a.Width+x;
                    if (portSlot[c] >= 0 || a.Mask[c] <= 0) continue;
                    if (a.Beta[c] != 0)
                    {
                        if (!boundary) continue;
                        // One layer only. A majority of this row's represented
                        // diagonal couples it to the original local unknowns.
                        double cross = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            int j = Neighbour(c,a.Width,k);
                            if (portSlot[j] >= 0 || (a.Mask[j] > 0 && a.Beta[j] == 0 &&
                                j >= a.Width && j < a.Width*(a.Height-1) &&
                                j % a.Width != 0 && j % a.Width != a.Width-1))
                                cross += Face(a,c,k);
                        }
                        if (!InteriorBoundaryCovered(cross,Diag(a,c))) continue;
                    }
                    Exclude[c] = cells.Count;
                    cells.Add(c);
                }
                if (boundary && a.CoarseGroups != null)
                    foreach (int[] group in a.CoarseGroups)
                    foreach (int cell in group) Need(Exclude[cell] >= 0, "interior group coverage");
                grid = cells.ToArray();
                int m = ports.Length;

                Rows = grid.Concat(ports).Select(c => new[] {c}).ToArray();
                gradient = new double[Rows.Length];
                diagonal = Rows.Select(row => (double)Diag(a,row[0])).ToArray();
                for (int g = 0; g < a.Ports.Length; g++)
                for (int h = 0; h < a.Ports.Length; h++)
                    if (a.Ports[g] == a.Ports[h]) diagonal[grid.Length + portSlot[a.Ports[g]]] += a.Y[g,h];
                Need(diagonal.All(d => Finite(d) && d > 0), "interior coordinate curvature");
                gridRhs = new double[grid.Length];
                portRhs = new double[m];
#if RW17
                if (boundary && seed == 0 && bounded != false)
                {
                    // Exact symbolic count; limits unchanged.
                    bool fits = InteriorFactor.FitsExact(a,grid,ports.Length,false,out long fill,out long work);
                    Need(bounded != true || fits, "direct support changed beyond preflight");
                    if (fits && (bounded.HasValue || InteriorFactor.FitsChokeEnvelope(a,portSlot,ports.Length)))
                    {
                        BuildDirect(halo:true);
                        Need(Direct.Nonzeros-grid.Length<=fill && Direct.Work<=work,"direct work exceeded proof");
                        return;
                    }
                }
#endif
                Sparse = new InteriorKrylov(a,grid,ports,boundary);
            }

            internal void Rebind(Input input)
            {
                // The lease covers coefficients, response and layout. Pressure,
                // flow, callback and per-call options remain the caller's inputs.
                RequireAffineResourceBudget(input);
                Need(input.Sweeps > 0 && input.Sweeps <= 64 && !input.AllowCertifiedExtendedBacktrack &&
                    input.InitialFlow != null && input.InitialFlow.Length == input.Ports.Length,
                    "interior window options");
                RequireAffineSeed(input,false);
                for (int z = 0; z < input.Height; z++)
                for (int x = 0; x < input.Width; x++)
                {
                    int c = z*input.Width+x;
                    if (z == 0 || z == input.Height-1 || x == 0 || x == input.Width-1 || input.Mask[c] <= 0)
                        Need(input.Pressure[c] == 0, "nonzero fixed cell");
                }
                a = input;
            }

            private double ResidualAt(int c, float[] p)
            {
                double r = a.Rhs[c] + (double)a.Alpha[c]*a.Pn[c] - (double)Diag(a,c)*p[c];
                for (int k = 0; k < 4; k++) r += (double)Face(a,c,k)*p[Neighbour(c,a.Width,k)];
                return r;
            }

            // Form the continuous direction before making ANY pressure store.
            // For the symmetric local block B <= 2D, rounding a true minimizer
            // by e costs at most e'De. Compare this with the predicted gain
            // r'd/2. This chooses a stencil, never certifies the accepted energy.
            private readonly double[] gradient, diagonal;

            private bool CoordinateRegime(float[] p)
            {
                bool changes = false;
                double gain = 0, cost = 0;
                for (int i = 0; i < Rows.Length; i++)
                {
                    int c = Rows[i][0];
                    double d = i < grid.Length ? gridRhs[i] : portRhs[i-grid.Length];
                    float stored = (float)(p[c] + d);
                    changes |= stored != p[c];
                    double error = ((double)stored - p[c]) - d;
                    gain += gradient[i]*d;
                    cost += diagonal[i]*error*error;
                }
                Need(Finite(gain) && Finite(cost), "interior update scale");
                return changes && gain <= 2d*cost;
            }

            private double CoordinateResidual(int c, float[] p)
            {
                double r = ResidualAt(c,p);
                for (int g = 0; g < a.Ports.Length; g++)
                {
                    if (a.Ports[g] != c) continue;
                    r -= a.F0[g];
                    for (int h = 0; h < a.Ports.Length; h++)
                        r -= a.Y[g,h]*p[a.Ports[h]];
                }
                return r;
            }

            // Minimize each scalar coordinate on the stored grid. The next row
            // consumes this value, so check changed ports before proceeding.
            private void Coordinate(float[] p, Frame frame)
            {
                for (int i = 0; i < Rows.Length; i++)
                {
                    int c = Rows[i][0];
                    double r = CoordinateResidual(c,p);
                    float before = p[c];
                    p[c] = (float)(before + r/diagonal[i]);
                    double coordinatePa = Math.Abs((double)p[c])*a.PaPerUnit;
                    Need(Finite(coordinatePa) && (!Guarded(a,c) || coordinatePa <= a.PressureLimitPa), "coordinate pressure");
                    if (portSlot[c] >= 0 && before != p[c])
                        Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                }
            }

#if RW17
            // Retry the existing scalar minimizer only after the full stored
            // proposal has failed its symmetric energy certificate. Each
            // accepted scalar change has its own certificate against the
            // already updated state; summing these bounds telescopes.
            internal double RetryCertifiedCoordinates(float[] p, Frame frame)
            {
                var energy = new I(0);
                var row = new int[1][];
                for (int i = 0; i < Rows.Length; i++)
                {
                    row[0] = Rows[i];
                    int c = row[0][0];
                    float before = p[c];
                    float next = (float)(before + CoordinateResidual(c,p)/diagonal[i]);
                    double upper = CertifiedInteriorCoordinate(a,row,p,next,out bool retained);
                    if (retained) frame.InteriorRetainedRows++;
                    energy = I.Add(energy,new I(upper));
                    if (portSlot[c] >= 0 && before != p[c])
                        Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                }
                Need(Finite(energy.Hi) && energy.Hi <= 0, "interior retry energy sum");
                return energy.Hi;
            }
#endif

            internal void Correct(float[] p, double[] flow, Frame frame, bool initial)
            {
                for (int i = 0; i < grid.Length; i++) gridRhs[i] = ResidualAt(grid[i],p);
                for (int j = 0; j < ports.Length; j++) portRhs[j] = ResidualAt(ports[j],p);
                for (int g = 0; g < a.Ports.Length; g++) portRhs[portSlot[a.Ports[g]]] -= flow[g];
                Array.Copy(gridRhs,gradient,grid.Length);
                Array.Copy(portRhs,0,gradient,grid.Length,ports.Length);
#if RW17
                if (Direct != null) SolveDirect();
                else
#endif
                {
                    Sparse.Solve(gridRhs,portRhs);
                    if (!Sparse.Converged) Capped++;
                }
                bool coordinate = !Skew && !initial && CoordinateRegime(p);
#if RW17
                frame.InteriorCoordinate = coordinate;
#endif
                if (coordinate) { Coordinate(p,frame); return; }
                for (int j = 0; j < ports.Length; j++) p[ports[j]] = (float)(p[ports[j]] + portRhs[j]);
                for (int i = 0; i < grid.Length; i++) p[grid[i]] = (float)(p[grid[i]] + gridRhs[i]);
            }
        }

        internal sealed class InteriorCache
        {
            private DynamicOperatorEpoch.Lease installed;
            private InteriorSystem system;
            private readonly bool boundary;
            private float[] priorPressure, scratchPressure;
            private double[] priorFlow, priorResidual;
            internal InteriorCache(bool boundary = false) { this.boundary = boundary; }
            internal int Rows => system.Rows.Length;
#if RW17
            internal long FactorEpoch => installed.Version;
            internal long TriangularVisits { get; private set; }
            internal long LiftVisits { get; private set; }
#endif
            internal int Steps => system.Sparse?.Steps ?? 0;
            internal int Capped => system.Capped;
            internal int Reuses => system.Sparse?.Reuses ?? 0;
            internal int Builds { get; private set; }
            internal int LastSteps { get; private set; }
            internal int LastCapped { get; private set; }
            internal int LastReuses { get; private set; }
#if RW17
            internal long BuildWork { get; private set; }
            internal int Nonzeros => system.Direct?.Nonzeros ?? 0;
#endif

            internal Result Run(Input input, DynamicOperatorEpoch epoch, DynamicOperatorEpoch.Lease lease,
                DynamicOperatorEpoch.Topology topology, int sweeps, bool direct = false,
                SeedPolicy entry = SeedPolicy.WorkingOnly, bool capture = false, Action<int,long> timing = null)
            {
                long setup = TimingStamp(timing);
                epoch.RequireCurrent(lease,input,topology);
                Need(sweeps >= 1 && sweeps <= 4, "interior window length");
#if RW17
                BuildWork = 0;
#endif
                Need(!direct && entry == SeedPolicy.WorkingOnly, "interior entry");
                const int seed = 0;
                bool rebuild = !ReferenceEquals(lease,installed);
                if (rebuild)
                {
                    Need(!boundary || !direct, "boundary extension only in iterative solve");
                    // The first preflight fixes the backend for this solve.
                    bool? selected = system == null ? (bool?)null : system.Sparse == null;
                    system = new InteriorSystem(input,topology,seed,direct,boundary,selected);
#if RW17
                    BuildWork = system.Direct?.Work ?? 0;
#endif
                    priorResidual = null;
                    installed = lease;
                    Builds++;
                }
                else
                {
                    system.Rebind(input);
                }
#if RW17
                long m = system.PortCount, n = Rows-m;
                TriangularVisits = Nonzeros == 0 ? 0 : (sweeps+(rebuild?m:0))*(2L*Nonzeros-n);
                LiftVisits = Nonzeros == 0 ? 0 : sweeps*m*n;
#endif
                int steps = direct ? 0 : Steps, capped = Capped, reuses = direct ? 0 : Reuses;
                // A frozen interval can have shared endpoints. Reuse a full
                // residual only for the identical represented rows, flow and
                // pressure. Never borrow the caller's mutable arrays.
                bool same = priorResidual != null &&
                    priorPressure.AsSpan().SequenceEqual(input.Pressure) &&
                    priorFlow.AsSpan().SequenceEqual(input.InitialFlow);
                TimingMark(timing,setup,0);
                // Never expose scratch as a result or checkpoint. Each store copies
                // the entire current field before evaluating its energy.
                if (scratchPressure == null || scratchPressure.Length != input.Pressure.Length)
                    scratchPressure = new float[input.Pressure.Length];
                var result = InteriorSweeps(input,system,sweeps,true,seed,same ? priorResidual : null,capture,timing,scratchPressure);
                if (priorPressure == null || priorPressure.Length != result.Pressure.Length)
                    priorPressure = new float[result.Pressure.Length];
                Array.Copy(result.Pressure,priorPressure,priorPressure.Length);
                priorFlow = (double[])result.Flow.Clone();
                if (priorResidual == null || priorResidual.Length != result.FinalResidual.Length)
                    priorResidual = new double[result.FinalResidual.Length];
                Array.Copy(result.FinalResidual,priorResidual,priorResidual.Length);
                LastSteps = direct ? 0 : Steps-steps;
                LastCapped = Capped-capped;
                LastReuses = direct ? 0 : Reuses-reuses;
                epoch.RequireCurrent(lease,input,topology);
                return result;
            }
        }

#if RW17
        private static readonly Vector<int> Alternating = AlternatingLanes();
        private static Vector<int> AlternatingLanes()
        {
            var lanes=new int[Vector<int>.Count];
            for(int i=0;i<lanes.Length;i+=2) lanes[i]=-1;
            return new Vector<int>(lanes);
        }
#endif

        // Both colors are in-place. Start each chunk on this color, preserving
        // the opposite lanes and excluded rows exactly, including signed zero.
        private static void SmoothExterior(Input a,float[] p,int[] slot,int color)
        {
#if RW17
            if(!Vector.IsHardwareAccelerated)
            {
                Smooth(a,p,p,slot,color);
                return;
            }
            int w=a.Width;
            for(int z=1;z<a.Height-1;z++)
            {
                int c=z*w+1+((1+z+color)&1),end=z*w+w-1;
                for(;c<=end-Vector<float>.Count;c+=Vector<float>.Count)
                {
                    var selected=Alternating & Vector.LessThan(new Vector<int>(slot,c),Vector<int>.Zero);
                    var active=selected & Vector.GreaterThan(new Vector<float>(a.Mask,c),Vector<float>.Zero);
                    var old=new Vector<float>(p,c);
                    var next=Vector<float>.Zero;
                    if(!Vector.EqualsAll(active,Vector<int>.Zero))
                    {
                        var left=new Vector<float>(a.X,c-1);
                        var right=new Vector<float>(a.X,c);
                        var up=new Vector<float>(a.Z,c-w);
                        var down=new Vector<float>(a.Z,c);
                        var alpha=new Vector<float>(a.Alpha,c);
                        var d=left+right+up+down+alpha+new Vector<float>(a.Beta,c);
                        var rhs=new Vector<float>(a.Rhs,c)+alpha*new Vector<float>(a.Pn,c)
                            +new Vector<float>(p,c-1)*left+new Vector<float>(p,c+1)*right
                            +new Vector<float>(p,c-w)*up+new Vector<float>(p,c+w)*down;
                        // Only active exterior rows have a guaranteed positive diagonal.
                        var gs=rhs/Vector.ConditionalSelect(active,d,Vector<float>.One);
                        next=Vector.ConditionalSelect(active,old+new Vector<float>(a.Omega,c)*(gs-old),Vector<float>.Zero);
                    }
                    Vector.ConditionalSelect(selected,next,old).CopyTo(p,c);
                }
                for(;c<end;c+=2)
                {
                    if(slot[c]>=0)continue;
                    if(a.Mask[c]<=0f){p[c]=0;continue;}
                    float gs=(a.Rhs[c]+a.Alpha[c]*a.Pn[c]+p[c-1]*a.X[c-1]+p[c+1]*a.X[c]
                        +p[c-w]*a.Z[c-w]+p[c+w]*a.Z[c])/Diag(a,c);
                    p[c]+=a.Omega[c]*(gs-p[c]);
                }
            }
#else
            Smooth(a,p,p,slot,color);
#endif
        }

        private static Result InteriorSweeps(Input a, InteriorSystem system, int sweeps, bool diagnostics, int seed = 0, double[] sharedResidual = null, bool capture = false, Action<int,long> timing = null,
            float[] scratch = null)
        {
            long stamp = TimingStamp(timing);
            var result = new Result();
            if (capture) result.Cells = Array.ConvertAll(system.Rows,row => row[0]);
            var p = (float[])a.Pressure.Clone();
            var old = scratch ?? new float[p.Length];
            var flow = Observe(a,p,ref result.InitialMaxPa,ref result.InitialMaxQ,seed != 0,seed == 4000);
            Need(flow.SequenceEqual(a.InitialFlow), "interior entry flow");
            if (diagnostics) result.InitialResidual = sharedResidual == null
                ? InteriorResidual(a,p,flow,system.Exclude) : (double[])sharedResidual.Clone();
            stamp = TimingMark(timing,stamp,1);
            for (int sweep = seed == 0 ? 1 : 0; sweep <= sweeps; sweep++)
            {
                var frame = new Frame { ResidualGuardUsed = system.Skew };
                // Each exterior row changes once. Ports remain fixed over both colors.
                if (sweep > 0)
                {
                    SmoothExterior(a,p,system.Exclude,0);
                    stamp = TimingMark(timing,stamp,2);
                    Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                    stamp = TimingMark(timing,stamp,3);
                    SmoothExterior(a,p,system.Exclude,1);
                    stamp = TimingMark(timing,stamp,2);
                    Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                    stamp = TimingMark(timing,stamp,3);
                }
                Array.Copy(p,old,p.Length);
                if (capture) frame.Before = Array.ConvertAll(result.Cells,c => (double)old[c]);
                system.Correct(p,flow,frame,sweep == 0);
                stamp = TimingMark(timing,stamp,4);
                flow = Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                stamp = TimingMark(timing,stamp,3);
                frame.Flow = flow;
                if (system.Skew)
                {
                    CheckStoredResidual(a,system.Rows,old,p,out frame.BlockResidualBefore,
                        out frame.BlockResidualAfter,out frame.BlockResidualLimit);
                    frame.EnergyUpper = double.NaN;
                }
                else
                {
                    double upper = StoredUpper(a,system.Rows,old,p);
#if RW17
                    if (sweep > 0 && Finite(upper) && upper > 0)
                    {
                        // Retire the rejected store, not its guards. The retry
                        // is a new proposal from exactly the pre-correction
                        // state. Nonfinite and initial-seed failures stay fatal.
                        frame.InteriorCertifiedRetry = true;
                        frame.InteriorRejectedEnergyUpper = upper;
                        Array.Copy(old,p,p.Length);
                        upper = system.RetryCertifiedCoordinates(p,frame);
                        frame.InteriorCoordinate = true;
                        flow = Observe(a,p,ref frame.MaxPressurePa,ref frame.MaxFlowQ);
                        frame.Flow = flow;
                    }
#endif
                    if (!Finite(upper) || upper > 0)
                        throw new InvalidOperationException($"interior energy sweep {sweep}, upper={upper:R}");
                    frame.EnergyUpper = upper;
                }
                if (capture) frame.After = Array.ConvertAll(result.Cells,c => (double)p[c]);
                result.Frames.Add(frame);
                stamp = TimingMark(timing,stamp,5);
            }
            result.Pressure = p;
            result.Flow = flow;
            if (diagnostics) result.FinalResidual = InteriorResidual(a,p,flow,system.Exclude);
            TimingMark(timing,stamp,1);
            return result;
        }

        private static double[] InteriorResidual(Input a,float[] p,double[] flow,int[] slots)
        {
#if RW17
            return Residual(a,p,flow,slots);
#else
            return Residual(a,p,flow);
#endif
        }

#if RW17
        // One symmetric represented row, with all other coordinates fixed.
        // Never accept an uncertain or uphill store. A retained coordinate
        // must have both raw residuals within the existing row-local binary32
        // store floor; a large unrelated row cannot justify retaining it.
        internal static double CertifiedInteriorCoordinate(Input a, int[][] row, float[] p,
            float trial, out bool retained)
        {
            Need(row != null && row.Length == 1 && row[0]?.Length == 1,"interior retry singleton");
            int c = row[0][0];
            float before = p[c];
            Need(Finite(trial) && Math.Abs((double)trial)*a.PaPerUnit <= a.PressureLimitPa,
                "interior retry pressure");
            retained = false;
            if (trial != before)
            {
                I Mid(int i) => i == c ? I.Mul(new I(.5),I.Add(new I(before),new I(trial))) : new I(p[i]);
                var v = I.Add(I.Mul(new I(Diag(a,c)),Mid(c)),new I(-a.Rhs[c]));
                v = I.Add(v,I.Mul(new I(-a.Alpha[c]),new I(a.Pn[c])));
                for (int k = 0; k < 4; k++)
                    v = I.Add(v,I.Mul(new I(-Face(a,c,k)),Mid(Neighbour(c,a.Width,k))));
                for (int g = 0; g < a.Ports.Length; g++)
                {
                    if (a.Ports[g] != c) continue;
                    v = I.Add(v,new I(a.F0[g]));
                    for (int h = 0; h < a.Ports.Length; h++)
                        v = I.Add(v,I.Mul(new I(a.Y[g,h]),Mid(a.Ports[h])));
                }
                double upper = I.Mul(v,I.Add(new I(trial),new I(-before))).Hi;
                Need(Finite(upper),"interior retry nonfinite energy");
                if (upper <= 0)
                {
                    p[c] = trial;
                    return upper;
                }
            }
            double r0 = LocalResidual(a,p,row,out double s0);
            double r1,s1;
            try
            {
                p[c] = trial;
                r1 = LocalResidual(a,p,row,out s1);
            }
            finally { p[c] = before; }
            double floor = (8d/16777216d)*Math.Max(s0,s1);
            if (!Finite(floor) || r0 > floor || r1 > floor)
                throw new InvalidOperationException($"interior retry unresolved cell {c}, before={before:R}, trial={trial:R}, residual={r0:R}/{r1:R}, floor={floor:R}");
            retained = true;
            return 0d; // Exact unchanged store, not an accepted ascent.
        }
#endif

        // Interval upper bound on d' (B (p + d/2) - b) for symmetric inputs.
        private static double StoredUpper(Input a, int[][] groups, float[] old, float[] p)
        {
            I Mid(int i) => I.Mul(new I(.5), I.Add(new I(p[i]),new I(old[i])));
            var energy = new I(0);
            foreach (var group in groups)
            foreach (int i in group)
            {
                if (old[i] == p[i]) continue;
                var v = I.Add(I.Mul(new I(Diag(a,i)), Mid(i)), new I(-a.Rhs[i]));
                v = I.Add(v, I.Mul(new I(-a.Alpha[i]), new I(a.Pn[i])));
                for (int k = 0; k < 4; k++)
                    v = I.Add(v, I.Mul(new I(-Face(a,i,k)), Mid(Neighbour(i,a.Width,k))));
                for (int g = 0; g < a.Ports.Length; g++)
                {
                    if (a.Ports[g] != i) continue;
                    v = I.Add(v, new I(a.F0[g]));
                    for (int h = 0; h < a.Ports.Length; h++)
                        v = I.Add(v, I.Mul(new I(a.Y[g,h]), Mid(a.Ports[h])));
                }
                energy = I.Add(energy, I.Mul(v, I.Add(new I(p[i]), new I(-old[i]))));
            }
            return energy.Hi;
        }
        internal static float InteriorDiagonal(Input a, int cell) => Diag(a, cell);
    }
}
#endif
