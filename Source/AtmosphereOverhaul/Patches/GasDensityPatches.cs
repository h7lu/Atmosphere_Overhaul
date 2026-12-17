using AtmosphereOverhaul.Gases;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(HediffComp_SeverityFromGas), nameof(HediffComp_SeverityFromGas.CompPostTick))]
    public static class HediffCompSeverityFromGasRotStinkPatch
    {
        private static float? contrast;

        private static float Contrast
        {
            get
            {
                if (!contrast.HasValue)
                {
                    AtmosphereGasDef def = DefDatabase<AtmosphereGasDef>.GetNamedSilentFail("AO_RotStink");
                    contrast = def != null ? def.densityContrast : 0f;
                }
                return contrast.Value;
            }
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(HediffComp_SeverityFromGas __instance, ref float severityAdjustment)
        {
            HediffCompProperties_SeverityFromGas props = __instance.Props;
            if (props.gasType != GasType.RotStink || Contrast <= 0f) return true;
            Pawn pawn = __instance.parent.pawn;
            if (!pawn.Spawned || !pawn.IsHashIntervalTick(props.intervalTicks)) return false;
            if (pawn.Position.AnyGas(pawn.Map, props.gasType))
            {
                float density01 = pawn.Position.GasDensity(pawn.Map, props.gasType) / 255f;
                float num = props.severityGasDensityFactor * 0.5f * AtmosphereGasDef.DensityScale(density01, Contrast);
                if (props.exposureStatFactor != null) num *= 1f - pawn.GetStatValue(props.exposureStatFactor);
                severityAdjustment += num;
            }
            else severityAdjustment += props.severityNotExposed;
            return false;
        }
    }
}
