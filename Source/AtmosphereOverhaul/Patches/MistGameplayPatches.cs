using System.Reflection;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(ShotReport), nameof(ShotReport.HitReportFor))]
    public static class ShotReportHitReportForMistPatch
    {
        private static readonly FieldInfo FactorFromCoveringGasField = AccessTools.Field(typeof(ShotReport), "factorFromCoveringGas");

        public static void Postfix(Thing caster, Verb verb, LocalTargetInfo target, ref ShotReport __result)
        {
            if (caster == null || caster.Map == null || FactorFromCoveringGasField == null)
            {
                return;
            }

            AtmosphereMapComponent component = caster.Map.GetComponent<AtmosphereMapComponent>();
            if (component == null)
            {
                return;
            }

            float mistFactor = component.GetMistObscuranceFactor(__result.ShootLine);
            float gasFactor = component.GetGasObscuranceFactor(__result.ShootLine);
            float atmosphereFactor = Mathf.Min(mistFactor, gasFactor);
            if (atmosphereFactor >= 0.999f)
            {
                return;
            }

            float currentFactor = (float)FactorFromCoveringGasField.GetValue(__result);
            float combinedFactor = Mathf.Min(currentFactor, atmosphereFactor);
            FactorFromCoveringGasField.SetValueDirect(__makeref(__result), combinedFactor);
        }
    }
}
