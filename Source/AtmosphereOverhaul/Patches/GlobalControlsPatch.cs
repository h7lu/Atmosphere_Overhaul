using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        internal static class CompassLabels
    {
        private static readonly string[] Keys =
            { "AO_Compass_N", "AO_Compass_NE", "AO_Compass_E", "AO_Compass_SE", "AO_Compass_S", "AO_Compass_SW", "AO_Compass_W", "AO_Compass_NW" };
        private static string[] labels;

        public const int Count = 8;

        public static string Get(int index)
        {
            if (labels == null)
            {
                labels = new string[Count];
                for (int i = 0; i < Count; i++) labels[i] = Keys[i].Translate().Resolve();
            }
            return labels[index];
        }
    }

    [HarmonyPatch(typeof(GlobalControls), "GlobalControlsOnGUI")]
    public static class GlobalControlsPatch
    {
        private static readonly AccessTools.FieldRef<GlobalControls, WidgetRow> RowVisibilityField = AccessTools.FieldRefAccess<GlobalControls, WidgetRow>("rowVisibility");

        private static string cachedReadout = string.Empty;
        private static IntVec3 cachedReadoutCell = IntVec3.Invalid;
        private static int cachedReadoutSnapshotVersion = -1;
        private static int cachedReadoutMapId = -1;

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(GlobalControls __instance)
        {
            if (ModernNotificationsCompat.PanelActive)
            {
                return true;
            }

            if (Event.current.type == EventType.Layout)
            {
                return false;
            }

            float num = UI.screenWidth - 200f;
            float num2 = UI.screenHeight;
            num2 -= 35f;
            GenUI.DrawTextWinterShadow(new Rect(UI.screenWidth - 270, UI.screenHeight - 450, 270f, 450f));
            num2 -= 4f;
            GlobalControlsUtility.DoPlaySettings(RowVisibilityField(__instance), worldView: false, ref num2);
            num2 -= 4f;
            GlobalControlsUtility.DoTimespeedControls(num, 200f, ref num2);
            num2 -= 4f;
            GlobalControlsUtility.DoDate(num, 200f, ref num2);
            if (!Find.CurrentMap.IsPocketMap)
            {
                Rect weatherRect = new Rect(num - 22f, num2 - 26f, 230f, 26f);
                DoWeatherGUI(Find.CurrentMap, weatherRect);
                num2 -= weatherRect.height;
            }

            string readout = BuildHoveredAtmosphereReadout(Find.CurrentMap);

            bool compact = AtmosphereOverhaulSettings.CompactReadout;
            if (compact)
            {
                int first = readout.IndexOf('\n');
                int second = first >= 0 ? readout.IndexOf('\n', first + 1) : -1;
                if (second >= 0) readout = readout.Substring(0, second);
            }
            float readoutHeight = Text.LineHeight * (compact ? 2f : 6f);
            Rect temperatureRect = new Rect(num - 100f, num2 - readoutHeight, 293f, readoutHeight);
            Text.Anchor = TextAnchor.LowerRight;
            Widgets.Label(temperatureRect, readout);
            Text.Anchor = TextAnchor.UpperLeft;
            num2 -= readoutHeight;

            float conditionWidth = 154f;
            float conditionHeight = Find.CurrentMap.gameConditionManager.TotalHeightAt(conditionWidth);
            Rect conditionRect = new Rect(UI.screenWidth - conditionWidth, num2 - conditionHeight, conditionWidth, conditionHeight);
            Find.CurrentMap.gameConditionManager.DoConditionsUI(conditionRect);
            num2 -= conditionRect.height;
            if (DebugViewSettings.showMemoryInfo)
            {
                GlobalControlsUtility.DrawMemoryInfo(num, 200f, ref num2);
            }

            if (DebugViewSettings.showTpsCounter)
            {
                GlobalControlsUtility.DrawTpsCounter(num, 200f, ref num2);
            }

            if (DebugViewSettings.showFpsCounter)
            {
                GlobalControlsUtility.DrawFpsCounter(num, 200f, ref num2);
            }

            if (Prefs.ShowRealtimeClock)
            {
                GlobalControlsUtility.DoRealtimeClock(num, 200f, ref num2);
            }

            TimedDetectionRaids timedDetectionRaids = Find.CurrentMap.Parent?.GetComponent<TimedDetectionRaids>();
            if (timedDetectionRaids != null && timedDetectionRaids.NextRaidCountdownActiveAndVisible)
            {
                Rect rect = new Rect(num, num2 - 26f, 193f, 26f);
                Text.Anchor = TextAnchor.MiddleRight;
                DoCountdownTimer(rect, timedDetectionRaids);
                Text.Anchor = TextAnchor.UpperLeft;
                num2 -= 26f;
            }

            num2 -= 10f;
            Find.LetterStack.LettersOnGUI(num2);
            return false;
        }

        public static void Postfix()
        {
            if (Event.current.type != EventType.Repaint || !ModernNotificationsCompat.PanelActive) return;
            Map map = Find.CurrentMap;
            if (map == null || Current.ProgramState != ProgramState.Playing || WorldRendererUtility.WorldRendered || Find.WindowStack.MouseObscuredNow) return;
            string readout = BuildHoveredAtmosphereReadout(map);
            if (readout.NullOrEmpty() || !ModernNotificationsCompat.TryGetSlot(out Rect rect)) return;
            string[] lines = readout.Split('\n');
            int shown = System.Math.Min(lines.Length, ModernNotificationsCompat.SlotLines);
            readout = string.Join("\n", lines, 0, shown);
            Text.Font = GameFont.Small;
            bool wrap = Text.WordWrap;
            Text.WordWrap = false;
            rect.height = System.Math.Min(rect.height, ModernNotificationsCompat.TextHeight(readout) + 10f);
            Widgets.DrawBoxSolid(rect, new Color(0.06f, 0.06f, 0.06f, 0.78f));
            TextAnchor anchor = Text.Anchor;
            Text.Anchor = TextAnchor.UpperRight;
            Widgets.Label(new Rect(rect.x + 4f, rect.y + 4f, rect.width - 12f, rect.height - 4f), readout);
            Text.Anchor = anchor;
            Text.WordWrap = wrap;
        }

        private static string BuildHoveredAtmosphereReadout(Map map)
        {
            if (map == null)
            {
                return string.Empty;
            }

            IntVec3 cell = UI.MouseCell();
            if (!cell.InBounds(map) || cell.Fogged(map))
            {
                return string.Empty;
            }

            int currentFrame = Time.frameCount;
            AtmosphereMapComponent component = map.GetComponent<AtmosphereMapComponent>();
            int snapshotVersion = component != null ? component.CompletedSteps : 0;
            bool blastLive = component != null && component.TryGetBlastPressureKPa(cell, out _);
            if (!blastLive && cachedReadoutSnapshotVersion == snapshotVersion && cachedReadoutMapId == map.uniqueID && cachedReadoutCell == cell)
            {
                return cachedReadout;
            }

            string built = BuildHoveredAtmosphereReadoutUncached(map, cell, component);

            if (blastLive) return built;
            cachedReadout = built;
            cachedReadoutCell = cell;
            cachedReadoutSnapshotVersion = snapshotVersion;
            cachedReadoutMapId = map.uniqueID;
            return built;
        }

                private static string BuildHoveredAtmosphereReadoutUncached(Map map, IntVec3 cell, AtmosphereMapComponent component)
        {
            string statusLabel = BuildStatusLabel(cell, map);
            float temperature = cell.GetTemperature(map);

            LocalAtmosphereSample sample;
            if (component == null || !component.TryGetSample(cell, out sample))
            {
                return statusLabel + "\n" + temperature.ToStringTemperature("F0");
            }

            float pascals;
            if (!component.TryGetStaticPressurePascals(cell, out pascals))
                pascals = AtmosphereColorUtility.PressurePascalsFromSolver(sample.Pressure);
            if (component.TryGetBlastPressureKPa(cell, out float blastKPa)) pascals += blastKPa * 1000f;
            int pressureHpa = Mathf.RoundToInt(pascals / 100f);
            int humidityPercent = Mathf.RoundToInt(Mathf.Clamp01(sample.Moisture) * 100f);
            float windSpeed = Mathf.Sqrt(sample.VelocityX * sample.VelocityX + sample.VelocityZ * sample.VelocityZ);

            var sb = new System.Text.StringBuilder(128);
            sb.Append(statusLabel).Append(' ').Append(pressureHpa).Append("hPa");
            sb.Append('\n').Append(temperature.ToStringTemperature("F0"));
            float groundTemp;
            if (component.TryGetGroundTemperature(cell, out groundTemp))
                sb.Append(" | ").Append("AO_ReadoutGround".Translate(groundTemp.ToStringTemperature("F0")));
            float feels;
            if (FeelsLikeTemperature.TryGet(map, cell, out feels))
                sb.Append('\n').Append("AO_FeelsLike".Translate(feels.ToStringTemperature("F0")));
            sb.Append('\n').Append(FormatWind(sample.VelocityX, sample.VelocityZ, windSpeed));
            sb.Append('\n').Append("AO_ReadoutHumid".Translate(humidityPercent));
            byte oxygen;
            if (AtmosphereInterface.TryGetOxygenPercent(map, cell, out oxygen))
                sb.Append(" | O2 ").Append(oxygen).Append('%');
            Plants.SoilWaterMapComponent soil = Plants.SoilWaterMapComponent.For(map);
            if (soil != null && soil.Active)
            {
                int index = map.cellIndices.CellToIndex(cell);
                float capacity = soil.CapacityMm(index);
                if (capacity > 0f)
                    sb.Append('\n').Append("AO_ReadoutSoil".Translate(Mathf.RoundToInt(soil.HeldMm(index)), Mathf.RoundToInt(capacity)));
            }
            return sb.ToString();
        }

                private static void DoWeatherGUI(Map map, Rect rect)
        {
            WeatherDef weather = map.weatherManager.CurWeatherPerceived;
            string label = weather.LabelCap;
            float mm, celsius, rh;
            if (!GlobalMapWeather.TryGetPrecipitation(map, out mm, out celsius, out rh))
                mm = (map.weatherManager.RainRate + map.weatherManager.SnowRate) * 6f;
            if ((weather.rainRate > 0f || weather.snowRate > 0f) && mm >= 0.05f)
                label += "(" + mm.ToString(mm >= 1f ? "0" : "0.0") + "mm/h)";
            Text.Anchor = TextAnchor.MiddleRight;
            Rect inner = new Rect(rect);
            inner.width -= 15f;
            Text.Font = GameFont.Small;
            Widgets.Label(inner, label);
            if (!weather.description.NullOrEmpty()) TooltipHandler.TipRegion(rect, weather.description);
            Text.Anchor = TextAnchor.UpperLeft;
        }

        private static string BuildStatusLabel(IntVec3 cell, Map map)
        {
            Room room = cell.GetRoom(map);
            if (room != null && !room.PsychologicallyOutdoors)
            {
                if (room.OpenRoofCount == 0)
                {
                    return "Indoors".Translate();
                }

                return "IndoorsUnroofed".Translate() + " (" + room.OpenRoofCount.ToStringCached() + ")";
            }

            return "Outdoors".Translate().CapitalizeFirst();
        }

        private static string FormatWind(float velocityX, float velocityZ, float speed)
        {
            int roundedSpeed = Mathf.RoundToInt(speed);
            if (speed < 0.05f)
            {
                return "AO_Readout_WindCalm".Translate(roundedSpeed);
            }

            float angle = Mathf.Atan2(velocityX, velocityZ) * Mathf.Rad2Deg;
            if (angle < 0f)
            {
                angle += 360f;
            }

            int directionIndex = (Mathf.RoundToInt(angle / 45f) + 4) % CompassLabels.Count;
            return "AO_Readout_Wind".Translate(CompassLabels.Get(directionIndex), roundedSpeed);
        }

        private static void DoCountdownTimer(Rect rect, TimedDetectionRaids timedForcedExit)
        {
            string detectionCountdownTimeLeftString = timedForcedExit.DetectionCountdownTimeLeftString;
            string text = "CaravanDetectedRaidCountdown".Translate(detectionCountdownTimeLeftString);
            float width = Text.CalcSize(text).x;
            Rect labelRect = new Rect(rect.xMax - width, rect.y, width, rect.height);
            if (Mouse.IsOver(labelRect))
            {
                Widgets.DrawHighlight(labelRect);
            }

            TooltipHandler.TipRegionByKey(labelRect, "CaravanDetectedRaidCountdownTip", detectionCountdownTimeLeftString);
            Widgets.Label(labelRect, text);
        }
    }
}
