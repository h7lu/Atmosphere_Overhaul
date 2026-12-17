using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
                internal static bool UseEnclosureDeflation = true;

        private int[] enclosureOf;
        private int[] enclosureCells = new int[0];
        private readonly List<int> enclosureStart = new List<int>(), enclosureCount = new List<int>();
        private readonly List<int> enclosureBoundaryStart = new List<int>(), enclosureBoundaryCount = new List<int>();
        private int[] boundaryCell = new int[0], boundaryNeighbour = new int[0], boundaryFace = new int[0];
        private bool[] boundaryAxisX = new bool[0];
        private int enclosureStamp = -1;
        private double[] enclosureResidual = new double[0], enclosureWeight = new double[0];

        private bool[] enclosureHole;

        private bool IsRoofedAir(int i)
        {
            int x = i % Width, z = i / Width;
            return ObstacleMask[i] > 0f && RoofMask[i] > 0.5f && x > 0 && z > 0 && x < Width - 1 && z < Height - 1;
        }

        private bool IsEnclosureCell(int i)
        {
            return IsRoofedAir(i) || (enclosureHole != null && enclosureHole[i]);
        }

                private void MarkHoleCells()
        {
            if (enclosureHole == null || enclosureHole.Length != Size) enclosureHole = new bool[Size];
            Array.Clear(enclosureHole, 0, Size);
            for (int z = 1; z < Height - 1; z++)
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f || RoofMask[i] > 0.5f) continue;
                    int roofed = 0;
                    if (FaceOpenX[i - 1] > 0f && IsRoofedAir(i - 1)) roofed++;
                    if (FaceOpenX[i] > 0f && IsRoofedAir(i + 1)) roofed++;
                    if (FaceOpenZ[i - Width] > 0f && IsRoofedAir(i - Width)) roofed++;
                    if (FaceOpenZ[i] > 0f && IsRoofedAir(i + Width)) roofed++;
                    enclosureHole[i] = roofed >= 2;
                }
        }

        private void EnsureEnclosures()
        {
            EnsureAirMoverConnectivity();
            if (enclosureOf != null && enclosureStamp == airMoverConnectivityStamp) return;
            BuildEnclosureGeometry();
            enclosureStamp = airMoverConnectivityStamp;
        }

        private void BuildEnclosureGeometry()
        {
            enclosureStamp = -1;
            if (enclosureOf == null || enclosureOf.Length != Size) { enclosureOf = new int[Size]; enclosureCells = new int[Size]; }
            Array.Clear(enclosureOf, 0, Size);
            MarkHoleCells();
            enclosureStart.Clear(); enclosureStart.Add(0);
            enclosureCount.Clear(); enclosureCount.Add(0);
            enclosureBoundaryStart.Clear(); enclosureBoundaryStart.Add(0);
            enclosureBoundaryCount.Clear(); enclosureBoundaryCount.Add(0);
            var bCell = new List<int>(); var bNb = new List<int>(); var bFace = new List<int>(); var bAxis = new List<bool>();
            int cursor = 0;
            for (int seed = 0; seed < Size; seed++)
            {
                if (enclosureOf[seed] != 0 || !IsEnclosureCell(seed)) continue;
                int id = enclosureStart.Count, head = cursor, tail = cursor;
                enclosureOf[seed] = id; enclosureCells[tail++] = seed;
                int boundaryFirst = bCell.Count;
                while (head < tail)
                {
                    int i = enclosureCells[head++];

                    for (int d = 0; d < 4; d++)
                    {
                        int nb, face; bool axisX;
                        switch (d)
                        {
                            case 0: nb = i - 1; face = i - 1; axisX = true; break;
                            case 1: nb = i + 1; face = i; axisX = true; break;
                            case 2: nb = i - Width; face = i - Width; axisX = false; break;
                            default: nb = i + Width; face = i; axisX = false; break;
                        }
                        float f = axisX ? FaceOpenX[face] : FaceOpenZ[face];
                        if (f <= 0f) continue;
                        if (IsEnclosureCell(nb))
                        {
                            if (enclosureOf[nb] == 0) { enclosureOf[nb] = id; enclosureCells[tail++] = nb; }
                        }
                        else { bCell.Add(i); bNb.Add(nb); bFace.Add(face); bAxis.Add(axisX); }
                    }
                }
                enclosureStart.Add(cursor);
                enclosureCount.Add(tail - cursor);
                enclosureBoundaryStart.Add(boundaryFirst);
                enclosureBoundaryCount.Add(bCell.Count - boundaryFirst);
                cursor = tail;
            }
            boundaryCell = bCell.ToArray(); boundaryNeighbour = bNb.ToArray(); boundaryFace = bFace.ToArray(); boundaryAxisX = bAxis.ToArray();
            int n = enclosureStart.Count;
            if (enclosureResidual.Length < n) { enclosureResidual = new double[n * 2]; enclosureWeight = new double[n * 2]; }
            BuildAggregates();
        }

