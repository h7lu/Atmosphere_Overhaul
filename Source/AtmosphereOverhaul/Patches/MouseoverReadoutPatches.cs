using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(MouseoverReadout), nameof(MouseoverReadout.MouseoverReadoutOnGUI))]
    public static class MouseoverReadoutWaterMistPatch
    {
        private const float YInterval = 19f;
        private static readonly Vector2 BotLeft = new Vector2(15f, 65f);

        private static readonly List<string> reusableLines = new List<string>(4);
        private static IntVec3 cachedCell = IntVec3.Invalid;
        private static int cachedSnapshotVersion = -1;
        private static int cachedMapId = -1;
        private static float cachedYOffset;
        private static bool cachedHasContent;

        public static void Postfix()
        {
            if (Event.current.type != EventType.Repaint || Find.CurrentMap == null)
            {
                return;
            }

            IntVec3 cell = UI.MouseCell();
            if (!cell.InBounds(Find.CurrentMap) || cell.Fogged(Find.CurrentMap))
            {
                return;
            }

            Map currentMap = Find.CurrentMap;
            AtmosphereMapComponent component = currentMap.GetComponent<AtmosphereMapComponent>();
            if (component == null)
            {
                return;
            }

            int snapshotVersion = component.CompletedSteps;
            if (cachedSnapshotVersion != snapshotVersion || cachedCell != cell || cachedMapId != currentMap.uniqueID)
            {
                reusableLines.Clear();
                float mistDensity;
                if (component.TryGetAtmosphereGasDensity(cell, AtmosphereGasType.WaterMist, out mistDensity))
                {
                    float normalizedDensity = Mathf.Clamp01(mistDensity / LocalAtmosphereSettings.Default.MaxMistDensity);
                    if (mistDensity >= component.MistReadoutMinimumDensity)
                    {
                        reusableLines.Add("Water Mist".Translate().CapitalizeFirst() + " " + normalizedDensity.ToStringPercent("F0"));
                    }
                }

                component.AppendAtmosphereGasReadoutLines(cell, reusableLines);
                component.AppendWindLoadReadoutLine(cell, reusableLines);

                cachedHasContent = reusableLines.Count > 0;
                if (cachedHasContent)
                {
                    cachedYOffset = ComputeBaseYOffset(cell) + CountVisibleVanillaGasLines(cell) * YInterval;
                }

                cachedCell = cell;
                cachedSnapshotVersion = snapshotVersion;
                cachedMapId = currentMap.uniqueID;
            }

            if (!cachedHasContent)
            {
                return;
            }

            float yOffset = cachedYOffset;
            for (int i = 0; i < reusableLines.Count; i++)
            {
                Rect rect = new Rect(BotLeft.x, UI.screenHeight - BotLeft.y - yOffset, 999f, 999f);
                Widgets.Label(rect, reusableLines[i]);
                yOffset += YInterval;
            }
        }

        private static float ComputeBaseYOffset(IntVec3 cell)
        {
            Map map = Find.CurrentMap;
            float yOffset = 0f;

            yOffset += YInterval;

            if (map.Biome.inVacuum)
            {
                yOffset += YInterval;
            }

            yOffset += YInterval;

            if (cell.GetZone(map) != null)
            {
                yOffset += YInterval;
            }

            if (map.snowGrid.GetDepth(cell) > 0.03f)
            {
                yOffset += YInterval;
            }

            if (ModsConfig.OdysseyActive && map.sandGrid.GetDepth(cell) > 0.03f)
            {
                yOffset += YInterval;
            }

            List<Thing> things = cell.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (thing.def.category != ThingCategory.Mote)
                {
                    yOffset += YInterval;
                }
            }

            if (cell.GetRoof(map) != null)
            {
                yOffset += YInterval;
            }

            return yOffset;
        }

        private static int CountVisibleVanillaGasLines(IntVec3 cell)
        {
            Map map = Find.CurrentMap;
            int count = 0;
            if (!map.gasGrid.AnyGasAt(cell))
            {
                return 0;
            }

            if (map.gasGrid.DensityAt(cell, GasType.BlindSmoke) > 0)
            {
                count++;
            }

            if (map.gasGrid.DensityAt(cell, GasType.ToxGas) > 0)
            {
                count++;
            }

            if (map.gasGrid.DensityAt(cell, GasType.RotStink) > 0)
            {
                count++;
            }

            if (map.gasGrid.DensityAt(cell, GasType.DeadlifeDust) > 0)
            {
                count++;
            }

            return count;
        }
    }
}
