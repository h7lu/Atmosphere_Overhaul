using System.Collections.Generic;
using System.Linq;
using AtmosphereOverhaul.Pawns;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(GasUtility), nameof(GasUtility.IsAffectedByExposure))]
    internal static class GasUtility_IsAffectedByExposure_BreathingPatch
    {
        public static void Postfix(Pawn pawn, ref bool __result)
        {
            if (__result && BreathingGear.SupplyingNow(pawn)) __result = false;
        }
    }

        [HarmonyPatch(typeof(GasUtility), nameof(GasUtility.GetLungRotAffectedBodyParts))]
    internal static class GasUtility_GetLungRotAffectedBodyParts_BreathingPatch
    {
        public static void Postfix(Pawn pawn, ref IEnumerable<BodyPartRecord> __result)
        {
            if (BreathingGear.SupplyingNow(pawn)) __result = Enumerable.Empty<BodyPartRecord>();
        }
    }
}
