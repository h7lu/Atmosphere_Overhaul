using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.Simulation
{
        public struct GroundResolved
    {
        public float Albedo;
        public float ThermalRate;
        public float MinTemp;
        public float MaxTemp;
    }

        public static class GroundMaterialTable
    {

        public const float DefaultGroundAlbedo = 0.20f;
        public const float DefaultGroundThermalRate = 0.45f;

                public const float NoLowerBound = -1e9f;

                public const float NoUpperBound = 1e9f;

        private static readonly Dictionary<TerrainDef, GroundResolved> ResolveCache =
            new Dictionary<TerrainDef, GroundResolved>();
        private static readonly object ResolveCacheLock = new object();

                public static GroundResolved ResolveGround(TerrainDef terrain)
        {
            if (terrain == null)
            {
                return new GroundResolved
                {
                    Albedo = DefaultGroundAlbedo,
                    ThermalRate = DefaultGroundThermalRate,
                    MinTemp = NoLowerBound,
                    MaxTemp = NoUpperBound
                };
            }

            lock (ResolveCacheLock)
            {
                if (ResolveCache.TryGetValue(terrain, out GroundResolved cached))
                {
                    return cached;
                }

                LookupGround(terrain, out float defaultAlbedo, out float defaultThermalRate);
                GroundResolved r;
                r.Albedo = defaultAlbedo;
                r.ThermalRate = defaultThermalRate;
                r.MinTemp = NoLowerBound;
                r.MaxTemp = NoUpperBound;

                AtmosphereTerrainExtension ext = terrain.GetModExtension<AtmosphereTerrainExtension>();
                if (ext != null)
                {
                    if (!float.IsNaN(ext.albedo))
                    {
                        r.Albedo = ext.albedo;
                    }
                    if (!float.IsNaN(ext.thermalRate))
                    {
                        r.ThermalRate = ext.thermalRate;
                    }

                    switch (ext.mode)
                    {
                        case AtmosphereGroundMode.Fixed:
                            r.MinTemp = ext.fixedTemperature;
                            r.MaxTemp = ext.fixedTemperature;
                            break;
                        case AtmosphereGroundMode.Capped:
                            r.MinTemp = ext.minTemperature;
                            r.MaxTemp = ext.maxTemperature;
                            if (r.MaxTemp < r.MinTemp)
                            {

                                float tmp = r.MinTemp;
                                r.MinTemp = r.MaxTemp;
                                r.MaxTemp = tmp;
                            }
                            break;
                    }
                }

                ResolveCache[terrain] = r;
                return r;
            }
        }

        public static void LookupGround(TerrainDef terrain, out float albedo, out float thermalRate)
        {
            if (terrain == null)
            {
                albedo = DefaultGroundAlbedo;
                thermalRate = DefaultGroundThermalRate;
                return;
            }

            if (terrain.IsWater)
            {

                albedo = 0.06f;
                thermalRate = 0.03f;
                return;
            }

            string name = terrain.defName ?? string.Empty;

            if (ContainsIgnoreCase(name, "Ice"))
            {

                albedo = 0.55f;
                thermalRate = 0.40f;
                return;
            }

            if (ContainsIgnoreCase(name, "Snow"))
            {

                albedo = 0.80f;
                thermalRate = 0.20f;
                return;
            }

            if (ContainsIgnoreCase(name, "Sand"))
            {

                albedo = 0.30f;
                thermalRate = 0.95f;
                return;
            }

            if (ContainsIgnoreCase(name, "Marsh") || ContainsIgnoreCase(name, "Mud"))
            {

                albedo = 0.10f;
                thermalRate = 0.20f;
                return;
            }

            if (terrain.fertility > 0.4f)
            {

                albedo = 0.18f;
                thermalRate = 0.70f;
                return;
            }

            albedo = DefaultGroundAlbedo;
            thermalRate = DefaultGroundThermalRate;
        }

        public const float RoofRockBaselineAlbedo = 0.20f;
        public const float ConstructedAlbedoMultiplier = 1.5f;

                public const float VanillaThinRoofThermalRate = 0.015f;

        public const float ThinRockAlbedo = RoofRockBaselineAlbedo;
        public const float ThinRockThermalRate = VanillaThinRoofThermalRate;
        public const float ConstructedRoofThermalRate = VanillaThinRoofThermalRate;

        public const float ThickRockAlbedo = 0.10f;
        public const float ThickRockThermalRate = 0f;

        public const float UnknownRoofAlbedo = RoofRockBaselineAlbedo;
        public const float UnknownRoofThermalRate = VanillaThinRoofThermalRate;

        public static void LookupRoof(RoofDef roof, out float albedo, out float thermalRate)
        {
            if (roof == null)
            {
                albedo = 0f;
                thermalRate = 0f;
                return;
            }

            if (roof == RoofDefOf.RoofRockThick)
            {
                albedo = ThickRockAlbedo;
                thermalRate = ThickRockThermalRate;
                return;
            }

            if (roof == RoofDefOf.RoofRockThin)
            {
                albedo = ThinRockAlbedo;
                thermalRate = ThinRockThermalRate;
                return;
            }

            if (roof == RoofDefOf.RoofConstructed)
            {
                albedo = RoofRockBaselineAlbedo * ConstructedAlbedoMultiplier;
                thermalRate = ConstructedRoofThermalRate;
                return;
            }

            string name = roof.defName ?? string.Empty;
            if (ContainsIgnoreCase(name, "Thick"))
            {
                albedo = ThickRockAlbedo;
                thermalRate = ThickRockThermalRate;
                return;
            }

            if (ContainsIgnoreCase(name, "Thin") || ContainsIgnoreCase(name, "Rock") || ContainsIgnoreCase(name, "Natural"))
            {
                albedo = ThinRockAlbedo;
                thermalRate = ThinRockThermalRate;
                return;
            }

            if (ContainsIgnoreCase(name, "Construct") || ContainsIgnoreCase(name, "Built"))
            {
                albedo = RoofRockBaselineAlbedo * ConstructedAlbedoMultiplier;
                thermalRate = ConstructedRoofThermalRate;
                return;
            }

            albedo = UnknownRoofAlbedo;
            thermalRate = UnknownRoofThermalRate;
        }

        private static bool ContainsIgnoreCase(string source, string value)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(value))
            {
                return false;
            }

            return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
