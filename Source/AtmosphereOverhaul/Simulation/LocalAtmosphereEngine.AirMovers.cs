using System;
using AtmosphereOverhaul.RimWorld;
using System.Collections.Generic;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private int[] airMoverComponents;
        private bool[] airMoverWasAir;
        private int[] airMoverFloodQueue;
        private readonly List<bool> airMoverOpenComponents = new List<bool>();

        private readonly List<bool> airMoverSkyComponents = new List<bool>();

        private int[] airMoverComponentCells;
        private readonly List<int> airMoverComponentStart = new List<int>();
        private readonly List<int> airMoverComponentCount = new List<int>();
        private readonly List<int> airMoverComponentUnroofed = new List<int>();

        private readonly List<int> airMoverComponentExtent = new List<int>();

                public float[] PressureOddityPa { get; private set; }
        private readonly List<int> oddityCells = new List<int>();
        private readonly List<float> oddityRequests = new List<float>();
        private readonly Dictionary<int, float> oddityComponentSum = new Dictionary<int, float>();
        private bool oddityActive;

                public float[] SealedPressurePa { get; private set; }

        internal enum NozzleEnd : byte { Solve, Sky, Sealed }

        internal int AirMoverComponentOf(int cell)
        {
            return airMoverComponents != null && (uint)cell < (uint)airMoverComponents.Length ? airMoverComponents[cell] : 0;
        }

        internal float SealedComponentPressure(int component)
        {
            if (component <= 0 || component >= airMoverComponentStart.Count || airMoverComponentCount[component] == 0) return 0f;
            return SealedPressurePa[airMoverComponentCells[airMoverComponentStart[component]]];
        }

                internal bool IsSealedComponent(int component)
        {
            return component > 0 && component < airMoverOpenComponents.Count
                && !airMoverOpenComponents[component] && !airMoverSkyComponents[component];
        }

        internal int ComponentCellCount(int component)
        {
            return component > 0 && component < airMoverComponentCount.Count ? airMoverComponentCount[component] : 0;
        }

                internal void AddSealedComponentPressure(int component, float deltaPa)
        {
            if (component <= 0 || component >= airMoverComponentStart.Count) return;
            if (airMoverOpenComponents[component] || airMoverSkyComponents[component]) return;
            int start = airMoverComponentStart[component], count = airMoverComponentCount[component];
            if (count == 0 || deltaPa == 0f) return;
            float standard = AmbientSurfacePressurePa;
            for (int n = 0; n < count; n++)
            {
                int i = airMoverComponentCells[start + n];
                SealedPressurePa[i] = Mathf.Clamp(SealedPressurePa[i] + deltaPa, -standard, 3f * standard);
            }
            sealedPressureActive = true;
        }

                internal float SealedComponentMean(int component)
        {
            if (component <= 0 || component >= airMoverComponentStart.Count) return 0f;
            int start = airMoverComponentStart[component], count = airMoverComponentCount[component];
            if (count == 0) return 0f;
            double sum = 0d;
            for (int n = 0; n < count; n++) sum += SealedPressurePa[airMoverComponentCells[start + n]];
            return (float)(sum / count);
        }

                internal void AddPressureOdditySources(LocalAtmosphereSettings settings)
        {
            oddityRequests.Clear();
            oddityOther.Clear();
            skyPinCells.Clear();
            skyPinnedComponents.Clear();
            for (int n = 0; n < skyPinRequests.Count; n++) AddSkyPinComponent(skyPinRequests[n]);
            skyPinRequests.Clear();
            if (!oddityActive) return;
            float denominator = settings.TimeStep * settings.PressureAccelerationScale;
            if (denominator <= 0f) return;
            float standard = AmbientSurfacePressurePa;
            oddityComponentSum.Clear();
            for (int n = 0; n < oddityCells.Count; n++)
            {
                int i = oddityCells[n];
                float request = 0f;
                if (RoofMask[i] <= 0.5f) PressureOddityPa[i] = 0f;
                else if (ObstacleMask[i] > 0f && airMoverComponents != null && airMoverComponents[i] != 0)
                {
                    request = PressureOddityPa[i] / Mathf.Max(1000f, standard + SealedPressurePa[i]);
                    int comp = airMoverComponents[i];
                    if (!airMoverOpenComponents[comp])
                    {
                        float sum;
                        oddityComponentSum.TryGetValue(comp, out sum);
                        oddityComponentSum[comp] = sum + request;
                    }
                }
                oddityRequests.Add(request);
                oddityOther.Add(externalDivergence[i] * ObstacleMask[i] * denominator);
                if (request != 0f) externalDivergence[i] += request / denominator / ObstacleMask[i];
            }
            skyPinCells.Clear();
            foreach (KeyValuePair<int, float> pair in oddityComponentSum)
            {
                int comp = pair.Key;
                float sum = pair.Value;
                int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
                if (airMoverSkyComponents[comp] && airMoverComponentUnroofed[comp] > 0)
                {

                    AddSkyPinComponent(comp);
                    continue;
                }
                if (sum == 0f) continue;

                float share = -sum / Math.Max(1, count);
                for (int n = 0; n < count; n++)
                {
                    int c = airMoverComponentCells[start + n];
                    if (ObstacleMask[c] > 0f) externalDivergence[c] += share / denominator / ObstacleMask[c];
                }
            }
        }

        private readonly List<int> skyPinCells = new List<int>();

        private readonly List<float> oddityOther = new List<float>();

        private readonly List<int> skyPinRequests = new List<int>();
        private readonly List<int> skyPinnedComponents = new List<int>();

                internal void RequestSkyPin(int component)
        {
            if (compressibleActive || component <= 0 || component >= airMoverSkyComponents.Count || !airMoverSkyComponents[component]) return;
            if (!skyPinRequests.Contains(component)) skyPinRequests.Add(component);
        }

        private void AddSkyPinComponent(int comp)
        {
            if (comp <= 0 || comp >= airMoverComponentStart.Count || skyPinnedComponents.Contains(comp)) return;
            skyPinnedComponents.Add(comp);
            int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
            for (int n = 0; n < count; n++)
            {
                int c = airMoverComponentCells[start + n];
                if (RoofMask[c] <= 0.5f && ObstacleMask[c] > 0f) skyPinCells.Add(c);
            }
        }

        private void PinSkyPressure()
        {
            for (int n = 0; n < skyPinCells.Count; n++) Pressure.Write[skyPinCells[n]] = 0f;
        }

                internal void ApplyPressureOddityRealized(LocalAtmosphereSettings settings)
        {
            if (!oddityActive || oddityRequests.Count != oddityCells.Count) return;
            float scale = settings.TimeStep * settings.PressureAccelerationScale;
            float standard = AmbientSurfacePressurePa;
            oddityPocketRequest.Clear();
            oddityPocketMeasured.Clear();
            for (int n = 0; n < oddityCells.Count; n++)
            {
                int i = oddityCells[n];
                float request = oddityRequests[n];
                if (request == 0f || i % Width == 0 || i % Width == Width - 1 || i / Width == 0 || i / Width == Height - 1) continue;

                float vx = VelocityX.Read[i], vz = VelocityZ.Read[i];
                float flux = 0f;
                if (FaceOpenX[i] > 0f && !SamePocket(i + 1, request)) flux += 0.5f * (vx + VelocityX.Read[i + 1]) * FaceOpenX[i];
                if (FaceOpenX[i - 1] > 0f && !SamePocket(i - 1, request)) flux -= 0.5f * (vx + VelocityX.Read[i - 1]) * FaceOpenX[i - 1];
                if (FaceOpenZ[i] > 0f && !SamePocket(i + Width, request)) flux += 0.5f * (vz + VelocityZ.Read[i + Width]) * FaceOpenZ[i];
                if (FaceOpenZ[i - Width] > 0f && !SamePocket(i - Width, request)) flux -= 0.5f * (vz + VelocityZ.Read[i - Width]) * FaceOpenZ[i - Width];
                float measured = flux * ObstacleMask[i] * scale;

                if (n < oddityOther.Count) measured -= oddityOther[n];
                int key = PocketKey(i, request);
                float r, m;
                oddityPocketRequest.TryGetValue(key, out r);
                oddityPocketMeasured.TryGetValue(key, out m);
                oddityPocketRequest[key] = r + request;
                oddityPocketMeasured[key] = m + measured;
            }

            foreach (var p in nozzlePumps)
            {
                if (p.Rate == 0f) continue;
                if (!p.PinInlet)
                {
                    if (p.InletCells == null) DiscountPumpEnd(p.Inlet, -p.Rate * scale);
                    else for (int k = 0; k < p.InletCells.Length; k++) DiscountPumpEnd(p.InletCells[k], -p.Rate * p.InletWeights[k] * scale);
                }
                if (!p.PinOutlet) DiscountPumpEnd(p.Outlet, p.Rate * scale);
            }

            lastPocketCount = 0;
            foreach (KeyValuePair<int, float> pair in oddityPocketRequest)
            {
                if (lastPocketCount >= lastPocketKey.Length) break;
                float m;
                oddityPocketMeasured.TryGetValue(pair.Key, out m);
                lastPocketKey[lastPocketCount] = pair.Key;
                lastPocketRequest[lastPocketCount] = pair.Value;
                lastPocketMeasured[lastPocketCount] = m;
                lastPocketCount++;
            }
            bool any = false;
            for (int n = oddityCells.Count - 1; n >= 0; n--)
            {
                int i = oddityCells[n];
                float request = oddityRequests[n];
                float remaining = PressureOddityPa[i];
                if (request != 0f)
                {
                    int key = PocketKey(i, request);
                    float total, measured;
                    if (oddityPocketRequest.TryGetValue(key, out total) && total != 0f && oddityPocketMeasured.TryGetValue(key, out measured))
                    {
                        float fraction = Mathf.Clamp01(measured / total);
                        remaining -= fraction * request * Mathf.Max(1000f, standard + SealedPressurePa[i]);
                        if ((request > 0f && remaining < 0f) || (request < 0f && remaining > 0f)) remaining = 0f;
                    }
                }
                if ((remaining > -1f && remaining < 1f) || ObstacleMask[i] <= 0f)
                {
                    PressureOddityPa[i] = 0f;
                    oddityCells.RemoveAt(n);
                    continue;
                }
                PressureOddityPa[i] = remaining;
                any = true;
            }
            oddityActive = any;
            oddityRequests.Clear();
        }

        private readonly Dictionary<int, float> oddityPocketRequest = new Dictionary<int, float>();
        private readonly Dictionary<int, float> oddityPocketMeasured = new Dictionary<int, float>();
        private readonly int[] lastPocketKey = new int[16];
        private readonly float[] lastPocketRequest = new float[16];
        private readonly float[] lastPocketMeasured = new float[16];
        private int lastPocketCount;

                internal string DescribePressureCell(int i, LocalAtmosphereSettings settings)
        {
            if ((uint)i >= (uint)Size) return "out of bounds";
            var sb = new System.Text.StringBuilder();
            float standard = AmbientSurfacePressurePa;
            float shown = AtmosphereColorUtility.StandardPressurePascals + Pressure.Snapshot[i] * AtmosphereColorUtility.CurrentSolverPressureToPascals();
            bool roofed = RoofMask[i] > 0.5f;
            float thermal = 0f;
            if (roofed)
            {
                float t = Temperature.Snapshot[i] + 273.15f, amb = settings.AmbientTemperatureCelsius + 273.15f;
                if (amb > 0.01f) thermal = standard * (Mathf.Max(1f, t) / amb) - standard;
            }
            float dyn = compressibleActive ? 0f : shown - standard - thermal - SealedPressurePa[i] - PressureOddityPa[i];
            if (compressibleActive)
                sb.Append("[compressible] stored ").Append((StoredPressurePa[i] / 100f).ToString("+0.0;-0.0")).Append(" hPa; ");
            sb.Append("shown ").Append((shown / 100f).ToString("0.0")).Append(" hPa = ambient ").Append((standard / 100f).ToString("0.0"))
                .Append(roofed ? " + heat (T/Tamb, roofed only) " + (thermal / 100f).ToString("+0.0;-0.0") : " (unroofed: no heat term)")
                .Append(" + room ").Append((SealedPressurePa[i] / 100f).ToString("+0.0;-0.0"))
                .Append(" + oddity ").Append((PressureOddityPa[i] / 100f).ToString("+0.0;-0.0"))
                .Append(" + flow (projection) ").Append((dyn / 100f).ToString("+0.0;-0.0")).Append(" hPa");
            sb.Append("; T ").Append(Temperature.Snapshot[i].ToString("0.0")).Append(" °C, ambient ").Append(settings.AmbientTemperatureCelsius.ToString("0.0"))
                .Append(", obstacle ").Append(ObstacleMask[i].ToString("0.00"));

            int wx = i % Width;
            sb.Append("\n    wind ").Append(VelocityXSnapshot != null ? VelocityXSnapshot[i].ToString("0.00") : "?").Append(", ")
                .Append(VelocityZSnapshot != null ? VelocityZSnapshot[i].ToString("0.00") : "?").Append(" m/s; roof ").Append(RoofMask[i].ToString("0"))
                .Append(", friction ").Append(DampingMask[i].ToString("0.000"))
                .Append(", open faces W").Append(wx > 0 ? FaceOpenX[i - 1].ToString("0") : "-").Append(" E").Append(FaceOpenX[i].ToString("0"))
                .Append(" S").Append(i >= Width ? FaceOpenZ[i - Width].ToString("0") : "-").Append(" N").Append(FaceOpenZ[i].ToString("0"))
                .Append("; external source ").Append(externalDivergence[i].ToString("0.000"));
            int comp = AirMoverComponentOf(i);
            if (airMoverConnectivityDirty) sb.Append("\n    region: connectivity stale (rebuilt at the next step)");
            if (comp > 0 && comp < airMoverComponentCount.Count)
            {
                int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
                int odd = 0; double sum = 0d; float min = 0f, max = 0f;
                for (int n = 0; n < count; n++)
                {
                    float o = PressureOddityPa[airMoverComponentCells[start + n]];
                    if (o == 0f) continue;
                    odd++; sum += o; min = Mathf.Min(min, o); max = Mathf.Max(max, o);
                }
                sb.Append("\n    region ").Append(comp).Append(": ").Append(count).Append(" cells, ")
                    .Append(airMoverOpenComponents[comp] ? "reaches the map edge" : airMoverSkyComponents[comp] ? "open to the sky (" + airMoverComponentUnroofed[comp] + " unroofed cells)" : "closed")
                    .Append("; oddity cells ").Append(odd).Append(", sum ").Append((sum / 100d).ToString("0")).Append(" hPa·cells, range ")
                    .Append((min / 100f).ToString("0.0")).Append("..").Append((max / 100f).ToString("0.0")).Append(" hPa");
                for (int p = 0; p < lastPocketCount; p++)
                {
                    if (lastPocketKey[p] / 2 != comp) continue;
                    sb.Append("\n    last step, ").Append(lastPocketKey[p] % 2 == 1 ? "surplus" : "deficit").Append(" pocket: requested ")
                        .Append(lastPocketRequest[p].ToString("0.0000")).Append(" cell-volumes, left ").Append(lastPocketMeasured[p].ToString("0.0000"))
                        .Append(" (").Append(lastPocketRequest[p] != 0f ? (100f * lastPocketMeasured[p] / lastPocketRequest[p]).ToString("0") : "-").Append("%)");
                }
            }
            else sb.Append("\n    no region (wall or not yet built)");
            sb.Append("\n    map: oddity active ").Append(oddityActive).Append(", oddity cells ").Append(oddityCells.Count)
                .Append(", sealed rooms active ").Append(sealedPressureActive);
            return sb.ToString();
        }

                private bool SamePocket(int j, float request)
        {
            float o = PressureOddityPa[j];
            return o != 0f && (o > 0f) == (request > 0f);
        }

        private void DiscountPumpEnd(int cell, float volumes)
        {
            float oddity = PressureOddityPa[cell];
            if (oddity == 0f) return;
            int key = PocketKey(cell, oddity);
            float m;
            if (oddityPocketMeasured.TryGetValue(key, out m)) oddityPocketMeasured[key] = m - volumes;
        }

        private int PocketKey(int cell, float request)
        {
            int comp = airMoverComponents != null ? airMoverComponents[cell] : 0;
            return comp * 2 + (request > 0f ? 1 : 0);
        }

        private void RebuildOddityCells()
        {
            oddityCells.Clear();
            for (int i = 0; i < Size; i++) if (PressureOddityPa[i] != 0f) oddityCells.Add(i);
            oddityActive = oddityCells.Count > 0;
        }

        private bool sealedPressureActive;

                internal void RefreshSealedRoomsIfNeeded()
        {
            if ((sealedPressureActive || oddityActive) && airMoverConnectivityDirty) EnsureAirMoverConnectivity();
        }

                internal void NotifySealedPressureRestored()
        {
            sealedPressureActive = false;
            for (int i = 0; i < Size; i++) if (SealedPressurePa[i] != 0f) { sealedPressureActive = true; break; }
            RebuildOddityCells();
            airMoverConnectivityDirty = true;
        }

                internal void EnsureAirMoverConnectivity()
        {
            if (airMoverConnectivityDirty) AirMoverHasReturnPath(0, 0);
        }
        private bool airMoverConnectivityDirty = true;
        private int airMoverConnectivityStamp;

        internal void InvalidateAirMoverConnectivity() { airMoverConnectivityDirty = true; }

        internal float AirMoverExternalVolumeBalanceForTest()
        {
            float total = 0f;
            for (int i = 0; i < Size; i++) total += externalDivergence[i] * ObstacleMask[i];
            return total;
        }

        internal bool AirMoverHasReturnPath(int inlet, int outlet)
        {
            if (airMoverConnectivityDirty)
            {

                bool history = airMoverComponents != null;
                if (airMoverComponents == null)
                { airMoverComponents = new int[Size]; airMoverFloodQueue = new int[Size]; airMoverComponentCells = new int[Size]; }
                if (airMoverWasAir == null || airMoverWasAir.Length != Size) airMoverWasAir = new bool[Size];
                for (int i = 0; i < Size; i++) airMoverWasAir[i] = !history || airMoverComponents[i] != 0;
                Array.Clear(airMoverComponents, 0, Size);
                airMoverOpenComponents.Clear(); airMoverOpenComponents.Add(false);
                airMoverSkyComponents.Clear(); airMoverSkyComponents.Add(false);
                airMoverComponentStart.Clear(); airMoverComponentStart.Add(0);
                airMoverComponentCount.Clear(); airMoverComponentCount.Add(0);
                airMoverComponentUnroofed.Clear(); airMoverComponentUnroofed.Add(0);
                airMoverComponentExtent.Clear(); airMoverComponentExtent.Add(0);
                int cellCursor = 0;
                for (int seed = 0; seed < Size; seed++)
                {
                    if (ObstacleMask[seed] <= 0f || airMoverComponents[seed] != 0) continue;
                    int id = airMoverOpenComponents.Count, head = 0, tail = 0;
                    bool open = false, sky = false;
                    int unroofed = 0, minX = int.MaxValue, maxX = -1, minZ = int.MaxValue, maxZ = -1;
                    airMoverComponents[seed] = id; airMoverFloodQueue[tail++] = seed;
                    while (head < tail)
                    {
                        int i = airMoverFloodQueue[head++], x = i % Width, z = i / Width;
                        if (x == 0 || z == 0 || x == Width - 1 || z == Height - 1) open = true;
                        if (RoofMask[i] <= 0.5f) { sky = true; unroofed++; }
                        if (x < minX) minX = x; if (x > maxX) maxX = x; if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                        if (x > 0) VisitAirMoverNeighbor(i - 1, FaceOpenX[i - 1], id, ref tail);
                        if (x < Width - 1) VisitAirMoverNeighbor(i + 1, FaceOpenX[i], id, ref tail);
                        if (z > 0) VisitAirMoverNeighbor(i - Width, FaceOpenZ[i - Width], id, ref tail);
                        if (z < Height - 1) VisitAirMoverNeighbor(i + Width, FaceOpenZ[i], id, ref tail);
                    }
                    airMoverOpenComponents.Add(open);
                    airMoverSkyComponents.Add(sky);
                    Array.Copy(airMoverFloodQueue, 0, airMoverComponentCells, cellCursor, tail);
                    airMoverComponentStart.Add(cellCursor);
                    airMoverComponentCount.Add(tail);
                    airMoverComponentUnroofed.Add(unroofed);
                    airMoverComponentExtent.Add(Math.Max(maxX - minX, maxZ - minZ) + 1);
                    cellCursor += tail;

                    float balance = 0f;
                    if (!open && !sky)
                    {
                        double sum = 0d;
                        int known = 0;
                        for (int n = 0; n < tail; n++)
                        {
                            int c = airMoverFloodQueue[n];
                            if (!airMoverWasAir[c]) continue;
                            sum += SealedPressurePa[c] + PressureOddityPa[c];
                            known++;
                        }
                        balance = known > 0 ? (float)(sum / known) : 0f;
                    }
                    for (int n = 0; n < tail; n++)
                    {
                        int cell = airMoverFloodQueue[n];

                        float oddity = airMoverWasAir[cell] ? SealedPressurePa[cell] + PressureOddityPa[cell] - balance : 0f;
                        SealedPressurePa[cell] = balance;

                        if (RoofMask[cell] <= 0.5f) oddity = 0f;
                        PressureOddityPa[cell] = oddity > 1f || oddity < -1f ? oddity : 0f;
                    }
                }

                for (int i = 0; i < Size; i++) if (airMoverComponents[i] == 0) PressureOddityPa[i] = 0f;
                RebuildOddityCells();
                sealedPressureActive = false;
                for (int i = 0; i < Size; i++)
                {
                    if (airMoverComponents[i] == 0) SealedPressurePa[i] = 0f;
                    else if (SealedPressurePa[i] != 0f) sealedPressureActive = true;
                }
                airMoverConnectivityDirty = false;
                airMoverConnectivityStamp++;
            }
            int a = airMoverComponents[inlet], b = airMoverComponents[outlet];

            if (compressibleActive) return a != 0 && b != 0;

            return a != 0 && b != 0 && (a == b || (airMoverOpenComponents[a] && airMoverOpenComponents[b]));
        }

                internal bool TryGetNozzleReturnPath(int inlet, int outlet, out NozzleEnd inletEnd, out NozzleEnd outletEnd)
        {
            inletEnd = outletEnd = NozzleEnd.Solve;
            if (AirMoverHasReturnPath(inlet, outlet)) return true;
            int a = airMoverComponents[inlet], b = airMoverComponents[outlet];
            if (a == 0 || b == 0) return false;

            if (!airMoverOpenComponents[a]) inletEnd = airMoverSkyComponents[a] ? NozzleEnd.Sky : NozzleEnd.Sealed;
            if (!airMoverOpenComponents[b]) outletEnd = airMoverSkyComponents[b] ? NozzleEnd.Sky : NozzleEnd.Sealed;
            return true;
        }

        private void VisitAirMoverNeighbor(int i, float face, int id, ref int tail)
        {
            if (face <= 0f || ObstacleMask[i] <= 0f || airMoverComponents[i] != 0) return;
            airMoverComponents[i] = id; airMoverFloodQueue[tail++] = i;
        }

        internal bool IsAirMoverPortOpen(int i)
        {
            if ((uint)i >= (uint)Size || ObstacleMask[i] <= 0.001f) return false;
            int x = i % Width, z = i / Width;
            return x > 0 && z > 0 && x < Width - 1 && z < Height - 1
                && FaceOpenX[i] + FaceOpenX[i - 1] + FaceOpenZ[i] + FaceOpenZ[i - Width] > 0f;
        }

        internal void AddAirMoverVolumeRate(int inlet, int outlet, float rate)
        {

            externalDivergence[inlet] -= rate / ObstacleMask[inlet];
            externalDivergence[outlet] += rate / ObstacleMask[outlet];
        }

                internal void AddSealedEndFlowPattern(int cell, float volumes, float denominator)
        {
            if (volumes == 0f || denominator <= 0f || (uint)cell >= (uint)Size || ObstacleMask[cell] <= 0f) return;
            int comp = AirMoverComponentOf(cell);
            if (comp <= 0 || comp >= airMoverComponentStart.Count) return;
            int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
            int open = 0;
            for (int n = 0; n < count; n++) if (ObstacleMask[airMoverComponentCells[start + n]] > 0f) open++;
            if (open < 2) return;
            float rate = volumes / denominator;
            externalDivergence[cell] += rate / ObstacleMask[cell];
            float share = -rate / open;
            for (int n = 0; n < count; n++)
            {
                int c = airMoverComponentCells[start + n];
                if (ObstacleMask[c] > 0f) externalDivergence[c] += share / ObstacleMask[c];
            }
        }

                private const float MaxSealedPatternVolumes = 8f;

        internal void AddPointVolume(int cell, float volumes, float denominator)
        {
            if (volumes == 0f || denominator <= 0f || (uint)cell >= (uint)Size || ObstacleMask[cell] <= 0f) return;
            EnsureAirMoverConnectivity();
            int comp = airMoverComponents[cell];
            if (comp <= 0 || comp >= airMoverOpenComponents.Count) return;
            if (compressibleActive)
            {

                float pAbs = Mathf.Max(1000f, AmbientSurfacePressurePa + StoredPressureAt(cell));
                float ledger = volumes * pAbs / AtmosphereColorUtility.StandardPressurePascals;
                externalDivergence[cell] += ledger / denominator / ObstacleMask[cell];
                NoteSourceVolume(comp, ledger);
                return;
            }
            if (airMoverOpenComponents[comp] || airMoverSkyComponents[comp])
            {
                externalDivergence[cell] += volumes / denominator / ObstacleMask[cell];
                if (!airMoverOpenComponents[comp]) RequestSkyPin(comp);
                return;
            }
            int cells = airMoverComponentCount[comp];
            if (cells <= 0) return;
            float absolute = AmbientSurfacePressurePa + SealedComponentMean(comp);
            AddSealedComponentPressure(comp, absolute * volumes / cells);

            AddSealedEndFlowPattern(cell, Mathf.Clamp(volumes, -MaxSealedPatternVolumes, MaxSealedPatternVolumes), denominator);
        }

        internal void AddAirMoverMomentum(int inlet, int outlet, Vector2 inletDirection,
            Vector2 outletDirection, float targetSpeed, float blend, float maxWind)
        {
            AddAirMoverPortMomentum(inlet, inletDirection, Mathf.Min(maxWind, targetSpeed), blend);
            AddAirMoverPortMomentum(outlet, outletDirection, Mathf.Min(maxWind, targetSpeed), blend);
        }

        private void AddAirMoverPortMomentum(int i, Vector2 direction, float speed, float blend)
        {
            Vector2 impulse = AirMoverPortImpulse(i, direction, speed, blend);
            VelocityX.Read[i] += impulse.x;
            VelocityZ.Read[i] += impulse.y;
        }

        internal Vector2 AirMoverPortImpulse(int i, Vector2 direction, float speed, float blend)
        {
            direction = direction.normalized;
            if (direction == Vector2.zero) return Vector2.zero;

            float axial = VelocityX.Read[i] * direction.x + VelocityZ.Read[i] * direction.y;
            return direction * ((speed - axial) * blend);
        }
    }
}
