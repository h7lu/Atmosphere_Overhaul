using AtmosphereOverhaul.RimWorld.Global;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;

namespace AtmosphereOverhaul.Patches
{

    [HarmonyPatch(typeof(TileTemperaturesComp), nameof(TileTemperaturesComp.GetOutdoorTemp), new[] { typeof(PlanetTile) })]
    internal static class TileTemperaturesComp_GetOutdoorTemp_Patch
    {
        private static void Postfix(PlanetTile tile, ref float __result)
        {
            if (GlobalAtmosphereWorldComponent.TryGetFrameOutdoorTemperature(tile, out float celsius)) __result = celsius;
        }
    }

    [HarmonyPatch(typeof(IncidentWorker_HeatWave), "CanFireNowSub")]
    internal static class IncidentWorker_HeatWave_CanFireNowSub_Patch
    {
        private static void Postfix(ref bool __result)
        {
            if (__result && GlobalAtmosphereWorldComponent.FrameDrivesOutdoorTemperature) __result = false;
        }
    }

    [HarmonyPatch(typeof(IncidentWorker_ColdSnap), "CanFireNowSub")]
    internal static class IncidentWorker_ColdSnap_CanFireNowSub_Patch
    {
        private static void Postfix(ref bool __result)
        {
            if (__result && GlobalAtmosphereWorldComponent.FrameDrivesOutdoorTemperature) __result = false;
        }
    }
}
