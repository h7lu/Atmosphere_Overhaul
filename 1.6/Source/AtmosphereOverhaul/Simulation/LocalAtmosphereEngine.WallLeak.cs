using AtmosphereOverhaul.RimWorld;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
        public sealed class WallLeakPairs
        {
            public int Count;
            public int[] A, B;
            public float[] AirConductance, HeatConductance;
        }

                public WallLeakPairs WallLeak;

                public const float WallLeakAirPerTick = 8e-5f;
                public const float WallLeakHeatPerTick = 1.7e-4f;
        private const float WallLeakMaxFractionPerStep = 0.25f;

        private float[] wallLeakVolume;
        private bool wallLeakAny;

        private void AddWallLeakSources(LocalAtmosphereSettings settings)
        {
            if (!wallLeakAny || wallLeakVolume == null) return;
            float denominator = settings.TimeStep * settings.PressureAccelerationScale;
            for (int i = 0; i < Size; i++)
            {
                float v = wallLeakVolume[i];
                if (v == 0f) continue;
                if (denominator > 0f && ObstacleMask[i] > 0f) externalDivergence[i] += v / denominator / ObstacleMask[i];
                wallLeakVolume[i] = 0f;
            }
            wallLeakAny = false;
        }

        public void ApplyWallLeakage(int elapsedTicks) => ApplyWallLeakage(elapsedTicks, WallLeak);

        internal void ApplyWallLeakage(int elapsedTicks, WallLeakPairs pairs)
        {
            if (pairs == null || pairs.Count == 0 || elapsedTicks <= 0) return;
            float[] t = Temperature.Read, vapor = Moisture.Read, stored = StoredPressurePa;
            float heatStep = WallLeakHeatPerTick * elapsedTicks;
            float airStep = WallLeakAirPerTick * elapsedTicks;
            bool air = compressibleActive && stored != null;
            float standard = AtmosphereColorUtility.StandardPressurePascals;
            for (int n = 0; n < pairs.Count; n++)
            {
                int a = pairs.A[n], b = pairs.B[n];
                if (ObstacleMask[a] <= 0f || ObstacleMask[b] <= 0f) continue;

                float gh = pairs.HeatConductance[n];
                if (gh > 0f)
                {
                    float k = Mathf.Min(WallLeakMaxFractionPerStep, gh * heatStep);
                    float dt = (t[b] - t[a]) * k;
                    if (dt != 0f)
                    {
                        if (compressibleActive && RoofMask[a] > 0.5f) NoteThermalExpansion(a, dt);
                        if (compressibleActive && RoofMask[b] > 0.5f) NoteThermalExpansion(b, -dt);
                        t[a] += dt; t[b] -= dt;
                    }
                }

                float ga = pairs.AirConductance[n];
                if (!air || ga <= 0f) continue;
                float flow = Mathf.Min(WallLeakMaxFractionPerStep, ga * airStep) * (stored[a] - stored[b]);
                if (flow == 0f) continue;
                if (wallLeakVolume == null || wallLeakVolume.Length != Size) wallLeakVolume = new float[Size];
                wallLeakVolume[a] -= flow / standard;
                wallLeakVolume[b] += flow / standard;
                wallLeakAny = true;
                int from = flow > 0f ? a : b, to = flow > 0f ? b : a;
                float share = Mathf.Min(1f, Mathf.Abs(flow) / standard);
                float carried = vapor[from] * share;
                vapor[from] -= carried; vapor[to] += carried;
                int dOxygen = Oxygen.Read[from] - Oxygen.Read[to];
                if (dOxygen != 0)
                {
                    AddOxygenPercent(to, dOxygen * share);
                }
            }
        }
    }
}
