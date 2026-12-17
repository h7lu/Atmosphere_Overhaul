using AtmosphereOverhaul.Simulation.Global;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(GenCelestial), nameof(GenCelestial.CelestialSunGlow), new[] { typeof(PlanetTile), typeof(int) })]
    public static class GenCelestialCelestialSunGlowPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(PlanetTile tile, int ticksAbs, ref float __result)
        {
            if (!PatchPolicy.SolarGettersAsPostfix) return;
            __result = GlobalSolarUtility.CelestialSunGlow(tile, GlobalSolarUtility.ClimateTickFromVanillaAbsTick(ticksAbs));
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(PlanetTile tile, int ticksAbs, ref float __result)
        {
            if (PatchPolicy.SolarGettersAsPostfix) return true;
            long climateTick = GlobalSolarUtility.ClimateTickFromVanillaAbsTick(ticksAbs);
            __result = GlobalSolarUtility.CelestialSunGlow(tile, climateTick);
            return false;
        }
    }

    [HarmonyPatch(typeof(GenCelestial), nameof(GenCelestial.CurSunPositionInWorldSpace))]
    public static class GenCelestialCurSunPositionInWorldSpacePatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(ref Vector3 __result)
        {
            if (!PatchPolicy.SolarGettersAsPostfix) return;
            __result = GlobalSolarUtility.SunDirectionWorldSpace(GlobalSolarUtility.ClimateTickFromVanillaAbsTick(GenTicks.TicksAbs));
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(ref Vector3 __result)
        {
            if (PatchPolicy.SolarGettersAsPostfix) return true;
            long climateTick = GlobalSolarUtility.ClimateTickFromVanillaAbsTick(GenTicks.TicksAbs);
            __result = GlobalSolarUtility.SunDirectionWorldSpace(climateTick);
            return false;
        }
    }

    [HarmonyPatch(typeof(GenCelestial), nameof(GenCelestial.GetLightSourceInfo))]
    public static class GenCelestialGetLightSourceInfoPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(Map map, GenCelestial.LightType type, ref GenCelestial.LightInfo __result)
        {
            if (!PatchPolicy.SolarGettersAsPostfix) return;
            if (TryCompute(map, type, out GenCelestial.LightInfo info)) __result = info;
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Map map, GenCelestial.LightType type, ref GenCelestial.LightInfo __result)
        {
            if (PatchPolicy.SolarGettersAsPostfix) return true;
            if (!TryCompute(map, type, out GenCelestial.LightInfo info)) return true;
            __result = info;
            return false;
        }

        private static bool TryCompute(Map map, GenCelestial.LightType type, out GenCelestial.LightInfo __result)
        {
            __result = default(GenCelestial.LightInfo);
            if (map == null || !map.Tile.Valid)
            {
                return false;
            }

            long climateTick = GlobalSolarUtility.ClimateTickFromVanillaAbsTick(GenTicks.TicksAbs);
            GlobalSolarSample sample;
            if (!GlobalSolarUtility.TrySample(map.Tile, climateTick, out sample))
            {
                return false;
            }

            float intensity;
            bool sunLikeVector;
            switch (type)
            {
                case GenCelestial.LightType.Shadow:
                    sunLikeVector = sample.SolarSinElevation >= 0f;
                    intensity = GlobalSolarUtility.ShadowStrength(sample.SolarSinElevation);
                    break;
                case GenCelestial.LightType.LightingSun:
                    sunLikeVector = true;
                    intensity = GlobalSolarUtility.LightingSunIntensity(sample.SolarSinElevation);
                    break;
                case GenCelestial.LightType.LightingMoon:
                    sunLikeVector = false;
                    intensity = Mathf.Clamp01(1f - GlobalSolarUtility.CelestialSunGlow(sample.SolarSinElevation));
                    break;
                default:
                    return false;
            }

            __result = new GenCelestial.LightInfo
            {
                vector = LightVector(sample.LocalHour / 24f, sunLikeVector),
                intensity = intensity
            };
            return true;
        }

        private static Vector2 LightVector(float localDayProgress, bool sunLikeVector)
        {
            float t = localDayProgress;
            float verticalBase;
            float maxHorizontal = 15f;
            if (sunLikeVector)
            {
                verticalBase = -1.5f;
            }
            else
            {
                t = localDayProgress > 0.5f
                    ? Mathf.InverseLerp(0.5f, 1f, localDayProgress) * 0.5f
                    : 0.5f + Mathf.InverseLerp(0f, 0.5f, localDayProgress) * 0.5f;
                verticalBase = -0.9f;
            }

            float x = Mathf.LerpUnclamped(0f - maxHorizontal, maxHorizontal, t);
            float y = verticalBase - 2.5f * (x * x / 100f);
            return new Vector2(x, y);
        }
    }
}
