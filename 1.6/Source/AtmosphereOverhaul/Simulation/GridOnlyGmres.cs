#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
#if RW17
using Doubles = System.Numerics.Vector<double>;
using Floats = System.Numerics.Vector<float>;
#endif

namespace AtmosphereOverhaul.Simulation
{
// Shared Immediate correction and the entry used by the Recovery solver. PCG comparison methods live in the managed tests.
internal sealed partial class GridOnlyGmres
{
    // One synchronous solve lane may share these buffers across factor rebuilds.
    // The operator-dependent factor arrays remain owned by each factor instance.
    internal sealed class Scratch
    {
        private readonly int length;
        private int capacity;
        private double[][] basis = Array.Empty<double[]>();
        internal readonly float[] Stored;
        internal readonly double[] X, Work;
        internal double[,] Hessenberg;
        internal double[] Cosine, Sine, G, Y;
        internal Scratch(int length)
        {
            Need(length > 0, "scratch grid length");
            this.length = length;
            Stored = new float[length];
            X = new double[length];
            Work = new double[length];
        }

        internal bool Fits(int requestedLength) => length == requestedLength;

        internal void EnsureKrylovCapacity(int steps)
        {
            Need(steps > 0 && steps <= 12, "scratch restart bound");
            if (capacity >= steps) return;
            var next = new double[steps + 1][];
            Array.Copy(basis, next, basis.Length);
            for (int i = basis.Length; i < next.Length; i++) next[i] = new double[length];
            basis = next;
            Hessenberg = new double[steps + 1, steps];
            Cosine = new double[steps];
            Sine = new double[steps];
            G = new double[steps + 1];
            Y = new double[steps];
            capacity = steps;
        }

        internal double[][] Vectors => basis;
        internal double[] Basis(int index) => basis[index];

    }

    internal sealed class Checkpoint
    {
        public int KrylovSteps;
        public double MaxPressurePa, MaxFlowQ;
        public double RmsScaledResidualPa, MaxScaledResidualPa;
    }

    internal sealed class Correction
    {
        public float[] Pressure;
        public double[] Flow;
        public int MatrixProducts, ProjectionProducts, PreconditionerApplications;
        public readonly List<Checkpoint> Checkpoints = new List<Checkpoint>();
    }

    private readonly DynamicOperatorEpoch epoch;
    private readonly int[] cells;
    private readonly int[] activeCells;
    private readonly bool[] unknownMask;
    private readonly double[] diagonal, pivot, left, down;
    private readonly DynamicOperatorEpoch.Lease lease;
    private readonly Scratch reusableScratch;
    private readonly bool interiorOnly;
    private double[,] symmetricResponse => null;

    private GridOnlyGmres(GuardedPortBlock.Input a, DynamicOperatorEpoch epoch,
        DynamicOperatorEpoch.Lease lease, DynamicOperatorEpoch.Topology topology, bool balance, bool sparse,
        Scratch reusableScratch, bool pcg, bool interiorOnly)
    {
        this.epoch = epoch;
        width = a.Width;
        this.lease = lease;
        this.interiorOnly = interiorOnly;
        GuardedPortBlock.RequireAffineResourceBudget(a);
        epoch.RequireCurrent(lease, a, topology);
        ValidateGrid(a);

        int n = checked(a.Width * a.Height);
        Need(reusableScratch == null || reusableScratch.Fits(n), "scratch grid shape mismatch");
        this.reusableScratch = reusableScratch;
        activeCells = Enumerable.Range(0, n).Where(c => IsActive(a, c)).ToArray();
        cells = activeCells;
        if (interiorOnly)
        {
            unknownMask = new bool[n];
            foreach (int port in a.Ports) unknownMask[port] = true;
            foreach (int cell in activeCells) if (a.Beta[cell] == 0f) unknownMask[cell] = true;
            cells = activeCells.Where(c => unknownMask[c]).ToArray();
        }
        Need(cells.Length > 0, "empty active grid");
#if RW17
        activeRuns = BuildRuns(cells);
#endif
        diagonal = new double[n];
        pivot = new double[n];
        left = new double[n];
        down = new double[n];

        // Native float association is part of the represented diagonal. IC(0)
        // sees A only; no port entry, including a diagonal Y entry, is read.
        foreach (int c in activeCells)
        {
            float d = a.X[c - 1] + a.X[c] + a.Z[c - a.Width] + a.Z[c] + a.Alpha[c] + a.Beta[c];
            diagonal[c] = d;
            if (interiorOnly && !unknownMask[c]) continue;
            if (interiorOnly ? unknownMask[c - 1] : IsActive(a,c - 1)) left[c] = -(double)a.X[c - 1] / pivot[c - 1];
            if (interiorOnly ? unknownMask[c - a.Width] : IsActive(a,c - a.Width)) down[c] = -(double)a.Z[c - a.Width] / pivot[c - a.Width];
            double p = diagonal[c] - left[c] * left[c] - down[c] * down[c];
            if (!Finite(p) || p <= 0d) throw new InvalidOperationException("Invalid grid IC pivot at " + c);
            pivot[c] = Math.Sqrt(p);
        }
        Need(!pcg, "PCG comparison unavailable");
        if (balance && a.CoarseGroups != null)
            coarse = new CoarseProjection(a, this, sparse);
    }

    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    private static void Need(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("GridOnlyGmres: " + message);
    }
    private static bool IsActive(GuardedPortBlock.Input a, int c)
        => c >= a.Width && c < a.Width * (a.Height - 1) && c % a.Width > 0
            && c % a.Width < a.Width - 1 && a.Mask[c] > 0f;

