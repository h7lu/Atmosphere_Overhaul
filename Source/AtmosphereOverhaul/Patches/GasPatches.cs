using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(GasGrid), nameof(GasGrid.Tick))]
    public static class GasGridTickPatch
    {
        private static readonly AccessTools.FieldRef<GasGrid, Map> MapField = AccessTools.FieldRefAccess<GasGrid, Map>("map");

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(GasGrid __instance)
        {
            Map map = MapField(__instance);
            if (map == null)
            {
                return true;
            }

            return map.GetComponent<AtmosphereMapComponent>() == null;
        }
    }
}
