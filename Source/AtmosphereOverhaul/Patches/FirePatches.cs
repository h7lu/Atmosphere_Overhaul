using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{

        internal static class FireBehaviorTuning
    {

                public const float AirHeatMultiplier = 3f;

                public const float GroundHeatRatePerCall = 24f;

                public const float GroundHeatCapCelsius = 500f;

                public const float WindReferenceSpeed = 3f;

                public const float WindBiasGamma = 1.5f;

                public const float HumiditySpawnFailMax = 0.9f;

                public const float HumidityGrowthPenalty = 0.7f;

                public const float OxygenExtinctionKPa = 13f;
                public const float OxygenReferenceKPa = 21.3f;
                public const float OxygenMaxFactor = 3f;
                public const float OxygenMaxIgnitionBoost = 2f;
                public const float OxygenUsePerSize = 2.7f;
                public const float LowOxygenExtinguish = 20f;
    }

        internal static class FireOxygen
    {
        public static float Factor(Map map, IntVec3 cell, out float oxygenKPa)
        {
            oxygenKPa = -1f;
            AtmosphereMapComponent atmosphere = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            if (atmosphere == null || !cell.InBounds(map)) return 1f;
            if (!atmosphere.TryGetStaticPressurePascals(cell, out float pascals)) return 1f;
            if (!AtmosphereInterface.TryGetOxygenPercent(map, cell, out byte percent)) return 1f;

            const float vacuum = 0f;
            oxygenKPa = pascals * percent * 0.01f * (1f - vacuum) * 0.001f;
            float g = (oxygenKPa - FireBehaviorTuning.OxygenExtinctionKPa)
                / (FireBehaviorTuning.OxygenReferenceKPa - FireBehaviorTuning.OxygenExtinctionKPa);
            return Mathf.Min(g, FireBehaviorTuning.OxygenMaxFactor);
        }
    }

    [HarmonyPatch(typeof(Fire), "DoComplexCalcs")]
    public static class Fire_DoComplexCalcs_Patch
    {
        private static readonly MethodInfo VanillaPushHeat = AccessTools.Method(typeof(GenTemperature), "PushHeat", new[] { typeof(IntVec3), typeof(Map), typeof(float) });
        private static readonly MethodInfo LocalAirHeat = AccessTools.Method(typeof(Fire_DoComplexCalcs_Patch), nameof(ApplyLocalAirHeat));

        public static void Prefix(Fire __instance, out float __state)
        {
            __state = __instance.fireSize;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(VanillaPushHeat))
                {
                    yield return new CodeInstruction(OpCodes.Call, LocalAirHeat);
                    continue;
                }

                yield return instruction;
            }
        }

        private static bool ApplyLocalAirHeat(IntVec3 cell, Map map, float deltaCelsius)
        {
            if (map == null)
            {
                return false;
            }

            return AtmosphereInterface.AddTemperatureDelta(map, cell, deltaCelsius * FireBehaviorTuning.AirHeatMultiplier);
        }

        public static void Postfix(Fire __instance, float __state)
        {

            if (!__instance.Spawned || __instance.Destroyed)
            {
                return;
            }

            Map map = __instance.Map;
            if (map == null)
            {
                return;
            }
            IntVec3 pos = __instance.Position;

            float oxygen = FireOxygen.Factor(map, pos, out _);
            float postSize = __instance.fireSize;
            float increment = postSize - __state;
            if (increment > 0f)
            {
                float scale = Mathf.Clamp(oxygen, 0f, FireBehaviorTuning.OxygenMaxFactor);
                if (AtmosphereInterface.TryGetRelativeHumidity(map, pos, out float rh))
                    scale *= Mathf.Max(0f, 1f - FireBehaviorTuning.HumidityGrowthPenalty * Mathf.Clamp01(rh));
                float adjusted = Mathf.Min(1.75f, __state + increment * scale);
                if (adjusted < Fire.MinFireSize) adjusted = Fire.MinFireSize;
                __instance.fireSize = adjusted;
            }
            if (oxygen < 0f)
            {

                __instance.TakeDamage(new DamageInfo(DamageDefOf.Extinguish,
                    FireBehaviorTuning.LowOxygenExtinguish * Mathf.Clamp01(-oxygen * 1.5f)));
                if (!__instance.Spawned || __instance.Destroyed) return;
            }
            else
            {

                float use = FireBehaviorTuning.OxygenUsePerSize * __instance.fireSize * oxygen;
                if (use > 0f) AtmosphereInterface.AddOxygenPercentDelta(map, pos, -use);
            }

            if (AtmosphereInterface.TryGetGroundTemperature(map, pos, out float groundC))
            {
                if (groundC < FireBehaviorTuning.GroundHeatCapCelsius)
                {
                    float headroom = FireBehaviorTuning.GroundHeatCapCelsius - groundC;
                    float gain = FireBehaviorTuning.GroundHeatRatePerCall
                               * __instance.fireSize
                               * (headroom / FireBehaviorTuning.GroundHeatCapCelsius);
                    if (gain > 0f)
                    {
                        AtmosphereInterface.AddGroundTemperatureDelta(map, pos, gain);
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(FireUtility), nameof(FireUtility.TryStartFireIn))]
    public static class FireUtility_TryStartFireIn_Patch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(IntVec3 c, Map map, ref bool __result)
        {
            if (map == null || !c.InBounds(map))
            {
                return true;
            }
            if (AtmosphereInterface.TryGetRelativeHumidity(map, c, out float rh))
            {
                float h = Mathf.Clamp01(rh);
                float failProb = FireBehaviorTuning.HumiditySpawnFailMax * h * h;
                if (failProb > 0f && Rand.Value < failProb)
                {
                    __result = false;
                    return false;
                }
            }

            float oxygen = FireOxygen.Factor(map, c, out _);
            if (oxygen <= 0f || (oxygen < 1f && Rand.Value >= oxygen))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Fire), "TrySpread")]
    public static class Fire_TrySpread_Patch
    {

        [System.ThreadStatic]
        private static float[] scratchWeights;

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Fire __instance)
        {
            Map map = __instance.Map;
            if (map == null)
            {
                return false;
            }
            IntVec3 origin = __instance.Position;

            Vector2 wind = Vector2.zero;
            AtmosphereInterface.TryGetWind(map, origin, out wind);
            float windMag = wind.magnitude;

            bool nearSpread = Rand.Chance(0.8f);
            int rangeStart, rangeEndInclusive;
            if (nearSpread)
            {
                rangeStart = 1;
                rangeEndInclusive = 8;
            }
            else
            {
                rangeStart = 10;
                rangeEndInclusive = 20;
            }
            int count = rangeEndInclusive - rangeStart + 1;

            if (scratchWeights == null || scratchWeights.Length < count)
            {
                scratchWeights = new float[count];
            }

            IntVec3[] pattern = GenRadial.ManualRadialPattern;
            float speedFactor = (windMag > 0f)
                ? Mathf.Clamp01(windMag / FireBehaviorTuning.WindReferenceSpeed)
                : 0f;
            float totalWeight = 0f;
            for (int i = 0; i < count; i++)
            {
                IntVec3 ofs = pattern[rangeStart + i];
                float w = ComputeWindWeight(ofs, wind, windMag, speedFactor);
                scratchWeights[i] = w;
                totalWeight += w;
            }
            if (totalWeight <= 0f)
            {
                return false;
            }

            float r = Rand.Value * totalWeight;
            int chosenIndex = count - 1;
            for (int i = 0; i < count; i++)
            {
                r -= scratchWeights[i];
                if (r <= 0f)
                {
                    chosenIndex = i;
                    break;
                }
            }
            IntVec3 target = origin + pattern[rangeStart + chosenIndex];

            float boost = target.InBounds(map)
                ? Mathf.Clamp(FireOxygen.Factor(map, target, out _), 1f, FireBehaviorTuning.OxygenMaxIgnitionBoost) : 1f;
            if (!target.InBounds(map) || !Rand.Chance(FireUtility.ChanceToStartFireIn(target, map) * boost))
            {
                return false;
            }

            if (nearSpread)
            {
                FireUtility.TryStartFireIn(target, map, 0.1f, __instance.instigator);
            }
            else
            {
                CellRect startRect = CellRect.SingleCell(origin);
                CellRect endRect = CellRect.SingleCell(target);
                if (GenSight.LineOfSight(origin, target, map, startRect, endRect))
                {
                    Spark spark = (Spark)GenSpawn.Spawn(ThingDefOf.Spark, origin, map);
                    spark.Launch(__instance, target, target, ProjectileHitFlags.All);
                }
            }
            return false;
        }

        private static float ComputeWindWeight(IntVec3 offset, Vector2 wind, float windMag, float speedFactor)
        {

            if (windMag < 0.001f || speedFactor <= 0f)
            {
                return 1f;
            }
            float dx = offset.x;
            float dz = offset.z;
            float dMag = Mathf.Sqrt(dx * dx + dz * dz);
            if (dMag < 0.001f)
            {
                return 1f;
            }
            float alignment = (dx * wind.x + dz * wind.y) / (dMag * windMag);
            float w = 1f + FireBehaviorTuning.WindBiasGamma * alignment * speedFactor;
            return w > 0f ? w : 0f;
        }
    }
}
