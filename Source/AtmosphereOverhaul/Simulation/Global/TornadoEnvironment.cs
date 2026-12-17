using System;

namespace AtmosphereOverhaul.Simulation.Global
{
        public static class TornadoEnvironment
    {
        public const float InstabilityScaleK = 4f;
        public const float DeepShearScale = 20f;
        public const float LowShearScale = 10f;
        public const float StormRainMm = 1f;

        public static float Index(
            float t10K, float rh10, float p10Pa, float u10, float v10,
            float u14, float v14,
            float t27K, float p27Pa, float t43K, float p43Pa,
            float t63K, float p63Pa, float u63, float v63,
            float rainMmPerHour)
        {
            float parcel = ThetaE(t10K, p10Pa, Saturation(t10K) * Clamp(rh10, 0f, 1f));
            float envMin = Math.Min(ThetaE(t27K, p27Pa, Saturation(t27K)),
                Math.Min(ThetaE(t43K, p43Pa, Saturation(t43K)), ThetaE(t63K, p63Pa, Saturation(t63K))));
            float instability = Clamp((parcel - envMin) / InstabilityScaleK, 0f, 2f);
            if (instability <= 0f) return 0f;
            float deep = Clamp(Hypot(u63 - u10, v63 - v10) / DeepShearScale, 0f, 2f);
            float low = Clamp(Hypot(u14 - u10, v14 - v10) / LowShearScale, 0f, 2f);
            float moisture = Clamp((rh10 - 0.5f) / 0.3f, 0f, 1f);
            float storm = Clamp(rainMmPerHour / StormRainMm, 0f, 1f);
            return instability * deep * low * moisture * storm;
        }

                public static float Saturation(float kelvin)
        {
            float c = kelvin - 273.15f;
            return 611.2f * (float)Math.Exp(17.67f * c / Math.Max(1f, c + 243.5f));
        }

                public static float ThetaE(float kelvin, float pressurePa, float vapourPa)
        {
            float p = Math.Max(1000f, pressurePa);
            float e = Math.Min(vapourPa, 0.5f * p);
            float r = 0.622f * e / Math.Max(1f, p - e);
            float theta = kelvin * (float)Math.Pow(100000.0 / p, 0.2854);
            return theta * (float)Math.Exp(2.5e6f * r / (1005f * Math.Max(150f, kelvin)));
        }

        private static float Hypot(float a, float b) => (float)Math.Sqrt(a * a + b * b);
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
