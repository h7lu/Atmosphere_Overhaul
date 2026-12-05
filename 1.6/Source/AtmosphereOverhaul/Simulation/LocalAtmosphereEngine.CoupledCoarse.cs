using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private const int CoupledCoarseMaxGroups = 128;

        private sealed class CoupledCoarseGroup
        {
            internal readonly int Component;
            internal readonly int[] Cells;

            internal CoupledCoarseGroup(int component, int[] cells)
            {
                Component = component;
                Cells = cells;
            }
        }

        // A snapshot of the basis and fixed-linearization operator for one correction.
        // Do not reuse across topology, choke, pressure-buffer or duct-response changes.
        private sealed class CoupledCoarseSystem
        {
            internal float[] P, Alpha, Beta, Pn, Rhs, Fx, Fz;
            internal int Width;
            internal int[] GroupOf, PortGroup;
            internal CoupledCoarseGroup[] Groups;
            internal double[,] Matrix;
            internal double[] Flow;
        }

        private static bool CoupledCoarseFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private bool CoupledCoarseInterior(int c)
        {
            return (uint)c < (uint)Size && c % Width > 0 && c % Width < Width - 1
                && c / Width > 0 && c / Width < Height - 1;
        }

        // Match v4 selection: air-mover components, not the legacy enclosure or
        // aggregate hierarchy. "Open" here means connected to the map edge;
        // sky coupling is represented by beta, not by a new roof-based exclusion.
        // Closed/inactive grilles can still identify a candidate component, as in v4.
        private CoupledCoarseSystem BuildCoupledCoarseSystem(DuctNetwork net, float[] p, out string skip)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledCoarseAssembly))
            {
            skip = null;
            if (net == null || !net.Prepared || net.Grilles.Length == 0)
            {
                skip = "no_prepared_duct_network";
                return null;
            }
            EnsureAirMoverConnectivity();
            int components = airMoverComponentStart.Count;
            if (net.Width != Width || net.Height != Height || p == null || p.Length != Size
                || airMoverComponents == null || airMoverComponents.Length != Size
                || airMoverComponentCells == null || ObstacleMask.Length != Size
                || airMoverComponentCount.Count != components || airMoverOpenComponents.Count != components
                || net.Fs.Length != net.Grilles.Length)
                throw new InvalidOperationException("Invalid coupled coarse connectivity dimensions.");

            // Nozzle edges have a separate pressure response. Exclude every touched
            // component, including inlet footprints and currently zero-rate pumps.
            var excluded = new HashSet<int>();
            foreach (var pump in nozzlePumps)
            {
                excluded.Add(AirMoverComponentOf(pump.Inlet));
                excluded.Add(AirMoverComponentOf(pump.Outlet));
                if (pump.InletCells != null)
                    foreach (int c in pump.InletCells)
                        excluded.Add(AirMoverComponentOf(c));
            }
            var ids = new SortedSet<int>();
            for (int g = 0; g < net.Grilles.Length; g++)
            {
                int c = net.Grilles[g].Port;
                if (!CoupledCoarseInterior(c) || !(ObstacleMask[c] > 0f)) continue;
                int id = airMoverComponents[c];
                if (id > 0 && id < components && !airMoverOpenComponents[id] && !excluded.Contains(id))
                    ids.Add(id);
            }
            if (ids.Count == 0)
            {
                skip = "no_eligible_closed_duct_component";
                return null;
            }
            if (ids.Count > CoupledCoarseMaxGroups)
            {
                skip = "group_limit";
                return null;
            }

            var groupOf = new int[Size];
            for (int i = 0; i < groupOf.Length; i++) groupOf[i] = -1;
            var groups = new List<CoupledCoarseGroup>(ids.Count);
            foreach (int id in ids)
            {
                int start = airMoverComponentStart[id], count = airMoverComponentCount[id];
                if (start < 0 || count <= 0 || start > airMoverComponentCells.Length - count)
                    throw new InvalidOperationException("Invalid coarse component cell range.");
                bool valid = true;
                for (int k = 0; k < count; k++)
                {
                    int c = airMoverComponentCells[start + k];
                    if (!CoupledCoarseInterior(c) || !(ObstacleMask[c] > 0f) || airMoverComponents[c] != id)
                    { valid = false; break; }
                }
                if (!valid) continue;
                var cells = new int[count];
                Array.Copy(airMoverComponentCells, start, cells, 0, count);
                foreach (int c in cells)
                {
                    if (groupOf[c] >= 0) throw new InvalidOperationException("Overlapping coarse groups.");
                    groupOf[c] = groups.Count;
                }
                groups.Add(new CoupledCoarseGroup(id, cells));
            }
            int m = groups.Count;
            if (m == 0)
            {
                skip = "no_valid_interior_groups";
                return null;
            }
            var s = new CoupledCoarseSystem
            {
                P = p, Alpha = compAlpha, Beta = compBeta, Pn = compPn, Rhs = compRhs,
                Fx = FaceOpenX, Fz = FaceOpenZ, Width = Width, GroupOf = groupOf,
                PortGroup = new int[net.Grilles.Length], Groups = groups.ToArray(),
                Matrix = new double[m, m], Flow = new double[net.Grilles.Length]
            };
            foreach (float[] a in new[] { s.Alpha, s.Beta, s.Pn, s.Rhs, s.Fx, s.Fz })
                if (a == null || a.Length != Size) throw new InvalidOperationException("Invalid coarse pressure stencil dimensions.");
            for (int j = 0; j < net.Grilles.Length; j++)
            {
                int c = net.Grilles[j].Port;
                if ((uint)c >= (uint)Size) throw new InvalidOperationException("Invalid coarse grille port.");
                s.PortGroup[j] = groupOf[c];
            }

            // Z^T A Z: storage/sky terms and only faces crossing a basis boundary.
            for (int g = 0; g < m; g++)
                foreach (int c in s.Groups[g].Cells)
                {
                    double weight = (double)s.Alpha[c] + s.Beta[c];
                    if (!CoupledCoarseFinite(weight) || weight < 0d)
                        throw new InvalidOperationException("Invalid coarse pressure weight.");
                    s.Matrix[g, g] += weight;
                    AddCoupledCoarseFace(s, g, c - 1, s.Fx[c - 1]);
                    AddCoupledCoarseFace(s, g, c + 1, s.Fx[c]);
                    AddCoupledCoarseFace(s, g, c - Width, s.Fz[c - Width]);
                    AddCoupledCoarseFace(s, g, c + Width, s.Fz[c]);
                }

            // Z^T S Y S^T Z: Ys is already scaled into the native pressure
            // equation units. The blocks are component-local and row-major,
            // exactly as in DuctNetwork.EvaluateFlows. Sum every port pair,
            // including duplicate ports and multiple ports in the same group.
            int nc = net.ComponentCount;
            if (nc < 0 || net.ComponentGrilleStart.Length < nc || net.ComponentGrilleCount.Length < nc
                || net.ComponentYOffset.Length < nc)
                throw new InvalidOperationException("Invalid coarse duct response layout.");
            for (int k = 0; k < nc; k++)
            {
                int count = net.ComponentGrilleCount[k], start = net.ComponentGrilleStart[k], off = net.ComponentYOffset[k];
                if (count == 0) continue;
                if (count < 0 || start < 0 || start > net.ComponentGrilles.Length - count
                    || off < 0 || (long)off + (long)count * count > net.Ys.Length)
                    throw new InvalidOperationException("Invalid coarse duct response range.");
                for (int i = 0; i < count; i++)
                {
                    int j = net.ComponentGrilles[start + i];
                    if ((uint)j >= (uint)s.PortGroup.Length) throw new InvalidOperationException("Invalid coarse grille index.");
                    int row = s.PortGroup[j];
                    if (row < 0) continue;
                    for (int l = 0; l < count; l++)
                    {
                        int jj = net.ComponentGrilles[start + l];
                        if ((uint)jj >= (uint)s.PortGroup.Length) throw new InvalidOperationException("Invalid coarse grille index.");
                        int col = s.PortGroup[jj];
                        double v = net.Ys[off + i * count + l];
                        if (!CoupledCoarseFinite(v)) throw new InvalidOperationException("Nonfinite coarse duct response.");
                        if (col >= 0) s.Matrix[row, col] += v;
                    }
                }
            }
            return s;
            }
        }

        private static void AddCoupledCoarseFace(CoupledCoarseSystem s, int g, int neighbor, float weight)
        {
            if (!CoupledCoarseFinite(weight) || weight < 0f)
                throw new InvalidOperationException("Invalid coarse face conductance.");
            int other = s.GroupOf[neighbor];
            if (other == g || weight == 0f) return;
            s.Matrix[g, g] += weight;
            if (other >= 0) s.Matrix[g, other] -= weight;
        }

        private static void AddCoupledCoarseResidualFace(CoupledCoarseSystem s, int g, int c,
            int neighbor, float weight, ref double residual)
        {
            if (weight != 0f && s.GroupOf[neighbor] != g)
                residual += (double)weight * ((double)s.P[neighbor] - s.P[c]);
        }

        // Z^T (b - A p - S F(p)). Use the base RHS and fresh exact flows;
        // neither the effective local-sweep RHS nor lagged Fs belongs here.
        // EvaluateFlows writes only the private scratch vector, not committed Fs.
        private static double[] EvaluateCoupledCoarseResidual(DuctNetwork net, CoupledCoarseSystem s)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledCoarseResidual))
            {
            net.EvaluateFlows(s.P, s.Flow, null);
            var r = new double[s.Groups.Length];
            int w = s.Width;
            for (int g = 0; g < r.Length; g++)
                foreach (int c in s.Groups[g].Cells)
                {
                    double v = (double)s.Rhs[c] + (double)s.Alpha[c] * ((double)s.Pn[c] - s.P[c])
                        - (double)s.Beta[c] * s.P[c];
                    AddCoupledCoarseResidualFace(s, g, c, c - 1, s.Fx[c - 1], ref v);
                    AddCoupledCoarseResidualFace(s, g, c, c + 1, s.Fx[c], ref v);
                    AddCoupledCoarseResidualFace(s, g, c, c - w, s.Fz[c - w], ref v);
                    AddCoupledCoarseResidualFace(s, g, c, c + w, s.Fz[c], ref v);
                    r[g] += v;
                }
            for (int j = 0; j < s.Flow.Length; j++)
            {
                if (!CoupledCoarseFinite(s.Flow[j])) throw new InvalidOperationException("Nonfinite exact coarse flow.");
                int g = s.PortGroup[j];
                if (g >= 0) r[g] -= s.Flow[j];
            }
            foreach (double value in r)
                if (!CoupledCoarseFinite(value)) throw new InvalidOperationException("Nonfinite projected residual.");
            return r;
            }
        }
    }
}
