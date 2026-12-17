using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(PlanetLayer), nameof(PlanetLayer.InitializeLayer))]
    public static class PlanetLayer_InitializeLayer_ForceFullSphere
    {
        private static readonly AccessTools.FieldRef<PlanetLayer, float> ViewAngleField =
            AccessTools.FieldRefAccess<PlanetLayer, float>("viewAngle");

        public static void Prefix(PlanetLayer __instance)
        {

            if (Scribe.mode != LoadSaveMode.Inactive)
            {
                return;
            }

            ViewAngleField(__instance) = 180f;
        }
    }
}
