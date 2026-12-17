using AtmosphereOverhaul.RimWorld.Global;
using HarmonyLib;
using Verse.Profile;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(MemoryUtility), nameof(MemoryUtility.ClearAllMapsAndWorld))]
    public static class GlobalClimateShutdownPatch
    {
        public static void Prefix()
        {
            GlobalAtmosphereWorldComponent.ReleaseWorkers();

            AtmosphereComponentCache.Clear();
            AtmosphereOverhaul.Plants.SoilWaterMapComponent.ClearAll();
            AtmosphereOverhaul.Pawns.DrinkSpots.ClearAll();
            WindWalkCostPatch.ClearCache();
            WindRouteRequestPatch.ClearCache();
            AtmosphereOverhaul.RimWorld.WindPathCosts.ReleaseAll();
        }
    }
}
