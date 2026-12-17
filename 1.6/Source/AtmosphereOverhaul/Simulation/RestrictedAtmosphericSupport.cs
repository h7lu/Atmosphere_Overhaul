using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation
{
    // Pure source-linked eligibility predicate. No pressure writes or topology
    // rebuilding. All inputs belong to one current native solve boundary.
    internal static class RestrictedAtmosphericSupport
    {
        // Conservative initial scope; over-limit regions are explicitly skipped.
        internal const int MaxCells = 4096;

        // A bounded Native solve can reuse these maps across support checks.
        // Decisions and partition inputs never reference the validation map.
        internal sealed class Scratch
        {
            private readonly int[] basis, seen;

            internal Scratch(int size)
            {
                basis = new int[size];
                seen = new int[size];
            }

            internal static int[] ResetBasis(int size, Scratch scratch)
            {
                var map = scratch == null ? new int[size] : scratch.basis;
                if (map.Length != size) throw new InvalidOperationException("Invalid basis scratch dimensions.");
                for (int c = 0; c < size; c++) map[c] = -1;
                return map;
            }

            internal Span<int> ClearSeen(int size)
            {
                if (seen.Length != size) throw new InvalidOperationException("Invalid partition scratch dimensions.");
                var map = new Span<int>(seen);
                map.Clear();
                return map;
            }
        }

        internal sealed class Decision
        {
            internal readonly int Enclosure;
            internal readonly string Reason;
            internal readonly int[] Cells;
            internal readonly int[][] Aggregates;
            internal bool Eligible => Reason == "eligible";
            internal Decision(int enclosure, string reason, int[] cells = null, int[][] aggregates = null)
            { Enclosure = enclosure; Reason = reason; Cells = cells; Aggregates = aggregates; }
        }

        private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

        private static void ValidatePartition(int size, int[] ids, int[] cells, IList<int> starts, IList<int> counts,
            Scratch scratch)
        {
            if (ids == null || ids.Length != size || cells == null || starts == null || counts == null ||
                starts.Count != counts.Count || starts.Count == 0 || starts[0] != 0 || counts[0] != 0)
                throw new InvalidOperationException("Invalid partition dimensions.");
            var seen = scratch == null ? new Span<int>(new int[size]) : scratch.ClearSeen(size);
            int cursor = 0;
            for (int id = 1; id < counts.Count; id++)
            {
                int n = counts[id];
                if (starts[id] != cursor || n <= 0 || n > size - cursor || n > cells.Length - cursor)
                    throw new InvalidOperationException("Invalid partition range.");
                for (int k = 0; k < n; k++)
                {
                    int c = cells[cursor + k];
                    if ((uint)c >= (uint)size || seen[c] != 0 || ids[c] != id)
                        throw new InvalidOperationException("Invalid/duplicate partition cell.");
                    seen[c] = id;
                }
                cursor += n;
            }
            for (int c = 0; c < size; c++)
                if (ids[c] != seen[c]) throw new InvalidOperationException("Incomplete partition reverse map.");
        }

        private static HashSet<int> Excluded(int size, IEnumerable<int> cells)
        {
            if (cells == null) throw new InvalidOperationException("Missing exclusion membership.");
            var set = new HashSet<int>();
            foreach (int c in cells)
            {
                if ((uint)c >= (uint)size) throw new InvalidOperationException("Invalid exclusion cell.");
                set.Add(c); // Duplicate grilles/nozzle footprint entries are valid.
            }
            return set;
        }

        // Uses actual enclosure and aggregate ranges, not just per-cell labels.
        // physical = before vent/choke; vent = after vent, before choke;
        // fx/fz = effective current operator. All three must be closed on E.
        internal static Decision[] Classify(int width, int height,
            float[] mask, float[] roof, float[] alpha, float[] beta, float[] pn, float[] rhs, float[] p,
            float[] fx, float[] fz, float[] physicalX, float[] physicalZ, float[] ventX, float[] ventZ,
            int[] enclosure, int[] enclosureCells, IList<int> enclosureStart, IList<int> enclosureCount,
            int[] aggregate, int[] aggregateCells, IList<int> aggregateStart, IList<int> aggregateCount,
            IEnumerable<int> grilleCells, IEnumerable<int> nozzleCells, int[] coupledGroupOf, Scratch scratch = null)
        {
            if (width < 3 || height < 3 || (long)width * height > int.MaxValue)
                throw new InvalidOperationException("Invalid map dimensions.");
            int size = width * height;
            foreach (float[] array in new[] { mask, roof, alpha, beta, pn, rhs, p, fx, fz,
                physicalX, physicalZ, ventX, ventZ })
                if (array == null || array.Length != size) throw new InvalidOperationException("Invalid operator dimensions.");
            if (coupledGroupOf == null || coupledGroupOf.Length != size)
                throw new InvalidOperationException("Missing actual coupled basis membership.");
            ValidatePartition(size, enclosure, enclosureCells, enclosureStart, enclosureCount, scratch);
            ValidatePartition(size, aggregate, aggregateCells, aggregateStart, aggregateCount, scratch);
            var ports = Excluded(size, grilleCells);
            var nozzles = Excluded(size, nozzleCells);
            var byEnclosure = new List<int>[enclosureCount.Count];
            for (int e = 1; e < byEnclosure.Length; e++) byEnclosure[e] = new List<int>();
            for (int c = 0; c < size; c++)
                if ((enclosure[c] > 0) != (aggregate[c] > 0) || coupledGroupOf[c] < -1)
                    throw new InvalidOperationException("Inconsistent partition or basis membership.");
            for (int g = 1; g < aggregateCount.Count; g++)
            {
                int start = aggregateStart[g], e = enclosure[aggregateCells[start]];
                if (e <= 0) throw new InvalidOperationException("Aggregate outside enclosure.");
                for (int k = 0; k < aggregateCount[g]; k++)
                    if (enclosure[aggregateCells[start + k]] != e)
                        throw new InvalidOperationException("Aggregate crosses enclosure.");
                byEnclosure[e].Add(g);
            }
            var decisions = new Decision[enclosureCount.Count - 1];
            for (int e = 1; e < enclosureCount.Count; e++)
            {
                string reason = CheckEnclosure(e, width, height, mask, roof, alpha, beta, pn, rhs, p,
                    fx, fz, physicalX, physicalZ, ventX, ventZ, enclosure, enclosureCells,
                    enclosureStart[e], enclosureCount[e], ports, nozzles, coupledGroupOf);
                if (reason != "eligible")
                { decisions[e - 1] = new Decision(e, reason); continue; }
                var members = new int[enclosureCount[e]];
                Array.Copy(enclosureCells, enclosureStart[e], members, 0, members.Length);
                Array.Sort(members);
                var groups = new int[byEnclosure[e].Count][];
                for (int j = 0; j < groups.Length; j++)
                {
                    int g = byEnclosure[e][j];
                    groups[j] = new int[aggregateCount[g]];
                    Array.Copy(aggregateCells, aggregateStart[g], groups[j], 0, groups[j].Length);
                    Array.Sort(groups[j]);
                }
                decisions[e - 1] = new Decision(e, reason, members, groups);
            }
            return decisions;
        }

        private static string CheckEnclosure(int e, int width, int height,
            float[] mask, float[] roof, float[] alpha, float[] beta, float[] pn, float[] rhs, float[] p,
            float[] fx, float[] fz, float[] physicalX, float[] physicalZ, float[] ventX, float[] ventZ,
            int[] enclosure, int[] cells, int start, int count, HashSet<int> ports, HashSet<int> nozzles,
            int[] coupledGroupOf)
        {
            if (count > MaxCells) return "cell_limit";
            // Stable exclusion priority independent of native BFS member order.
            for (int k = 0; k < count; k++) if (ports.Contains(cells[start+k])) return "grille";
            for (int k = 0; k < count; k++) if (nozzles.Contains(cells[start+k])) return "nozzle_footprint";
            for (int k = 0; k < count; k++) if (coupledGroupOf[cells[start+k]] >= 0) return "coupled_basis";
            float storage = alpha[cells[start]];
            for (int k = 0; k < count; k++)
            {
                int c = cells[start + k], x = c % width, z = c / width;
                if (x == 0 || x == width - 1 || z == 0 || z == height - 1 ||
                    !Finite(mask[c]) || mask[c] <= 0f || !Finite(roof[c]) || roof[c] <= 0.5f)
                    return "not_interior_roofed_air";
                if (!Finite(alpha[c]) || alpha[c] <= 0f || alpha[c] != storage || beta[c] != 0f)
                    return "storage_or_sky";
                if (!Finite(pn[c]) || !Finite(rhs[c]) || !Finite(p[c])) return "nonfinite_state";
                for (int d = 0; d < 4; d++)
                {
                    int nb = Neighbor(c, d, width);
                    float f = Face(c,d,width,fx,fz), raw = Face(c,d,width,physicalX,physicalZ),
                        vent = Face(c,d,width,ventX,ventZ);
                    if (!Finite(f) || !Finite(raw) || !Finite(vent) || f < 0f || raw < 0f || vent < 0f)
                        return "invalid_face";
                    if (enclosure[nb] != e && (f > 0f || raw > 0f || vent > 0f))
                        return "crossing_face";
                }
                float diag = fx[c-1] + fx[c] + fz[c-width] + fz[c] + alpha[c] + beta[c];
                if (!Finite(diag) || diag <= 0f) return "invalid_diagonal";
            }
            // Effective faces are shared slots, so symmetry follows from the
            // actual row layout. Require one connected effective component.
            var seen = new HashSet<int>();
            var queue = new Queue<int>();
            seen.Add(cells[start]); queue.Enqueue(cells[start]);
            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nb = Neighbor(c, d, width);
                    if (Face(c,d,width,fx,fz) > 0f && seen.Add(nb)) queue.Enqueue(nb);
                }
            }
            return seen.Count == count ? "eligible" : "disconnected";
        }

        private static int Neighbor(int c, int d, int w) => d == 0 ? c-1 : d == 1 ? c+1 : d == 2 ? c-w : c+w;
        private static float Face(int c, int d, int w, float[] fx, float[] fz)
            => d == 0 ? fx[c-1] : d == 1 ? fx[c] : d == 2 ? fz[c-w] : fz[c];
    }
}