    internal static GridOnlyGmres Create(GuardedPortBlock.Input input, DynamicOperatorEpoch epoch,
        DynamicOperatorEpoch.Lease lease, DynamicOperatorEpoch.Topology topology, bool balance = true,
        bool sparse = true, Scratch reusableScratch = null, bool pcg = false, bool interiorOnly = false)
    {
        Need(input != null && epoch != null && lease != null && topology != null, "missing factor input/epoch");
        Need(!interiorOnly || !pcg, "interior-only PCG unavailable");
        return new GridOnlyGmres(input, epoch, lease, topology, balance, sparse, reusableScratch, pcg, interiorOnly);
    }

    // Only the frozen PCG comparison requests an uninterrupted block above 12 steps.
    // Every block recomputes the true residual from the rounded float pressure,
    // then applies pressure and affine-flow guards before continuing.
    internal Correction Correct(GuardedPortBlock.Input input, DynamicOperatorEpoch.Topology topology,
        int budget, int restart = 12, GuardedPortBlock.SeedPolicy entry=GuardedPortBlock.SeedPolicy.WorkingOnly)
    {
        epoch.RequireCurrent(lease, input, topology);
        Need(budget > 0 && budget <= 36 && restart > 0 && restart <= (symmetricResponse == null ? 12 : 36), "Krylov budget/restart bounds");
        GuardedPortBlock.RequireAffineResourceBudget(input);
        // The lease covers grid coefficients and support. The current pressure is checked below.

        int n = checked(input.Width * input.Height);
        Scratch scratch = reusableScratch ?? new Scratch(n);
        Need(scratch.Fits(n), "scratch grid shape mismatch");
        Array.Copy(input.Pressure, scratch.Stored, n);
        float[] stored = scratch.Stored;
        for (int c = 0; c < stored.Length; c++)
            if (!IsActive(input, c)) Need(stored[c] == 0f, "fixed pressure changed");
        double[] flow = EvaluateFlow(input, stored);
        Need(input.InitialFlow != null && input.InitialFlow.Length == flow.Length, "flow shape");
        for (int g = 0; g < flow.Length; g++)
            Need(input.InitialFlow[g] == flow[g], "initial affine flow mismatch at port=" + g);
        // Only the detached entry may inspect a high seed. Every stored
        // correction still goes through the ordinary GuardCheckpoint.
        if (entry != GuardedPortBlock.SeedPolicy.WorkingOnly)
        {
            Need(budget == 6 && restart == 12 && symmetricResponse == null, "detached seed scope");
            Need(DynamicGuardedSolve.SelectImmediateSeed(input, topology, entry),
                "expected out-of-work seed");
        }
        else
            GuardCheckpoint(input, stored, flow);

        var x = scratch.X;
        for (int c = 0; c < n; c++) x[c] = stored[c];
        var result = new Correction();
        var work = scratch.Work;
        int steps = 0;
        while (steps < budget)
        {
            int cycle = Math.Min(restart, budget - steps);
            scratch.EnsureKrylovCapacity(cycle);
            var r = scratch.Basis(0);
            Array.Clear(r);
            Apply(input, x, work);
            result.MatrixProducts++;
            foreach (int c in cells)
                r[c] = (double)input.Rhs[c] + (double)input.Alpha[c] * input.Pn[c] - work[c];
            for (int g = 0; g < input.Ports.Length; g++) r[input.Ports[g]] -= input.F0[g];
            Precondition(input, r, result);
            result.PreconditionerApplications++;
            double beta = Norm(r);
            if (beta == 0d) break;
            Need(Finite(beta), "nonfinite preconditioned residual");
            foreach (int c in cells) r[c] /= beta;

            var basis = scratch.Vectors;
            var h = scratch.Hessenberg;
            var cosine = scratch.Cosine;
            var sine = scratch.Sine;
            var gvec = scratch.G;
            gvec[0] = beta;
            int used = 0;

            for (int j = 0; j < cycle; j++)
            {
                Apply(input, basis[j], work);
                result.MatrixProducts++;
                Precondition(input, work, result);
                result.PreconditionerApplications++;
                for (int i = 0; i <= j; i++)
                {
                    h[i, j] = Dot(work, basis[i]);
                    Axpy(work, -h[i, j], basis[i]);
                }
                // A second modified-Gram-Schmidt pass limits loss of
                // orthogonality without changing the raw operator.
                for (int i = 0; i <= j; i++)
                {
                    double correction = Dot(work, basis[i]);
                    h[i, j] += correction;
                    Axpy(work, -correction, basis[i]);
                }
                double nextNorm = Norm(work);
                Need(Finite(nextNorm), "nonfinite Arnoldi norm");
                h[j + 1, j] = nextNorm;
                bool breakdown = nextNorm == 0d;
                if (!breakdown)
                {
                    foreach (int c in cells) work[c] /= nextNorm;
                    var next = scratch.Basis(j + 1);
                    Array.Copy(work, next, n);
                }

                for (int i = 0; i < j; i++)
                {
                    double top = cosine[i] * h[i, j] + sine[i] * h[i + 1, j];
                    h[i + 1, j] = -sine[i] * h[i, j] + cosine[i] * h[i + 1, j];
                    h[i, j] = top;
                }
                double scale = double.Hypot(h[j, j], h[j + 1, j]);
                Need(Finite(scale) && scale > 0d, "Arnoldi Givens breakdown");
                cosine[j] = h[j, j] / scale;
                sine[j] = h[j + 1, j] / scale;
                h[j, j] = scale;
                h[j + 1, j] = 0d;
                gvec[j + 1] = -sine[j] * gvec[j];
                gvec[j] *= cosine[j];
                used = j + 1;
                steps++;
                if (breakdown) break;
            }

            Need(used > 0, "empty Arnoldi restart");
            var y = scratch.Y;
            for (int i = used - 1; i >= 0; i--)
            {
                double value = gvec[i];
                for (int j = i + 1; j < used; j++) value -= h[i, j] * y[j];
                Need(Finite(h[i, i]) && h[i, i] != 0d, "singular Hessenberg factor");
                y[i] = value / h[i, i];
                Need(Finite(y[i]), "nonfinite Krylov correction");
            }
            for (int i = 0; i < used; i++) Axpy(x, y[i], basis[i]);

            flow = StoreCheckpoint(input, scratch, steps, result);
        }

        return Publish(input, topology, scratch, flow, result);
    }

