using UnityEngine;

namespace AtmosphereOverhaul.Simulation.Global
{
    public static class GlobalPrecipitationUtility
    {
        public const float MaxDisplayedMillimetersPerHour = 100f;

        public static float MillimetersPerHour(float precipitationIntensity01)
        {
            float intensity = Mathf.Clamp01(precipitationIntensity01);
            return intensity * intensity * MaxDisplayedMillimetersPerHour;
        }

        public static float IntensityFromMillimetersPerHour(float millimetersPerHour)
        {
            return Mathf.Sqrt(Mathf.Clamp01(millimetersPerHour / MaxDisplayedMillimetersPerHour));
        }
    }
}