#if RW17
        private void RequireBoundedReceiverCells(DuctNetwork net, bool general = false)
        {
            if (ObstacleMask?.Length != Size || net.GrilleKey?.Length != net.Grilles.Length)
                throw new InvalidOperationException("Missing bounded receiver geometry.");
            for (int g = 0; g < net.Grilles.Length; g++)
            {
                int c = net.Grilles[g].Port;
                if (!AffineCycleAdmission.PoweredPortInBounds(c, Width, Height))
                    throw new InvalidOperationException("Invalid bounded grille cell.");
                // A shut grille can still own a prior delivery at its original cell.
                if (!float.IsFinite(ObstacleMask[c]) || ObstacleMask[c]<0f || !general && !(ObstacleMask[c]>0f))
                    throw new InvalidOperationException("Missing or blocked bounded gas receiver cell.");
                if (!(general && net.GrilleKey[g]==-1) && (uint)net.GrilleKey[g] >= (uint)net.KeyCount)
                    throw new InvalidOperationException("Invalid bounded grille key.");
            }
        }

        // Before the map consumes sources. Settling
        // dirty air-mover connectivity would redistribute stored pressure.
        internal void RequireBoundedSupportBudget(DuctNetwork net, AffineCycleAdmission.MapKind kind,
            LocalAtmosphereSettings settings, AffineCycleAdmission.DeviceCommands generalCommands = null)
        {
            if (net == null || net.Width != Width || net.Height != Height || net.Grilles == null)
                throw new InvalidOperationException("Missing bounded support geometry.");
            GuardedPortBlock.RequireAffineGridBudget(Width, Height);
            GuardedPortBlock.RequireFullPortBudget(net.Grilles.Length);
            bool general = kind == AffineCycleAdmission.MapKind.GeneralDuct;
            RequireBoundedReceiverCells(net, general);
            bool[] active = null;
            if (general)
            {
                if (generalCommands == null || !generalCommands.MatchesDevices(
                    Array.ConvertAll(net.Fans, f => f.Id), Array.ConvertAll(net.Grilles, g => g.Id)))
                    throw new InvalidOperationException("Missing bounded general support commands.");
                active = new bool[net.Grilles.Length];
                for (int g = 0; g < active.Length; g++)
                    active[g] = GeneralPortSelected(net, generalCommands, g);
                // Match the preselected atmosphere-only path, even if shut,
                // blocked or disconnected grilles are installed.
                if (!Array.Exists(active, v => v)) return;
            }
            if (airMoverConnectivityDirty || enclosureOf == null || enclosureStamp != airMoverConnectivityStamp)
            {
                BuildEnclosureGeometry();
                if (!airMoverConnectivityDirty) enclosureStamp = airMoverConnectivityStamp;
            }

            // All grilles participate in native coarse selection, including shut
            // ones. An edge-connected component contributes no duct enclosure.
            int ducts = 0, groups = 0, cells = 0;
            float dt = Math.Max(1e-4f, settings.TimeStep);
            float h = Math.Max(1e-3f, Math.Max(0f, settings.PressureAccelerationScale) * 0.5f);
            float alpha = CompressibleStorageCoefficient(dt, h);
            float sky = Math.Max(0f, settings.CompressibleSkyCoupling);
            bool choked = ChokeOn && chokeAny && chokeX?.Length == Size;
            foreach (var grille in net.Grilles)
            {
                int c = grille.Port;
                // Native coarse selection already skips blocked cells.
                if (kind==AffineCycleAdmission.MapKind.GeneralDuct && ObstacleMask[c]==0f) continue;
                if (enclosureOf[c] == 0 && !BoundedReachesEdge(c))
                    throw new InvalidOperationException("Missing complete bounded duct enclosure.");
            }
            for (int e = 1; e < enclosureCount.Count; e++)
            {
                int port = -1;
                foreach (var grille in net.Grilles)
                    if (enclosureOf[grille.Port] == e &&
                        (kind!=AffineCycleAdmission.MapKind.GeneralDuct || ObstacleMask[grille.Port]>0f))
                    { port = grille.Port; break; }
                int count = enclosureCount[e], start = enclosureStart[e];
                if (port >= 0)
                {
                    if (enclosureBoundaryCount[e] != 0)
                    {
                        if (BoundedReachesEdge(port)) continue;
                        for (int k = 0; k < enclosureBoundaryCount[e]; k++)
                            if (ObstacleMask[boundaryNeighbour[enclosureBoundaryStart[e] + k]] > 0f)
                                throw new InvalidOperationException("Partial bounded duct enclosure.");
                    }
                    ducts++;
                }
                else
                {
                    // Bound the atmospheric selector from above. An effective
                    // face or storage test can still exclude a sealed room.
                    if (enclosureBoundaryCount[e] != 0 || count > RestrictedAtmosphericSupport.MaxCells) continue;
                    bool roofed = true;
                    for (int k = 0; k < count; k++)
                        if (enclosureHole[enclosureCells[start + k]]) { roofed = false; break; }
                    if (!roofed) continue;
                }
                cells += count;
                for (int k = 0; k < count; k++)
                {
                    int c = enclosureCells[start + k];
                    if (aggregateCells[aggregateStart[aggregateOf[c]]] == c) groups++;
                }
                GuardedPortBlock.RequireCoarseBudget(groups, cells);
                if (port >= 0 && sky > 0f)
                    for (int k = 0; k < count; k++)
                    {
                        int c = enclosureCells[start + k];
                        if (enclosureHole[c] && !BoundedInteriorRowCovered(net, c, alpha, sky, choked, active))
                            throw new InvalidOperationException("Bounded interior group coverage: uncovered cell " + c);
                    }
            }
            if (!(kind==AffineCycleAdmission.MapKind.GeneralDuct
                ? AffineCycleAdmission.GeneralSupportShape(net.Grilles.Length,ducts)
                : AffineCycleAdmission.MapSupportShape(kind, net.Grilles.Length, ducts)))
                throw new InvalidOperationException("Bounded duct support count changed.");
        }

        private bool BoundedInteriorRowCovered(DuctNetwork net, int cell, float alpha, float sky, bool choked,
            bool[] active)
        {
            bool IsPort(int c)
            {
                for (int g = 0; g < net.Grilles.Length; g++)
                    if ((active == null || active[g]) && net.Grilles[g].Port == c) return true;
                return false;
            }

            float Beta(int c) => RoofMask[c] > 0.5f ? 0f : sky * (choked ? chokeSky[c] : 1f);

            float beta = Beta(cell);
            if (beta == 0f || IsPort(cell)) return true;
            float diagonal = 0f;
            double cross = 0d;
            for (int d = 0; d < 4; d++)
            {
                FaceOf(cell, d, out int neighbour, out int face, out bool axisX);
                float f = (axisX ? FaceOpenX : FaceOpenZ)[face];
                if (Vents != null && f > 0f)
                    for (int k = 0; k < Vents.Count; k++)
                    {
                        if (Vents.AxisX[k] != axisX) continue;
                        for (int side = 2 * k; side < 2 * k + 2; side++)
                            if (Vents.Face[side] == face && f > 0f) f = Vents.Conductance[side];
                    }
                if (choked) f *= (axisX ? chokeX : chokeZ)[face];
                diagonal += f;
                if (IsPort(neighbour) || (CoupledCoarseInterior(neighbour) && ObstacleMask[neighbour] > 0f && Beta(neighbour) == 0f))
                    cross += f;
            }
            return GuardedPortBlock.InteriorBoundaryCovered(cross, diagonal + alpha + beta);
        }

        private bool BoundedReachesEdge(int seed)
        {
            if (!airMoverConnectivityDirty) return airMoverOpenComponents[airMoverComponents[seed]];
            var visited = new bool[Size];
            var queue = new Queue<int>();
            visited[seed] = true;
            queue.Enqueue(seed);
            while (queue.Count != 0)
            {
                int c = queue.Dequeue(), x = c % Width, z = c / Width;
                if (x == 0 || z == 0 || x == Width - 1 || z == Height - 1) return true;
                for (int d = 0; d < 4; d++)
                {
                    FaceOf(c, d, out int nb, out int face, out bool axisX);
                    if (visited[nb] || ObstacleMask[nb] <= 0f || (axisX ? FaceOpenX[face] : FaceOpenZ[face]) <= 0f)
                        continue;
                    visited[nb] = true;
                    queue.Enqueue(nb);
                }
            }
            return false;
        }

        // The solver pressure envelope screens only
        // the duct-coupled domain. That is every enclosure holding an unblocked
        // grille port (the support budget's duct enclosures), plus the
        // unenclosed air when a port sits there or a duct enclosure opens onto
        // it. A sealed room without a port is still solved and finite-checked,
        // only not screened. Null means the whole map: no current geometry.
        // The cache is one immutable record swapped whole, and the array is
        // never mutated, so a concurrent reader or holder keeps a valid view.
        private sealed class GuardDomainCache
        {
            internal int Stamp; internal int[] Ports; internal bool[] Domain;
        }
        private GuardDomainCache pressureGuardCache;

        internal bool[] PressureGuardDomain(DuctNetwork net)
        {
            if (net?.Grilles == null || airMoverConnectivityDirty || enclosureOf == null || enclosureOf.Length != Size
                || enclosureStamp < 0 || enclosureStamp != airMoverConnectivityStamp || ObstacleMask?.Length != Size)
                return null;
            var ports = new List<int>();
            foreach (var grille in net.Grilles)
            {
                int c = grille.Port;
                if (c >= 0 && c < Size && ObstacleMask[c] > 0f) ports.Add(c);
            }
            if (ports.Count == 0) return null;
            int[] key = ports.ToArray();
            var cached = pressureGuardCache;
            if (cached != null && cached.Stamp == enclosureStamp && ((ReadOnlySpan<int>)cached.Ports).SequenceEqual(key))
                return cached.Domain;
            var duct = new bool[enclosureCount.Count];
            bool outdoor = false;
            foreach (int c in key)
            {
                int e = enclosureOf[c];
                if (e == 0) outdoor = true; else duct[e] = true;
            }
            for (int e = 1; e < duct.Length; e++)
                if (duct[e] && enclosureBoundaryCount[e] != 0) outdoor = true;
            var domain = new bool[Size];
            for (int i = 0; i < Size; i++)
            {
                int e = enclosureOf[i];
                domain[i] = e == 0 ? outdoor : duct[e];
            }
            pressureGuardCache = new GuardDomainCache { Stamp = enclosureStamp, Ports = key, Domain = domain };
            return domain;
        }

        // The largest stored |p| on a guard domain (null: every cell).
        // The stored field seeds each cut's solver pressure, so this is what
        // the cut's envelope screen would see. NaN propagates.
        internal double DomainPressurePeak(bool[] domain, out int cell)
        {
            double peak = 0; cell = -1;
            for (int i = 0; i < Size; i++)
            {
                if (domain != null && !domain[i]) continue;
                double v = Math.Abs((double)StoredPressureAt(i));
                if (double.IsNaN(v) || double.IsInfinity(v)) { cell = i; return double.NaN; }
                if (v > peak) { peak = v; cell = i; }
            }
            return peak;
        }

        private bool[] noPressureGuard;
        private bool[] NoPressureGuard()
        {
            var empty = noPressureGuard;
            if (empty == null || empty.Length != Size) noPressureGuard = empty = new bool[Size];
            return empty;
        }

        // Main thread, at activation or restore, before the first cut. Resets
        // the session's pressure warm-up and arms it when the duct-coupled
        // domain is above the envelope. Refreshing the derived enclosure cache
        // is the only side effect. Returns the entry line, or null.
        internal string ArmRecoveryPressureWarmup(DuctNetwork net)
        {
            RecoveryPressureWarmup.Reset();
            RecoveryFlowWarmup.Reset();
            if (net == null) return null;
            EnsureEnclosures();
            double peak = DomainPressurePeak(PressureGuardDomain(net), out int cell);
            if (!(peak > GuardedPortBlock.MaxPa) || cell < 0) return null;
            string where = "(" + cell % Width + "," + cell / Width + ")";
            RecoveryPressureWarmup.Arm(peak, where);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "duct-coupled max|p| {0:0} Pa at {1}", peak, where);
        }