    private double[] StoreCheckpoint(GuardedPortBlock.Input input, Scratch scratch, int steps, Correction result)
    {
        // Native pressure stores are float32. The next block starts from the
        // rounded pressure and its true residual under the raw operator.
        float[] stored = scratch.Stored;
        double[] x = scratch.X;
        for (int c = 0; c < stored.Length; c++) stored[c] = (float)x[c];
        foreach (int c in cells) x[c] = stored[c];
        double[] flow = EvaluateFlow(input, stored);
        Checkpoint checkpoint = GuardCheckpoint(input, stored, flow);
        checkpoint.KrylovSteps = steps;
        ResidualMetrics(input, x, scratch.Work, result, out checkpoint.RmsScaledResidualPa,
            out checkpoint.MaxScaledResidualPa);
        result.Checkpoints.Add(checkpoint);
        return flow;
    }

    private Correction Publish(GuardedPortBlock.Input input, DynamicOperatorEpoch.Topology topology,
        Scratch scratch, double[] flow, Correction result)
    {
        epoch.RequireCurrent(lease, input, topology);
        float[] stored = scratch.Stored;
        GuardCheckpoint(input, stored, flow);
        float[] inputPressure = reusableScratch == null ? stored : (float[])stored.Clone();
        result.Pressure = (float[])stored.Clone();
        result.Flow = (double[])flow.Clone();
        input.Pressure = inputPressure;
        input.InitialFlow = flow;
        return result;
    }

