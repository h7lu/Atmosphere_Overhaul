using HarmonyLib;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.DBH
{
        public static class DbhHydroponics
    {
        public static void Patch(Harmony harmony)
        {
            System.Type plumbing = AccessTools.TypeByName("DubsBadHygiene.Patches.HarmonyPatches_Plumbing");
            var method = plumbing != null ? AccessTools.Method(plumbing, "PlantGrowerTickRare_Prefix") : null;
            if (method == null)
            {
                Log.Warning("[AtmosphereOverhaul] DBH hydroponics: PlantGrowerTickRare_Prefix not found; DBH's flat water use stays.");
                return;
            }
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(DbhHydroponics), nameof(Prefix)));
        }

        private static bool Prefix(Building_PlantGrower __0, ref bool __result)
        {
            __result = true;
            return false;
        }
    }
}
