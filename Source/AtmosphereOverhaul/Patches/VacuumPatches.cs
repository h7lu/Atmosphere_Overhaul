using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace AtmosphereOverhaul.Patches
{

        [HarmonyPatch(typeof(MapTemperature), "get_OutdoorTemp")]
    internal static class MapTemperature_OutdoorTemp_VacuumPatch
    {
        internal static readonly AccessTools.FieldRef<MapTemperature, Map> MapField = AccessTools.FieldRefAccess<MapTemperature, Map>("map");

        private static void Postfix(MapTemperature __instance, ref float __result)
        {
            Map map = MapField(__instance);
            if (VacuumEnvironment.IsVacuumMap(map)) __result = VacuumEnvironment.AmbientFor(map);
        }
    }

    [HarmonyPatch(typeof(MapTemperature), "get_SeasonalTemp")]
    internal static class MapTemperature_SeasonalTemp_VacuumPatch
    {
        private static void Postfix(MapTemperature __instance, ref float __result)
        {
            if (VacuumEnvironment.IsVacuumMap(MapTemperature_OutdoorTemp_VacuumPatch.MapField(__instance))) __result = VacuumEnvironment.AmbientCelsius;
        }
    }

        [HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.GetCellExtraColor))]
    internal static class MapTemperature_GetCellExtraColor_VacuumPatch
    {
        private static void Postfix(MapTemperature __instance, int index, ref UnityEngine.Color __result)
        {
            Map map = MapTemperature_OutdoorTemp_VacuumPatch.MapField(__instance);
            if (!VacuumEnvironment.IsVacuumMap(map))
            {

                if (__result.a <= 0f) return;
                UnityEngine.Color smooth = AtmosphereColorUtility.SmoothTemperatureColor(map.cellIndices.IndexToCell(index).GetTemperature(map));
                smooth.a = __result.a;
                __result = smooth;
                return;
            }
            __result = AtmosphereColorUtility.OrbitTemperatureColor(map.cellIndices.IndexToCell(index).GetTemperature(map));
        }
    }

        [HarmonyPatch(typeof(Gravship), MethodType.Constructor, new[] { typeof(Building_GravEngine) })]
    internal static class Gravship_Constructor_AirPatch
    {
        internal static readonly ConditionalWeakTable<Gravship, AtmosphereMapComponent.ShipAir> Air =
            new ConditionalWeakTable<Gravship, AtmosphereMapComponent.ShipAir>();

        private static void Prefix(Building_GravEngine engine, out AtmosphereMapComponent.ShipAir __state)
        {
            __state = null;
            Map map = engine != null ? engine.Map : null;
            AtmosphereMapComponent component = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            if (component == null) return;
            engine.ForceSubstructureDirty();
            __state = component.MeasureShipAir(engine.ValidSubstructure);
        }

        private static void Postfix(Gravship __instance, AtmosphereMapComponent.ShipAir __state)
        {
            if (__state == null) return;
            Air.Remove(__instance);
            Air.Add(__instance, __state);
        }
    }

        [HarmonyPatch(typeof(GravshipPlacementUtility), nameof(GravshipPlacementUtility.PlaceGravshipInMap))]
    internal static class GravshipPlacement_AirPatch
    {
        private static void Postfix(Gravship gravship, IntVec3 root, Map map)
        {
            if (gravship == null || map == null) return;
            AtmosphereMapComponent component = map.GetComponent<AtmosphereMapComponent>();
            if (component == null) return;
            var cells = new List<IntVec3>();
            foreach (IntVec3 local in gravship.Foundations.Keys) cells.Add(root + local);
            AtmosphereMapComponent.ShipAir air;
            if (!Gravship_Constructor_AirPatch.Air.TryGetValue(gravship, out air)) air = null;
            component.SeedShipAir(cells, air);
        }
    }
}
