using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{
        public static class WeatherRadarAccess
    {
        private const float RecheckSeconds = 1f;
        private static float lastCheck = -100f;
        private static bool cached;
        private static ThingDef radarDef;

        public static ThingDef RadarDef => radarDef ?? (radarDef = DefDatabase<ThingDef>.GetNamedSilentFail("AO_DopplerWeatherRadar"));

        public static bool Granted
        {
            get
            {
                if (!Simulation.Global.WeatherEngineChoice.UsesSimulator) return false;
                if (Prefs.DevMode) return true;
                float now = Time.realtimeSinceStartup;
                if (now - lastCheck < RecheckSeconds) return cached;
                lastCheck = now;
                cached = AnyWorkingRadar();
                return cached;
            }
        }

        private static float lastForecastCheck = -100f;
        private static bool forecastCached;

                public static bool ForecastGranted
        {
            get
            {
                if (!Simulation.Global.WeatherEngineChoice.UsesSimulator) return false;
                if (Prefs.DevMode) return true;
                float now = Time.realtimeSinceStartup;
                if (now - lastForecastCheck < RecheckSeconds) return forecastCached;
                lastForecastCheck = now;
                forecastCached = AnyLinkedRadar();
                return forecastCached;
            }
        }

        private static bool AnyLinkedRadar()
        {
            ThingDef def = RadarDef;
            if (def == null || Find.Maps == null) return false;
            foreach (Map map in Find.Maps)
                foreach (Building b in map.listerBuildings.AllBuildingsColonistOfDef(def))
                {
                    if (!Working(b)) continue;
                    CompAffectedByFacilities facilities = b.GetComp<CompAffectedByFacilities>();
                    if (facilities == null) continue;
                    foreach (Thing facility in facilities.LinkedFacilitiesListForReading)
                    {
                        if (facility == null || !facility.Spawned || facility.def.defName != "MultiAnalyzer") continue;
                        CompPowerTrader power = facility.TryGetComp<CompPowerTrader>();
                        if (power == null || power.PowerOn) return true;
                    }
                }
            return false;
        }

        private static bool AnyWorkingRadar()
        {
            ThingDef def = RadarDef;
            if (def == null || Find.Maps == null) return false;
            List<Map> maps = Find.Maps;
            for (int m = 0; m < maps.Count; m++)
            {
                foreach (Building b in maps[m].listerBuildings.AllBuildingsColonistOfDef(def))
                    if (Working(b)) return true;
            }
            return false;
        }

                public static bool Working(Building radar)
        {
            if (radar == null || !radar.Spawned) return false;
            CompPowerTrader power = radar.GetComp<CompPowerTrader>();
            if (power != null && !power.PowerOn) return false;
            CompBreakdownable breakdown = radar.GetComp<CompBreakdownable>();
            if (breakdown != null && breakdown.BrokenDown) return false;
            Map map = radar.Map;
            foreach (IntVec3 c in radar.OccupiedRect())
                if (c.InBounds(map) && c.Roofed(map)) return false;
            return true;
        }
    }
}
