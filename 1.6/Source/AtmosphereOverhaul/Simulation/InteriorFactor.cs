#if RW17
using System;

namespace AtmosphereOverhaul.Simulation
{
    // Exact sparse LDLᵀ in natural grid order for the atmospheric interior block.
    // The caller selects nonport cells and owns the coupled operator and guards.
    internal sealed class InteriorFactor
    {
        private const int MaxLowerEntries = 1_048_576;
        private const long MaxWork = 16_000_000;

        private readonly int[] starts, rows;
        private readonly double[] lower, diagonal;

        // Includes the diagonal. Work counts one diagonal update per lower entry
        // and all updates to earlier stored entries in its column during factorization.
        internal int Nonzeros => diagonal.Length + lower.Length;
        internal long Work { get; }

        // Natural ordering cannot introduce a fill edge longer than the
        // initial half-bandwidth. A sliding window over the sorted grid gives
        // an upper bound even if some represented faces happen to be closed.
        internal static bool Fits(int width, int[] cells, int ports, out long fill, out long work)
        {
            long n = cells.Length, b = 0;
            for (int i=0, first=0; i<cells.Length; i++)
            {
                while (cells[i]-cells[first] > width) first++;
                b = Math.Max(b,i-first);
            }
            fill = (n-b)*b + b*(b-1)/2;
            work = (n-b)*b*(b+1)/2 + (b-1)*b*(b+1)/6;
            // Include retained Schur lifts and their construction in the
            // same finite scratch and setup budgets as the sparse factor.
            return n>0 && fill+n*ports <= MaxLowerEntries &&
                work+ports*(2*fill+n) <= MaxWork;
        }

#if RW17
        // A Choke update can move the majority threshold on any face
        // bordering a zero-beta cell or a port. Include the entire possible
        // first ring when choosing a backend. Factor only the actual rows.
        internal static bool FitsChokeEnvelope(GuardedPortBlock.Input a, int[] portSlot, int ports)
        {
            // NextChoke floors its multiplier at 1e-4. Count products
            // that could become subnormal as zero, including FTZ runtimes.
            bool Core(int c) => portSlot[c] >= 0 ||
                (a.Mask[c] > 0 && a.Beta[c] * 1e-4f < 1.17549435e-38f);

            int w = a.Width;
            var possible = new System.Collections.Generic.List<int>();
            for (int z = 1; z < a.Height - 1; z++)
            for (int x = 1; x < w - 1; x++)
            {
                int c = z*w+x;
                if (a.Mask[c] <= 0 || portSlot[c] >= 0) continue;
                if (Core(c) || (x > 1 && Core(c-1)) || (x < w-2 && Core(c+1)) ||
                    (z > 1 && Core(c-w)) || (z < a.Height-2 && Core(c+w)))
                    possible.Add(c);
            }
            return FitsExact(a,possible.ToArray(),ports,true,out _,out _);
        }

        // The exact natural-order symbolic count that the
        // constructor enforces, with the same port terms as Fits. Fits stays
        // a valid but loose bound: it assumes fill across every gap of one
        // map row, so scattered rooms on a wide map were rejected at ~15x
        // their real cost. With allOpen every face between two listed cells
        // counts. Natural-order fill of any subset of those cells, with any
        // subset of those faces, is contained in that count, so a backend
        // chosen on the envelope cannot be outgrown by a later Choke update.
        internal static bool FitsExact(GuardedPortBlock.Input a, int[] cells, int ports, bool allOpen,
            out long fill, out long work)
        {
            fill = 0; work = 0;
            int n = cells.Length, w = a.Width;
            if (n == 0) return false;
            var index = new int[a.Mask.Length];
            Array.Fill(index, -1);
            for (int i = 0; i < n; i++)
            {
                int cell = cells[i];
                if (cell < w || cell >= a.Mask.Length - w || cell % w == 0 || cell % w == w - 1 ||
                    (i > 0 && cell <= cells[i - 1]))
                    throw new InvalidOperationException($"invalid exact factor count row at cell {cell}");
                index[cell] = i;
            }
            var parent = new int[n];
            var marks = new int[n];
            var counts = new int[n + 1];
            Array.Fill(parent, -1);
            Array.Fill(marks, -1);
            int entries = 0;
            long updates = 0;
            for (int row = 0; row < n; row++)
            {
                int cell = cells[row];
                marks[row] = row;
                if (allOpen || a.X[cell - 1] > 0)
                    CountPath(index[cell - 1], row, parent, marks, counts, ref entries, ref updates);
                if (allOpen || a.Z[cell - w] > 0)
                    CountPath(index[cell - w], row, parent, marks, counts, ref entries, ref updates);
                if (entries > MaxLowerEntries || updates > MaxWork) return false;
            }
            fill = entries; work = updates;
            return fill + (long)n * ports <= MaxLowerEntries &&
                work + ports * (2 * fill + n) <= MaxWork;
        }
#endif

