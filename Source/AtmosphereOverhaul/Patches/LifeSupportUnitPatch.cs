using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(Building_LifeSupportUnit), nameof(Building_LifeSupportUnit.TickRare))]
    internal static class Building_LifeSupportUnit_TickRare_Patch
    {
        private const float TargetCelsius = 20f;
        private const float EnergyPerSecond = 30f;
        private const float IntervalToPerSecond = 250f / 60f;
        private const float AirPerSecondPerHundredCells = 0.05f;
        private const float TargetPa = 95000f;
        private const float StandardPa = 101325f;
        private const float CellColumnMetres = 5f;
        private const int MaxSamples = 100;

        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Building_LifeSupportUnit __instance)
        {
            Building_LifeSupportUnit unit = __instance;
            if (!unit.Spawned) return true;
            Map map = unit.Map;
            AtmosphereMapComponent component = map != null ? AtmosphereComponentCache.Get(map) : null;
            if (component == null || component.Engine == null) return true;

            Room room = unit.GetRoom();
            if (room == null || room.CellCount <= 0) return false;

            float ambient = unit.AmbientTemperature;
            float efficiency = ambient < TargetCelsius ? 1f : (ambient > 120f ? 0f : Mathf.InverseLerp(120f, TargetCelsius, ambient));
            float perCell = GenTemperature.ControlTemperatureTempChange(unit.Position, map, EnergyPerSecond * efficiency * IntervalToPerSecond, TargetCelsius);
            if (!Mathf.Approximately(perCell, 0f)) component.PushHeat(unit.Position, perCell * room.CellCount);

            if (map.Biome != null && map.Biome.inVacuum && !room.ExposedToSpace) DeliverAir(unit, room, map);
            return false;
        }

        private static void DeliverAir(Building_LifeSupportUnit unit, Room room, Map map)
        {
            int count = room.CellCount;
            int step = Mathf.Max(1, count / MaxSamples);
            double sum = 0; int n = 0, k = 0;
            foreach (IntVec3 c in room.Cells)
            {
                if (k++ % step != 0) continue;
                if (AtmosphereInterface.TryGetPressurePascals(map, c, out float pa)) { sum += pa; n++; }
            }
            if (n == 0) return;
            float meanPa = (float)(sum / n);
            float neededM3 = (TargetPa - meanPa) / StandardPa * count * CellColumnMetres;
            if (neededM3 <= 0.01f) return;
            float m3 = Mathf.Min(neededM3, 100f * AirPerSecondPerHundredCells * IntervalToPerSecond * CellColumnMetres);
            float kPa = Mathf.Max(1f, meanPa / 1000f);
            float cellVolumes = m3 * (StandardPa / 1000f) / kPa / CellColumnMetres;
            if (!AtmosphereInterface.TryGetTemperature(map, unit.Position, out float celsius)) celsius = TargetCelsius;
            AtmosphereInterface.AddVolumeSourceAtTemperature(map, unit.Position, cellVolumes, 21f, Mathf.Clamp(celsius, 15f, 25f));
        }
    }
}
