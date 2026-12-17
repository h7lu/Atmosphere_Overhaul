using HarmonyLib;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(GasUtility), nameof(GasUtility.RotStinkToSpawnForCorpse))]
    internal static class GasUtility_RotStinkToSpawnForCorpse_Patch
    {
        public const float Factor = 0.8f;

        public static void Postfix(ref int __result)
        {
            if (__result > 0) __result = Mathf.Max(1, Mathf.CeilToInt(__result * Factor));
        }
    }
}
