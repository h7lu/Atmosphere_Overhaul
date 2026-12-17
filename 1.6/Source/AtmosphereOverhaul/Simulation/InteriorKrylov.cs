#if RW17
using System;

namespace AtmosphereOverhaul.Simulation
{

    // Interior correction on copied arrays. The caller forms the raw residual on the stored
    // pressure, then checks the rounded result and exact raw flow.
    internal sealed class InteriorKrylov
    {
        internal const int MaxSteps = 64;
        private const double DoubleEpsilon = 2.220446049250313e-16;
        private const double StoreFraction = 1.4901161193847656e-8;

        private readonly int[] gridRows, portRows, west, south;
        private readonly float[] westFace, southFace;
        private readonly double[,] response;
        private readonly double[] diagonal, inversePivot, x, rhs, r, direction, work;
        private readonly double minMargin, maxRowNorm;
        private readonly int edges;

        internal int Steps { get; private set; }
        internal int Reuses { get; private set; }
        // Atmospheric modified IC(0) lower entries and diagonal. The compact response is
        // tracked separately in Work, which counts scalar operator, factor, and vector visits.
        internal int Nonzeros => diagonal.Length + edges;
        internal long Work { get; private set; }
        internal bool Converged { get; private set; }
        internal double ResidualBefore { get; private set; }
        internal double ResidualAfter { get; private set; }
        internal double ResidualTolerance { get; private set; }

        internal InteriorKrylov(GuardedPortBlock.Input a, int[] grid, int[] ports, bool boundary = false)
        {
            int width = a.Width;
            long size = (long)width * a.Height;
            Need(width >= 3 && a.Height >= 3 && size <= GuardedPortBlock.MaxCells &&
                ports.Length > 0 && a.Ports.Length >= ports.Length && a.Ports.Length <= GuardedPortBlock.MaxPorts &&
                (long)grid.Length + ports.Length <= size,
                "size bounds");
            int n = grid.Length + ports.Length;
            var slot = new int[(int)size];
            Array.Fill(slot, -1);
            foreach (int c in grid) Mark(c, requireInterior: !boundary);
            foreach (int c in ports) Mark(c, requireInterior: false);
            var cells = new int[n];
            for (int c = 0, i = 0; c < slot.Length; c++)
                if (slot[c] == -2) { slot[c] = i; cells[i++] = c; }
            gridRows = Array.ConvertAll(grid, c => slot[c]);
            portRows = Array.ConvertAll(ports, c => slot[c]);
            response = PortResponse(a, ports);
            var portSlot = new int[n];
            Array.Fill(portSlot, -1);
            for (int i = 0; i < ports.Length; i++) portSlot[portRows[i]] = i;

            west = new int[n]; south = new int[n];
            westFace = new float[n]; southFace = new float[n];
            diagonal = new double[n]; inversePivot = new double[n];
            x = new double[n]; rhs = new double[n]; r = new double[n];
            direction = new double[n]; work = new double[n];
            minMargin = double.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                int c = cells[i];
                west[i] = slot[c - 1]; south[i] = slot[c - width];
                westFace[i] = a.X[c - 1]; southFace[i] = a.Z[c - width];
                if (westFace[i] == 0) west[i] = -1;
                if (southFace[i] == 0) south[i] = -1;
                edges += (west[i] >= 0 ? 1 : 0) + (south[i] >= 0 ? 1 : 0);
                double d = GuardedPortBlock.InteriorDiagonal(a, c);
                diagonal[i] = d;
                double margin = d, norm = Math.Abs(d);
                ScreenFace(c - 1, a.X[c - 1], ref margin, ref norm);
                ScreenFace(c + 1, a.X[c], ref margin, ref norm);
                ScreenFace(c - width, a.Z[c - width], ref margin, ref norm);
                ScreenFace(c + width, a.Z[c], ref margin, ref norm);
                int p = portSlot[i];
                if (p >= 0)
                    for (int q = 0; q < ports.Length; q++)
                    {
                        double value = response[p, q];
                        if (value != 0d) margin = Math.BitDecrement(margin + value);
                        norm += Math.Abs(value);
                    }
                Need(double.IsFinite(margin) && margin > 0d && double.IsFinite(norm), "nonpositive symmetric row margin", c);
                minMargin = Math.Min(minMargin, margin);
                maxRowNorm = Math.Max(maxRowNorm, norm);
                Need(float.IsFinite(a.Pressure[c]), "nonfinite pressure scale", c);


                // Lump each dropped fill into both affected diagonals to
                // preserve the atmospheric row sums. In natural grid order a
                // predecessor has at most one other forward neighbour.
                if (west[i] >= 0)
                {
                    double sibling = slot[c - 1 + width] >= 0 ? a.Z[c - 1] : 0d;
                    d -= (double)westFace[i] * (westFace[i] + sibling) * inversePivot[west[i]];
                }
                if (south[i] >= 0)
                {
                    double sibling = slot[c - width + 1] >= 0 ? a.X[c - width] : 0d;
                    d -= (double)southFace[i] * (southFace[i] + sibling) * inversePivot[south[i]];
                }
                inversePivot[i] = 1d / d;
                Need(d > 0d && double.IsFinite(d) && double.IsFinite(inversePivot[i]), "nonpositive IC pivot", c);
            }

