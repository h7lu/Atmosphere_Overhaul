using UnityEngine;

namespace AtmosphereOverhaul.Simulation.Global
{
    public struct GlobalOceanCurrentSample
    {
        public float EastMetersPerSecond;
        public float NorthMetersPerSecond;
        public float ThermalOffsetCelsius;
    }

    public static class GlobalStaticOceanCurrent
    {
        public static GlobalOceanCurrentSample Sample(bool ocean, float latitudeRadians, float longitudeRadians)
        {
            GlobalOceanCurrentSample sample = default(GlobalOceanCurrentSample);
            if (!ocean)
            {
                return sample;
            }

            float latDeg = latitudeRadians * Mathf.Rad2Deg;
            float absLatDeg = Mathf.Abs(latDeg);
            float hemisphere = latDeg >= 0f ? 1f : -1f;
            float cosLat = Mathf.Max(0f, Mathf.Cos(latitudeRadians));

            float tradeBand = 1f - Mathf.Clamp01(absLatDeg / 28f);
            float westerlyBand = Bell(absLatDeg, 42f, 18f);
            float polarBand = Bell(absLatDeg, 72f, 12f);
            float gyrePhase = Mathf.Sin(longitudeRadians * 2f + hemisphere * 0.65f);

            sample.EastMetersPerSecond =
                -1.15f * tradeBand +
                0.95f * westerlyBand -
                0.35f * polarBand +
                0.25f * gyrePhase * cosLat;

            sample.NorthMetersPerSecond =
                hemisphere * 0.65f * Mathf.Sin(longitudeRadians * 2f) *
                Mathf.Clamp01((55f - absLatDeg) / 55f);

            sample.ThermalOffsetCelsius = Mathf.Clamp(
                sample.NorthMetersPerSecond * hemisphere * 5.0f + gyrePhase * 2.5f,
                -8f,
                8f);

            return sample;
        }

        private static float Bell(float x, float center, float halfWidth)
        {
            float t = Mathf.Abs(x - center) / Mathf.Max(halfWidth, 0.001f);
            return Mathf.Clamp01(1f - t * t);
        }
    }
}
