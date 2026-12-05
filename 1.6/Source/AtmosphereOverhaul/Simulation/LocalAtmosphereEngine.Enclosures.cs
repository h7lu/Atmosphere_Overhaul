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
            enclosureStamp = airMoverConnectivityStamp;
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
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.DeflateEnclosures))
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
}
