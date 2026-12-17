using AtmosphereOverhaul.Simulation.Global;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public static class VanillaWeatherDerivation
    {
        public const float MetersPerSecondPerWindUnit = 10f;
        private const float TicksPerDay = 60000f;

        public static Vector2 AmbientWind(Map map, float maxSpeed)
        {
            if (map == null || map.windManager == null) return Vector2.zero;
            float speed = map.windManager.WindSpeed * MetersPerSecondPerWindUnit;
            if (speed <= 0f) return Vector2.zero;
            float heading = Heading(map);
            return Vector2.ClampMagnitude(new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)) * speed, Mathf.Max(0f, maxSpeed));
        }

                public static float Heading(Map map)
        {
            int seed = Gen.HashCombineInt(Find.World.info.Seed, map.Tile.tileId);
            float baseHeading = Unit(seed, 1) * Mathf.PI * 2f;
            float ticks = Find.TickManager != null ? Find.TickManager.TicksAbs : 0;
            float slow = 1.1f * Mathf.Sin(Mathf.PI * 2f * (ticks / (2.7f * TicksPerDay) + Unit(seed, 2)));
            float fast = 0.45f * Mathf.Sin(Mathf.PI * 2f * (ticks / (0.83f * TicksPerDay) + Unit(seed, 3)));
            float wet = map.weatherManager != null ? Mathf.Clamp01(map.weatherManager.RainRate + map.weatherManager.SnowRate) : 0f;
            return baseHeading + slow + fast + wet * (Unit(seed, 4) - 0.5f) * 1.6f;
        }

        private static float Unit(int seed, int salt)
        {
            uint h = (uint)seed ^ ((uint)salt * 0x9E3779B9u);
            h ^= h >> 16; h *= 0x85EBCA6Bu; h ^= h >> 13; h *= 0xC2B2AE35u; h ^= h >> 16;
            return (h & 0xFFFFFFu) / 16777216f;
        }
    }
}