#endif

        private int[] aggregateOf;
        private int[] aggregateCells = new int[0];
        private readonly List<int> aggregateStart = new List<int>(), aggregateCount = new List<int>();
        private readonly List<int> aggregateFaceStart = new List<int>(), aggregateFaceCount = new List<int>();
        private int[] aggFaceCell = new int[0], aggFaceNb = new int[0], aggFaceSlot = new int[0], aggFaceNbAgg = new int[0];
        private bool[] aggFaceAxisX = new bool[0];
        private double[] aggregateResidual = new double[0], aggregateDiag = new double[0], aggregateShift = new double[0];
        private const int CoarseSweeps = 24;

                private bool IsPassageCell(int i)
        {
            bool l = FaceOpenX[i - 1] > 0f, r = FaceOpenX[i] > 0f, d = FaceOpenZ[i - Width] > 0f, u = FaceOpenZ[i] > 0f;
            return (l && r && !d && !u) || (d && u && !l && !r);
        }

        private void FaceOf(int i, int d, out int nb, out int face, out bool axisX)
        {
            switch (d)
            {
                case 0: nb = i - 1; face = i - 1; axisX = true; break;
                case 1: nb = i + 1; face = i; axisX = true; break;
                case 2: nb = i - Width; face = i - Width; axisX = false; break;
                default: nb = i + Width; face = i; axisX = false; break;
            }
        }

                private void BuildAggregates()
        {
            if (aggregateOf == null || aggregateOf.Length != Size) { aggregateOf = new int[Size]; aggregateCells = new int[Size]; }
            Array.Clear(aggregateOf, 0, Size);
            aggregateStart.Clear(); aggregateStart.Add(0);
            aggregateCount.Clear(); aggregateCount.Add(0);
            int cursor = 0;
            for (int seed = 0; seed < Size; seed++)
            {
                if (aggregateOf[seed] != 0 || enclosureOf[seed] == 0) continue;
                int id = aggregateStart.Count, head = cursor, tail = cursor;
                aggregateOf[seed] = id; aggregateCells[tail++] = seed;
                if (!IsPassageCell(seed))
                {
                    while (head < tail)
                    {
                        int i = aggregateCells[head++];
                        for (int d = 0; d < 4; d++)
                        {
                            FaceOf(i, d, out int nb, out int face, out bool axisX);
                            if ((axisX ? FaceOpenX[face] : FaceOpenZ[face]) <= 0f) continue;
                            if (aggregateOf[nb] != 0 || enclosureOf[nb] != enclosureOf[seed] || IsPassageCell(nb)) continue;
                            aggregateOf[nb] = id; aggregateCells[tail++] = nb;
                        }
                    }
                }
                aggregateStart.Add(cursor);
                aggregateCount.Add(tail - cursor);
                cursor = tail;
            }

            var fc = new List<int>(); var fn = new List<int>(); var fs = new List<int>(); var fa = new List<int>(); var fx = new List<bool>();
            aggregateFaceStart.Clear(); aggregateFaceStart.Add(0);
            aggregateFaceCount.Clear(); aggregateFaceCount.Add(0);
            for (int a = 1; a < aggregateStart.Count; a++)
            {
                int first = fc.Count;
                for (int n = 0; n < aggregateCount[a]; n++)
                {
                    int i = aggregateCells[aggregateStart[a] + n];
                    for (int d = 0; d < 4; d++)
                    {
                        FaceOf(i, d, out int nb, out int face, out bool axisX);
                        if ((axisX ? FaceOpenX[face] : FaceOpenZ[face]) <= 0f || aggregateOf[nb] == a) continue;
                        fc.Add(i); fn.Add(nb); fs.Add(face); fa.Add(aggregateOf[nb]); fx.Add(axisX);
                    }
                }
                aggregateFaceStart.Add(first);
                aggregateFaceCount.Add(fc.Count - first);
            }
            aggFaceCell = fc.ToArray(); aggFaceNb = fn.ToArray(); aggFaceSlot = fs.ToArray(); aggFaceNbAgg = fa.ToArray(); aggFaceAxisX = fx.ToArray();
            int count = aggregateStart.Count;
            if (aggregateResidual.Length < count)
            {
                aggregateResidual = new double[count * 2]; aggregateDiag = new double[count * 2]; aggregateShift = new double[count * 2];
                aggregateCellR = new double[count * 2]; aggregateCellW = new double[count * 2]; aggregateEnclosure = new int[count * 2];
            }
            aggregateCellTotal = 0;
            for (int a = 1; a < count; a++)
            {
                aggregateEnclosure[a] = enclosureOf[aggregateCells[aggregateStart[a]]];
                aggregateCellTotal += aggregateCount[a];
            }
        }

        private int[] aggregateEnclosure = new int[0];
        private double[] aggregateCellR = new double[0], aggregateCellW = new double[0];
        private int aggregateCellTotal;
        private const int CoarseParallelCells = 4096;

        private float[] coarseP, coarseAlpha, coarseBeta, coarsePn, coarseRhs;
        private Action<int> coarseSumBody, coarseApplyBody;
        private float[] coarseEnclosureShift = new float[0];

        private void CoarseSumAggregate(int a)
        {
            float[] p = coarseP, alpha = coarseAlpha, beta = coarseBeta, pn = coarsePn, rhs = coarseRhs;
            double r = 0d, w = 0d;
            int start = aggregateStart[a], cells = aggregateCount[a];
            for (int n = 0; n < cells; n++)
            {
                int i = aggregateCells[start + n];
                r += (double)rhs[i] + (double)alpha[i] * ((double)pn[i] - p[i]) - (double)beta[i] * p[i];
                w += alpha[i] + beta[i];
            }
            aggregateCellR[a] = r; aggregateCellW[a] = w;
        }

        private void CoarseApplyAggregate(int a)
        {
            float[] p = coarseP;
            float sa = (float)aggregateShift[a], se = coarseEnclosureShift[aggregateEnclosure[a]];
            if (float.IsNaN(sa) || float.IsInfinity(sa)) sa = 0f;
            if (sa == 0f && se == 0f) return;
            int start = aggregateStart[a], cells = aggregateCount[a];
            for (int n = 0; n < cells; n++)
            {
                int i = aggregateCells[start + n];
                float v = p[i] + sa;
                p[i] = v + se;
            }
        }

                private float DeflateEnclosures()
        {
            EnsureEnclosures();
            float[] p = Pressure.Read, alpha = compAlpha, beta = compBeta, pn = compPn, rhs = compRhs;
            int count = aggregateStart.Count, enclosures = enclosureStart.Count;
            if (count <= 1 || aggregateOf == null) return 0f;
            coarseP = p; coarseAlpha = alpha; coarseBeta = beta; coarsePn = pn; coarseRhs = rhs;
            if (coarseSumBody == null) { coarseSumBody = CoarseSumAggregate; coarseApplyBody = CoarseApplyAggregate; }
            bool parallel = aggregateCellTotal >= CoarseParallelCells && count > 8;
            if (parallel) Parallel.For(1, count, coarseSumBody);
            else for (int a = 1; a < count; a++) CoarseSumAggregate(a);

            bool coarseSolve = count > 2;
            for (int a = 1; a < count; a++)
            {
                double r = aggregateCellR[a], w = aggregateCellW[a];
                int fStart = aggregateFaceStart[a], fCount = aggregateFaceCount[a];
                for (int k = fStart; k < fStart + fCount; k++)
                {
                    float f = aggFaceAxisX[k] ? FaceOpenX[aggFaceSlot[k]] : FaceOpenZ[aggFaceSlot[k]];
                    r -= (double)f * ((double)p[aggFaceCell[k]] - p[aggFaceNb[k]]);
                    w += f;
                }
                aggregateResidual[a] = r; aggregateDiag[a] = w; aggregateShift[a] = 0d;
            }
            bool ductBlock = DuctsCoarseBegin(p, count);
            if (ductBlock) coarseSolve = true;
            if (coarseSolve)
                for (int sweep = 0; sweep < CoarseSweeps; sweep++)
                {
                    for (int a = 1; a < count; a++)
                    {
                        if (aggregateDiag[a] <= 0d) continue;
                        if (ductBlock && ductAggIndex[a] >= 0) continue;
                        double sum = aggregateResidual[a];
                        int fStart = aggregateFaceStart[a], fCount = aggregateFaceCount[a];
                        for (int k = fStart; k < fStart + fCount; k++)
                        {
                            int b = aggFaceNbAgg[k];
                            if (b == 0) continue;
                            float f = aggFaceAxisX[k] ? FaceOpenX[aggFaceSlot[k]] : FaceOpenZ[aggFaceSlot[k]];
                            sum += f * aggregateShift[b];
                        }
                        aggregateShift[a] = sum / aggregateDiag[a];
                    }
                    if (ductBlock) DuctsCoarseBlock();
                }

            if (coarseEnclosureShift.Length < enclosures) coarseEnclosureShift = new float[enclosures * 2];
            for (int e = 1; e < enclosures; e++) { enclosureResidual[e] = 0d; enclosureWeight[e] = 0d; }
            float maxShift = 0f;
            for (int a = 1; a < count; a++)
            {
                int e = aggregateEnclosure[a];
                float sa = (float)aggregateShift[a];
                if (float.IsNaN(sa) || float.IsInfinity(sa)) { aggregateShift[a] = 0d; sa = 0f; }
                enclosureResidual[e] += aggregateCellR[a] - (double)sa * aggregateCellW[a];
                enclosureWeight[e] += aggregateCellW[a];
                float m = sa < 0f ? -sa : sa;
                if (m > maxShift) maxShift = m;
            }
            for (int e = 1; e < enclosures; e++)
            {
                int bStart = enclosureBoundaryStart[e], bCount = enclosureBoundaryCount[e];
                double r = enclosureResidual[e], w = enclosureWeight[e];
                for (int k = bStart; k < bStart + bCount; k++)
                {
                    float f = boundaryAxisX[k] ? FaceOpenX[boundaryFace[k]] : FaceOpenZ[boundaryFace[k]];
                    int i = boundaryCell[k];
                    float shifted = p[i] + (float)aggregateShift[aggregateOf[i]];
                    r -= (double)f * ((double)shifted - p[boundaryNeighbour[k]]);
                    w += f;
                }
                enclosureResidual[e] = r; enclosureWeight[e] = w;
            }

            foreach (var pump in nozzlePumps)
            {
                if (pump.Rate == 0f) continue;
                int a = (uint)pump.Inlet < (uint)Size ? enclosureOf[pump.Inlet] : 0;
                int b = (uint)pump.Outlet < (uint)Size ? enclosureOf[pump.Outlet] : 0;
                if (a > 0) enclosureResidual[a] -= pump.Rate;
                if (b > 0) enclosureResidual[b] += pump.Rate;
            }
            DuctsCoarseEnclosures(p);
            for (int e = 1; e < enclosures; e++)
            {
                float shift = enclosureWeight[e] > 0d ? (float)(enclosureResidual[e] / enclosureWeight[e]) : 0f;
                if (float.IsNaN(shift) || float.IsInfinity(shift)) shift = 0f;
                coarseEnclosureShift[e] = shift;
                float m = shift < 0f ? -shift : shift;
                if (m > maxShift) maxShift = m;
            }
            if (parallel) Parallel.For(1, count, coarseApplyBody);
            else for (int a = 1; a < count; a++) CoarseApplyAggregate(a);
            DuctsCoarseEnd(p);
            return maxShift;
        }
    }
}
