using System;
using System.Collections.Generic;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public static class GasRenderBudgetManager
    {
        private const int MaxBaseQuadCount = 6;
        private const int QuadBudget = 100000;

        private static readonly Dictionary<int, MapRenderBudgetState> StatesByMapId = new Dictionary<int, MapRenderBudgetState>();

        public static int BaseQuadCountForDensity(float density01)
        {
            if (density01 <= 0f)
            {
                return 0;
            }

            if (density01 <= 1f / 6f)
            {
                return 1;
            }

            if (density01 <= 2f / 6f)
            {
                return 2;
            }

            if (density01 <= 3f / 6f)
            {
                return 3;
            }

            if (density01 <= 4f / 6f)
            {
                return 4;
            }

            if (density01 <= 5f / 6f)
            {
                return 5;
            }

            return 6;
        }

        public static int ApplyRenderLevel(int baseQuadCount, int renderLevel)
        {
            int adjusted = baseQuadCount - renderLevel;
            return adjusted > 0 ? adjusted : 0;
        }

        public static int GetRenderVersion(Map map)
        {
            if (map == null) return 0;
            MapRenderBudgetState state;
            return StatesByMapId.TryGetValue(map.uniqueID, out state) ? state.Version : 0;
        }

        public static int UpdateContribution(Map map, string key, int[] histogram, out bool renderLevelChanged)
        {
            renderLevelChanged = false;
            if (map == null || string.IsNullOrEmpty(key))
            {
                return 0;
            }

            MapRenderBudgetState state = GetOrCreateState(map);
            int[] oldHistogram;
            if (state.Contributions.TryGetValue(key, out oldHistogram))
            {
                Accumulate(state.AggregateHistogram, oldHistogram, -1);
            }

            int[] storedHistogram = new int[MaxBaseQuadCount + 1];
            if (histogram != null)
            {
                int copyLength = histogram.Length < storedHistogram.Length ? histogram.Length : storedHistogram.Length;
                Array.Copy(histogram, storedHistogram, copyLength);
            }

            state.Contributions[key] = storedHistogram;
            Accumulate(state.AggregateHistogram, storedHistogram, 1);

            int previousLevel = state.RenderLevel;
            state.RenderLevel = ComputeRenderLevel(state.AggregateHistogram);
            if (state.RenderLevel != previousLevel)
            {
                state.Version++;
                renderLevelChanged = true;
            }
            return state.RenderLevel;
        }

        public static void ClearMap(Map map)
        {
            if (map == null)
            {
                return;
            }

            StatesByMapId.Remove(map.uniqueID);
        }

        private static MapRenderBudgetState GetOrCreateState(Map map)
        {
            MapRenderBudgetState state;
            if (!StatesByMapId.TryGetValue(map.uniqueID, out state))
            {
                state = new MapRenderBudgetState();
                StatesByMapId.Add(map.uniqueID, state);
            }

            return state;
        }

        private static void Accumulate(int[] target, int[] source, int sign)
        {
            for (int i = 1; i < target.Length && i < source.Length; i++)
            {
                target[i] += source[i] * sign;
                if (target[i] < 0)
                {
                    target[i] = 0;
                }
            }
        }

        private static int ComputeRenderLevel(int[] histogram)
        {
            for (int renderLevel = 0; renderLevel < MaxBaseQuadCount; renderLevel++)
            {
                long totalQuads = 0L;
                for (int baseQuadCount = 1; baseQuadCount <= MaxBaseQuadCount; baseQuadCount++)
                {
                    int adjustedQuads = ApplyRenderLevel(baseQuadCount, renderLevel);
                    if (adjustedQuads <= 0)
                    {
                        continue;
                    }

                    totalQuads += (long)histogram[baseQuadCount] * adjustedQuads;
                }

                if (totalQuads <= QuadBudget)
                {
                    return renderLevel;
                }
            }

            return MaxBaseQuadCount;
        }

        private sealed class MapRenderBudgetState
        {
            public readonly Dictionary<string, int[]> Contributions = new Dictionary<string, int[]>();
            public readonly int[] AggregateHistogram = new int[MaxBaseQuadCount + 1];
            public int RenderLevel;
            public int Version;
        }
    }
}
