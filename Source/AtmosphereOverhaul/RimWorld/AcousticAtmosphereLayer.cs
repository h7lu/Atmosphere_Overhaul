using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using UnityEngine;

namespace AtmosphereOverhaul.RimWorld
{
    internal struct AcousticInjectionCell
    {
        public int Index;
        public float PressureKPa;
        public int DelayTicks;
    }

    internal struct AcousticPendingCell
    {
        public int Index;
        public float PressureKPa;
        public int DueTick;
    }

        internal sealed class AcousticField
    {
                public int LastInjectTick = int.MinValue;

        private sealed class ActiveRegion
        {
            public int MinX;
            public int MaxX;
            public int MinZ;
            public int MaxZ;
            public int ExpireTick;
            public int HandoffTick;
            public float HandoffRate;
            public float Courant;
            public float Damping;
            public float UnroofedDecay;
            public float WindGain;
            public float MaxPressure;
            public float MaxRarefaction;
            public float MaxWind;
        }

        private readonly int width;
        private readonly int height;
        private readonly float[] current;
        private readonly float[] previous;
        private readonly float[] next;
        private readonly float[] windX;
        private readonly float[] windZ;
        internal static float RoofedDecayPerTick = 0.015f;

        private readonly List<ActiveRegion> regions = new List<ActiveRegion>();
        private readonly List<AcousticPendingCell> pending = new List<AcousticPendingCell>();
        private int pendingHead;

        public AcousticField(int width, int height)
        {
            this.width = width;
            this.height = height;
            int size = width * height;
            current = new float[size];
            previous = new float[size];
            next = new float[size];
            windX = new float[size];
            windZ = new float[size];
        }

        public bool Active { get { return regions.Count != 0; } }

                public float PressureKPaAt(int index)
        {
            return (uint)index < (uint)current.Length ? current[index] : 0f;
        }

        public void AddToSample(int index, ref LocalAtmosphereSample sample)
        {
            if ((uint)index >= (uint)current.Length) return;
            sample.Pressure += current[index];
            sample.VelocityX += windX[index];
            sample.VelocityZ += windZ[index];
        }

        public void Inject(
            IList<AcousticInjectionCell> cells,
            IList<int> fireballCells,
            int minX,
            int maxX,
            int minZ,
            int maxZ,
            int currentTick,
            int lifetimeTicks,
            int handoffDelayTicks,
            float handoffRatePerTick,
            float airMassFactor,
            int centerX,
            int centerZ,
            float fireballRadius,
            float[] obstacle,
            float courant,
            float damping,
            float unroofedDecayPerTick,
            float windGain,
            float maxPressure,
            float maxRarefaction,
            float maxWind)
        {
            if (cells == null || cells.Count == 0) return;
            LastInjectTick = currentTick;

            if (pendingHead > 0)
            {
                pending.RemoveRange(0, pendingHead);
                pendingHead = 0;
            }
            List<AcousticInjectionCell> immediate = new List<AcousticInjectionCell>(cells.Count);
            for (int n = 0; n < cells.Count; n++)
            {
                if (cells[n].DelayTicks > 0)
                    pending.Add(new AcousticPendingCell { Index = cells[n].Index, PressureKPa = cells[n].PressureKPa, DueTick = currentTick + cells[n].DelayTicks });
                else
                    immediate.Add(cells[n]);
            }
            pending.Sort((a, b) => a.DueTick.CompareTo(b.DueTick));
            if (immediate.Count == 0) return;
            cells = immediate;

            float pressureCap = Mathf.Max(0.01f, maxPressure);
            float rarefactionCap = Mathf.Clamp(maxRarefaction, 0.01f, 99f);
            ActiveRegion injectedRegion = new ActiveRegion
            {
                MinX = Clamp(minX - 1, 1, width - 2),
                MaxX = Clamp(maxX + 1, 1, width - 2),
                MinZ = Clamp(minZ - 1, 1, height - 2),
                MaxZ = Clamp(maxZ + 1, 1, height - 2),
                ExpireTick = currentTick + Math.Max(1, lifetimeTicks),
                HandoffTick = currentTick + Math.Max(0, handoffDelayTicks),
                HandoffRate = Mathf.Clamp01(handoffRatePerTick),
                Courant = Mathf.Clamp(courant, 0.01f, 0.707f),
                Damping = Mathf.Clamp01(damping),
                UnroofedDecay = Mathf.Clamp01(unroofedDecayPerTick),
                WindGain = Mathf.Max(0f, windGain),
                MaxPressure = pressureCap,
                MaxRarefaction = rarefactionCap,
                MaxWind = Mathf.Max(0f, maxWind)
            };
            float actualAddedSum = 0f;
            for (int n = 0; n < cells.Count; n++)
            {
                int index = cells[n].Index;
                if ((uint)index >= (uint)current.Length) continue;
                float addition = Mathf.Clamp(cells[n].PressureKPa, 0f, pressureCap);

                float oldValue = current[index];
                float newValue = Mathf.Clamp(oldValue + addition, -rarefactionCap, pressureCap);
                current[index] = newValue;
                previous[index] = Mathf.Clamp(previous[index] + (newValue - oldValue),
                    -rarefactionCap, pressureCap);
                actualAddedSum += newValue - oldValue;
            }

            float uncompensated = ApplyFireballCompensation(
                current,
                previous,
                injectedRegion,
                obstacle,
                centerX,
                centerZ,
                fireballRadius,
                fireballCells,
                actualAddedSum * (1f - Mathf.Clamp01(airMassFactor)));
            if (uncompensated > 0.0001f)
            {

                RemovePositiveExcess(current, previous, cells, uncompensated);
            }

            regions.Add(injectedRegion);
            MergeTouchingRegions();
        }