        internal InteriorFactor(GuardedPortBlock.Input a, int[] cells, int[] index, bool halo = false)
        {
            int count = cells.Length;
            long size = (long)a.Width * a.Height;
            if (a.Width < 3 || a.Height < 3 || size > GuardedPortBlock.MaxCells ||
                count > size || index.Length != size || a.Mask.Length != size ||
                a.X.Length != size || a.Z.Length != size || a.Alpha.Length != size || a.Beta.Length != size)
                throw new InvalidOperationException("interior factor grid bounds");

            starts = new int[count + 1];
            var parent = new int[count];
            var marks = new int[count];
            Array.Fill(parent, -1);
            Array.Fill(marks, -1);
            int entries = 0;
            long work = 0;
            for (int row = 0; row < count; row++)
            {
                int cell = cells[row];
                if (cell < a.Width || cell >= size - a.Width || cell % a.Width == 0 ||
                    cell % a.Width == a.Width - 1 || (row > 0 && cell <= cells[row - 1]) || index[cell] != row ||
                    !float.IsFinite(a.Mask[cell]) || a.Mask[cell] <= 0 ||
                    !float.IsFinite(a.Beta[cell]) || a.Beta[cell] < 0 || (!halo && a.Beta[cell] != 0) ||
                    !float.IsFinite(a.Alpha[cell]) || a.Alpha[cell] <= 0 ||
                    !ValidFace(a.X[cell - 1]) || !ValidFace(a.X[cell]) ||
                    !ValidFace(a.Z[cell - a.Width]) || !ValidFace(a.Z[cell]))
                    throw new InvalidOperationException($"invalid interior factor row at cell {cell}");

                marks[row] = row;
                if (a.X[cell - 1] > 0)
                    CountPath(Previous(cell - 1, row, cells, index), row, parent, marks, starts, ref entries, ref work);
                if (a.Z[cell - a.Width] > 0)
                    CountPath(Previous(cell - a.Width, row, cells, index), row, parent, marks, starts, ref entries, ref work);
                if (entries > MaxLowerEntries || work > MaxWork)
                    throw new InvalidOperationException($"interior factor budget at cell {cell}: " +
                        $"{entries} lower entries (limit {MaxLowerEntries}), {work} updates (limit {MaxWork})");
            }

            // The symbolic pass bounds both sparse storage and numeric work before
            // allocating the factor. Each column lists its later rows in order.
            for (int i = 0; i < count; i++) starts[i + 1] += starts[i];
            Work = work;
            rows = new int[entries];
            lower = new double[entries];
            diagonal = new double[count];
            Factor(a, cells, index, parent, marks);
        }

        private static bool ValidFace(float face) => float.IsFinite(face) && face >= 0;

        private static int Previous(int cell, int row, int[] cells, int[] index)
        {
            int previous = index[cell];
            if (previous != -1 && (previous < 0 || previous >= row || cells[previous] != cell))
                throw new InvalidOperationException($"invalid interior factor index at cell {cell}");
            return previous;
        }

        private static void CountPath(int column, int row, int[] parent, int[] marks, int[] counts,
            ref int entries, ref long work)
        {
            if (column < 0) return;
            // Walk from an original neighbour to the current row. Every new
            // ancestor contributes one distinct filled entry in this row.
            while (marks[column] != row)
            {
                marks[column] = row;
                if (parent[column] < 0) parent[column] = row;
                entries++;
                work += ++counts[column + 1];
                column = parent[column];
            }
        }

        private static int OrderPath(int column, int row, int[] parent, int[] marks, int[] order, int first)
        {
            int length = 0;
            while (marks[column] != row)
            {
                marks[column] = row;
                order[length++] = column;
                column = parent[column];
            }
            // Insert the path ahead of any shared ancestors already in the order.
            while (length > 0) order[--first] = order[--length];
            return first;
        }

