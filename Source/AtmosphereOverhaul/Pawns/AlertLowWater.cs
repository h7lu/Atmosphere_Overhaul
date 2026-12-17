using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        public class Alert_LowWater : Alert
    {
        public const int UnitsThresholdPerColonist = 10;
        public const float UnitsPerPawnPerDay = 6f;

        public Alert_LowWater()
        {
            defaultLabel = "AO_LowWater".Translate();
            defaultPriority = AlertPriority.High;
        }

        public override TaggedString GetExplanation()
        {
            Map map = MapWithLowWater(out int units);
            if (map == null) return string.Empty;
            int pawns = map.mapPawns.FreeColonistsSpawnedCount + map.mapPawns.PrisonersOfColonyCount;
            float days = units / Mathf.Max(1f, pawns * UnitsPerPawnPerDay);
            return "AO_LowWaterDesc".Translate(units, pawns, days.ToString("0.#"));
        }

        public override AlertReport GetReport()
        {
            if (!HydrationUtility.Enabled || Find.TickManager.TicksGame < 150000) return false;
            return MapWithLowWater(out _) != null;
        }

        private static Map MapWithLowWater(out int units)
        {
            units = 0;
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null) return null;
            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                Map map = maps[i];
                if (!map.IsPlayerHome || !map.mapPawns.AnyColonistSpawned) continue;
                int count = 0;
                List<Thing> things = map.listerThings.ThingsOfDef(water);
                for (int k = 0; k < things.Count; k++)
                    if (!things[k].IsForbidden(Faction.OfPlayer)) count += things[k].stackCount;
                if (count < UnitsThresholdPerColonist * map.mapPawns.FreeColonistsSpawnedCount)
                {
                    units = count;
                    return map;
                }
            }
            return null;
        }
    }
}