    private static void ValidateGrid(GuardedPortBlock.Input a)
    {
        Need(a != null && a.Width >= 3 && a.Height >= 3
            && (long)a.Width * a.Height <= GuardedPortBlock.MaxCells, "grid bounds");
        int size = checked(a.Width * a.Height);
        foreach (var values in new[] { a.Pressure, a.Mask, a.Alpha, a.Beta, a.Pn, a.Rhs, a.X, a.Z })
            Need(values != null && values.Length == size, "grid array shape");
        Need(a.Ports != null && a.Ports.Length > 0 && a.Ports.Length <= GuardedPortBlock.MaxPorts
            && a.Y != null && a.Y.GetLength(0) == a.Ports.Length && a.Y.GetLength(1) == a.Ports.Length
            && a.F0 != null && a.F0.Length == a.Ports.Length, "affine response shape");
        for (int c = 0; c < size; c++)
        {
            Need(Finite(a.Pressure[c]) && Finite(a.Mask[c]), "nonfinite field");
            int x = c % a.Width, z = c / a.Width;
            if (x == 0 || x == a.Width - 1 || z == 0 || z == a.Height - 1 || a.Mask[c] <= 0f)
            {
                Need(a.Pressure[c] == 0f, "nonzero fixed pressure cell=" + c);
                continue;
            }
            Need(Finite(a.Alpha[c]) && a.Alpha[c] > 0f && Finite(a.Beta[c]) && a.Beta[c] >= 0f,
                "invalid storage");
            Need(Finite(a.X[c - 1]) && a.X[c - 1] >= 0f && Finite(a.X[c]) && a.X[c] >= 0f
                && Finite(a.Z[c - a.Width]) && a.Z[c - a.Width] >= 0f && Finite(a.Z[c]) && a.Z[c] >= 0f,
                "invalid face");
        }
        foreach (int port in a.Ports)
            Need(port >= 0 && port < size && port % a.Width > 0 && port % a.Width < a.Width - 1
                && port / a.Width > 0 && port / a.Width < a.Height - 1 && a.Mask[port] > 0f,
                "inactive port cell=" + port);
        foreach (double value in a.Y) Need(Finite(value), "nonfinite Y");
        foreach (double value in a.F0) Need(Finite(value), "nonfinite F0");
    }

    private static GuardedPortBlock.Input GuardView(GuardedPortBlock.Input a, float[] pressure, double[] flow)
        => new GuardedPortBlock.Input {
            Width = a.Width, Height = a.Height, Pressure = pressure, Mask = a.Mask, Alpha = a.Alpha,
            Beta = a.Beta, Pn = a.Pn, Rhs = a.Rhs, X = a.X, Z = a.Z, Ports = a.Ports,
            Y = a.Y, F0 = a.F0, InitialFlow = flow, PaPerUnit = a.PaPerUnit, FPerQ = a.FPerQ,
            PressureLimitPa = a.PressureLimitPa, FlowLimitQ = a.FlowLimitQ, PressureGuardCells = a.PressureGuardCells
        };

