using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        internal static class WallLeakBuilder
    {
        public const float ReferenceHitPoints = 300f;
        public const int MaxWallCells = 3;
        public const float DoorAirFactor = 5f, DoorHeatFactor = 1.5f;
                public const float CommonDoorAirScale = 1.5f, AutoDoorAirScale = 0.8f;

        private static readonly List<int> A = new List<int>(), B = new List<int>();
        private static readonly List<float> Air = new List<float>(), Heat = new List<float>();

        public static LocalAtmosphereEngine.WallLeakPairs Build(Map map, LocalAtmosphereEngine engine, float[] projectedMask = null)
        {
            A.Clear(); B.Clear(); Air.Clear(); Heat.Clear();
            int w = engine.Width, h = engine.Height;
            float[] obstacle = projectedMask ?? engine.ObstacleMask;
            Building[] edifices = map.edificeGrid.InnerArray;
            for (int z = 1; z < h - 1; z++)
                for (int x = 1; x < w - 1; x++)
                {
                    int start = z * w + x;
                    if (obstacle[start] <= 0f) continue;
                    Walk(start, 1, 0, x, z, w, h, obstacle, edifices);
                    Walk(start, 0, 1, x, z, w, h, obstacle, edifices);
                }
            return new LocalAtmosphereEngine.WallLeakPairs
            {
                Count = A.Count, A = A.ToArray(), B = B.ToArray(),
                AirConductance = Air.ToArray(), HeatConductance = Heat.ToArray()
            };
        }

        private static void Walk(int start, int dx, int dz, int x, int z, int w, int h, float[] obstacle, Building[] edifices)
        {
            float airResistance = 0f, heatResistance = 0f;
            for (int k = 1; k <= MaxWallCells + 1; k++)
            {
                int cx = x + dx * k, cz = z + dz * k;
                if (cx <= 0 || cz <= 0 || cx >= w - 1 || cz >= h - 1) return;
                int c = cz * w + cx;
                if (obstacle[c] > 0f)
                {
                    if (k == 1) return;
                    float ga = airResistance > 0f && !float.IsInfinity(airResistance) ? 1f / airResistance : 0f;
                    float gh = heatResistance > 0f && !float.IsInfinity(heatResistance) ? 1f / heatResistance : 0f;
                    if (ga <= 0f && gh <= 0f) return;
                    A.Add(start); B.Add(c); Air.Add(ga); Heat.Add(gh);
                    return;
                }
                if (k > MaxWallCells) return;
                Building b = edifices[c];
                if (b == null || b.def == null || b.def.building == null || b.def.building.isNaturalRock) return;
                float hp = b.def.useHitPoints ? Mathf.Max(1f, b.HitPoints) : 10f * ReferenceHitPoints;
                BuildingAtmosphereExtension ext = BuildingAtmosphereExtension.For(b.def);
                bool door = b is Building_Door;
                float doorAir = !door ? 1f : DoorAirFactor * (b.GetComp<global::RimWorld.CompPowerTrader>() != null ? AutoDoorAirScale : CommonDoorAirScale);
                float airFactor = ext.airLeakFactor * doorAir;
                float heatFactor = ext.heatExchangeFactor * (door ? DoorHeatFactor : 1f);
                float r = hp / ReferenceHitPoints;
                airResistance = airFactor > 0f ? airResistance + r / airFactor : float.PositiveInfinity;
                heatResistance = heatFactor > 0f ? heatResistance + r / heatFactor : float.PositiveInfinity;
            }
        }
    }
}
