using System;
using System.Collections.Generic;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {

        internal sealed class NozzlePump
        {
            public int Inlet, Outlet;
            public float Requested, Head, Rate;

            public bool PinInlet, PinOutlet;
            public float PinInletPressure, PinOutletPressure;

            public int[] InletCells;
            public float[] InletWeights;

            public float SweptPerPa;
        }
        private readonly List<NozzlePump> nozzlePumps = new List<NozzlePump>();
        internal void ClearNozzlePumps() { nozzlePumps.Clear(); }

        internal NozzlePump AddNozzlePump(int inlet, int outlet, float requested, float head,
            bool pinInlet, float pinInletPressure, bool pinOutlet, float pinOutletPressure)
        {
            var pump = new NozzlePump { Inlet = inlet, Outlet = outlet,
                Requested = Mathf.Max(0f, requested), Head = Mathf.Max(0.0001f, head),
                PinInlet = pinInlet, PinInletPressure = pinInletPressure,
                PinOutlet = pinOutlet, PinOutletPressure = pinOutletPressure };
            nozzlePumps.Add(pump);
            return pump;
        }
        private float NozzleDiagonal(int i)
        { return FaceOpenX[i - 1] + FaceOpenX[i] + FaceOpenZ[i - Width] + FaceOpenZ[i]; }

        internal static float SolveNozzleRate(float requested, float head, float freeDifference, float resistance)
        {
            if (requested <= 0f || head <= 0f) return 0f;
            double conductance = requested / (double)head;
            return (float)Math.Max(0d, Math.Min(requested,
                (requested - conductance * freeDifference) / (1d + conductance * resistance)));
        }
        private void SolveNozzlePressureEdges() { SolveNozzlePressureEdges(Pressure.Write, null); }

                private void SolveNozzlePressureEdges(float[] pressure, float[] omegaMap)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.NozzlePressureEdges))
            {

            foreach (var p in nozzlePumps)
            {
                if (!p.PinInlet)
                {
                    if (p.InletCells == null) pressure[p.Inlet] -= (omegaMap != null ? omegaMap[p.Inlet] : 1f) * p.Rate / NozzleDiagonal(p.Inlet);
                    else for (int k = 0; k < p.InletCells.Length; k++)
                        pressure[p.InletCells[k]] -= (omegaMap != null ? omegaMap[p.InletCells[k]] : 1f) * p.Rate * p.InletWeights[k] / NozzleDiagonal(p.InletCells[k]);
                }
                if (!p.PinOutlet) pressure[p.Outlet] += (omegaMap != null ? omegaMap[p.Outlet] : 1f) * p.Rate / NozzleDiagonal(p.Outlet);
            }
            foreach (var p in nozzlePumps)
            {
                float old = p.Rate;

                float ra, a;
                if (p.PinInlet) { ra = 0f; a = p.PinInletPressure; }
                else if (p.InletCells == null) { ra = 1f / NozzleDiagonal(p.Inlet); a = pressure[p.Inlet] + old * ra; }
                else
                {
                    ra = 0f; a = 0f;
                    for (int k = 0; k < p.InletCells.Length; k++)
                    {
                        float w = p.InletWeights[k], r = w / NozzleDiagonal(p.InletCells[k]);
                        a += w * (pressure[p.InletCells[k]] + old * r);
                        ra += w * r;
                    }
                }
                float rb = p.PinOutlet ? 0f : 1f / NozzleDiagonal(p.Outlet);
                float b = p.PinOutlet ? p.PinOutletPressure : pressure[p.Outlet] - old * rb;
                p.Rate = SolveNozzleRate(p.Requested, p.Head, b - a, ra + rb);

                if (compressibleActive && p.SweptPerPa > 0f && !p.PinInlet)
                {
                    double s = p.SweptPerPa, u = nozzlePaPerUnit;
                    double limit = s * Math.Max(0d, nozzleAmbientPa + a * u) / (1d + s * ra * u);
                    if (limit < p.Rate) p.Rate = (float)limit;
                }
                if (!p.PinInlet)
                {
                    if (p.InletCells == null) pressure[p.Inlet] = a - p.Rate * ra;
                    else for (int k = 0; k < p.InletCells.Length; k++)
                        pressure[p.InletCells[k]] += (old - p.Rate) * p.InletWeights[k] / NozzleDiagonal(p.InletCells[k]);
                }
                if (!p.PinOutlet) pressure[p.Outlet] = b + p.Rate * rb;
            }
            }
        }

        private readonly Dictionary<long, KeyValuePair<int[], float[]>> inletFootprints = new Dictionary<long, KeyValuePair<int[], float[]>>();
        private int[] footprintQueue, footprintDistance;

                internal void SetNozzleInletSpread(NozzlePump pump, int spread)
        {
            if (pump == null || spread <= 0 || pump.PinInlet) return;
            if (inletFootprintsStamp != airMoverConnectivityStamp) { inletFootprints.Clear(); inletFootprintsStamp = airMoverConnectivityStamp; }
            long key = ((long)pump.Inlet << 8) | (uint)Math.Min(255, spread);
            KeyValuePair<int[], float[]> fp;
            if (!inletFootprints.TryGetValue(key, out fp))
            {
                fp = BuildInletFootprint(pump.Inlet, Math.Min(255, spread));
                inletFootprints[key] = fp;
            }
            if (fp.Key.Length > 1) { pump.InletCells = fp.Key; pump.InletWeights = fp.Value; }
        }
        private int inletFootprintsStamp = -1;

        private KeyValuePair<int[], float[]> BuildInletFootprint(int inlet, int spread)
        {
            if (footprintQueue == null || footprintQueue.Length != Size)
            {
                footprintQueue = new int[Size];
                footprintDistance = new int[Size];
                for (int i = 0; i < Size; i++) footprintDistance[i] = -1;
            }
            int head = 0, tail = 0;
            footprintQueue[tail++] = inlet; footprintDistance[inlet] = 0;
            while (head < tail)
            {
                int i = footprintQueue[head++], d = footprintDistance[i];
                if (d >= spread) continue;
                int x = i % Width, z = i / Width;
                if (x > 1) VisitFootprint(i - 1, FaceOpenX[i - 1], d, ref tail);
                if (x < Width - 2) VisitFootprint(i + 1, FaceOpenX[i], d, ref tail);
                if (z > 1) VisitFootprint(i - Width, FaceOpenZ[i - Width], d, ref tail);
                if (z < Height - 2) VisitFootprint(i + Width, FaceOpenZ[i], d, ref tail);
            }
            var cells = new int[tail];
            var weights = new float[tail];
            float sum = 0f;
            for (int n = 0; n < tail; n++)
            {
                int c = footprintQueue[n];
                cells[n] = c;
                weights[n] = spread + 1 - footprintDistance[c];
                sum += weights[n];
                footprintDistance[c] = -1;
            }
            for (int n = 0; n < tail; n++) weights[n] /= sum;
            return new KeyValuePair<int[], float[]>(cells, weights);
        }

        private void VisitFootprint(int j, float face, int d, ref int tail)
        {
            if (face <= 0f || ObstacleMask[j] <= 0f || footprintDistance[j] >= 0 || NozzleDiagonal(j) <= 0f) return;
            footprintDistance[j] = d + 1;
            footprintQueue[tail++] = j;
        }
    }
}
