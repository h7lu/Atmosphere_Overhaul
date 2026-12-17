using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    [StaticConstructorOnStartup]
    public static class AtmosphereOverlayButtons
    {
        private static readonly Texture2D HumidityIcon = ContentFinder<Texture2D>.Get("UI/Buttons/Showhumidity");
        private static readonly Texture2D AirPressureIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowAirPressure");
        private static readonly Texture2D WindIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowWind");
        private static readonly Texture2D OxygenIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowOxygen");
        private static readonly Texture2D StreamlineIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowStreamline");
        private static readonly Texture2D BuildingRiskIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowBuildingFailureRisk");
        private static readonly Texture2D RoofRiskIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowRoofFailureRisk");
        private static readonly Texture2D TemperatureIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowTemperature");
        private static readonly Texture2D CloudsIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowClouds");
        private static readonly Texture2D AllCloudsIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowCloudsTotal");
        private static readonly Texture2D SliderIndicator = ContentFinder<Texture2D>.Get("UI/Buttons/Slider");
        private static readonly Texture2D CurrentIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowCurrent");
        private static readonly Texture2D AltitudeIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowAltitude");
        private static readonly Texture2D PrecipitationIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowPrecipitation");
        private static readonly Texture2D SurfaceTemperatureIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowSurfaceTemperature");
        private static readonly Texture2D FeelsLikeTemperatureIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowFeellikeTemperature");
        private static readonly Texture2D SoilWaterIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowSoilWaterHolding");
        private static readonly Texture2D LatLonGridIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowLat-LonGrid");
        private static readonly Texture2D WeatherSystemIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowWeatherSystem");
        private static readonly Texture2D ForecastSliderIcon = ContentFinder<Texture2D>.Get("UI/Buttons/ShowForcastSlider");

        public static void DoMapOverlayButtons(WidgetRow row)
        {
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowHumidityOverlay, HumidityIcon, "AO_Overlay_Humidity".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowAirPressureOverlay, AirPressureIcon, "AO_Overlay_AirPressure".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowWindOverlay, WindIcon, "AO_Overlay_Wind".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowOxygenOverlay, OxygenIcon, "AO_Overlay_Oxygen".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowStreamlineOverlay, StreamlineIcon, "AO_Overlay_Streamlines".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowGroundTemperatureOverlay, SurfaceTemperatureIcon,
                "AO_Overlay_GroundTemperature".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowFeelsLikeTemperatureOverlay, FeelsLikeTemperatureIcon,
                "AO_Overlay_FeelsLike".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowSoilWaterOverlay, SoilWaterIcon,
                "AO_Overlay_SoilWater".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowBuildingFailureRiskOverlay, BuildingRiskIcon,
                "AO_Overlay_BuildingRisk".Translate(), SoundDefOf.Mouseover_ButtonToggle);
            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowRoofFailureRiskOverlay, RoofRiskIcon,
                "AO_Overlay_RoofRisk".Translate(), SoundDefOf.Mouseover_ButtonToggle);
        }

        private static float rowLeftX;

        public static void DoWorldOverlayButtons(WidgetRow row)
        {
            rowLeftX = row.FinalX;
            Toggle<AtmosphereWorldAltitudeLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalAltitudeOverlay,
                AltitudeIcon, "AO_Overlay_Altitude".Translate());
            Toggle<AtmosphereWorldLatLonGridLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalLatLonGridOverlay,
                LatLonGridIcon, "AO_Overlay_LatLonGrid".Translate());

            if (!Global.WeatherRadarAccess.Granted)
            {
                Global.WeatherForecastPreview.Clear();
                HideRadarOverlays();
                ThingDef radar = Global.WeatherRadarAccess.RadarDef;

                if (global::AtmosphereOverhaul.Simulation.Global.WeatherEngineChoice.UsesSimulator && radar != null && radar.uiIcon != null)
                {
                    GUI.color = new Color(1f, 1f, 1f, 0.45f);
                    row.Icon(radar.uiIcon, "AO_WeatherRadarNeeded".Translate());
                    GUI.color = Color.white;
                }
                return;
            }

            row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowGlobalLowerStreamlineOverlay, StreamlineIcon,
                "AO_Overlay_FlowAt".Translate(AtmosphereOverlaySettings.SelectedLayerLabel), SoundDefOf.Mouseover_ButtonToggle);
            rowLeftX = Mathf.Min(rowLeftX, row.FinalX);
            Toggle<AtmosphereWorldLowerWindLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalLowerWindOverlay,
                WindIcon, "AO_Overlay_WindAt".Translate(AtmosphereOverlaySettings.SelectedLayerLabel));
            Toggle<AtmosphereWorldLowerAirPressureLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalLowerAirPressureOverlay,
                AirPressureIcon, "AO_Overlay_PressureAt".Translate(AtmosphereOverlaySettings.SelectedLayerLabel));
            Toggle<AtmosphereWorldLowerHumidityLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalLowerHumidityOverlay,
                HumidityIcon, "AO_Overlay_HumidityAt".Translate(AtmosphereOverlaySettings.SelectedLayerLabel));
            Toggle<AtmosphereWorldLowerTemperatureLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalLowerTemperatureOverlay,
                TemperatureIcon, "AO_Overlay_TemperatureAt".Translate(AtmosphereOverlaySettings.SelectedLayerLabel));
            bool selectedCloudBefore = AtmosphereOverlaySettings.ShowGlobalCloudOverlay;
            Toggle<AtmosphereWorldCloudLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalCloudOverlay,
                CloudsIcon, "AO_Overlay_CloudAt".Translate(AtmosphereOverlaySettings.SelectedLayerLabel));
            if (!selectedCloudBefore && AtmosphereOverlaySettings.ShowGlobalCloudOverlay
                && AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay)
            {
                AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay = false;
                DirtyWorldLayer<AtmosphereWorldCloudLayer>();
            }
            bool allCloudsBefore = AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay;
            Toggle<AtmosphereWorldCloudLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay,
                AllCloudsIcon, "AO_Overlay_AllClouds".Translate());
            if (!allCloudsBefore && AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay
                && AtmosphereOverlaySettings.ShowGlobalCloudOverlay)
            {
                AtmosphereOverlaySettings.ShowGlobalCloudOverlay = false;
                DirtyWorldLayer<AtmosphereWorldCloudLayer>();
            }
            if (selectedCloudBefore != AtmosphereOverlaySettings.ShowGlobalCloudOverlay
                || allCloudsBefore != AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay)
                DirtyWorldLayer<AtmosphereWorldCloudShadeLayer>();

            Toggle<AtmosphereWorldPrecipitationLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalPrecipitationOverlay,
                PrecipitationIcon, "AO_Overlay_Precipitation".Translate());
            Toggle<AtmosphereWorldFrontLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalWeatherSystemOverlay,
                WeatherSystemIcon, "AO_Overlay_WeatherSystems".Translate());
            if (AtmosphereOverlaySettings.ShowGlobalWeatherSystemOverlay)
            {
                Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_WeatherSystems);
                Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_TropicalCyclones, global::RimWorld.OpportunityType.GoodToKnow);
            }
            Toggle<AtmosphereWorldCurrentLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalCurrentOverlay,
                CurrentIcon, "AO_Overlay_OceanCurrent".Translate());
            Toggle<AtmosphereWorldSurfaceTemperatureLayer>(row, ref AtmosphereOverlaySettings.ShowGlobalSurfaceTemperatureOverlay,
                SurfaceTemperatureIcon, "AO_Overlay_SurfaceTemperature".Translate());

            if (Global.WeatherRadarAccess.ForecastGranted)
            {
                row.ToggleableIcon(ref AtmosphereOverlaySettings.ShowForecastSlider, ForecastSliderIcon,
                    "AO_Overlay_ForecastSlider".Translate(), SoundDefOf.Mouseover_ButtonToggle);
                rowLeftX = Mathf.Min(rowLeftX, row.FinalX);
            }
            else AtmosphereOverlaySettings.ShowForecastSlider = false;

            DrawLayerSelector(row);
            if (AtmosphereOverlaySettings.ShowForecastSlider) Global.WeatherForecastPreview.OnGUI();
            else if (Global.WeatherForecastPreview.LeadHours != 0) Global.WeatherForecastPreview.Clear();
        }

        private static void Toggle<T>(WidgetRow row, ref bool enabled, Texture2D icon, string tooltip) where T : WorldDrawLayer
        {
            bool previous = enabled;
            row.ToggleableIcon(ref enabled, icon, tooltip, SoundDefOf.Mouseover_ButtonToggle);
            if (previous != enabled) DirtyWorldLayer<T>();
            rowLeftX = Mathf.Min(rowLeftX, row.FinalX);
        }

        private static void DrawLayerSelector(WidgetRow row)
        {

            float x = Mathf.Max(24f, rowLeftX - 42f);
            float bottom = UI.screenHeight - 54f;
            float top = Mathf.Max(92f, bottom - 186f);
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(x - 54f, top - 31f, 108f, 25f), AtmosphereOverlaySettings.SelectedLayerLabel);
            Text.Anchor = TextAnchor.UpperLeft;
            Widgets.DrawBoxSolid(new Rect(x - 1f, top, 2f, bottom - top), new Color(0.88f, 0.88f, 0.88f));
            for (int layer = 0; layer < 8; layer++)
            {
                float y = Mathf.Lerp(top, bottom, layer / 7f);
                bool selected = layer == AtmosphereOverlaySettings.SelectedLayer;
                Rect hit = new Rect(x - 25f, y - 11f, 50f, 22f);
                bool endpoint = layer == 0 || layer == 7;
                float tickWidth = endpoint ? 16f : 9f;
                Color tickColor = endpoint ? Color.white : new Color(1f, 1f, 1f, 0.46f);
                Widgets.DrawBoxSolid(new Rect(x - tickWidth * 0.5f, y - 1f, tickWidth, 2f), tickColor);
                if (selected) GUI.DrawTexture(new Rect(x - 12f, y - 12f, 24f, 24f), SliderIndicator, ScaleMode.ScaleToFit, true);
                if (Widgets.ButtonInvisible(hit)) SelectLayer(layer);
                TooltipHandler.TipRegion(hit, AtmosphereOverlaySettings.LayerAltitudeMeters[layer] + "m");
            }
        }

        private static void SelectLayer(int layer)
        {
            layer = Mathf.Clamp(layer, 0, 7);
            if (AtmosphereOverlaySettings.GlobalAtmosphereLayer == layer) return;
            AtmosphereOverlaySettings.GlobalAtmosphereLayer = layer;
            DirtyWorldLayer<AtmosphereWorldLowerTemperatureLayer>();
            DirtyWorldLayer<AtmosphereWorldLowerHumidityLayer>();
            DirtyWorldLayer<AtmosphereWorldLowerAirPressureLayer>();
            DirtyWorldLayer<AtmosphereWorldLowerWindLayer>();
            DirtyWorldLayer<AtmosphereWorldCloudLayer>();
            DirtyWorldLayer<AtmosphereWorldCloudShadeLayer>();
        }

                private static void HideRadarOverlays()
        {
            AtmosphereOverlaySettings.ShowGlobalLowerStreamlineOverlay = false;
            if (AtmosphereOverlaySettings.ShowGlobalLowerWindOverlay) { AtmosphereOverlaySettings.ShowGlobalLowerWindOverlay = false; DirtyWorldLayer<AtmosphereWorldLowerWindLayer>(); }
            if (AtmosphereOverlaySettings.ShowGlobalLowerAirPressureOverlay) { AtmosphereOverlaySettings.ShowGlobalLowerAirPressureOverlay = false; DirtyWorldLayer<AtmosphereWorldLowerAirPressureLayer>(); }
            if (AtmosphereOverlaySettings.ShowGlobalLowerHumidityOverlay) { AtmosphereOverlaySettings.ShowGlobalLowerHumidityOverlay = false; DirtyWorldLayer<AtmosphereWorldLowerHumidityLayer>(); }
            if (AtmosphereOverlaySettings.ShowGlobalLowerTemperatureOverlay) { AtmosphereOverlaySettings.ShowGlobalLowerTemperatureOverlay = false; DirtyWorldLayer<AtmosphereWorldLowerTemperatureLayer>(); }
            if (AtmosphereOverlaySettings.ShowGlobalCloudOverlay || AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay)
            {
                AtmosphereOverlaySettings.ShowGlobalCloudOverlay = false;
                AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay = false;
                DirtyWorldLayer<AtmosphereWorldCloudLayer>();
                DirtyWorldLayer<AtmosphereWorldCloudShadeLayer>();
            }
            if (AtmosphereOverlaySettings.ShowGlobalPrecipitationOverlay) { AtmosphereOverlaySettings.ShowGlobalPrecipitationOverlay = false; DirtyWorldLayer<AtmosphereWorldPrecipitationLayer>(); }
            if (AtmosphereOverlaySettings.ShowGlobalWeatherSystemOverlay) { AtmosphereOverlaySettings.ShowGlobalWeatherSystemOverlay = false; DirtyWorldLayer<AtmosphereWorldFrontLayer>(); }
            if (AtmosphereOverlaySettings.ShowGlobalCurrentOverlay) { AtmosphereOverlaySettings.ShowGlobalCurrentOverlay = false; DirtyWorldLayer<AtmosphereWorldCurrentLayer>(); }
            if (AtmosphereOverlaySettings.ShowGlobalSurfaceTemperatureOverlay) { AtmosphereOverlaySettings.ShowGlobalSurfaceTemperatureOverlay = false; DirtyWorldLayer<AtmosphereWorldSurfaceTemperatureLayer>(); }
        }

        private static void DirtyWorldLayer<T>() where T : WorldDrawLayer
        {
            if (Find.World == null || Find.World.renderer == null || Find.WorldGrid == null) return;
            PlanetLayer surface = Find.WorldGrid.Surface;
            if (surface != null) Find.World.renderer.SetDirty<T>(surface);
        }
    }
}