    private static Checkpoint GuardCheckpoint(GuardedPortBlock.Input a, float[] pressure, double[] flow)
    {
#if RW17
        GuardedPortBlock.RequireAffineSeed(GuardView(a, pressure, flow), false, false, out double maxPa);
        double maxQ = 0d;
#else
        GuardedPortBlock.RequireAffineSeed(GuardView(a, pressure, flow), false);
        double maxPa = 0d, maxQ = 0d;
        for (int i = 0; i < pressure.Length; i++)
        {
            double pa = Math.Abs((double)pressure[i]) * a.PaPerUnit;
            Need(Finite(pa), "working envelope");
            if (GuardedPortBlock.Guarded(a, i)) maxPa = Math.Max(maxPa, pa);
        }
#endif
        foreach (double value in flow) maxQ = Math.Max(maxQ, Math.Abs(value) / a.FPerQ);
        Need(maxPa <= a.PressureLimitPa && maxQ <= a.FlowLimitQ, "working envelope");
        return new Checkpoint { MaxPressurePa = maxPa, MaxFlowQ = maxQ };
    }

    private void Apply(GuardedPortBlock.Input a, double[] x, double[] result, bool symmetric = false)
    {
        Array.Clear(result);
        ApplyRows(a, x, result, cells, symmetric);
    }

#if RW17
    // Runs belong to this factor's operator lease. No lane may write a fixed
    // cell or read beyond the halo, even for disconnected or narrow supports.
    private readonly (int Start, int End)[] activeRuns;
    private static (int, int)[] BuildRuns(int[] ordered)
    {
        var spans = new List<(int, int)>();
        for (int i = 0; i < ordered.Length;)
        {
            int start = ordered[i++], end = start + 1;
            while (i < ordered.Length && ordered[i] == end) { i++; end++; }
            spans.Add((start, end));
        }
        return spans.ToArray();
    }

    private void ApplyGrid(GuardedPortBlock.Input a, double[] x, double[] result)
    {
        var east = a.X;
        var north = a.Z;
        int w = a.Width;
        foreach (var (start, end) in activeRuns)
        {
            int i = start;
            for (; i <= end - Floats.Count; i += Floats.Count)
            {
                // Widen before multiplication and preserve subtraction order.
                System.Numerics.Vector.Widen(new Floats(east, i - 1), out Doubles l0, out Doubles l1);
                System.Numerics.Vector.Widen(new Floats(east, i), out Doubles r0, out Doubles r1);
                System.Numerics.Vector.Widen(new Floats(north, i - w), out Doubles d0, out Doubles d1);
                System.Numerics.Vector.Widen(new Floats(north, i), out Doubles u0, out Doubles u1);
                int j = i + Doubles.Count;
                (new Doubles(diagonal, i) * new Doubles(x, i) - l0 * new Doubles(x, i - 1) - r0 * new Doubles(x, i + 1)
                    - d0 * new Doubles(x, i - w) - u0 * new Doubles(x, i + w)).CopyTo(result, i);
                (new Doubles(diagonal, j) * new Doubles(x, j) - l1 * new Doubles(x, j - 1) - r1 * new Doubles(x, j + 1)
                    - d1 * new Doubles(x, j - w) - u1 * new Doubles(x, j + w)).CopyTo(result, j);
            }
            for (; i < end; i++)
                result[i] = diagonal[i] * x[i] - (double)east[i - 1] * x[i - 1] - (double)east[i] * x[i + 1]
                    - (double)north[i - w] * x[i - w] - (double)north[i] * x[i + w];
        }
    }
#endif

    private void ApplyRows(GuardedPortBlock.Input a, double[] x, double[] result, int[] rows, bool symmetric = false)
    {
#if RW17
        if (ReferenceEquals(rows, cells)) ApplyGrid(a, x, result);
        else
#endif
        foreach (int c in rows)
            result[c] = diagonal[c] * x[c] - (double)a.X[c - 1] * x[c - 1] - (double)a.X[c] * x[c + 1]
                - (double)a.Z[c - a.Width] * x[c - a.Width] - (double)a.Z[c] * x[c + a.Width];
        double[,] response = symmetric ? symmetricResponse : a.Y;
        for (int g = 0; g < a.Ports.Length; g++)
            for (int h = 0; h < a.Ports.Length; h++)
                result[a.Ports[g]] += response[g, h] * x[a.Ports[h]];
    }

    private readonly CoarseProjection coarse;