        public bool Tick(
            LocalAtmosphereEngine engine,
            int currentTick,
            float cutoffKPa,
            float[] pressureHandoff,
            out bool handedOffPressure)
        {
            handedOffPressure = false;
            if (regions.Count == 0 || engine == null) return false;

            int size = current.Length;
            if (engine.Width != width || engine.Height != height || engine.ObstacleMask == null || engine.ObstacleMask.Length != size
                || engine.FaceOpenX == null || engine.FaceOpenX.Length != size || engine.FaceOpenZ == null || engine.FaceOpenZ.Length != size
                || (engine.RoofMask != null && engine.RoofMask.Length != size)
                || (pressureHandoff != null && pressureHandoff.Length != size))
            {
                Array.Clear(current, 0, size); Array.Clear(previous, 0, size); Array.Clear(next, 0, size);
                Array.Clear(windX, 0, size); Array.Clear(windZ, 0, size);
                regions.Clear();
                pending.Clear();
                pendingHead = 0;
                return true;
            }

            int dueEnd = pendingHead;
            while (dueEnd < pending.Count && pending[dueEnd].DueTick <= currentTick) dueEnd++;
            for (int i = 0; i < regions.Count; i++) Expand(regions[i]);
            MergeTouchingRegions();
            float[] obstacle = engine.ObstacleMask;
            float[] roof = engine.RoofMask;
            float[] faceX = engine.FaceOpenX;
            float[] faceZ = engine.FaceOpenZ;
            bool changed = false;

            for (int regionIndex = regions.Count - 1; regionIndex >= 0; regionIndex--)
            {
                ActiveRegion region = regions[regionIndex];
                ClearRectangle(next, region);
                ClearRectangle(windX, region);
                ClearRectangle(windZ, region);

                float c2 = region.Courant * region.Courant;
                float damping = region.Damping;
                bool handoffActive = currentTick >= region.HandoffTick
                    && region.HandoffRate > 0f && pressureHandoff != null;
                float maxPositive = 0f;
                float minNegative = 0f;
                for (int z = region.MinZ; z <= region.MaxZ; z++)
                {
                    int row = z * width;
                    for (int x = region.MinX; x <= region.MaxX; x++)
                    {
                        int i = row + x;
                        if (obstacle[i] <= 0f)
                        {
                            next[i] = 0f;
                            continue;
                        }

                        float center = current[i];
                        float laplacian =
                            (current[i + 1] - center) * faceX[i] +
                            (current[i - 1] - center) * faceX[i - 1] +
                            (current[i + width] - center) * faceZ[i] +
                            (current[i - width] - center) * faceZ[i - width];
                        float value = (2f - damping) * center
                            - (1f - damping) * previous[i]
                            + c2 * laplacian;
                        if (roof != null && roof[i] <= 0.5f)
                            value *= 1f - region.UnroofedDecay;
                        else
                            value *= 1f - RoofedDecayPerTick;
                        next[i] = value;
                        if (value > maxPositive) maxPositive = value;
                        if (value < minNegative) minNegative = value;
                    }
                }

                for (int k = pendingHead; k < dueEnd; k++)
                {
                    AcousticPendingCell front = pending[k];
                    int fx = front.Index % width, fz = front.Index / width;
                    if (fx < region.MinX || fx > region.MaxX || fz < region.MinZ || fz > region.MaxZ) continue;
                    if (obstacle[front.Index] <= 0f) continue;
                    next[front.Index] = front.PressureKPa;
                    if (front.PressureKPa > maxPositive) maxPositive = front.PressureKPa;
                }
                float pressureScale = 1f;
                if (maxPositive > region.MaxPressure)
                    pressureScale = region.MaxPressure / maxPositive;
                if (minNegative < -region.MaxRarefaction)
                    pressureScale = Mathf.Min(pressureScale,
                        region.MaxRarefaction / -minNegative);
                float maxAbs = 0f;
                for (int z = region.MinZ; z <= region.MaxZ; z++)
                {
                    int row = z * width;
                    for (int x = region.MinX; x <= region.MaxX; x++)
                    {
                        int i = row + x;
                        if (obstacle[i] <= 0f) continue;
                        float value = next[i] * pressureScale;
                        if (handoffActive)
                        {

                            float transferred = value * region.HandoffRate;
                            if (Mathf.Abs(transferred) > 0.000001f)
                            {
                                pressureHandoff[i] += transferred;
                                handedOffPressure = true;
                            }

                            value *= 1f - region.HandoffRate;
                        }
                        next[i] = value;
                        float abs = Mathf.Abs(value);
                        if (abs > maxAbs) maxAbs = abs;
                    }
                }

                CopyRectangle(current, previous, region,
                    handoffActive ? 1f - region.HandoffRate : 1f);
                CopyRectangle(next, current, region);
                RebuildWind(region, obstacle, faceX, faceZ);
                changed = true;

                if (currentTick >= region.ExpireTick || maxAbs < Mathf.Max(0.0001f, cutoffKPa))
                {

                    if (pressureHandoff != null)
                    {
                        for (int z = region.MinZ; z <= region.MaxZ; z++)
                        {
                            int row = z * width;
                            for (int x = region.MinX; x <= region.MaxX; x++)
                            {
                                int i = row + x;
                                float remainder = current[i];
                                if (Mathf.Abs(remainder) <= 0.000001f) continue;
                                pressureHandoff[i] += remainder;
                                handedOffPressure = true;
                            }
                        }
                    }
                    ClearRectangle(current, region);
                    ClearRectangle(previous, region);
                    ClearRectangle(next, region);
                    ClearRectangle(windX, region);
                    ClearRectangle(windZ, region);
                    regions.RemoveAt(regionIndex);
                }
            }
            pendingHead = dueEnd;
            if (pendingHead >= pending.Count || regions.Count == 0)
            {
                pending.Clear();
                pendingHead = 0;
            }
            return changed;
        }

