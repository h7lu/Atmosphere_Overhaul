namespace AtmosphereOverhaul.RimWorld
{
    public sealed class AtmosphereWorldLowerTemperatureLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.LowerTemperature;
    }

    public sealed class AtmosphereWorldLowerHumidityLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.LowerHumidity;
    }

    public sealed class AtmosphereWorldLowerAirPressureLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.LowerAirPressure;
    }

    public sealed class AtmosphereWorldLowerWindLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.LowerWind;
    }

    public sealed class AtmosphereWorldLowerStreamlineLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.LowerStreamline;
    }

    public sealed class AtmosphereWorldUpperTemperatureLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.UpperTemperature;
    }

    public sealed class AtmosphereWorldUpperHumidityLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.UpperHumidity;
    }

    public sealed class AtmosphereWorldUpperAirPressureLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.UpperAirPressure;
    }

    public sealed class AtmosphereWorldUpperWindLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.UpperWind;
    }

    public sealed class AtmosphereWorldUpperStreamlineLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.UpperStreamline;
    }

    public sealed class AtmosphereWorldCloudLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.Clouds;
    }

    public sealed class AtmosphereWorldUpperCloudLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.UpperClouds;
    }

    public sealed class AtmosphereWorldCloudShadeLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.CloudShade;
    }

    public sealed class AtmosphereWorldCurrentLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.Current;
    }

    public sealed class AtmosphereWorldSeaIceLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.SeaIce;
    }

    public sealed class AtmosphereWorldAltitudeLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.Altitude;
    }

    public sealed class AtmosphereWorldPrecipitationLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.Precipitation;
    }

    public sealed class AtmosphereWorldSurfaceTemperatureLayer : AtmosphereWorldOverlayLayer
    {
        protected override AtmosphereWorldOverlayMode Mode => AtmosphereWorldOverlayMode.SurfaceTemperature;
    }
}
