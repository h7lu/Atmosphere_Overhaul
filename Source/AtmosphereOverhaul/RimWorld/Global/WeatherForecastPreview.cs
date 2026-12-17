using AtmosphereOverhaul.Simulation.Global;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{
        public static class WeatherForecastPreview
    {
        private const float BarWidth = 640f, BarHeight = 30f, BottomOffset = 92f;
        private static int leadHours;

        public static int LeadHours => leadHours;

                public static string ReadoutHeader()
        {
            GlobalForecastReader reader = GlobalAtmosphereWorldComponent.Current?.Reader;
            if (reader == null || !reader.Previewing || reader.DisplayFrame == null) return null;
            return "AO_Forecast_ReadoutHeader".Translate(leadHours, DateLabel(reader.DisplayFrame.FrameTick));
        }

                public static void Clear()
        {
            leadHours = 0;
            GlobalAtmosphereWorldComponent.Current?.Reader?.SetPreviewFrame(null);
        }

                public static void WorldUpdate()
        {
            if (leadHours != 0 && !WorldRendererUtility.WorldSelected) Clear();
        }

                public static void OnGUI()
        {
            GlobalForecastReader reader = GlobalAtmosphereWorldComponent.Current?.Reader;
            GlobalAtmosphereFrame published = reader?.PublishedFrame;
            if (reader == null || published == null || !WeatherRadarAccess.ForecastGranted)
            {
                if (leadHours != 0 || (reader != null && reader.Previewing)) Clear();
                return;
            }

            int available = 0;
            for (int lead = 1; lead < GlobalClimateConstants.ForecastLeadFrames; lead++)
            {
                if (!reader.TryGetFrameForTick(published.FrameTick + lead * GlobalClimateConstants.TicksPerHour, out _)) break;
                available = lead;
            }
            int maxLead = GlobalClimateConstants.ForecastLeadFrames - 1;

            float width = Mathf.Min(BarWidth, UI.screenWidth - 420f);
            Rect bar = new Rect((UI.screenWidth - width) * 0.5f, UI.screenHeight - BottomOffset, width, BarHeight);
            Rect panel = bar.ExpandedBy(10f, 6f);
            panel.yMin -= 22f;
            Widgets.DrawWindowBackground(panel);

            float step = bar.width / maxLead;
            float trackY = bar.y + bar.height * 0.5f;
            if (available < maxLead)
                Widgets.DrawBoxSolid(new Rect(bar.x + available * step, trackY - 8f, (maxLead - available) * step, 16f),
                    new Color(0f, 0f, 0f, 0.45f));
            for (int h = 0; h <= maxLead; h++)
            {
                float x = bar.x + h * step;
                bool major = h % 6 == 0;
                float tick = major ? 9f : 5f;
                Widgets.DrawBoxSolid(new Rect(x - 0.5f, bar.yMax - tick, 1f, tick),
                    h <= available ? new Color(1f, 1f, 1f, major ? 0.8f : 0.45f) : new Color(1f, 1f, 1f, 0.15f));
            }

            float value = Widgets.HorizontalSlider(bar, leadHours, 0f, maxLead, false, null, null, null, 1f);
            leadHours = Mathf.Clamp(Mathf.RoundToInt(value), 0, available);

            GlobalAtmosphereFrame frame = null;
            if (leadHours > 0) reader.TryGetFrameForTick(published.FrameTick + leadHours * GlobalClimateConstants.TicksPerHour, out frame);
            reader.SetPreviewFrame(frame);
            int shownTick = frame != null ? frame.FrameTick : published.FrameTick;

            Text.Font = GameFont.Small;
            Rect labelRect = new Rect(panel.x + 8f, panel.y + 2f, panel.width - 16f, 22f);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(labelRect, leadHours == 0 ? "AO_Forecast_Now".Translate(DateLabel(shownTick))
                : "AO_Forecast_Ahead".Translate(leadHours, DateLabel(shownTick)));
            Text.Anchor = TextAnchor.MiddleRight;
            Widgets.Label(labelRect, "AO_Forecast_Computed".Translate(available));
            Text.Anchor = TextAnchor.UpperLeft;
            TooltipHandler.TipRegion(panel, "AO_Forecast_Tip".Translate().Resolve());
        }

        private static string DateLabel(int frameTick)
        {
            Vector2 location = Vector2.zero;
            Map map = Find.CurrentMap ?? Find.AnyPlayerHomeMap;
            if (map != null && Find.WorldGrid != null) location = Find.WorldGrid.LongLatOf(map.Tile);
            return GenDate.DateFullStringWithHourAt(GenDate.TickGameToAbs(frameTick), location);
        }
    }
}
