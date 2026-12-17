using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [StaticConstructorOnStartup]
    internal static class WorldClockPatchStartup
    {
        static WorldClockPatchStartup()
        {
            AtmosphereOverhaulMod.Harmony?.Patch(AccessTools.Method(typeof(DateReadout), nameof(DateReadout.DateOnGUI)),
                prefix: new HarmonyMethod(typeof(DateReadout_WorldClockPatch), "Prefix"),
                postfix: new HarmonyMethod(typeof(DateReadout_WorldClockPatch), "Postfix"));
        }
    }

    internal static class DateReadout_WorldClockPatch
    {
        private static List<string> hours24, hours12;
        private static int swappedIndex = -1;
        private static string swappedOriginal;
        private static List<string> swappedList;

        private static void Prefix()
        {
            swappedIndex = -1;
            if (!WorldRendererUtility.WorldSelected || Find.TickManager == null || Find.WorldGrid == null) return;
            if (hours24 == null)
            {
                hours24 = AccessTools.StaticFieldRefAccess<List<string>>(typeof(DateReadout), "fastHourStrings24h");
                hours12 = AccessTools.StaticFieldRefAccess<List<string>>(typeof(DateReadout), "fastHourStrings12h");
            }

            Vector2 location;
            if (Find.WorldSelector.SelectedTile.Valid) location = Find.WorldGrid.LongLatOf(Find.WorldSelector.SelectedTile);
            else if (Find.WorldSelector.NumSelectedObjects > 0) location = Find.WorldGrid.LongLatOf(Find.WorldSelector.FirstSelectedObject.Tile);
            else if (Find.CurrentMap != null) location = Find.WorldGrid.LongLatOf(Find.CurrentMap.Tile);
            else return;
            long ticks = Find.TickManager.TicksAbs;
            int index = GenDate.HourInteger(ticks, location.x);
            List<string> list = Prefs.TwelveHourClockMode ? hours12 : hours24;
            if (list == null || index < 0 || index >= list.Count) return;
            int standard = GenDate.HourInteger(ticks, 0f);
            string label = Format(standard);
            PlanetTile mouse = GenWorld.MouseTile();
            if (mouse.Valid) label += "(" + Format(GenDate.HourInteger(ticks, Find.WorldGrid.LongLatOf(mouse).x)) + ")";
            swappedList = list; swappedIndex = index; swappedOriginal = list[index];
            list[index] = label;
        }

        private static void Postfix()
        {
            if (swappedIndex < 0 || swappedList == null) return;
            swappedList[swappedIndex] = swappedOriginal;
            swappedIndex = -1;
        }

        private static string Format(int hour)
            => Prefs.TwelveHourClockMode && hours12 != null && hour >= 0 && hour < hours12.Count ? hours12[hour] : hour + ":00";
    }
}