            void Mark(int cell, bool requireInterior)
            {
                Need(cell >= width && cell < size - width && cell % width > 0 && cell % width < width - 1 &&
                    slot[cell] == -1 && float.IsFinite(a.Mask[cell]) && a.Mask[cell] > 0 &&
                    (!requireInterior || a.Beta[cell] == 0), "invalid row", cell);
                slot[cell] = -2;
            }

            void ScreenFace(int neighbour, float face, ref double margin, ref double norm)
            {
                Need(float.IsFinite(face) && face >= 0, "invalid face", neighbour);
                if (slot[neighbour] < 0 || face == 0) return;
                margin = Math.BitDecrement(margin - face);
                norm += face;
            }
        }

        private static double[,] PortResponse(GuardedPortBlock.Input a, int[] ports)
        {
            int[] map = Array.ConvertAll(a.Ports, c => Array.IndexOf(ports, c));
            var result = new double[ports.Length, ports.Length];
            for (int i = 0; i < map.Length; i++)
            {
                Need(map[i] >= 0 && double.IsFinite(a.Y[i, i]) && a.Y[i, i] >= 0, "invalid port diagonal");
                result[map[i], map[i]] += a.Y[i, i];
                for (int j = 0; j < i; j++)
                {
                    double left = a.Y[i, j], right = a.Y[j, i];
                    Need(double.IsFinite(left) && double.IsFinite(right) && left <= 0 && right <= 0, "invalid port pair");
                    double value = left == right ? left : .5d * left + .5d * right;
                    result[map[i], map[j]] += value;
                    result[map[j], map[i]] += value;
                }
            }
            return result;
        }

        internal void Solve(double[] gridRhs, double[] portRhs)
        {
            Need(gridRhs.Length == gridRows.Length && portRhs.Length == portRows.Length &&
                !ReferenceEquals(gridRhs, portRhs), "right-hand side shape");
            int n = x.Length;
            // An exterior store need not change any local RHS. Within this
            // immutable operator reuse only a bit-identical converged solve.
            if (Converged && Same(gridRhs,gridRows) && Same(portRhs,portRows))
            {
                Reuses++;
                CopySolution(gridRhs,portRhs);
                return;
            }
            Converged = false;
            double rhsNorm = 0d;
            for (int i = 0; i < gridRows.Length; i++) rhs[gridRows[i]] = gridRhs[i];
            for (int i = 0; i < portRows.Length; i++) rhs[portRows[i]] = portRhs[i];
            for (int i = 0; i < n; i++)
            {
                Need(double.IsFinite(rhs[i]), "nonfinite right-hand side", i);
                rhsNorm = Math.Max(rhsNorm, Math.Abs(rhs[i]));
                r[i] = rhs[i];
                x[i] = 0d;
            }
            Work += 2L * n;
            ResidualBefore = rhsNorm;
            ResidualAfter = rhsNorm;
            ResidualTolerance = 0d;
            Converged = rhsNorm == 0d;
            if (Converged) return;

            double previousRho = 0d;
            for (int step = 1; step <= MaxSteps; step++)
            {
                double rho = Precondition();
                Need(double.IsFinite(rho) && rho > 0d, "preconditioned residual breakdown");
                double beta = previousRho == 0d ? 0d : rho / previousRho;
                Need(double.IsFinite(beta), "direction breakdown");
                if (beta == 0d) Array.Copy(work, direction, n);
                else for (int i = 0; i < n; i++) direction[i] = work[i] + beta * direction[i];
                Apply(direction);
                double curvature = 0d;
                for (int i = 0; i < n; i++) curvature += direction[i] * work[i];
                Need(double.IsFinite(curvature) && curvature > 0d, "curvature breakdown");
                double alpha = rho / curvature;
                Need(double.IsFinite(alpha) && alpha > 0d, "step breakdown");
                double recursive = 0d, xNorm = 0d;
                for (int i = 0; i < n; i++)
                {
                    x[i] += alpha * direction[i];
                    r[i] -= alpha * work[i];
                    xNorm = Math.Max(xNorm, Math.Abs(x[i]));
                    recursive = Math.Max(recursive, Math.Abs(r[i]));
                }
                Steps++;
                Work += 3L * n;
                Need(double.IsFinite(xNorm) && double.IsFinite(recursive), "nonfinite iterate");
                // The strict row margin bounds infinity-norm pressure error until
                // double cancellation reaches the backward-error floor.
                // A large seed can mask the last correction at a rounding boundary.
                // Scale forward accuracy by the correction itself.
                ResidualTolerance = Math.Max(32d * DoubleEpsilon * (rhsNorm + maxRowNorm * xNorm),
                    minMargin * StoreFraction * xNorm);
                Need(double.IsFinite(ResidualTolerance), "nonfinite residual tolerance");
                previousRho = rho;
                if (recursive > ResidualTolerance && step != MaxSteps) continue;

                // Verify the true residual on convergence and at the budget. A
                // false convergence signal restarts from the verified residual.
                Apply(x);
                ResidualAfter = 0d;
                for (int i = 0; i < n; i++)
                {
                    r[i] = rhs[i] - work[i];
                    ResidualAfter = Math.Max(ResidualAfter, Math.Abs(r[i]));
                }
                Work += n;
                Need(double.IsFinite(ResidualAfter), "nonfinite verified residual");
                Converged = ResidualAfter <= ResidualTolerance;
                if (Converged) break;
                previousRho = 0d;
            }
            if (!Converged && ResidualAfter >= ResidualBefore)
                throw new InvalidOperationException($"interior PCG no verified residual reduction after {MaxSteps} steps: " +
                    $"{ResidualBefore:R} to {ResidualAfter:R}");
            CopySolution(gridRhs,portRhs);
        }

