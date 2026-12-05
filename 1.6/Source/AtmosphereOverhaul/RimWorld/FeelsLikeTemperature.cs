using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public static class FeelsLikeTemperature
    {
        public static float Celsius(float airCelsius, float relativeHumidity01, float windMetersPerSecond, float pressureRatio)
        {
            return Celsius(airCelsius, relativeHumidity01, windMetersPerSecond, pressureRatio, AtmosphereOverhaulSettings.HeatIndexScale);
        }

        public static float Celsius(float airCelsius, float relativeHumidity01, float windMetersPerSecond, float pressureRatio, float heatIndexScale)
        {
            float result = airCelsius;
            float density = Mathf.Clamp(pressureRatio * 288.15f / Mathf.Max(150f, airCelsius + 273.15f), 0f, 3f);

            float coldWeight = Mathf.Clamp01((20f - airCelsius) / 10f);
            if (coldWeight > 0f)
            {
                float kmh = Mathf.Max(0f, windMetersPerSecond) * density * 3.6f * 1.5f;
                float fade = Mathf.Clamp01(kmh / 4.8f);
                if (fade > 0f)
                {
                    float p = Mathf.Pow(Mathf.Max(4.8f, kmh), 0.16f);
                    float chill = 13.12f + 0.6215f * airCelsius - 11.37f * p + 0.3965f * airCelsius * p;
                    result += coldWeight * fade * Mathf.Min(0f, chill - airCelsius);
                }
            }

            if (heatIndexScale > 0f)
            {
                float warmWeight = Mathf.Clamp01((airCelsius - 20f) / 7f);
                if (warmWeight > 0f) result += warmWeight * heatIndexScale * HeatIndexDelta(airCelsius, Mathf.Clamp01(relativeHumidity01) * 100f);
            }
            return result;
        }

        public static float HeatIndexScaleFor(Pawn pawn)
        {
            if (pawn == null || pawn.RaceProps == null) return AtmosphereOverhaulSettings.HeatIndexScale;
            if (pawn.RaceProps.Humanlike) return AtmosphereOverhaulSettings.HeatIndexScale;
            if (!pawn.RaceProps.IsFlesh) return 0f;
            return AtmosphereOverhaulSettings.AnimalHeatIndexScale;
        }

                private static float HeatIndexDelta(float celsius, float rh)
        {
            float t = Mathf.Min(celsius, 50f) * 1.8f + 32f;
            float simple = 0.5f * (t + 61f + (t - 68f) * 1.2f + rh * 0.094f);
            float blend = Mathf.Clamp01(((simple + t) * 0.5f - 78f) / 4f);
            float hi = simple;
            if (blend > 0f)
            {
                float r = -42.379f + 2.04901523f * t + 10.14333127f * rh - 0.22475541f * t * rh - 0.00683783f * t * t
                    - 0.05481717f * rh * rh + 0.00122874f * t * t * rh + 0.00085282f * t * rh * rh - 0.00000199f * t * t * rh * rh;
                if (rh < 13f && t >= 80f && t <= 112f)
                    r -= (13f - rh) / 4f * Mathf.Sqrt(Mathf.Max(0f, (17f - Mathf.Abs(t - 95f)) / 17f));
                else if (rh > 85f && t >= 80f && t <= 87f)
                    r += (rh - 85f) / 10f * ((87f - t) / 5f);
                hi = Mathf.Lerp(simple, r, blend);
            }
            float delta = (hi - t) / 1.8f;
            return Mathf.Clamp(delta, -8f, 25f);
        }

                public static bool TryGet(AtmosphereMapComponent component, int index, out float celsius)
        {
            celsius = 0f;
            if (component == null || component.Engine == null) return false;
            if (!component.TryGetSample(index, out LocalAtmosphereSample sample)) return false;
            float wind = Mathf.Sqrt(sample.VelocityX * sample.VelocityX + sample.VelocityZ * sample.VelocityZ);
            float pressure = VacuumEnvironment.LocalPressureRatio(component.Engine, index);
            celsius = Celsius(sample.Temperature, sample.Moisture, wind, pressure);
            return true;
        }

                public static bool TryGetFromAir(AtmosphereMapComponent component, int index, float airCelsius, out float celsius)
        {
            return TryGetFromAir(component, index, airCelsius, AtmosphereOverhaulSettings.HeatIndexScale, out celsius);
        }

                public static bool TryGetFromAir(AtmosphereMapComponent component, int index, float airCelsius, float heatIndexScale, out float celsius)
        {
            celsius = airCelsius;
            if (component == null || component.Engine == null) return false;
            if (!component.TryGetSample(index, out LocalAtmosphereSample sample) || sample.ObstacleMask <= 0.5f) return false;
            float wind = Mathf.Sqrt(sample.VelocityX * sample.VelocityX + sample.VelocityZ * sample.VelocityZ);
            celsius = Celsius(airCelsius, sample.Moisture, wind, VacuumEnvironment.LocalPressureRatio(component.Engine, index), heatIndexScale);
            return true;
        }

        public static bool TryGet(Map map, IntVec3 cell, out float celsius)
        {
            celsius = 0f;
            if (map == null || !cell.InBounds(map)) return false;
            return TryGet(map.GetComponent<AtmosphereMapComponent>(), map.cellIndices.CellToIndex(cell), out celsius);
        }
    }
}