        private void RebuildWind(ActiveRegion region, float[] obstacle, float[] faceX, float[] faceZ)
        {
            for (int z = region.MinZ; z <= region.MaxZ; z++)
            {
                int row = z * width;
                for (int x = region.MinX; x <= region.MaxX; x++)
                {
                    int i = row + x;
                    if (obstacle != null && obstacle[i] <= 0f) continue;
                    float openRight = faceX != null ? faceX[i] : 1f;
                    float openLeft = faceX != null ? faceX[i - 1] : 1f;
                    float openUp = faceZ != null ? faceZ[i] : 1f;
                    float openDown = faceZ != null ? faceZ[i - width] : 1f;
                    float gx = 0.5f * ((current[i + 1] - current[i]) * openRight
                        + (current[i] - current[i - 1]) * openLeft);
                    float gz = 0.5f * ((current[i + width] - current[i]) * openUp
                        + (current[i] - current[i - width]) * openDown);
                    float vx = -region.WindGain * gx;
                    float vz = -region.WindGain * gz;
                    float speedSq = vx * vx + vz * vz;
                    float cap = region.MaxWind;
                    if (cap > 0f && speedSq > cap * cap)
                    {
                        float scale = cap / Mathf.Sqrt(speedSq);
                        vx *= scale;
                        vz *= scale;
                    }
                    windX[i] = vx;
                    windZ[i] = vz;
                }
            }
        }

        private void Expand(ActiveRegion region)
        {
            region.MinX = Math.Max(1, region.MinX - 1);
            region.MaxX = Math.Min(width - 2, region.MaxX + 1);
            region.MinZ = Math.Max(1, region.MinZ - 1);
            region.MaxZ = Math.Min(height - 2, region.MaxZ + 1);
        }

