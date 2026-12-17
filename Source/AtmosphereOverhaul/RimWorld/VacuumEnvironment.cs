using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        internal static class VacuumEnvironment
    {
                public const float AmbientCelsius = -75f;
        public const float AmbientOxygenPercent = 80f;

                internal static System.Func<Map, float?> AmbientOverride;

        public static float AmbientFor(Map map)
        {
            System.Func<Map, float?> f = AmbientOverride;
            if (f != null) { float? v = f(map); if (v.HasValue) return v.Value; }
            return AmbientCelsius;
        }
                public const float SubstructureRoofStrengthScale = 4f;
                public const float SubstructureWallFactor = 1f;

                public const float OrbitGripFactor = 0.1f;

        public static float Grip(Map map)
        {
            return IsVacuumMap(map) ? OrbitGripFactor : 1f;
        }

        public static bool IsVacuumMap(Map map)
        {
            if (map == null || !ModsConfig.OdysseyActive) return false;

            try
            {
                if (!map.Tile.Valid) return false;
                var biome = map.Biome;
                return biome != null && biome.inVacuum;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

                public static float LocalPressureRatio(LocalAtmosphereEngine engine, int index)
        {
            if (engine == null) return 1f;
            return Mathf.Max(0f, engine.AmbientSurfacePressurePa + engine.StoredPressureAt(index))
                / AtmosphereColorUtility.StandardPressurePascals;
        }

        private static readonly Dictionary<TerrainDef, bool> SubstructureCache = new Dictionary<TerrainDef, bool>();

                public static bool IsSubstructure(TerrainDef terrain)
        {
            if (terrain == null) return false;
            bool result;
            if (SubstructureCache.TryGetValue(terrain, out result)) return result;
            result = false;
            if (terrain.affordances != null)
                for (int i = 0; i < terrain.affordances.Count; i++)
                    if (terrain.affordances[i] != null && terrain.affordances[i].defName == "Substructure") { result = true; break; }
            SubstructureCache[terrain] = result;
            return result;
        }

                public const float SubstructureWindFactor = 1f;

                public static float WallWindFactor(TerrainDef terrain)
        {
            AtmosphereTerrainExtension ext = terrain != null ? terrain.GetModExtension<AtmosphereTerrainExtension>() : null;
            if (ext != null && ext.wallWindToleranceFactor > 0f) return ext.wallWindToleranceFactor;
            return IsSubstructure(terrain) ? SubstructureWindFactor : 1f;
        }

                public static float RoofWindFactor(TerrainDef terrain)
        {
            AtmosphereTerrainExtension ext = terrain != null ? terrain.GetModExtension<AtmosphereTerrainExtension>() : null;
            return ext != null && ext.roofWindToleranceFactor > 0f ? ext.roofWindToleranceFactor : 1f;
        }

                public static float WallPressureFactor(TerrainDef terrain)
        {
            AtmosphereTerrainExtension ext = terrain != null ? terrain.GetModExtension<AtmosphereTerrainExtension>() : null;
            if (ext != null && ext.wallPressureToleranceFactor > 0f) return ext.wallPressureToleranceFactor;
            return IsSubstructure(terrain) ? SubstructureWallFactor : 1f;
        }

                public static float RoofTolerancePa(TerrainDef terrain)
        {
            AtmosphereTerrainExtension ext = terrain != null ? terrain.GetModExtension<AtmosphereTerrainExtension>() : null;
            return ext != null && ext.roofPressureTolerancePa > 0f ? ext.roofPressureTolerancePa : 0f;
        }

                public static float RoofStrengthScale(TerrainDef terrain)
        {
            return IsSubstructure(terrain) ? SubstructureRoofStrengthScale : 1f;
        }
    }
}
