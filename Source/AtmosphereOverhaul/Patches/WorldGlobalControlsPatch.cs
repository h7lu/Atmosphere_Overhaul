using System.Text;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(WorldGlobalControls), nameof(WorldGlobalControls.WorldGlobalControlsOnGUI))]
    public static class WorldGlobalControlsPatch
    {
        private const float ReadoutWidth = 293f;
        private const float ReadoutBottomOffset = 1200f;
        private const float ReadoutTopMargin = 40f;

        public static void Postfix()
        {
            if (Event.current.type == EventType.Layout || Current.ProgramState != ProgramState.Playing)
            {
                return;
            }

            float statusHeight = DrawAlwaysStatus();

            if (!WeatherRadarAccess.Granted)
            {
                return;
            }

            string readout = BuildWorldAtmosphereReadout();
            if (readout.NullOrEmpty())
            {
                return;
            }

            float height = Mathf.Max(96f, Text.CalcHeight(readout, ReadoutWidth));
            float y = Mathf.Max(ReadoutTopMargin + statusHeight, UI.screenHeight - height - ReadoutBottomOffset);
            Rect rect = new Rect(UI.screenWidth - ReadoutWidth - 7f, y, ReadoutWidth, height);
            GenUI.DrawTextWinterShadow(rect);
            Text.Anchor = TextAnchor.UpperRight;
            Widgets.Label(rect, readout);
            Text.Anchor = TextAnchor.UpperLeft;
        }

                private static float DrawAlwaysStatus()
        {
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            GlobalAtmosphereFrame published = component?.Reader?.PublishedFrame;
            if (component == null || published == null || published.EngineMode != GlobalClimateEngineMode.GpuAutodrive) return 0f;
            float next = Mathf.Max(0f, (published.FrameTick + GlobalClimateConstants.TicksPerHour - Find.TickManager.TicksGame)
                / (float)GlobalClimateConstants.TicksPerHour);
            string text = "AO_Readout_Cache".Translate(component.CachedFutureFrames, 23) + " | " + "AO_Readout_NextUpdate".Translate(next.ToString("F1"));
            float height = Text.CalcHeight(text, ReadoutWidth);
            Rect rect = new Rect(UI.screenWidth - ReadoutWidth - 7f, ReadoutTopMargin, ReadoutWidth, height);
            GenUI.DrawTextWinterShadow(rect);
            Text.Anchor = TextAnchor.UpperRight;
            Widgets.Label(rect, text);
            Text.Anchor = TextAnchor.UpperLeft;
            return height + 2f;
        }

        private static string BuildWorldAtmosphereReadout()
        {
            PlanetTile tile = GenWorld.MouseTile();
            if (!tile.Valid)
            {
                return string.Empty;
            }

            PlanetLayer layer = tile.Layer ?? Find.WorldGrid?.Surface;
            if (layer == null || (uint)tile.tileId >= (uint)layer.TilesCount)
            {
                return string.Empty;
            }

            Tile worldTile = layer[tile.tileId];
            GlobalAtmosphereSample sample;
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            if (component == null
                || component.Reader == null
                || !component.Reader.TrySampleDisplayTile(tile.tileId, out sample))
            {
                sample = default(GlobalAtmosphereSample);
                float fallbackTemperature = worldTile != null ? worldTile.temperature : 20f;
                float fallbackHumidity = worldTile != null ? Mathf.Clamp01(worldTile.rainfall / 2200f) : 0.45f;
                sample.GroundTemperatureCelsius = fallbackTemperature;
                sample.LowerTemperatureCelsius = fallbackTemperature;
                sample.UpperTemperatureCelsius = fallbackTemperature - 35f;
                sample.LowerHumidity01 = fallbackHumidity;
                sample.UpperHumidity01 = fallbackHumidity * 0.55f;
            }

            bool water = worldTile != null && worldTile.WaterCovered;
            GlobalAtmosphereFrame iceFrame = component?.Reader?.PublishedFrame;
            float iceCover = water && iceFrame != null && iceFrame.IsValidTile(tile.tileId) && iceFrame.EngineMode == GlobalClimateEngineMode.GpuAutodrive
                ? iceFrame.SeaIceCover[tile.tileId] / 255f : 0f;
            float iceThickness = iceCover > 0f ? iceFrame.SeaIceThicknessDm[tile.tileId] / 10f : 0f;
            string landSea = !water ? "AO_Readout_Land".Translate().Resolve()
                : iceCover >= 0.02f ? "AO_Readout_SeaIce".Translate(Mathf.RoundToInt(iceCover * 100f), iceThickness.ToString("F1")).Resolve()
                : IsSeaIce(worldTile) ? "AO_Readout_SeaIceBiomeOpen".Translate().Resolve() : "AO_Readout_Sea".Translate().Resolve();
            int altitude = worldTile == null || water ? Mathf.RoundToInt(0.1f * iceThickness * (iceCover >= 0.5f ? 1f : 0f)) : Mathf.RoundToInt(worldTile.elevation);
            float temperature = sample.LowerTemperatureCelsius;
            float humidity = sample.LowerHumidity01;
            float pressureHpa = AtmosphereColorUtility.PressurePascalsFromSolver(sample.LowerPressureSolver) / 100f;
            float windEast = sample.LowerWindEast;
            float windNorth = sample.LowerWindNorth;
            float cloudCoverage = sample.CloudCoverage01;
            string layerLabel = "AO_Readout_NearGround".Translate().Resolve();

            GlobalAtmosphereFrame frame = component?.Reader?.DisplayFrame;
            if (frame != null && frame.HasLayerData && frame.IsValidTile(tile.tileId))
            {
                int selectedLayer = AtmosphereOverlaySettings.SelectedLayer;
                int layerIndex = selectedLayer * frame.TileCount + tile.tileId;
                temperature = GlobalQuantization.DecodeLayerTemperature(frame.LayerTemperature[layerIndex]);
                humidity = GlobalQuantization.DecodeHumidity01(frame.LayerHumidity[layerIndex]);
                pressureHpa = GlobalQuantization.DecodeLayerPressure(frame.LayerPressure[layerIndex]) / 100f;
                windEast = GlobalQuantization.DecodeWind(frame.LayerWindEast[layerIndex]);
                windNorth = GlobalQuantization.DecodeWind(frame.LayerWindNorth[layerIndex]);
                float cloudWater = GlobalQuantization.DecodeCloudWaterMillimeters(frame.LayerCloudWater[layerIndex]);
                cloudCoverage = 1f - Mathf.Exp(-cloudWater / 0.1f);
                layerLabel = AtmosphereOverlaySettings.SelectedLayerLabel;
            }

            float windSpeed = Mathf.Sqrt(windEast * windEast + windNorth * windNorth);

            StringBuilder sb = new StringBuilder();
            string forecast = WeatherForecastPreview.ReadoutHeader();
            if (forecast != null) sb.AppendLine(forecast);
            sb.AppendLine("AO_Readout_Layer".Translate(layerLabel));
            sb.AppendLine("AO_Readout_Place".Translate(landSea, altitude, Mathf.RoundToInt(pressureHpa)));
            sb.AppendLine("AO_Readout_Temperatures".Translate(temperature.ToString("F1"), Mathf.RoundToInt(sample.GroundTemperatureCelsius)));
            sb.AppendLine("AO_Readout_Wind".Translate(FormatWindDirection(windEast, windNorth), windSpeed.ToString("F1")));
            sb.AppendLine("AO_Readout_CloudHumid".Translate(Mathf.RoundToInt(Mathf.Clamp01(cloudCoverage) * 100f),
                Mathf.RoundToInt(Mathf.Clamp01(humidity) * 100f)));
            sb.Append("AO_Readout_Rain".Translate(GlobalPrecipitationUtility.MillimetersPerHour(sample.PrecipitationChance01).ToString("F1")));
            GlobalWeatherSystems systems = frame?.Weather;
            if (systems != null)
                foreach (GlobalGasDef gas in GlobalGasDef.All)
                {
                    float q = systems.GasAt(gas.tracerIndex, tile.tileId);
                    int percent = Mathf.RoundToInt(100f * q / Mathf.Max(1e-3f, gas.DensityThreshold));
                    if (percent > 0) sb.AppendLine().Append(gas.ReadoutLabel).Append(" ").Append(percent).Append("%");
                }
            if (sample.IsGpuAutodrive && component != null)
            {
                string clockStatus = component.WeatherClockStatus;
                if (!string.IsNullOrEmpty(clockStatus)) sb.AppendLine().Append(clockStatus);
            }
            return sb.ToString();
        }

        private static string FormatWindDirection(float east, float north)
        {
            float speedSquared = east * east + north * north;
            if (speedSquared < 0.01f)
            {
                return "AO_Readout_Calm".Translate();
            }

            float angle = Mathf.Atan2(east, north) * Mathf.Rad2Deg;
            if (angle < 0f)
            {
                angle += 360f;
            }

            int directionIndex = (Mathf.RoundToInt(angle / 45f) + 4) % CompassLabels.Count;
            return CompassLabels.Get(directionIndex);
        }

        private static bool IsSeaIce(Tile tile)
        {
            return tile != null
                && tile.PrimaryBiome != null
                && tile.PrimaryBiome.defName == "SeaIce";
        }
    }
}