        private bool Same(double[] values,int[] rows)
        {
            for (int i = 0; i < rows.Length; i++)
                if (BitConverter.DoubleToInt64Bits(values[i]) != BitConverter.DoubleToInt64Bits(rhs[rows[i]]))
                    return false;
            return true;
        }

        private void CopySolution(double[] gridRhs, double[] portRhs)
        {
            int n = x.Length;
            for (int i = 0; i < gridRows.Length; i++) gridRhs[i] = x[gridRows[i]];
            for (int i = 0; i < portRows.Length; i++) portRhs[i] = x[portRows[i]];
            Work += n;
        }

        private void Apply(double[] vector)
        {
            int n = x.Length, m = portRows.Length;
            for (int i = 0; i < n; i++) work[i] = diagonal[i] * vector[i];
            for (int i = 0; i < n; i++)
            {
                if (west[i] >= 0) Edge(i, west[i], westFace[i]);
                if (south[i] >= 0) Edge(i, south[i], southFace[i]);
            }
            for (int i = 0; i < m; i++)
                for (int j = 0; j < m; j++) work[portRows[i]] += response[i, j] * vector[portRows[j]];
            Work += n + 2L * edges + m * m;

            void Edge(int i, int j, float value)
            {
                work[i] -= value * vector[j];
                work[j] -= value * vector[i];
            }
        }

        private double Precondition()
        {
            int n = x.Length;
            // Solve the unit-lower factor with L_ij = -face_ij / D_j.
            Array.Copy(r, work, n);
            for (int i = 0; i < n; i++)
            {
                if (west[i] >= 0) work[i] += westFace[i] * work[west[i]];
                if (south[i] >= 0) work[i] += southFace[i] * work[south[i]];
                work[i] *= inversePivot[i];
            }
            for (int i = n - 1; i >= 0; i--)
            {
                if (west[i] >= 0) work[west[i]] += westFace[i] * inversePivot[west[i]] * work[i];
                if (south[i] >= 0) work[south[i]] += southFace[i] * inversePivot[south[i]] * work[i];
            }
            double result = 0d;
            for (int i = 0; i < n; i++) result += r[i] * work[i];
            Work += 3L * n + 2L * edges;
            return result;
        }

        private static void Need(bool ok, string reason, int row = -1)
        {
            if (!ok) throw new InvalidOperationException($"interior PCG {reason}" + (row < 0 ? "" : $" at {row}"));
        }
    }
}
#endif
