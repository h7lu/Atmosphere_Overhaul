using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(Thing), "get_AmbientTemperature")]
    internal static class Thing_AmbientTemperature_FeelsLikePatch
    {
        public static void Postfix(Thing __instance, ref float __result)
        {
            if (!(__instance is Pawn pawn) || !pawn.Spawned) return;
            Map map = pawn.Map;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null || component.Engine == null) return;
            if (FeelsLikeTemperature.TryGetFromAir(component, map.cellIndices.CellToIndex(pawn.Position), __result, FeelsLikeTemperature.HeatIndexScaleFor(pawn), out float feels))
                __result = feels;
        }
    }

        [HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.SafeTemperatureAtCell))]
    internal static class GenTemperature_SafeTemperatureAtCell_FeelsLikePatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(Pawn p, IntVec3 cell, Map map, ref bool __result)
        {
            if (!PatchPolicy.TemperatureGettersAsPostfix) return;
            if (PawnEnvironmentCell.TryFeelsLike(p, cell, map, out float feels)) __result = p.SafeTemperatureRange().Includes(feels);
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Pawn p, IntVec3 cell, Map map, ref bool __result)
        {
            if (PatchPolicy.TemperatureGettersAsPostfix) return true;
            if (!PawnEnvironmentCell.TryFeelsLike(p, cell, map, out float feels)) return true;
            __result = p.SafeTemperatureRange().Includes(feels);
            return false;
        }
    }

    [HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.ComfortableTemperatureAtCell))]
    internal static class GenTemperature_ComfortableTemperatureAtCell_FeelsLikePatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(Pawn p, IntVec3 cell, Map map, ref bool __result)
        {
            if (!PatchPolicy.TemperatureGettersAsPostfix) return;
            if (PawnEnvironmentCell.TryFeelsLike(p, cell, map, out float feels)) __result = p.ComfortableTemperatureRange().Includes(feels);
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Pawn p, IntVec3 cell, Map map, ref bool __result)
        {
            if (PatchPolicy.TemperatureGettersAsPostfix) return true;
            if (!PawnEnvironmentCell.TryFeelsLike(p, cell, map, out float feels)) return true;
            __result = p.ComfortableTemperatureRange().Includes(feels);
            return false;
        }
    }

    internal static class PawnEnvironmentCell
    {
        public static bool TryFeelsLike(Pawn pawn, IntVec3 cell, Map map, out float feels)
        {
            feels = 0f;
            if (map == null || !cell.InBounds(map)) return false;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null || component.Engine == null) return false;
            float air = GenTemperature.GetTemperatureForCell(cell, map);
            return FeelsLikeTemperature.TryGetFromAir(component, map.cellIndices.CellToIndex(cell), air, FeelsLikeTemperature.HeatIndexScaleFor(pawn), out feels);
        }
    }

        [HarmonyPatch(typeof(VacuumUtility), nameof(VacuumUtility.PawnVacuumTickInterval))]
    internal static class VacuumUtility_PawnVacuumTickInterval_Patch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Pawn pawn)
        {
            if (pawn == null || !pawn.Spawned) return true;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(pawn.Map);
            return component == null || component.Engine == null;
        }
    }
}
