using System.Collections.Generic;
using AtmosphereOverhaul.Simulation.Global;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{
        public static class GlobalGasMapCoupling
    {
        private const int CheckTicks = GlobalClimateConstants.TicksPerHour;
        private const int KeepTicks = 3 * GlobalClimateConstants.TicksPerHour;
        private const int LetterGapTicks = 3 * 60000;
        private static readonly Dictionary<long, int> lastLetter = new Dictionary<long, int>();

        private static readonly Dictionary<long, bool> weatherOn = new Dictionary<long, bool>();
        private static readonly Dictionary<GameConditionDef, FloatRange> vanillaDurations = new Dictionary<GameConditionDef, FloatRange>();
        private static HashSet<string> mutedConditions;

                public static void Tick(int tick, GlobalForecastReader reader)
        {
            if (tick % CheckTicks != 0 || reader?.PublishedFrame?.Weather == null || Find.Maps == null) return;
            GlobalWeatherSystems systems = reader.PublishedFrame.Weather;
            var defs = GlobalGasDef.All;
            foreach (Map map in Find.Maps)
            {
                if (map == null || !map.Tile.Valid || map.Biome != null && map.Biome.inVacuum) continue;
                if (Find.WorldGrid?.Surface == null || map.Tile.Layer != Find.WorldGrid.Surface) continue;
                for (int d = 0; d < defs.Count; d++)
                {
                    GlobalGasDef def = defs[d];
                    float q = systems.GasAt(def.tracerIndex, map.Tile.tileId);
                    for (int e = 0; e < def.mapConditions.Count; e++)
                    {
                        GlobalGasMapEffect effect = def.mapConditions[e];
                        GameConditionDef condition = DefDatabase<GameConditionDef>.GetNamedSilentFail(effect.condition);
                        if (condition == null) continue;
                        float density = Density(def, q, Threshold(def, effect));
                        FloatRange hours = effect.episodeHours.max > 0f ? effect.episodeHours : VanillaHours(condition);
                        StepCondition(map, condition, density, hours);
                    }
                    StepWeather(map, def, d, q);
                }
            }
        }

        private static float Density(GlobalGasDef def, float q, float threshold)
            => q < def.displayFloor || threshold <= 0f ? 0f : Mathf.Clamp01(q / threshold);

        private static float EpisodeLength(FloatRange hours, float density) => Mathf.Max(1f, Mathf.Lerp(hours.min, hours.max, density));

        private static bool ShouldStart(float density, float length)
        {
            if (density <= 0f) return false;
            if (density >= 1f) return true;
            return Rand.Chance(Mathf.Min(1f, density / (length * (1f - density))));
        }

        private static void StepCondition(Map map, GameConditionDef def, float density, FloatRange hours)
        {
            GameCondition active = map.gameConditionManager.GetActiveCondition(def);
            float length = EpisodeLength(hours, density);
            if (active != null)
            {

                if (active.quest != null || active.conditionCauser != null || active.psychicRitualDef != null || active.Permanent) return;
                bool end = density <= 0f || (density < 1f && Rand.Chance(1f / length));
                if (end) active.TicksLeft = 1;
                else if (active.TicksLeft < KeepTicks) active.TicksLeft = KeepTicks;
                return;
            }
            if (ShouldStart(density, length)) Start(map, def);
        }

        private static void StepWeather(Map map, GlobalGasDef def, int defIndex, float q)
        {
            WeatherDef weather = GasWeather(def);
            if (weather == null) return;
            long key = ((long)map.uniqueID << 32) | (uint)defIndex;
            float density = Density(def, q, def.weatherThreshold);
            float length = EpisodeLength(def.weatherEpisodeHours, density);
            bool on = weatherOn.TryGetValue(key, out bool known) ? known : map.weatherManager?.curWeather == weather;
            if (on) on = density > 0f && (density >= 1f || !Rand.Chance(1f / length));
            else on = ShouldStart(density, length);
            if (on) Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_DustSmogAsh, map);
            weatherOn[key] = on;
        }

        private static WeatherDef GasWeather(GlobalGasDef def)
        {
            if (def.mapWeather.NullOrEmpty()) return null;
            return DefDatabase<WeatherDef>.GetNamedSilentFail(def.mapWeather)
                ?? (def.mapWeatherFallback.NullOrEmpty() ? null : DefDatabase<WeatherDef>.GetNamedSilentFail(def.mapWeatherFallback));
        }

        private static FloatRange VanillaHours(GameConditionDef condition)
        {
            if (vanillaDurations.TryGetValue(condition, out FloatRange cached)) return cached;
            FloatRange hours = new FloatRange(12f, 48f);
            foreach (IncidentDef incident in DefDatabase<IncidentDef>.AllDefsListForReading)
                if (incident.gameCondition == condition && incident.durationDays.max > 0f)
                {
                    hours = new FloatRange(incident.durationDays.min * 24f, incident.durationDays.max * 24f);
                    break;
                }
            vanillaDurations[condition] = hours;
            return hours;
        }

        private static float Threshold(GlobalGasDef def, GlobalGasMapEffect effect)
        {
            if (effect.thresholdIfAlone <= 0f) return effect.threshold;
            foreach (GlobalGasMapEffect other in def.mapConditions)
                if (other != effect && DefDatabase<GameConditionDef>.GetNamedSilentFail(other.condition) != null) return effect.threshold;
            return effect.thresholdIfAlone;
        }

        private static void Start(Map map, GameConditionDef def)
        {
            GameCondition condition = GameConditionMaker.MakeCondition(def, KeepTicks);
            map.gameConditionManager.RegisterCondition(condition);
            Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_DustSmogAsh, map);
            long key = ((long)map.uniqueID << 32) | (uint)def.shortHash;
            int now = Find.TickManager.TicksGame;
            if (lastLetter.TryGetValue(key, out int last) && now - last < LetterGapTicks) return;
            lastLetter[key] = now;
            IncidentDef incident = DefDatabase<IncidentDef>.GetNamedSilentFail(def.defName);
            string label = incident != null && !incident.letterLabel.NullOrEmpty() ? incident.letterLabel : def.LabelCap.ToString();
            string text = incident != null && !incident.letterText.NullOrEmpty() ? incident.letterText : def.description;
            if (!text.NullOrEmpty())
                Find.LetterStack.ReceiveLetter(label, text, incident?.letterDef ?? LetterDefOf.NegativeEvent, new LookTargets(map.Parent));
        }

                public static bool WeatherFor(Map map, WeatherDef current, float rainMm, out WeatherDef weather)
        {
            weather = null;
            if (rainMm >= Patches.GlobalMapWeather.DrizzleMm || map == null) return false;
            var defs = GlobalGasDef.All;
            for (int d = 0; d < defs.Count; d++)
            {
                WeatherDef w = GasWeather(defs[d]);
                if (w == null) continue;
                long key = ((long)map.uniqueID << 32) | (uint)d;
                if (weatherOn.TryGetValue(key, out bool on) && on) { weather = w; return true; }
            }
            return false;
        }

                public static bool IsGasCondition(string defName)
        {
            if (mutedConditions == null)
            {
                mutedConditions = new HashSet<string>();
                foreach (GlobalGasDef def in GlobalGasDef.All)
                    foreach (GlobalGasMapEffect effect in def.mapConditions)
                        if (!effect.condition.NullOrEmpty()) mutedConditions.Add(effect.condition);
            }
            return mutedConditions.Contains(defName);
        }
    }

    [HarmonyPatch(typeof(IncidentWorker), nameof(IncidentWorker.CanFireNow))]
    internal static class IncidentWorker_CanFireNow_GlobalGasPatch
    {
        private static void Postfix(IncidentWorker __instance, ref bool __result)
        {
            if (!__result || __instance?.def == null || !GlobalAtmosphereWorldComponent.FrameDrivesOutdoorTemperature) return;
            string condition = __instance.def.gameCondition?.defName ?? __instance.def.defName;
            if (GlobalGasMapCoupling.IsGasCondition(condition)) __result = false;
        }
    }
}