        private void MergeTouchingRegions()
        {
            for (int a = 0; a < regions.Count; a++)
            {
                ActiveRegion first = regions[a];
                for (int b = regions.Count - 1; b > a; b--)
                {
                    ActiveRegion second = regions[b];
                    if (first.MaxX + 1 < second.MinX || second.MaxX + 1 < first.MinX
                        || first.MaxZ + 1 < second.MinZ || second.MaxZ + 1 < first.MinZ)
                        continue;

                    first.MinX = Math.Min(first.MinX, second.MinX);
                    first.MaxX = Math.Max(first.MaxX, second.MaxX);
                    first.MinZ = Math.Min(first.MinZ, second.MinZ);
                    first.MaxZ = Math.Max(first.MaxZ, second.MaxZ);
                    first.ExpireTick = Math.Max(first.ExpireTick, second.ExpireTick);
                    first.HandoffTick = Math.Min(first.HandoffTick, second.HandoffTick);
                    first.HandoffRate = Math.Max(first.HandoffRate, second.HandoffRate);
                    first.Courant = Math.Max(first.Courant, second.Courant);
                    first.Damping = Math.Min(first.Damping, second.Damping);
                    first.UnroofedDecay = Math.Max(first.UnroofedDecay, second.UnroofedDecay);
                    first.WindGain = Math.Max(first.WindGain, second.WindGain);
                    first.MaxPressure = Math.Max(first.MaxPressure, second.MaxPressure);
                    first.MaxRarefaction = Math.Min(first.MaxRarefaction, second.MaxRarefaction);
                    first.MaxWind = Math.Max(first.MaxWind, second.MaxWind);
                    regions.RemoveAt(b);
                }
            }
        }

        private void ClearRectangle(float[] field, ActiveRegion region)
        {
            int count = region.MaxX - region.MinX + 1;
            for (int z = region.MinZ; z <= region.MaxZ; z++)
                Array.Clear(field, z * width + region.MinX, count);
        }

        private void CopyRectangle(float[] source, float[] destination, ActiveRegion region)
        {
            CopyRectangle(source, destination, region, 1f);
        }

