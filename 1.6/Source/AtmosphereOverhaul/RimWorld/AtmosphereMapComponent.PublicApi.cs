using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{

    public sealed partial class AtmosphereMapComponent
    {

        private int lastStepPreparingTick = -1;

                private void RaiseStepPreparing(int currentTick)
        {
            int elapsed = lastStepPreparingTick < 0 ? 0 : Math.Max(0, currentTick - lastStepPreparingTick);
            lastStepPreparingTick = currentTick;
            AtmosphereInterface.RaiseStepPreparing(map, currentTick, elapsed);
        }

                private void RaiseStepApplied(int previousSynchronizedTick)
        {
            if (Scribe.mode != LoadSaveMode.Inactive) return;
            int tick = lastSynchronizedSimulationTick;
            int elapsed = previousSynchronizedTick < 0 ? 0 : Math.Max(0, tick - previousSynchronizedTick);
            AtmosphereInterface.RaiseStepApplied(map, tick, elapsed);
        }

        internal int ZeroContinuousSourcesWithPrefix(Thing owner, string prefix)
        {
            int n = 0;
            int currentTick = CurrentGameTick;
            lock (continuousSourcesLock)
            {
                foreach (ContinuousSource src in continuousSources.Values)
                {
                    if (src.Owner != owner || src.SourceKey == null || !src.SourceKey.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    FlushContinuousIntervalToQueues(src, currentTick);
                    src.RatesPerTick = default(AtmosphereSourceRates);
                    src.LastAppliedTick = currentTick;
                    src.PatchLastAppliedTick = currentTick;
                    n++;
                }
            }
            return n;
        }

        internal int RemoveContinuousSourcesWithPrefix(Thing owner, string prefix)
        {
            int currentTick = CurrentGameTick;
            lock (continuousSourcesLock)
            {
                List<int> ids = null;
                foreach (KeyValuePair<int, ContinuousSource> pair in continuousSources)
                {
                    ContinuousSource src = pair.Value;
                    if (src.Owner != owner || src.SourceKey == null || !src.SourceKey.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    FlushContinuousIntervalToQueues(src, currentTick);
                    (ids ?? (ids = new List<int>())).Add(pair.Key);
                }
                if (ids == null) return 0;
                for (int i = 0; i < ids.Count; i++) continuousSources.Remove(ids[i]);
                return ids.Count;
            }
        }

        internal int EnqueueTemperatureExternalDeltas(int[] indices, float[] deltas, int count)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || count <= 0) return 0;
            int n = 0;
            lock (incomingDeltasLock)
            {
                EnsureIncomingTemperatureDeltaBufferLocked(size);
                for (int k = 0; k < count; k++)
                {
                    int i = indices[k];
                    float d = deltas[k];
                    if ((uint)i >= (uint)size || d == 0f || float.IsNaN(d) || float.IsInfinity(d)) continue;
#if RW17
                    if (!CanAcceptRecoveryOffer(i)) continue;
#endif
                    incomingTemperatureDeltas[i] += d;
                    n++;
                }
            }
#if RW17
            if (recovery != null) return n; // Recovery excludes temporal patches.
#endif
            int tick = CurrentGameTick;
            for (int k = 0; k < count; k++)
                if ((uint)indices[k] < (uint)size && deltas[k] != 0f) temporalPatchManager.RecordImpulse(tick, indices[k], temperature: deltas[k]);
            return n;
        }

        internal int EnqueueMoistureExternalDeltas(int[] indices, float[] deltas, int count)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0 || count <= 0) return 0;
            int n = 0;
            lock (incomingDeltasLock)
            {
                EnsureBufferLocked(ref incomingMoistureDeltas, size);
                for (int k = 0; k < count; k++)
                {
                    int i = indices[k];
                    float d = deltas[k];
                    if ((uint)i >= (uint)size || d == 0f || float.IsNaN(d) || float.IsInfinity(d)) continue;
#if RW17
                    if (!CanAcceptRecoveryOffer(i)) continue;
#endif
                    incomingMoistureDeltas[i] += d;
                    n++;
                }
            }
#if RW17
            if (recovery != null) return n; // Recovery excludes temporal patches.
#endif
            int tick = CurrentGameTick;
            for (int k = 0; k < count; k++)
                if ((uint)indices[k] < (uint)size && deltas[k] != 0f) temporalPatchManager.RecordImpulse(tick, indices[k], moisture: deltas[k]);
            return n;
        }

        private sealed class ApiRegion
        {
            public int Id;
            public Thing Owner;
            public int[] Cells;
            public AtmosphereRegionSpec Spec;
        }

        private readonly List<ApiRegion> apiRegions = new List<ApiRegion>();
        private int nextApiRegionId = 1;
        private int[] regionMark;

        private int[] ToIndices(IEnumerable<IntVec3> cells)
        {
            var list = new List<int>();
            var seen = new HashSet<int>();
            foreach (IntVec3 c in cells)
            {
                if (!c.InBounds(map)) continue;
                int i = map.cellIndices.CellToIndex(c);
                if (seen.Add(i)) list.Add(i);
            }
            return list.ToArray();
        }

        private static bool ChangesMask(AtmosphereRegionSpec spec) { return spec.Isolated || spec.SealSky; }

        internal int RegisterRegion(Thing owner, IEnumerable<IntVec3> cells, AtmosphereRegionSpec spec)
        {
            if (owner == null || owner.Destroyed) return 0;
            var r = new ApiRegion { Id = nextApiRegionId++, Owner = owner, Cells = ToIndices(cells), Spec = spec };
            apiRegions.Add(r);
            if (ChangesMask(spec)) MarkCachedMapDataDirty();
            return r.Id;
        }

        internal bool UpdateRegion(int id, IEnumerable<IntVec3> cells, AtmosphereRegionSpec spec)
        {
            for (int k = 0; k < apiRegions.Count; k++)
            {
                ApiRegion r = apiRegions[k];
                if (r.Id != id) continue;
                bool maskBefore = ChangesMask(r.Spec);
                bool cellsChanged = cells != null;
                if (cellsChanged) r.Cells = ToIndices(cells);
                bool layoutChanged = r.Spec.Isolated != spec.Isolated || r.Spec.SealSky != spec.SealSky;
                r.Spec = spec;
                if (layoutChanged || ((maskBefore || ChangesMask(spec)) && cellsChanged)) MarkCachedMapDataDirty();
                return true;
            }
            return false;
        }

        internal bool UnregisterRegion(int id)
        {
            for (int k = 0; k < apiRegions.Count; k++)
            {
                if (apiRegions[k].Id != id) continue;
                if (ChangesMask(apiRegions[k].Spec)) MarkCachedMapDataDirty();
                apiRegions.RemoveAt(k);
                return true;
            }
            return false;
        }

        internal int UnregisterRegions(Thing owner)
        {
            int n = 0;
            for (int k = apiRegions.Count - 1; k >= 0; k--)
            {
                if (apiRegions[k].Owner != owner) continue;
                if (ChangesMask(apiRegions[k].Spec)) MarkCachedMapDataDirty();
                apiRegions.RemoveAt(k);
                n++;
            }
            return n;
        }

                private void PruneApiRegions()
        {
            for (int k = apiRegions.Count - 1; k >= 0; k--)
            {
                Thing o = apiRegions[k].Owner;
                if (o != null && !o.Destroyed && o.Spawned && o.Map == map) continue;
                if (ChangesMask(apiRegions[k].Spec)) MarkCachedMapDataDirty();
                apiRegions.RemoveAt(k);
            }
        }

                private void ApplyApiRegionMasksUnsafe()
        {
            if (apiRegions.Count == 0 || engine == null) return;
            int size = engine.Size, width = engine.Width;
            float[] fx = engine.FaceOpenX, fz = engine.FaceOpenZ, roof = engine.RoofMask;
            if (regionMark == null || regionMark.Length != size) regionMark = new int[size];
            for (int k = 0; k < apiRegions.Count; k++)
            {
                ApiRegion r = apiRegions[k];
                if (!r.Spec.Isolated && !r.Spec.SealSky) continue;
                int[] cells = r.Cells;
                for (int n = 0; n < cells.Length; n++) regionMark[cells[n]] = r.Id;
                for (int n = 0; n < cells.Length; n++)
                {
                    int i = cells[n];
                    if (r.Spec.SealSky && roof != null) roof[i] = 1f;
                    if (!r.Spec.Isolated) continue;
                    int x = i % width;

                    if (x < width - 1 && regionMark[i + 1] != r.Id) fx[i] = 0f;
                    if (x > 0 && regionMark[i - 1] != r.Id) fx[i - 1] = 0f;
                    if (i + width < size && regionMark[i + width] != r.Id) fz[i] = 0f;
                    if (i - width >= 0 && regionMark[i - width] != r.Id) fz[i - width] = 0f;
                }
                for (int n = 0; n < cells.Length; n++) regionMark[cells[n]] = 0;
            }
        }

                private bool ApplyApiRegionHoldsUnsafe()
        {
            if (apiRegions.Count == 0 || engine == null) return false;
            bool any = false;
            for (int k = 0; k < apiRegions.Count; k++)
            {
                ApiRegion r = apiRegions[k];
                AtmosphereRegionSpec s = r.Spec;
                if (float.IsNaN(s.TemperatureCelsius) && float.IsNaN(s.RelativeHumidity) && float.IsNaN(s.OxygenPercent)
                    && float.IsNaN(s.PressurePascals) && !s.HoldStill) continue;
                int[] cells = r.Cells;
                for (int n = 0; n < cells.Length; n++)
                    engine.HoldCell(cells[n], s.TemperatureCelsius, s.RelativeHumidity, s.OxygenPercent, s.PressurePascals, s.HoldStill, settings);
                any = true;
            }
            return any;
        }
    }
}
