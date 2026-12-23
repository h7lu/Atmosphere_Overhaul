using System;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
                internal DuctNetwork Ducts;
                internal static bool DuctJets = true;
        private double[] ductEval = new double[0], ductShift = new double[0], ductPort = new double[0];
        private int[] ductAggIndex = new int[0];
        private int[] ductBlockAgg = new int[0];
        private double[] ductBlock = new double[0], ductBlockRhs = new double[0];
        private int[] ductBlockPivot = new int[0];
        private int ductBlockSize;
        private int[] ductEnclosures = new int[0], ductEnclosureRow = new int[0];
        private bool ductBlockFactored;
        private const int DuctBlockDirectMax = 48;

                internal bool PrepareDucts(DuctNetwork net, LocalAtmosphereSettings settings)
        {
            Ducts = null;
            if (net == null || !compressibleActive || !net.HasGrilles || StoredPressurePa == null) return false;
            float dt = Math.Max(1e-4f, settings.TimeStep);
            float acceleration = Math.Max(1e-4f, settings.PressureAccelerationScale);
            double paPerUnit = acceleration * AirDensity * CellMetres / dt;

            double fPerQ = DuctNetwork.Pstd / AtmosphereOverhaul.RimWorld.AtmosphereColorUtility.StandardPressurePascals
                / (DuctNetwork.CellVolume * acceleration);

            if (net.GrilleRoomResistance == null || net.GrilleRoomResistance.Length != net.Grilles.Length) net.GrilleRoomResistance = new double[net.Grilles.Length];
            EnsureEnclosures();
            for (int g = 0; g < net.Grilles.Length; g++)
            {
                int c = net.Grilles[g].Port, e = (uint)c < (uint)Size && enclosureOf != null ? enclosureOf[c] : 0;
                net.GrilleRoomResistance[g] = e > 0 ? 0.5 * dt * DuctNetwork.Pstd / (DuctNetwork.CellVolume * Math.Max(1, enclosureCount[e])) : 0;
            }
            net.PrepareStep(StoredPressurePa, AmbientSurfacePressurePa, Temperature.Read, VelocityX.Read, VelocityZ.Read,
                ObstacleMask, dt, paPerUnit, fPerQ, settings.AmbientTemperatureCelsius);
            if (net.Prepared) Ducts = net;
            return Ducts != null;
        }

        internal void ClearDucts() { Ducts = null; }

        private void EnsureDuctScratch(int grilles)
        {
            if (ductEval.Length < grilles) { ductEval = new double[grilles]; ductShift = new double[grilles]; ductPort = new double[grilles]; }
        }

        private float DuctPortDiagonal(int c)
        {
            float d = FaceOpenX[c - 1] + FaceOpenX[c] + FaceOpenZ[c - Width] + FaceOpenZ[c];
            if (compAlpha != null) d += compAlpha[c] + compBeta[c];
            return d;
        }

                private void DuctsBeginSolve(float[] p)
        {
            DuctNetwork net = Ducts;
            if (net == null) return;
            EnsureDuctScratch(net.Grilles.Length);
            net.EvaluateFlows(p, net.Fs, null);
        }

                private void DuctsAfterSweep(float[] p, float[] omegaMap)
        {
            DuctNetwork net = Ducts;
            if (net == null) return;
            var grilles = net.Grilles;
            double[] f = net.Fs;

            for (int g = 0; g < grilles.Length; g++)
            {
                double flow = f[g];
                if (flow == 0) continue;
                int c = grilles[g].Port;
                float d = DuctPortDiagonal(c);
                if (d <= 0f) continue;
                float w = omegaMap != null ? omegaMap[c] : 1f;
                p[c] -= (float)(w * flow / d);
            }

            double[] y = net.Ys;
            for (int comp = 0; comp < net.ComponentCount; comp++)
            {
                int m = net.ComponentGrilleCount[comp], first = net.ComponentGrilleStart[comp], off = net.ComponentYOffset[comp];
                for (int a = 0; a < m; a++)
                {
                    int g = net.ComponentGrilles[first + a];
                    int c = grilles[g].Port;
                    float d = DuctPortDiagonal(c);
                    double yaa = y[off + a * m + a];
                    if (d <= 0f) continue;
                    double r = 1.0 / d;
                    double free = p[c] + f[g] * r;
                    double sum = net.F0s[g];
                    for (int b = 0; b < m; b++)
                    {
                        if (b == a) continue;
                        double yab = y[off + a * m + b];
                        if (yab != 0) sum += yab * p[grilles[net.ComponentGrilles[first + b]].Port];
                    }
                    double next = (sum + yaa * free) / (1.0 + yaa * r);
                    if (double.IsNaN(next) || double.IsInfinity(next)) continue;
                    p[c] = (float)(free - next * r);
                    f[g] = next;
                }
            }
        }

                private void DuctsEndSolve(float[] p)
        {
            DuctNetwork net = Ducts;
            if (net == null) return;
            EnsureDuctScratch(net.Grilles.Length);
            for (int g = 0; g < net.Grilles.Length; g++) ductPort[g] = p[net.Grilles[g].Port];
            net.Record(net.Fs, ductPort);
        }

        private readonly double[][] ductFields = new double[4][];
        private readonly double[][] ductSource = new double[4][], ductOut = new double[4][];
        private readonly double[] ductSkySource = new double[4];
        private readonly System.Collections.Generic.Dictionary<int, int> ductPortSlot = new System.Collections.Generic.Dictionary<int, int>();
        private readonly System.Collections.Generic.List<int> ductPortCells = new System.Collections.Generic.List<int>();
        private float[] ductPortVolume = new float[0];
        private double[] ductPortContent = new double[0];

                internal int FinishDucts(DuctNetwork net, LocalAtmosphereSettings settings, System.Collections.Generic.List<int> touched)
        {
            if (net == null) return 0;
            net.FinishStep(AmbientSurfacePressurePa);
            if (!net.Recorded) return 0;
            double dt = net.LastDt;
            int m = net.Grilles.Length;
            float ambient = AmbientSurfacePressurePa;
            for (int k = 0; k < 4; k++)
            {
                if (ductSource[k] == null || ductSource[k].Length < m) { ductSource[k] = new double[Math.Max(1, m)]; ductOut[k] = new double[Math.Max(1, m)]; }
                Array.Clear(ductOut[k], 0, ductOut[k].Length);
            }
            ductFields[0] = net.NodeT; ductFields[1] = net.NodeVapor; ductFields[2] = net.NodeMist; ductFields[3] = net.NodeOxygen;
            float[] t = Temperature.Read;
            if (oxygenResidual == null || oxygenResidual.Length != Size) { oxygenResidual = new float[Size]; oxygenResidualWrite = new float[Size]; }
            for (int g = 0; g < m; g++)
            {
                int c = net.Grilles[g].Port;
                if ((uint)c >= (uint)Size) continue;
                for (int k = 0; k < 4; k++) ductSource[k][g] = DuctField(k, c);
            }

            float ambientT = settings.AmbientTemperatureCelsius;
            ductSkySource[0] = ambientT;
            ductSkySource[1] = RelativeHumidityToAbsoluteVapor(ambientT, Mathf.Clamp01(settings.AmbientRelativeHumidity), settings);
            ductSkySource[2] = 0;
            ductSkySource[3] = settings.OxygenPercent;
            int substeps = net.Substeps(net.ChainQ, net.GrilleQ, net.NodeAmount, dt, net.SkyQ);
            net.Advect(ductFields, 4, ductSource, ductOut, net.ChainQ, net.GrilleQ, net.NodeAmount, dt, substeps, net.SkyQ, ductSkySource);

            EnsureEnclosures();
            ductMeanCount = 0;
            for (int g = 0; g < m; g++)
            {
                double q = net.GrilleQ[g];
                int c = net.Grilles[g].Port;
                if (q == 0 || (uint)c >= (uint)Size || ObstacleMask[c] <= 0f) continue;
                double v = Math.Abs(q) * dt;
                int encl = enclosureOf != null ? enclosureOf[c] : 0;
                int meanSlot = encl > 0 ? DuctEnclosureMeans(encl) : -1;
                for (int k = 0; k < 4; k++)
                {
                    double mean = meanSlot >= 0 ? ductMeans[meanSlot * 4 + k] : DuctField(k, c);
                    double delta, target;
                    if (q < 0) { target = ductOut[k][g] / v; delta = v * (target - mean); }
                    else { target = mean; delta = v * (mean - DuctField(k, c)); }
                    if (delta != 0) DuctSpread(c, encl, k, delta, target);
                }
                touched?.Add(c);
            }
            if (touched != null)
                for (int n = 0; n < touched.Count; n++)
                {
                    int c = touched[n];
                    RelativeHumidity.Read[c] = Mathf.Clamp01(Moisture.Read[c] / AtmosphereThermodynamicKernel.VaporCapacity(Temperature.Read[c], settings));
                }

            if (net.Skies.Length > 0)
            {
                float ambientVapor = (float)ductSkySource[1], ambientO2 = (float)ductSkySource[3];
                double rhoOut = Math.Max(0.005, ambient / (DuctNetwork.Rgas * Math.Max(20, ambientT + 273.15)));
                for (int k = 0; k < net.Skies.Length; k++)
                {
                    if (!net.SkyActive(k)) continue;
                    int node = net.KeyNode[net.SkyKey[k]];
                    double wind = Math.Sqrt(Math.Max(0, net.SkyWindHeadPa[k]) / (DuctNetwork.CowlSuction * 0.5 * rhoOut));
                    int g = net.SkyGrille[k];
                    int port = g >= 0 && net.GrilleIsOpen(g) ? net.Grilles[g].Port : -1;
                    double inside = port >= 0 && (uint)port < (uint)Size ? t[port] : net.NodeT[node];
                    double warm = inside - ambientT;
                    double perSecond = DuctNetwork.CowlExchangeBase + DuctNetwork.CowlExchangeWindPerMs * wind
                        + (warm > 0 ? DuctNetwork.CowlExchangeStack * Math.Sqrt(warm / 20.0) : 0);
                    perSecond = Math.Min(DuctNetwork.CowlExchangeMax, perSecond);
                    double w = 1 - Math.Pow(1 - perSecond, dt);
                    net.NodeT[node] += (ambientT - net.NodeT[node]) * w;
                    net.NodeVapor[node] += (ambientVapor - net.NodeVapor[node]) * w;
                    net.NodeMist[node] *= 1 - w;
                    net.NodeOxygen[node] += (ambientO2 - net.NodeOxygen[node]) * w;
                    if (port >= 0 && (uint)port < (uint)Size)
                    {
                        BlendCellTowardAmbient(port, (float)w, ambientT, ambientVapor, ambientO2, settings);
                        touched?.Add(port);
                    }
                }
            }
            for (int n = 0; n < net.NodeCount; n++)
            {
                if (double.IsNaN(net.NodeT[n]) || double.IsInfinity(net.NodeT[n])) net.NodeT[n] = 20;
                if (!(net.NodeVapor[n] >= 0)) net.NodeVapor[n] = 0;
                if (!(net.NodeMist[n] >= 0)) net.NodeMist[n] = 0;
                net.NodeOxygen[n] = Math.Max(0, Math.Min(100, double.IsNaN(net.NodeOxygen[n]) ? 21 : net.NodeOxygen[n]));
            }

            float maxWind = Mathf.Max(0f, settings.MaxWindSpeed);
            for (int g = 0; g < m && DuctJets; g++)
            {
                DuctNetwork.GrilleSpec s = net.Grilles[g];
                if (s.Floor || net.GrilleQ[g] >= 0) continue;
                int port = s.Port, px = port % Width - s.NormalX, pz = port / Width - s.NormalZ;
                if (px <= 0 || pz <= 0 || px >= Width - 1 || pz >= Height - 1) continue;
                int c = pz * Width + px;
                if (ObstacleMask[c] <= 0f || ObstacleMask[port] <= 0f) continue;
                float pAbs = Mathf.Max(1000f, ambient + StoredPressureAt(c));
                double rho = pAbs / (DuctNetwork.Rgas * Mathf.Max(20f, t[c] + 273.15f));
                double qv = -net.GrilleQ[g] * DuctNetwork.RhoStd / rho;
                float speed = Mathf.Min(maxWind, (float)(qv / DuctNetwork.Area));
                float blend = Mathf.Clamp01((float)(qv * dt / DuctNetwork.CellVolume));
                Vector2 impulse = AirMoverPortImpulse(c, new Vector2(-s.NormalX, -s.NormalZ), speed, blend);
                VelocityX.Read[c] += impulse.x;
                VelocityZ.Read[c] += impulse.y;
            }
            net.Publish();
            return substeps;
        }

        private int[] ductMeanEnclosure = new int[0];
        private double[] ductMeans = new double[0], ductMeanWeight = new double[0];
        private int ductMeanCount;
        private int[] ductSpreadQueue, ductSpreadStamp;
        private int ductSpreadMark;
        private const int DuctSpreadCells = 48;

        private double DuctCellAmount(int i)
        {
            return DuctNetwork.CellVolume * Math.Max(1000.0, AmbientSurfacePressurePa + StoredPressureAt(i)) / DuctNetwork.Pstd;
        }

                private double DuctField(int k, int i)
        {
            switch (k)
            {
                case 0: return Temperature.Read[i];
                case 1: return Moisture.Read[i];
                case 2: return Mist.Read[i];
                default: return Oxygen.Read[i] + (oxygenResidual != null ? oxygenResidual[i] : 0f);
            }
        }

        private void DuctSetField(int k, int i, double value)
        {
            switch (k)
            {
                case 0: Temperature.Read[i] = (float)value; break;
                case 1: Moisture.Read[i] = (float)Math.Max(0, value); break;
                case 2: Mist.Read[i] = (float)Math.Max(0, value); break;
                default:
                    float v = Mathf.Clamp((float)value, 0f, 100f);
                    byte whole = QuantizeOxygen(v);
                    Oxygen.Read[i] = whole;
                    oxygenResidual[i] = v - whole;
                    break;
            }
        }

        private int DuctEnclosureMeans(int encl)
        {
            for (int s = 0; s < ductMeanCount; s++) if (ductMeanEnclosure[s] == encl) return s;
            if (ductMeanEnclosure.Length <= ductMeanCount)
            {
                int length = Math.Max(8, ductMeanCount * 2);
                Array.Resize(ref ductMeanEnclosure, length); Array.Resize(ref ductMeans, length * 4); Array.Resize(ref ductMeanWeight, length);
            }
            int slot = ductMeanCount++;
            ductMeanEnclosure[slot] = encl;
            int start = enclosureStart[encl], count = enclosureCount[encl];
            double w = 0, s0 = 0, s1 = 0, s2 = 0, s3 = 0;
            for (int n = 0; n < count; n++)
            {
                int i = enclosureCells[start + n];
                double a = DuctCellAmount(i);
                w += a; s0 += a * DuctField(0, i); s1 += a * DuctField(1, i); s2 += a * DuctField(2, i); s3 += a * DuctField(3, i);
            }
            if (w <= 0) w = 1;
            ductMeans[slot * 4] = s0 / w; ductMeans[slot * 4 + 1] = s1 / w; ductMeans[slot * 4 + 2] = s2 / w; ductMeans[slot * 4 + 3] = s3 / w;
            ductMeanWeight[slot] = w;
            return slot;
        }

                private void DuctSpread(int c, int encl, int k, double content, double target)
        {
            if (ductSpreadQueue == null || ductSpreadQueue.Length != Size) { ductSpreadQueue = new int[Size]; ductSpreadStamp = new int[Size]; ductSpreadMark = 0; }
            if (++ductSpreadMark == int.MaxValue) { Array.Clear(ductSpreadStamp, 0, Size); ductSpreadMark = 1; }
            int head = 0, tail = 0;
            ductSpreadQueue[tail++] = c; ductSpreadStamp[c] = ductSpreadMark;
            double remaining = content;
            while (head < tail && Math.Abs(remaining) > 1e-12)
            {
                int i = ductSpreadQueue[head++];
                double a = DuctCellAmount(i), x = DuctField(k, i);
                double room = a * (target - x);
                double take = remaining > 0 ? Math.Min(remaining, Math.Max(0, room)) : Math.Max(remaining, Math.Min(0, room));
                if (take != 0) { DuctSetField(k, i, x + take / a); remaining -= take; }
                if (tail >= DuctSpreadCells) continue;
                int xx = i % Width, zz = i / Width;
                if (xx + 1 < Width) DuctSpreadVisit(i + 1, FaceOpenX[i], encl, ref tail);
                if (xx > 0) DuctSpreadVisit(i - 1, FaceOpenX[i - 1], encl, ref tail);
                if (zz + 1 < Height) DuctSpreadVisit(i + Width, FaceOpenZ[i], encl, ref tail);
                if (zz > 0) DuctSpreadVisit(i - Width, FaceOpenZ[i - Width], encl, ref tail);
            }
            if (Math.Abs(remaining) <= 1e-12 || encl <= 0) return;
            int slot = DuctEnclosureMeans(encl);
            double w = ductMeanWeight[slot];
            int start = enclosureStart[encl], count = enclosureCount[encl];
            for (int n = 0; n < count; n++)
            {
                int i = enclosureCells[start + n];
                DuctSetField(k, i, DuctField(k, i) + remaining / w);
            }
        }

        private void DuctSpreadVisit(int j, float face, int encl, ref int tail)
        {
            if (face <= 0f || ObstacleMask[j] <= 0f || ductSpreadStamp[j] == ductSpreadMark) return;
            if (encl > 0 && (enclosureOf == null || enclosureOf[j] != encl)) return;
            ductSpreadStamp[j] = ductSpreadMark;
            ductSpreadQueue[tail++] = j;
        }

                private int DuctOpenSample(int cell)
        {
            if (ObstacleMask[cell] > 0f) return cell;
            int x = cell % Width, z = cell / Width;
            if (x + 1 < Width && ObstacleMask[cell + 1] > 0f) return cell + 1;
            if (x > 0 && ObstacleMask[cell - 1] > 0f) return cell - 1;
            if (z + 1 < Height && ObstacleMask[cell + Width] > 0f) return cell + Width;
            if (z > 0 && ObstacleMask[cell - Width] > 0f) return cell - Width;
            return -1;
        }

                private bool DuctsCoarseBegin(float[] p, int aggregates)
        {
            DuctNetwork net = Ducts;
            ductBlockSize = 0;
            if (net == null) return false;
            EnsureDuctScratch(net.Grilles.Length);
            if (ductAggIndex.Length < aggregates) { ductAggIndex = new int[aggregates * 2]; for (int i = 0; i < ductAggIndex.Length; i++) ductAggIndex[i] = -1; }
            var grilles = net.Grilles;
            net.EvaluateFlows(p, ductEval, null);
            for (int g = 0; g < grilles.Length; g++)
            {
                int a = aggregateOf[grilles[g].Port];
                if (a <= 0) continue;
                aggregateResidual[a] -= ductEval[g];
                if (ductAggIndex[a] < 0)
                {
                    if (ductBlockAgg.Length <= ductBlockSize) Array.Resize(ref ductBlockAgg, Math.Max(8, ductBlockSize * 2));
                    ductAggIndex[a] = ductBlockSize;
                    ductBlockAgg[ductBlockSize++] = a;
                }
            }
            int n = ductBlockSize;
            if (n == 0) return false;
            if (ductBlock.Length < n * n) { ductBlock = new double[n * n * 2]; ductBlockRhs = new double[n * 2]; ductBlockPivot = new int[n * 2]; }
            Array.Clear(ductBlock, 0, n * n);
            for (int i = 0; i < n; i++)
            {
                int a = ductBlockAgg[i];
                ductBlock[i * n + i] += aggregateDiag[a];
                int fStart = aggregateFaceStart[a], fCount = aggregateFaceCount[a];
                for (int k = fStart; k < fStart + fCount; k++)
                {
                    int b = aggFaceNbAgg[k];
                    if (b <= 0 || ductAggIndex[b] < 0) continue;
                    float fo = aggFaceAxisX[k] ? FaceOpenX[aggFaceSlot[k]] : FaceOpenZ[aggFaceSlot[k]];
                    ductBlock[i * n + ductAggIndex[b]] -= fo;
                }
            }
            double[] y = net.Ys;
            for (int comp = 0; comp < net.ComponentCount; comp++)
            {
                int m = net.ComponentGrilleCount[comp], first = net.ComponentGrilleStart[comp], off = net.ComponentYOffset[comp];
                for (int ga = 0; ga < m; ga++)
                {
                    int aggA = aggregateOf[grilles[net.ComponentGrilles[first + ga]].Port];
                    if (aggA <= 0) continue;
                    int i = ductAggIndex[aggA];
                    for (int gb = 0; gb < m; gb++)
                    {
                        double v = y[off + ga * m + gb];
                        if (v == 0) continue;
                        int aggB = aggregateOf[grilles[net.ComponentGrilles[first + gb]].Port];
                        if (aggB <= 0) continue;
                        ductBlock[i * n + ductAggIndex[aggB]] += v;
                    }
                }
            }
            ductBlockFactored = n <= DuctBlockDirectMax && FactorDense(ductBlock, ductBlockPivot, n);
            return true;
        }

                private void DuctsCoarseBlock()
        {
            int n = ductBlockSize;
            if (n == 0) return;
            for (int i = 0; i < n; i++)
            {
                int a = ductBlockAgg[i];
                double sum = aggregateResidual[a];
                int fStart = aggregateFaceStart[a], fCount = aggregateFaceCount[a];
                for (int k = fStart; k < fStart + fCount; k++)
                {
                    int b = aggFaceNbAgg[k];
                    if (b == 0 || ductAggIndex[b] >= 0) continue;
                    float fo = aggFaceAxisX[k] ? FaceOpenX[aggFaceSlot[k]] : FaceOpenZ[aggFaceSlot[k]];
                    sum += fo * aggregateShift[b];
                }
                ductBlockRhs[i] = sum;
            }
            if (ductBlockFactored) SolveDense(ductBlock, ductBlockPivot, ductBlockRhs, n);
            else
            {

                for (int i = 0; i < n; i++) ductBlockRhs[n + i] = 0;
                for (int sweep = 0; sweep < 8; sweep++)
                    for (int i = 0; i < n; i++)
                    {
                        double s = ductBlockRhs[i], dii = ductBlock[i * n + i];
                        for (int j = 0; j < n; j++) if (j != i) s -= ductBlock[i * n + j] * aggregateShift[ductBlockAgg[j]];
                        if (dii > 0) aggregateShift[ductBlockAgg[i]] = s / dii;
                    }
                return;
            }
            for (int i = 0; i < n; i++)
            {
                double s = ductBlockRhs[i];
                aggregateShift[ductBlockAgg[i]] = double.IsNaN(s) || double.IsInfinity(s) ? 0d : s;
            }
        }

                private void DuctsCoarseEnclosures(float[] p)
        {
            DuctNetwork net = Ducts;
            if (net == null) return;
            var grilles = net.Grilles;
            for (int g = 0; g < grilles.Length; g++)
            {
                int c = grilles[g].Port, a = aggregateOf != null ? aggregateOf[c] : 0;
                double s = a > 0 ? aggregateShift[a] : 0d;
                if (double.IsNaN(s) || double.IsInfinity(s)) s = 0d;
                ductShift[g] = s;
            }
            net.EvaluateFlows(p, ductEval, ductShift);
            for (int g = 0; g < grilles.Length; g++)
            {
                int e = enclosureOf[grilles[g].Port];
                if (e > 0) enclosureResidual[e] -= ductEval[g];
            }
            SolveDuctEnclosures(net);
        }

        // A shift of a whole room changes its grille pressures, so its duct flow
        // changes with it. Dividing by the storage and faces alone overshoots as
        // soon as something is left to correct here, as in a room split by an open
        // vent, and the flow reverses. Solve the duct rooms together with Y.
        private void SolveDuctEnclosures(DuctNetwork net)
        {
            int n = 0;
            for (int i = 0; i < ductBlockSize; i++)
            {
                int e = aggregateEnclosure[ductBlockAgg[i]];
                bool listed = enclosureWeight[e] <= 0d;
                for (int k = 0; k < n && !listed; k++) listed = ductEnclosures[k] == e;
                if (listed) continue;
                if (ductEnclosures.Length <= n) Array.Resize(ref ductEnclosures, Math.Max(8, n * 2));
                ductEnclosures[n++] = e;
            }
            if (n == 0) return;
            // The block solve of the groups is finished, and there are at least as many groups as rooms.
            double[] a = ductBlock, b = ductBlockRhs;
            Array.Clear(a, 0, n * n);
            for (int i = 0; i < n; i++) { a[i * n + i] = enclosureWeight[ductEnclosures[i]]; b[i] = enclosureResidual[ductEnclosures[i]]; }
            for (int comp = 0; comp < net.ComponentCount; comp++)
            {
                int m = net.ComponentGrilleCount[comp], first = net.ComponentGrilleStart[comp], off = net.ComponentYOffset[comp];
                if (ductEnclosureRow.Length < m) Array.Resize(ref ductEnclosureRow, m);
                for (int g = 0; g < m; g++) ductEnclosureRow[g] = DuctEnclosureIndex(net, first + g, n);
                for (int ga = 0; ga < m; ga++)
                {
                    int i = ductEnclosureRow[ga];
                    if (i < 0) continue;
                    for (int gb = 0; gb < m; gb++)
                    {
                        double v = net.Ys[off + ga * m + gb];
                        int j = ductEnclosureRow[gb];
                        if (j >= 0) a[i * n + j] += v;
                    }
                }
            }
            if (!FactorDense(a, ductBlockPivot, n)) return;
            SolveDense(a, ductBlockPivot, b, n);
            for (int i = 0; i < n; i++)
            {
                // The caller divides by the weight.
                int e = ductEnclosures[i];
                enclosureResidual[e] = b[i] * enclosureWeight[e];
            }
        }

        private int DuctEnclosureIndex(DuctNetwork net, int slot, int n)
        {
            int e = enclosureOf[net.Grilles[net.ComponentGrilles[slot]].Port];
            for (int k = 0; k < n; k++) if (ductEnclosures[k] == e) return k;
            return -1;
        }

                private void DuctsCoarseEnd(float[] p)
        {
            DuctNetwork net = Ducts;
            if (net == null) return;
            for (int i = 0; i < ductBlockSize; i++) ductAggIndex[ductBlockAgg[i]] = -1;
            ductBlockSize = 0;
            net.EvaluateFlows(p, net.Fs, null);
        }

        private static bool FactorDense(double[] a, int[] pivot, int n)
        {
            for (int k = 0; k < n; k++)
            {
                int best = k; double max = Math.Abs(a[k * n + k]);
                for (int i = k + 1; i < n; i++) { double v = Math.Abs(a[i * n + k]); if (v > max) { max = v; best = i; } }
                if (!(max > 1e-300)) return false;
                pivot[k] = best;
                if (best != k) for (int j = 0; j < n; j++) { double t = a[k * n + j]; a[k * n + j] = a[best * n + j]; a[best * n + j] = t; }
                double inv = 1.0 / a[k * n + k];
                for (int i = k + 1; i < n; i++)
                {
                    double l = a[i * n + k] * inv;
                    a[i * n + k] = l;
                    if (l == 0) continue;
                    for (int j = k + 1; j < n; j++) a[i * n + j] -= l * a[k * n + j];
                }
            }
            return true;
        }

        private static void SolveDense(double[] a, int[] pivot, double[] b, int n)
        {

            for (int k = 0; k < n; k++)
            {
                int pk = pivot[k];
                if (pk != k) { double t = b[k]; b[k] = b[pk]; b[pk] = t; }
            }
            for (int k = 0; k < n; k++)
                for (int i = k + 1; i < n; i++) b[i] -= a[i * n + k] * b[k];
            for (int i = n - 1; i >= 0; i--)
            {
                double s = b[i];
                for (int j = i + 1; j < n; j++) s -= a[i * n + j] * b[j];
                b[i] = s / a[i * n + i];
            }
        }
    }
}