        private void Factor(GuardedPortBlock.Input a, int[] cells, int[] index, int[] parent, int[] marks)
        {
            int count = cells.Length;
            var next = new int[count];
            Array.Copy(starts, next, count);
            Array.Fill(marks, -1);
            var order = new int[count];
            var values = new double[count];
            for (int row = 0; row < count; row++)
            {
                int cell = cells[row];
                int west = index[cell - 1], south = index[cell - a.Width];
                int first = count;
                marks[row] = row;
                if (west >= 0 && a.X[cell - 1] > 0)
                {
                    values[west] = -a.X[cell - 1];
                    first = OrderPath(west, row, parent, marks, order, first);
                }
                if (south >= 0 && a.Z[cell - a.Width] > 0)
                {
                    values[south] = -a.Z[cell - a.Width];
                    first = OrderPath(south, row, parent, marks, order, first);
                }

                double pivot = GuardedPortBlock.InteriorDiagonal(a, cell);
                for (int i = first; i < count; i++)
                {
                    int column = order[i];
                    double value = values[column];
                    values[column] = 0d;
                    int slot = next[column]++;
                    for (int j = starts[column]; j < slot; j++)
                        values[rows[j]] -= lower[j] * value;
                    double coefficient = value / diagonal[column];
                    pivot -= coefficient * value;
                    rows[slot] = row;
                    lower[slot] = coefficient;
                }
                if (!double.IsFinite(pivot) || pivot <= 0d)
                    throw new InvalidOperationException($"nonpositive or nonfinite interior factor pivot at cell {cell}");
                diagonal[row] = pivot;
            }
        }

        internal void Solve(double[] vector)
        {
            int count = diagonal.Length;
            if (vector.Length != count) throw new ArgumentException("interior factor solve length", nameof(vector));
            for (int column = 0; column < count; column++)
                for (int j = starts[column]; j < starts[column + 1]; j++)
                    vector[rows[j]] -= lower[j] * vector[column];
            for (int i = 0; i < count; i++) vector[i] /= diagonal[i];
            for (int column = count - 1; column >= 0; column--)
                for (int j = starts[column]; j < starts[column + 1]; j++)
                    vector[column] -= lower[j] * vector[rows[j]];
        }
    }

    internal static partial class GuardedPortBlock
    {
        private sealed partial class InteriorSystem
        {
            internal InteriorFactor Direct;
            private int[] gridSlot;
            private double[][] lift;
            private double[,] schur;

            private void BuildDirect(bool halo=false)
            {
                int m = ports.Length;
                gridSlot = new int[a.Pressure.Length];
                Array.Fill(gridSlot,-1);
                for (int i = 0; i < grid.Length; i++) gridSlot[grid[i]] = i;
                Direct = new InteriorFactor(a,grid,gridSlot,halo);
                lift = new double[m][];
                var block = new double[m,m];
                for (int j = 0; j < m; j++)
                {
                    int c = ports[j];
                    var col = new double[grid.Length];
                    block[j,j] = Diag(a,c);
                    for (int k = 0; k < 4; k++)
                    {
                        int nb = Neighbour(c,a.Width,k);
                        if (gridSlot[nb] >= 0) col[gridSlot[nb]] += Face(a,c,k);
                        if (portSlot[nb] >= 0) block[j,portSlot[nb]] -= Face(a,c,k);
                    }
                    Direct.Solve(col);
                    lift[j] = col;
                }
                for (int g = 0; g < a.Ports.Length; g++)
                for (int h = 0; h < a.Ports.Length; h++)
                    block[portSlot[a.Ports[g]],portSlot[a.Ports[h]]] += a.Y[g,h];
                for (int i = 0; i < m; i++)
                for (int j = 0; j < m; j++)
                    block[i,j] -= FromGrid(ports[i],lift[j]);
                // The represented equation and residual always retain raw Y.
                SymmetricPreconditioner(block);
                schur = CheckedPortFactor(block);
            }

            private double FromGrid(int c, double[] x)
            {
                double sum = 0;
                for (int k = 0; k < 4; k++)
                {
                    int j = gridSlot[Neighbour(c,a.Width,k)];
                    if (j >= 0) sum += Face(a,c,k)*x[j];
                }
                return sum;
            }


            private void SolveDirect()
            {
                Direct.Solve(gridRhs);
                for (int j = 0; j < ports.Length; j++) portRhs[j] += FromGrid(ports[j],gridRhs);
                var delta = SolveFactor(schur,portRhs);
                for (int j = 0; j < ports.Length; j++)
                {
                    portRhs[j] = delta[j];
                    for (int i = 0; i < grid.Length; i++) gridRhs[i] += delta[j]*lift[j][i];
                }
            }
        }
    }
}
#endif
