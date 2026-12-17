namespace AtmosphereOverhaul.RimWorld
{
    public static class AtmosphereOverlaySettings
    {
        public static bool ShowHumidityOverlay;
        public static bool ShowAirPressureOverlay;
        public static bool ShowWindOverlay;
        public static bool ShowOxygenOverlay;
        public static bool ShowStreamlineOverlay;
        public static bool ShowGroundTemperatureOverlay;
        public static bool ShowFeelsLikeTemperatureOverlay;
        public static bool ShowSoilWaterOverlay;
        public static bool ShowBuildingFailureRiskOverlay;
        public static bool ShowRoofFailureRiskOverlay;
        public static bool ShowGlobalLowerTemperatureOverlay;
        public static bool ShowGlobalLowerHumidityOverlay;
        public static bool ShowGlobalLowerAirPressureOverlay;
        public static bool ShowGlobalLowerWindOverlay;
        public static bool ShowGlobalLowerStreamlineOverlay;

        public static bool ShowGlobalCloudOverlay;
        public static bool ShowGlobalAllCloudsOverlay;
        public static bool ShowGlobalCurrentOverlay;
        public static bool ShowGlobalAltitudeOverlay;
        public static bool ShowGlobalPrecipitationOverlay;
        public static bool ShowGlobalSurfaceTemperatureOverlay;
        public static bool ShowGlobalLatLonGridOverlay;
        public static bool ShowGlobalWeatherSystemOverlay;
        public static bool ShowForecastSlider;
        public static int GlobalAtmosphereLayer = 7;

        public static void SwitchAllOff()
        {
            ShowHumidityOverlay = false;
            ShowAirPressureOverlay = false;
            ShowWindOverlay = false;
            ShowOxygenOverlay = false;
            ShowStreamlineOverlay = false;
            ShowGroundTemperatureOverlay = false;
            ShowFeelsLikeTemperatureOverlay = false;
            ShowSoilWaterOverlay = false;
            ShowBuildingFailureRiskOverlay = false;
            ShowRoofFailureRiskOverlay = false;
            ShowGlobalLowerTemperatureOverlay = false;
            ShowGlobalLowerHumidityOverlay = false;
            ShowGlobalLowerAirPressureOverlay = false;
            ShowGlobalLowerWindOverlay = false;
            ShowGlobalLowerStreamlineOverlay = false;
            ShowGlobalCloudOverlay = false;
            ShowGlobalAllCloudsOverlay = false;
            ShowGlobalCurrentOverlay = false;
            ShowGlobalAltitudeOverlay = false;
            ShowGlobalPrecipitationOverlay = false;
            ShowGlobalSurfaceTemperatureOverlay = false;
            ShowGlobalLatLonGridOverlay = false;
            ShowGlobalWeatherSystemOverlay = ShowForecastSlider = false;
        }

        public static readonly int[] LayerAltitudeMeters = { 16000, 11800, 8500, 6300, 4300, 2700, 1400, 10 };
        public static int SelectedLayer => UnityEngine.Mathf.Clamp(GlobalAtmosphereLayer, 0, 7);
        public static string SelectedLayerLabel => LayerAltitudeMeters[SelectedLayer] + "m";
    }
}