    internal int ProjectionRows => coarse?.Rows.Length ?? 0;
    internal int SetupProducts => coarse?.GroupCount ?? 0;

    // BZ is supported on groups, their one-face neighbours and the port
    // rows. Z^T B needs just the group rows. Use their union for both
    // products so the original per-row arithmetic and port order are exact.
    private sealed class CoarseProjection
    {
        private readonly int[][] groups;
        private readonly double[,] factor;
        private readonly int[] pivots;
        internal readonly double[] Field, Product;
        internal readonly int[] Rows;
        internal int GroupCount => groups.Length;

        internal CoarseProjection(GuardedPortBlock.Input a, GridOnlyGmres solver, bool sparse)
        {
            groups = a.CoarseGroups.Select(g => (int[])g.Clone()).ToArray();
            var used = new HashSet<int>();
            foreach (int[] group in groups)
                foreach (int cell in group)
                    Need(IsActive(a, cell) && used.Add(cell) && (!solver.interiorOnly || solver.unknownMask[cell]),
                        "invalid or incomplete coarse partition");
            if (sparse)
            {
                foreach (int[] group in groups)
                    foreach (int cell in group)
                    {
                        bool Include(int c) => solver.interiorOnly ? solver.unknownMask[c] : IsActive(a, c);
                        if (Include(cell - 1)) used.Add(cell - 1);
                        if (Include(cell + 1)) used.Add(cell + 1);
                        if (Include(cell - a.Width)) used.Add(cell - a.Width);
                        if (Include(cell + a.Width)) used.Add(cell + a.Width);
                    }
                used.UnionWith(a.Ports);
                Rows = used.ToArray();
            }
            else Rows = solver.cells;
            Field = new double[a.Pressure.Length];
            Product = new double[Field.Length];
            int count = groups.Length;
            factor = new double[count, count];
            bool symmetric = solver.symmetricResponse != null;
            for (int j = 0; j < count; j++)
            {
                foreach (int cell in groups[j]) Field[cell] = 1;
                solver.ApplyRows(a, Field, Product, Rows, symmetric);
                foreach (int cell in groups[j]) Field[cell] = 0;
                for (int i = 0; i < count; i++)
                    foreach (int cell in groups[i]) factor[i,j] += Product[cell];
            }
            pivots = new int[count];
            for (int k = 0; k < count; k++)
            {
                int pivot = k;
                for (int i = k + 1; i < count; i++)
                    if (Math.Abs(factor[i,k]) > Math.Abs(factor[pivot,k])) pivot = i;
                pivots[k] = pivot;
                Need(Finite(factor[pivot,k]) && factor[pivot,k] != 0, "singular coarse pivot");
                for (int j = 0; j < count; j++)
                    (factor[k,j], factor[pivot,j]) = (factor[pivot,j], factor[k,j]);
                for (int i = k + 1; i < count; i++)
                {
                    factor[i,k] /= factor[k,k];
                    for (int j = k + 1; j < count; j++) factor[i,j] -= factor[i,k] * factor[k,j];
                }
            }
        }

        internal double[] Solve(double[] v)
        {
            var q = new double[groups.Length];
            for (int i = 0; i < groups.Length; i++)
                foreach (int cell in groups[i]) q[i] += v[cell];
            for (int i = 0; i < groups.Length; i++)
                (q[i], q[pivots[i]]) = (q[pivots[i]], q[i]);
            for (int i = 0; i < q.Length; i++)
                for (int j = 0; j < i; j++) q[i] -= factor[i,j] * q[j];
            for (int i = q.Length - 1; i >= 0; i--)
            {
                for (int j = i + 1; j < q.Length; j++) q[i] -= factor[i,j] * q[j];
                q[i] /= factor[i,i];
            }
            return q;
        }

        internal void Add(double[] v, double[] q, double[] subtract = null)
        {
            for (int i = 0; i < groups.Length; i++)
                foreach (int c in groups[i]) v[c] += q[i] - (subtract?[i] ?? 0d);
        }
    }

