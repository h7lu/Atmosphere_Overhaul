using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation.Global;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        public static class GlobalMapWeather
    {
        public const float DrizzleMm = 0.1f, RainMm = 1f, StormMm = 8f, HardSnowMm = 1.5f;
        public const float LeaveFactor = 0.7f;

        public static bool Enabled => AtmosphereOverhaulMod.Settings == null || AtmosphereOverhaulMod.Settings.globalDrivesMapWeather;

        private static WeatherDef fog, foggyRain, rain, storm, snowGentle, snowHard;

        private static void Resolve()
        {
            if (rain != null) return;
            fog = DefDatabase<WeatherDef>.GetNamedSilentFail("Fog");
            foggyRain = DefDatabase<WeatherDef>.GetNamedSilentFail("FoggyRain");
            rain = DefDatabase<WeatherDef>.GetNamedSilentFail("Rain") ?? WeatherDefOf.Clear;
            storm = DefDatabase<WeatherDef>.GetNamedSilentFail("RainyThunderstorm") ?? rain;
            snowGentle = DefDatabase<WeatherDef>.GetNamedSilentFail("SnowGentle") ?? rain;
            snowHard = DefDatabase<WeatherDef>.GetNamedSilentFail("SnowHard") ?? snowGentle;
            fog = fog ?? WeatherDefOf.Clear;
            foggyRain = foggyRain ?? rain;
        }

                public static bool TryGetPrecipitation(Map map, out float mmPerHour, out float celsius, out float rh01)
        {
            mmPerHour = 0f;
            celsius = 0f;
            rh01 = 0f;
            if (map == null || map.Biome != null && map.Biome.inVacuum) return false;
            if (!GlobalAtmosphereInterface.TryGetSample(map, out GlobalAtmosphereSample sample)) return false;
            mmPerHour = GlobalPrecipitationUtility.MillimetersPerHour(sample.PrecipitationChance01);
            celsius = sample.LowerTemperatureCelsius;
            rh01 = Mathf.Clamp01(sample.LowerHumidity01);
            return true;
        }

                public static float RainMmPerHour(Map map)
        {
            if (map == null) return 0f;
            if (TryGetPrecipitation(map, out float mm, out float c, out _))
                return c > 0f && !RainPrevented(map) ? mm : 0f;
            if (map.weatherManager == null) return 0f;
            if (map.weatherManager.SnowRate > 0.01f || map.mapTemperature.OutdoorTemp <= 0f) return 0f;
            return map.weatherManager.RainRate * 6f;
        }

        private static bool RainPrevented(Map map)
        {
            var conditions = map.gameConditionManager.ActiveConditions;
            for (int i = 0; i < conditions.Count; i++)
                if (conditions[i].def.preventRain) return true;
            return false;
        }

        private static int Level(WeatherDef w)
        {
            if (w == null) return 0;
            if (w == storm) return 3;
            if (w == rain || w == snowHard) return 2;
            if (w == foggyRain || w == snowGentle) return 1;
            if (w.snowRate > 0f) return w.snowRate >= 0.8f ? 2 : 1;
            if (w.rainRate > 0f)
            {
                if (w.isBad || w.rainRate >= 1.5f) return 3;
                return w.rainRate >= 0.6f ? 2 : 1;
            }
            return 0;
        }

        private static float Threshold(int level, bool snow)
        {
            if (snow) return level >= 2 ? HardSnowMm : DrizzleMm;
            return level >= 3 ? StormMm : level == 2 ? RainMm : DrizzleMm;
        }

        public static WeatherDef Choose(WeatherDef current, float mm, float celsius, float rh01, bool rainPrevented)
        {
            return Choose(current, mm, celsius, rh01, rainPrevented, null);
        }

        public static WeatherDef Choose(WeatherDef current, float mm, float celsius, float rh01, bool rainPrevented, BiomeDef biome)
        {
            Resolve();
            bool snow = celsius < 0f;
            int maxLevel = snow ? 2 : 3;
            int raw = 0;
            for (int l = maxLevel; l >= 1; l--)
                if (mm >= Threshold(l, snow)) { raw = l; break; }
            int cur = Mathf.Min(Level(current), maxLevel);
            int level = raw;
            if (raw < cur && mm >= LeaveFactor * Threshold(cur, snow)) level = cur;
            if (rainPrevented) level = 0;
            WeatherDef preferred;
            switch (level)
            {
                case 3: preferred = storm; break;
                case 2: preferred = snow ? snowHard : rain; break;
                case 1: preferred = snow ? snowGentle : foggyRain; break;
                default:
                    bool foggy = current == fog ? rh01 >= 0.93f : rh01 >= 0.97f;
                    preferred = foggy ? fog : WeatherDefOf.Clear;
                    break;
            }
            return SelectForBiome(biome, preferred, level, snow, celsius);
        }

        private static float BiomeCommonality(BiomeDef biome, WeatherDef weather)
        {
            if (biome == null || weather == null || biome.baseWeatherCommonalities == null) return 0f;
            for (int i = 0; i < biome.baseWeatherCommonalities.Count; i++)
            {
                WeatherCommonalityRecord rec = biome.baseWeatherCommonalities[i];
                if (rec != null && rec.weather == weather) return rec.commonality;
            }
            return 0f;
        }

        private static WeatherDef SelectForBiome(BiomeDef biome, WeatherDef preferred, int level, bool snow, float celsius)
        {
            if (biome == null || biome.baseWeatherCommonalities == null || biome.baseWeatherCommonalities.Count == 0)
                return preferred;
            if (BiomeCommonality(biome, preferred) > 0f) return preferred;

            if (level == 0)
            {
                if (preferred == WeatherDefOf.Clear) return preferred;
                WeatherDef bestFog = null;
                float bestCommonality = 0f;
                for (int i = 0; i < biome.baseWeatherCommonalities.Count; i++)
                {
                    WeatherCommonalityRecord rec = biome.baseWeatherCommonalities[i];
                    if (rec == null || rec.commonality <= 0f || rec.weather == null) continue;
                    WeatherDef w = rec.weather;
                    if (w.isBad || string.IsNullOrEmpty(w.defName) || w.defName.IndexOf("Fog", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (w.rainRate > 0f || w.snowRate > 0f || w.accuracyMultiplier >= 0.99f || !w.temperatureRange.Includes(celsius)) continue;
                    if (bestFog == null || rec.commonality > bestCommonality) { bestFog = w; bestCommonality = rec.commonality; }
                }
                return bestFog ?? WeatherDefOf.Clear;
            }

            if (level == 1 && !snow)
            {
                WeatherDef bestDrizzle = null;
                float bestRate = float.MaxValue;
                float bestCommonality = 0f;
                for (int i = 0; i < biome.baseWeatherCommonalities.Count; i++)
                {
                    WeatherCommonalityRecord rec = biome.baseWeatherCommonalities[i];
                    if (rec == null || rec.commonality <= 0f || rec.weather == null) continue;
                    WeatherDef w = rec.weather;
                    if (w.rainRate <= 0f || w.snowRate > 0f || !w.temperatureRange.Includes(celsius)) continue;
                    if (bestDrizzle == null || w.rainRate < bestRate - 0.001f
                        || (Mathf.Abs(w.rainRate - bestRate) <= 0.001f && rec.commonality > bestCommonality))
                    {
                        bestDrizzle = w;
                        bestRate = w.rainRate;
                        bestCommonality = rec.commonality;
                    }
                }
                return bestDrizzle ?? WeatherDefOf.Clear;
            }

            float targetRate = snow ? preferred.snowRate : preferred.rainRate;
            WeatherDef bestMatch = null;
            bool bestBad = false;
            float bestMetric = level == 3 ? -1f : float.MaxValue;
            float bestMatchCommonality = 0f;
            for (int i = 0; i < biome.baseWeatherCommonalities.Count; i++)
            {
                WeatherCommonalityRecord rec = biome.baseWeatherCommonalities[i];
                if (rec == null || rec.commonality <= 0f || rec.weather == null) continue;
                WeatherDef w = rec.weather;
                if (snow)
                {
                    if (w.snowRate <= 0f) continue;
                }
                else
                {
                    if (w.rainRate <= 0f || w.snowRate > 0f) continue;
                }
                if (!w.temperatureRange.Includes(celsius)) continue;

                if (level == 3)
                {
                    bool bad = w.isBad;
                    float rate = w.rainRate;
                    bool better = bestMatch == null
                        || (bad && !bestBad)
                        || (bad == bestBad && (rate > bestMetric + 0.001f
                            || (Mathf.Abs(rate - bestMetric) <= 0.001f && rec.commonality > bestMatchCommonality)));
                    if (better)
                    {
                        bestMatch = w;
                        bestBad = bad;
                        bestMetric = rate;
                        bestMatchCommonality = rec.commonality;
                    }
                }
                else
                {
                    float rate = snow ? w.snowRate : w.rainRate;
                    float diff = Mathf.Abs(rate - targetRate);
                    bool better = bestMatch == null
                        || diff < bestMetric - 0.001f
                        || (Mathf.Abs(diff - bestMetric) <= 0.001f && rec.commonality > bestMatchCommonality);
                    if (better)
                    {
                        bestMatch = w;
                        bestMetric = diff;
                        bestMatchCommonality = rec.commonality;
                    }
                }
            }
            if (bestMatch != null) return bestMatch;
            if (level == 3 && BiomeCommonality(biome, rain) > 0f) return rain;
            return preferred;
        }
    }

    [HarmonyPatch(typeof(WeatherDecider), nameof(WeatherDecider.WeatherDeciderTick))]
    internal static class WeatherDecider_GlobalWeatherPatch
    {

        private static readonly System.Collections.Generic.Dictionary<int, bool> driven =
            new System.Collections.Generic.Dictionary<int, bool>();

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(WeatherDecider __instance, Map ___map)
        {
            Map map = ___map;
            if (!GlobalMapWeather.Enabled || map?.weatherManager == null) return true;
            if (((Find.TickManager.TicksGame + map.uniqueID * 37) % 250) != 0)
                return !(driven.TryGetValue(map.uniqueID, out bool d) && d);
            bool have = GlobalMapWeather.TryGetPrecipitation(map, out float mm, out float celsius, out float rh);
            driven[map.uniqueID] = have;
            if (!have) return true;
            if (__instance.ForcedWeather != null) return true;
            WeatherManager wm = map.weatherManager;
            bool prevented = false;
            var conditions = map.gameConditionManager.ActiveConditions;
            for (int i = 0; i < conditions.Count; i++)
                if (conditions[i].def.preventRain) { prevented = true; break; }
            WeatherDef desired = GlobalMapWeather.Choose(wm.curWeather, mm, celsius, rh, prevented, map.Biome);

            if (!prevented && AtmosphereOverhaul.RimWorld.Global.GlobalGasMapCoupling.WeatherFor(map, wm.curWeather, mm, out WeatherDef gasWeather))
                desired = gasWeather;
            if (desired != null && desired != wm.curWeather && wm.curWeatherAge > 1000) wm.TransitionTo(desired);
            return false;
        }
    }
}
