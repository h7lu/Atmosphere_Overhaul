using HarmonyLib;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(Region), nameof(Region.DangerFor))]
    internal static class Region_DangerFor_NoTemperaturePatch
    {
        public static void Postfix(ref Danger __result)
        {
            __result = Danger.None;
        }
    }
}