    private void Precondition(GuardedPortBlock.Input a, double[] v, Correction result)
    {
        double[] q = null;
        if (coarse != null)
        {
            q = coarse.Solve(v);
            foreach (int c in coarse.Rows) coarse.Field[c] = 0;
            coarse.Add(coarse.Field, q);
            ApplyRows(a, coarse.Field, coarse.Product, coarse.Rows, symmetricResponse != null);
            result.ProjectionProducts++;
            foreach (int c in coarse.Rows) v[c] -= coarse.Product[c];
        }
#if RW17
        // The triangular dependency crosses adjacent cells only. Reload the
        // boundary value at every gap, including its original sign of zero.
        foreach (var (start, end) in activeRuns)
        {
            double adjacent = v[start - 1];
            for (int c = start; c < end; c++)
                v[c] = adjacent = (v[c] - left[c] * adjacent - down[c] * v[c - width]) / pivot[c];
        }
        for (int row = activeRuns.Length - 1; row >= 0; row--)
        {
            var (start, end) = activeRuns[row];
            double adjacent = v[end];
            for (int c = end - 1; c >= start; c--)
                v[c] = adjacent = (v[c] - left[c + 1] * adjacent - down[c + width] * v[c + width]) / pivot[c];
        }
#else
        foreach (int c in cells)
            v[c] = (v[c] - left[c] * v[c - 1] - down[c] * v[c - width]) / pivot[c];
        for (int row = cells.Length - 1; row >= 0; row--)
        {
            int c = cells[row];
            v[c] = (v[c] - left[c + 1] * v[c + 1] - down[c + width] * v[c + width]) / pivot[c];
        }
#endif
        if (coarse != null)
        {
            ApplyRows(a, v, coarse.Product, coarse.Rows, symmetricResponse != null);
            result.ProjectionProducts++;
            coarse.Add(v, q, coarse.Solve(coarse.Product));
        }
    }

    private readonly int width;

    private double Dot(double[] x, double[] y)
    {
        double sum = 0d;
#if RW17
        // Retain the original serial reduction order.
        foreach (var (start, end) in activeRuns)
            for (int i = start; i < end; i++) sum += x[i] * y[i];
#else
        foreach (int c in cells) sum += x[c] * y[c];
#endif
        return sum;
    }
    private double Norm(double[] x) => Math.Sqrt(Dot(x, x));
    private void Axpy(double[] y, double alpha, double[] x)
    {
#if RW17
        var scale = new Doubles(alpha);
        foreach (var (start, end) in activeRuns)
        {
            int i = start;
            for (; i <= end - Doubles.Count; i += Doubles.Count)
                (new Doubles(y, i) + scale * new Doubles(x, i)).CopyTo(y, i);
            for (; i < end; i++) y[i] += alpha * x[i];
        }
#else
        foreach (int c in cells) y[c] += alpha * x[c];
#endif
    }

    private double[] EvaluateFlow(GuardedPortBlock.Input a, float[] pressure)
    {
        var flow = new double[a.Ports.Length];
        for (int g = 0; g < a.Ports.Length; g++)
        {
            double value = a.F0[g];
            for (int h = 0; h < a.Ports.Length; h++) value += a.Y[g, h] * pressure[a.Ports[h]];
            flow[g] = value;
        }
        return flow;
    }

    private void ResidualMetrics(GuardedPortBlock.Input a, double[] x, double[] work,
        Correction correction, out double rmsPa, out double maxPa)
    {
        if (interiorOnly)
        {
            // The Krylov operator is restricted to local rows, but report the
            // represented residual on every active row, including fixed
            // exterior neighbors whose pressure remains in x.
            Array.Clear(work);
            ApplyRows(a, x, work, activeCells);
        }
        else Apply(a, x, work);
        correction.MatrixProducts++;
        double squares = 0d, max = 0d;
        foreach (int c in interiorOnly ? activeCells : cells)
        {
            double residual = (double)a.Rhs[c] + (double)a.Alpha[c] * a.Pn[c] - work[c];
            for (int g = 0; g < a.Ports.Length; g++) if (a.Ports[g] == c) residual -= a.F0[g];
            double value = Math.Abs(residual / diagonal[c]) * a.PaPerUnit;
            squares += value * value;
            max = Math.Max(max, value);
        }
        rmsPa = Math.Sqrt(squares / activeCells.Length);
        maxPa = max;
    }
}
}
#endif
