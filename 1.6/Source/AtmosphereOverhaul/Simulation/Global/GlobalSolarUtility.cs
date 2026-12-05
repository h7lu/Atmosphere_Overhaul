using System.Threading;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Simulation.Global
{
    public enum GlobalSolarDayState
    {
        Normal,
        PolarDay,
        PolarNight
    }

    public struct GlobalSolarSample
    {
        public float LatitudeRadians;
        public float LongitudeRadians;
        public float DeclinationRadians;
        public float SubsolarLongitudeRadians;
        public float SolarElevationRadians;
        public float SolarSinElevation;
        public float SolarIrradiance01;
        public float DailyMeanIrradiance01;
        public float LocalHour;
        public float SunriseHour;
        public float SunsetHour;
        public GlobalSolarDayState DayState;
    }

    public static class GlobalSolarUtility
    {
        public const float ObliquityDegrees = 23.5f;
        public const float ObliquityRadians = ObliquityDegrees * Mathf.Deg2Rad;
        private const long VanillaTicksPerDay = 60000;
        private const long VanillaTicksPerYear = 60 * VanillaTicksPerDay;
        private const long ClimateSecondsPerDay = 86400;
        private const int ClimateSecondsPerYear = 60 * 86400;

        public static long GameStartAbsTick;

        public static void SetGameStartAbsTick(long value)
        {
            Volatile.Write(ref GameStartAbsTick, value);
        }

        public static long GetGameStartAbsTick()
        {
            return Volatile.Read(ref GameStartAbsTick);
        }

        public static long ClimateSecondsForGameTick(long ticksGame)
        {
            return ClimateTickFromVanillaAbsTick(ticksGame + Volatile.Read(ref GameStartAbsTick));
        }

        private const float TwoPi = Mathf.PI * 2f;

        public static GlobalSolarSample Sample(float latitudeRadians, float longitudeRadians, long tick)
        {
            float declination = DeclinationRadians(tick);
            float localDay = LocalDayProgress01(tick, longitudeRadians);
            float hourAngle = TwoPi * (localDay - 0.5f);
            float sinLat = Mathf.Sin(latitudeRadians);
            float cosLat = Mathf.Cos(latitudeRadians);
            float sinDec = Mathf.Sin(declination);
            float cosDec = Mathf.Cos(declination);
            float sinElevation = sinLat * sinDec + cosLat * cosDec * Mathf.Cos(hourAngle);
            sinElevation = Mathf.Clamp(sinElevation, -1f, 1f);

            GlobalSolarSample sample = default(GlobalSolarSample);
            sample.LatitudeRadians = latitudeRadians;
            sample.LongitudeRadians = longitudeRadians;
            sample.DeclinationRadians = declination;
            sample.SubsolarLongitudeRadians = SubsolarLongitudeRadians(tick);
            sample.SolarSinElevation = sinElevation;
            sample.SolarElevationRadians = Mathf.Asin(sinElevation);
            sample.SolarIrradiance01 = SolarIrradianceFromSinElevation(sinElevation);
            sample.DailyMeanIrradiance01 = DailyMeanIrradiance01(latitudeRadians, declination);
            sample.LocalHour = localDay * 24f;

            GlobalSolarDayState state;
            float sunrise;
            float sunset;
            ComputeSunriseSunsetHours(latitudeRadians, declination, out state, out sunrise, out sunset);
            sample.DayState = state;
            sample.SunriseHour = sunrise;
            sample.SunsetHour = sunset;
            return sample;
        }

        public static bool TrySample(PlanetTile tile, long tick, out GlobalSolarSample sample)
        {
            if (!tile.Valid || Find.WorldGrid == null)
            {
                sample = default(GlobalSolarSample);
                return false;
            }

            Vector2 longLat = Find.WorldGrid.LongLatOf(tile);
            sample = Sample(longLat.y * Mathf.Deg2Rad, longLat.x * Mathf.Deg2Rad, tick);
            return true;
        }

        public static float CelestialSunGlow(PlanetTile tile, long tick)
        {
            GlobalSolarSample sample;
            if (!TrySample(tile, tick, out sample))
            {
                return 0f;
            }

            return CelestialSunGlow(sample.SolarSinElevation);
        }

        public static float CelestialSunGlow(float solarSinElevation)
        {
            return Mathf.Clamp01(Mathf.InverseLerp(-0.05f, 0.70f, solarSinElevation));
        }

        public static float LightingSunIntensity(float solarSinElevation)
        {
            return Mathf.Clamp01(Mathf.InverseLerp(-0.02f, 0.35f, solarSinElevation));
        }

        public static float ShadowStrength(float solarSinElevation)
        {
            float glow = CelestialSunGlow(solarSinElevation);
            return Mathf.Clamp01(Mathf.Abs(glow - 0.6f) / 0.15f);
        }

        public static float YearProgress01(long tick)
        {
            return PositiveModulo(tick, ClimateSecondsPerYear) / (float)ClimateSecondsPerYear;
        }

        public static float DayProgress01(long tick)
        {
            return PositiveModulo(tick, (int)ClimateSecondsPerDay) / (float)ClimateSecondsPerDay;
        }

        public static float LocalDayProgress01(long tick, float longitudeRadians)
        {
            float day = DayProgress01(tick);
            return Repeat01(day + longitudeRadians / TwoPi);
        }

        public static float DeclinationRadians(long tick)
        {
            return ObliquityRadians * Mathf.Sin(TwoPi * YearProgress01(tick));
        }

        public static float SubsolarLongitudeRadians(long tick)
        {
            float longitude = Mathf.PI - TwoPi * DayProgress01(tick);
            return NormalizeRadians(longitude);
        }

        public static Vector3 SunDirectionWorldSpace(long tick)
        {
            return SurfaceNormal(DeclinationRadians(tick), SubsolarLongitudeRadians(tick));
        }

        public static float SolarIrradianceFromSinElevation(float solarSinElevation)
        {
            return Mathf.Clamp01(solarSinElevation);
        }

        public static float DailyMeanIrradiance01(float latitudeRadians, float declinationRadians)
        {
            float sinLat = Mathf.Sin(latitudeRadians);
            float cosLat = Mathf.Cos(latitudeRadians);
            float sinDec = Mathf.Sin(declinationRadians);
            float cosDec = Mathf.Cos(declinationRadians);
            float cosH0 = -Mathf.Tan(latitudeRadians) * Mathf.Tan(declinationRadians);

            float mean;
            if (cosH0 <= -1f)
            {
                mean = sinLat * sinDec;
            }
            else if (cosH0 >= 1f)
            {
                mean = 0f;
            }
            else
            {
                float h0 = Mathf.Acos(Mathf.Clamp(cosH0, -1f, 1f));
                mean = (h0 * sinLat * sinDec + cosLat * cosDec * Mathf.Sin(h0)) / Mathf.PI;
            }

            return Mathf.Clamp01(mean / 0.42f);
        }

        public static void ComputeSunriseSunsetHours(
            float latitudeRadians,
            float declinationRadians,
            out GlobalSolarDayState state,
            out float sunriseHour,
            out float sunsetHour)
        {
            float cosH0 = -Mathf.Tan(latitudeRadians) * Mathf.Tan(declinationRadians);
            if (cosH0 <= -1f)
            {
                state = GlobalSolarDayState.PolarDay;
                sunriseHour = 0f;
                sunsetHour = 24f;
                return;
            }

            if (cosH0 >= 1f)
            {
                state = GlobalSolarDayState.PolarNight;
                sunriseHour = -1f;
                sunsetHour = -1f;
                return;
            }

            float h0 = Mathf.Acos(Mathf.Clamp(cosH0, -1f, 1f));
            float daylightHours = 24f * h0 / Mathf.PI;
            state = GlobalSolarDayState.Normal;
            sunriseHour = 12f - daylightHours * 0.5f;
            sunsetHour = 12f + daylightHours * 0.5f;
        }

        public static long ClimateTickFromVanillaAbsTick(long ticksAbs)
        {
            long yearTick = ticksAbs % VanillaTicksPerYear;
            if (yearTick < 0) yearTick += VanillaTicksPerYear;
            return VanillaTicksToClimateSeconds(yearTick);
        }

        private static long VanillaTicksToClimateSeconds(long ticks)
        {
            return (long)Mathf.Round((float)(ticks * (double)ClimateSecondsPerDay / VanillaTicksPerDay));
        }

        private static Vector3 SurfaceNormal(float latitudeRadians, float longitudeRadians)
        {
            float cosLat = Mathf.Cos(latitudeRadians);
            return new Vector3(
                Mathf.Sin(longitudeRadians) * cosLat,
                Mathf.Sin(latitudeRadians),
                -Mathf.Cos(longitudeRadians) * cosLat).normalized;
        }

        private static long PositiveModulo(long value, int modulus)
        {
            long result = value % modulus;
            return result < 0L ? result + modulus : result;
        }

        private static float Repeat01(float value)
        {
            value -= Mathf.Floor(value);
            return value < 0f ? value + 1f : value;
        }

        private static float NormalizeRadians(float radians)
        {
            while (radians <= -Mathf.PI)
            {
                radians += TwoPi;
            }

            while (radians > Mathf.PI)
            {
                radians -= TwoPi;
            }

            return radians;
        }
    }
}