        private void CopyRectangle(float[] source, float[] destination, ActiveRegion region, float scale)
        {
            int count = region.MaxX - region.MinX + 1;
            for (int z = region.MinZ; z <= region.MaxZ; z++)
            {
                int start = z * width + region.MinX;
                if (scale == 1f)
                {
                    Array.Copy(source, start, destination, start, count);
                    continue;
                }
                for (int i = start; i < start + count; i++) destination[i] = source[i] * scale;
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private float ApplyFireballCompensation(
            float[] currentField,
            float[] previousField,
            ActiveRegion region,
            float[] obstacle,
            int centerX,
            int centerZ,
            float fireballRadius,
            IList<int> fireballCells,
            float amount)
        {
            if (amount <= 0.0001f) return 0f;
            List<int> annulus = new List<int>();
            List<int> innerFallback = new List<int>();
            List<int> rimFallback = new List<int>();
            float radius = Mathf.Max(1f, fireballRadius);

            for (int n = 0; n < fireballCells.Count; n++)
            {
                int index = fireballCells[n];
                int x = index % width;
                int z = index / width;
                float dx = x - centerX;
                float dz = z - centerZ;
                float normalizedRadius = Mathf.Sqrt(dx * dx + dz * dz) / radius;
                if (normalizedRadius >= 0.25f && normalizedRadius <= 0.78f)
                    AddUnique(annulus, index, obstacle);
                else if (normalizedRadius < 0.78f && normalizedRadius > 0.001f)
                    AddUnique(innerFallback, index, obstacle);
                else if (normalizedRadius > 0.001f)
                    AddUnique(rimFallback, index, obstacle);
            }

            float remaining = amount;
            remaining = SubtractCompensation(
                currentField, previousField, annulus, region.MaxRarefaction, remaining);
            remaining = SubtractCompensation(
                currentField, previousField, innerFallback, region.MaxRarefaction, remaining);
            if (remaining > 0.0001f)
            {

                remaining = SubtractCompensation(
                    currentField, previousField, rimFallback, region.MaxRarefaction, remaining);
            }
            if (remaining > 0.0001f)
            {

                List<int> centerFallback = new List<int>(1);
                AddUnique(centerFallback, centerZ * width + centerX, obstacle);
                remaining = SubtractCompensation(
                    currentField, previousField, centerFallback, region.MaxRarefaction, remaining);
            }
            return remaining;
        }

        private static void RemovePositiveExcess(
            float[] currentField,
            float[] previousField,
            IList<AcousticInjectionCell> sourceCells,
            float amount)
        {
            float remaining = amount;
            for (int pass = 0; pass < 8 && remaining > 0.0001f; pass++)
            {
                int available = 0;
                for (int n = 0; n < sourceCells.Count; n++)
                    if (currentField[sourceCells[n].Index] > 0.0001f) available++;
                if (available == 0) break;
                float share = remaining / available;
                for (int n = 0; n < sourceCells.Count && remaining > 0.0001f; n++)
                {
                    int index = sourceCells[n].Index;
                    float removal = Mathf.Min(Mathf.Min(share, currentField[index]), remaining);
                    if (removal <= 0f) continue;
                    currentField[index] -= removal;
                    previousField[index] -= removal;
                    remaining -= removal;
                }
            }
        }

        private static float SubtractCompensation(
            float[] currentField,
            float[] previousField,
            List<int> candidates,
            float pressureCap,
            float amount)
        {
            float remaining = amount;
            for (int pass = 0; pass < 8 && remaining > 0.0001f; pass++)
            {
                int available = 0;
                for (int n = 0; n < candidates.Count; n++)
                    if (currentField[candidates[n]] > -pressureCap + 0.0001f) available++;
                if (available == 0) break;
                float share = remaining / available;
                for (int n = 0; n < candidates.Count && remaining > 0.0001f; n++)
                {
                    int index = candidates[n];
                    float capacity = currentField[index] + pressureCap;
                    if (capacity <= 0.0001f) continue;
                    float subtraction = Mathf.Min(Mathf.Min(share, capacity), remaining);
                    currentField[index] -= subtraction;
                    previousField[index] -= subtraction;
                    remaining -= subtraction;
                }
            }
            return remaining;
        }

        private static void AddUnique(List<int> candidates, int index, float[] obstacle)
        {
            if ((uint)index >= (uint)(obstacle != null ? obstacle.Length : int.MaxValue)) return;
            if (obstacle != null && obstacle[index] <= 0f) return;
            if (!candidates.Contains(index)) candidates.Add(index);
        }
    }

        internal sealed class AcousticAtmosphereLayer
    {
        public const int MaxFields = 3;
        private readonly int width;
        private readonly int height;
        private readonly List<AcousticField> fields = new List<AcousticField>(MaxFields);

        public AcousticAtmosphereLayer(int width, int height)
        {
            this.width = width;
            this.height = height;
        }

        public bool Active
        {
            get
            {
                for (int i = 0; i < fields.Count; i++) if (fields[i].Active) return true;
                return false;
            }
        }

        public float PressureKPaAt(int index)
        {
            float sum = 0f;
            for (int i = 0; i < fields.Count; i++) if (fields[i].Active) sum += fields[i].PressureKPaAt(index);
            return sum;
        }

        public void AddToSample(int index, ref LocalAtmosphereSample sample)
        {
            for (int i = 0; i < fields.Count; i++) if (fields[i].Active) fields[i].AddToSample(index, ref sample);
        }

        public void Inject(
            IList<AcousticInjectionCell> cells, IList<int> fireballCells, int minX, int maxX, int minZ, int maxZ, int currentTick,
            int lifetimeTicks, int handoffDelayTicks, float handoffRatePerTick, float airMassFactor, int centerX, int centerZ,
            float fireballRadius, float[] obstacle, float courant, float damping, float unroofedDecayPerTick, float windGain,
            float maxPressure, float maxRarefaction, float maxWind)
        {
            if (cells == null || cells.Count == 0) return;
            AcousticField target = null;
            for (int i = 0; i < fields.Count && target == null; i++) if (!fields[i].Active) target = fields[i];
            if (target == null && fields.Count < MaxFields)
            {
                target = new AcousticField(width, height);
                fields.Add(target);
            }
            if (target == null)
            {
                target = fields[0];
                for (int i = 1; i < fields.Count; i++) if (fields[i].LastInjectTick < target.LastInjectTick) target = fields[i];
            }
            target.Inject(cells, fireballCells, minX, maxX, minZ, maxZ, currentTick, lifetimeTicks, handoffDelayTicks,
                handoffRatePerTick, airMassFactor, centerX, centerZ, fireballRadius, obstacle, courant, damping,
                unroofedDecayPerTick, windGain, maxPressure, maxRarefaction, maxWind);
        }

        public bool Tick(LocalAtmosphereEngine engine, int currentTick, float cutoffKPa, float[] pressureHandoff, out bool handedOffPressure)
        {
            handedOffPressure = false;
            bool changed = false;
            for (int i = 0; i < fields.Count; i++)
            {
                if (!fields[i].Active) continue;
                bool handed;
                if (fields[i].Tick(engine, currentTick, cutoffKPa, pressureHandoff, out handed)) changed = true;
                if (handed) handedOffPressure = true;
            }
            return changed;
        }
    }
}
