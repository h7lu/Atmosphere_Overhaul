using RimWorld.Planet;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation.Global
{
    public sealed class GlobalClimateTileCache
    {
        public readonly int TileCount;
        public readonly float[] BaseTemperature;
        public readonly float[] Rainfall;
        public readonly float[] Elevation;
        public readonly float[] LatitudeRadians;
        public readonly float[] LongitudeRadians;
        public readonly bool[] Ocean;
        public readonly bool[] SeaIce;
        public readonly bool[] UnderlyingOcean;
        public readonly float[] PhysicsSeaIceFraction;
        public readonly float[] AerodynamicElevation;
        public readonly int[] NeighborOffsets;
        public readonly int[] NeighborIds;
        public readonly float[] NeighborDirectionEast;
        public readonly float[] NeighborDirectionNorth;
        public readonly float[] NeighborDistanceMeters;
        public readonly float[] ElevationGradientEast;
        public readonly float[] ElevationGradientNorth;
        public readonly float[] OceanCurrentEast;
        public readonly float[] OceanCurrentNorth;
        public readonly float[] OceanCurrentHeat;
        public readonly float[] Albedo;
        public readonly float[] HeatCapacity;
        public readonly float[] SurfaceFriction;

        public float[] SeasonalCos, SeasonalSin;

        public string[] TileBiomeName;
        public string[][] TileMutatorNames;
        public float[] Pollution;
        public readonly float[] EvaporationBase;

        public OverallTemperature PlanetTemperature = OverallTemperature.Normal;

        public double BuildMilliseconds;

        private GlobalClimateTileCache(
            int tileCount,
            float[] baseTemperature,
            float[] rainfall,
            float[] elevation,
            float[] latitudeRadians,
            float[] longitudeRadians,
            bool[] ocean,
            bool[] seaIce,
            bool[] underlyingOcean,
            float[] physicsSeaIceFraction,
            float[] aerodynamicElevation,
            int[] neighborOffsets,
            int[] neighborIds,
            float[] neighborDirectionEast,
            float[] neighborDirectionNorth,
            float[] neighborDistanceMeters,
            float[] elevationGradientEast,
            float[] elevationGradientNorth,
            float[] oceanCurrentEast,
            float[] oceanCurrentNorth,
            float[] oceanCurrentHeat,
            float[] albedo,
            float[] heatCapacity,
            float[] surfaceFriction,
            float[] evaporationBase)
        {
            TileCount = tileCount;
            BaseTemperature = baseTemperature;
            Rainfall = rainfall;
            Elevation = elevation;
            LatitudeRadians = latitudeRadians;
            LongitudeRadians = longitudeRadians;
            Ocean = ocean;
            SeaIce = seaIce;
            UnderlyingOcean = underlyingOcean;
            PhysicsSeaIceFraction = physicsSeaIceFraction;
            AerodynamicElevation = aerodynamicElevation;
            NeighborOffsets = neighborOffsets;
            NeighborIds = neighborIds;
            NeighborDirectionEast = neighborDirectionEast;
            NeighborDirectionNorth = neighborDirectionNorth;
            NeighborDistanceMeters = neighborDistanceMeters;
            ElevationGradientEast = elevationGradientEast;
            ElevationGradientNorth = elevationGradientNorth;
            OceanCurrentEast = oceanCurrentEast;
            OceanCurrentNorth = oceanCurrentNorth;
            OceanCurrentHeat = oceanCurrentHeat;
            Albedo = albedo;
            HeatCapacity = heatCapacity;
            SurfaceFriction = surfaceFriction;
            EvaporationBase = evaporationBase;
        }

        public static GlobalClimateTileCache Build(PlanetLayer layer)
        {
            if (layer == null || layer.TilesCount <= 0)
            {
                return null;
            }

            var buildClock = System.Diagnostics.Stopwatch.StartNew();
            int tileCount = layer.TilesCount;
            float[] baseTemperature = new float[tileCount];
            float[] rainfall = new float[tileCount];
            float[] elevation = new float[tileCount];
            float[] latitudeRadians = new float[tileCount];
            float[] longitudeRadians = new float[tileCount];
            bool[] ocean = new bool[tileCount];
            bool[] seaIce = new bool[tileCount];
            bool[] underlyingOcean = new bool[tileCount];
            float[] physicsSeaIceFraction = new float[tileCount];
            float[] hillRoughness = new float[tileCount];
            float[] seasonalCos = new float[tileCount];
            float[] seasonalSin = new float[tileCount];
            float[] aerodynamicElevation = new float[tileCount];
            float[] wetness = new float[tileCount];
            float[] landIce = new float[tileCount];
            Vector3[] centers = new Vector3[tileCount];
            int[] neighborOffsets = new int[tileCount + 1];

            int neighborTotal = 0;
            for (int tileId = 0; tileId < tileCount; tileId++)
            {
                Tile tile = layer[tileId];
                Vector2 longLat = layer.LongLatOf(layer.PlanetTileForID(tileId));
                longitudeRadians[tileId] = longLat.x * Mathf.Deg2Rad;
                latitudeRadians[tileId] = longLat.y * Mathf.Deg2Rad;

                baseTemperature[tileId] = tile != null ? tile.temperature : 20f;
                rainfall[tileId] = tile != null ? tile.rainfall : 1000f;
                hillRoughness[tileId] = tile != null ? HillRoughness(tile.hilliness) : 0f;
                FitSeasonalHarmonic(layer.PlanetTileForID(tileId), out seasonalCos[tileId], out seasonalSin[tileId]);
                seaIce[tileId] = IsSeaIce(tile);
                underlyingOcean[tileId] = tile != null && tile.WaterCovered;
                physicsSeaIceFraction[tileId] = SeaIceFractionForTile(tile, seaIce[tileId], underlyingOcean[tileId], Mathf.Abs(longLat.y));
                ocean[tileId] = underlyingOcean[tileId] && physicsSeaIceFraction[tileId] < 0.92f;
                elevation[tileId] = tile == null
                    ? 0f
                    : seaIce[tileId]
                        ? Mathf.Max(300f, tile.elevation)
                        : ocean[tileId] ? 0f : tile.elevation;
                aerodynamicElevation[tileId] = tile == null
                    ? 0f
                    : underlyingOcean[tileId]
                        ? 0f
                        : tile.elevation;
                wetness[tileId] = TileWetness(tile);
                landIce[tileId] = LandIce(tile);

                centers[tileId] = layer.GetTileCenter(tileId).normalized;

                neighborOffsets[tileId] = neighborTotal;
                int neighborCount = layer.GetTileNeighborCount(tileId);
                for (int i = 0; i < neighborCount; i++)
                {
                    PlanetTile neighbor = layer.GetTileNeighbor(tileId, i);
                    if (neighbor.Valid && (uint)neighbor.tileId < (uint)tileCount)
                    {
                        neighborTotal++;
                    }
                }
            }

            neighborOffsets[tileCount] = neighborTotal;
            int[] neighborIds = new int[neighborTotal];
            float[] neighborDirectionEast = new float[neighborTotal];
            float[] neighborDirectionNorth = new float[neighborTotal];
            float[] neighborDistanceMeters = new float[neighborTotal];
            float[] elevationGradientEast = new float[tileCount];
            float[] elevationGradientNorth = new float[tileCount];
            float[] oceanCurrentEast = new float[tileCount];
            float[] oceanCurrentNorth = new float[tileCount];
            float[] oceanCurrentHeat = new float[tileCount];
            float[] albedo = new float[tileCount];
            float[] heatCapacity = new float[tileCount];
            float[] surfaceFriction = new float[tileCount];
            float[] evaporationBase = new float[tileCount];

            int cursor = 0;
            for (int tileId = 0; tileId < tileCount; tileId++)
            {
                Vector3 normal = centers[tileId];
                Vector3 east;
                Vector3 north;
                TangentBasis(normal, out east, out north);

                int neighborCount = layer.GetTileNeighborCount(tileId);
                for (int i = 0; i < neighborCount; i++)
                {
                    PlanetTile neighbor = layer.GetTileNeighbor(tileId, i);
                    if (!neighbor.Valid || (uint)neighbor.tileId >= (uint)tileCount)
                    {
                        continue;
                    }

                    Vector3 toNeighbor = centers[neighbor.tileId] - normal;
                    toNeighbor -= Vector3.Dot(toNeighbor, normal) * normal;
                    Vector3 direction = Vector3.zero;
                    if (toNeighbor.sqrMagnitude >= 1e-8f)
                    {
                        direction = toNeighbor.normalized;
                    }

                    neighborIds[cursor] = neighbor.tileId;
                    neighborDirectionEast[cursor] = Vector3.Dot(direction, east);
                    neighborDirectionNorth[cursor] = Vector3.Dot(direction, north);
                    float angularDistance = Mathf.Acos(Mathf.Clamp(Vector3.Dot(normal, centers[neighbor.tileId]), -1f, 1f));
                    neighborDistanceMeters[cursor] = Mathf.Max(1f, angularDistance * 6371000f);
                    cursor++;
                }
            }

            for (int tileId = 0; tileId < tileCount; tileId++)
            {
                BuildStaticForcing(
                    tileId,
                    ocean,
                    seaIce,
                    underlyingOcean,
                    physicsSeaIceFraction,
                    rainfall,
                    elevation,
                    aerodynamicElevation,
                    baseTemperature,
                    latitudeRadians,
                    longitudeRadians,
                    neighborOffsets,
                    neighborIds,
                    neighborDirectionEast,
                    neighborDirectionNorth,
                    elevationGradientEast,
                    elevationGradientNorth,
                    oceanCurrentEast,
                    oceanCurrentNorth,
                    oceanCurrentHeat,
                    albedo,
                    heatCapacity,
                    surfaceFriction,
                    evaporationBase,
                    hillRoughness);
            }
            ApplyBiomeSurface(underlyingOcean, wetness, landIce, albedo, heatCapacity, evaporationBase);

            var result = new GlobalClimateTileCache(
                tileCount,
                baseTemperature,
                rainfall,
                elevation,
                latitudeRadians,
                longitudeRadians,
                ocean,
                seaIce,
                underlyingOcean,
                physicsSeaIceFraction,
                aerodynamicElevation,
                neighborOffsets,
                neighborIds,
                neighborDirectionEast,
                neighborDirectionNorth,
                neighborDistanceMeters,
                elevationGradientEast,
                elevationGradientNorth,
                oceanCurrentEast,
                oceanCurrentNorth,
                oceanCurrentHeat,
                albedo,
                heatCapacity,
                surfaceFriction,
                evaporationBase);
            result.SeasonalCos = seasonalCos;
            result.SeasonalSin = seasonalSin;
            result.PlanetTemperature = Verse.Find.World?.info?.overallTemperature ?? OverallTemperature.Normal;
            result.TileBiomeName = new string[tileCount];
            result.TileMutatorNames = new string[tileCount][];
            result.Pollution = new float[tileCount];
            for (int tileId = 0; tileId < tileCount; tileId++)
            {
                Tile tile = layer[tileId];
                if (tile == null) continue;
                result.TileBiomeName[tileId] = tile.PrimaryBiome?.defName;
                result.Pollution[tileId] = tile.pollution;
                if (tile.Mutators != null && tile.Mutators.Count > 0)
                {
                    var names = new string[tile.Mutators.Count];
                    for (int m = 0; m < names.Length; m++) names[m] = tile.Mutators[m]?.defName;
                    result.TileMutatorNames[tileId] = names;
                }
            }
            result.BuildMilliseconds = buildClock.Elapsed.TotalMilliseconds;
            return result;
        }

                public void RefreshPollution(PlanetLayer layer)
        {
            if (layer == null || Pollution == null || layer.TilesCount != TileCount) return;
            for (int tileId = 0; tileId < TileCount; tileId++)
            {
                Tile tile = layer[tileId];
                Pollution[tileId] = tile != null ? tile.pollution : 0f;
            }
        }

        private static float TileWetness(Tile tile)
        {
            if (tile == null || tile.WaterCovered) return 0f;
            float wet = Mathf.Clamp01(tile.swampiness);
            string biome = tile.PrimaryBiome != null ? tile.PrimaryBiome.defName : "";
            if (biome == "TemperateSwamp" || biome == "TropicalSwamp" || biome == "ColdBog") wet = Mathf.Max(wet, 0.6f);
            var surface = tile as global::RimWorld.Planet.SurfaceTile;
            if (surface != null && surface.Rivers != null && surface.Rivers.Count > 0) wet += 0.25f;
            if (tile.Mutators != null)
                foreach (var mutator in tile.Mutators)
                {
                    string name = mutator != null ? mutator.defName : "";
                    if (name.Contains("Lake") || name.Contains("Pond") || name.Contains("Wetland") || name.Contains("Marsh")
                        || name.Contains("Swamp") || name.Contains("Bog") || name.Contains("River"))
                    { wet += 0.25f; break; }
                }
            return Mathf.Clamp01(wet);
        }

        private static float LandIce(Tile tile)
        {
            if (tile == null || tile.WaterCovered || tile.PrimaryBiome == null) return 0f;
            string biome = tile.PrimaryBiome.defName;
            return biome == "IceSheet" ? 1f : biome == "GlacialPlain" ? 0.7f : 0f;
        }

        private static void ApplyBiomeSurface(bool[] underlyingOcean, float[] wetness, float[] landIce,
            float[] albedo, float[] heatCapacity, float[] evaporationBase)
        {
            for (int tileId = 0; tileId < albedo.Length; tileId++)
            {
                if (underlyingOcean[tileId]) continue;
                float wet = wetness[tileId], ice = landIce[tileId];
                evaporationBase[tileId] = Mathf.Clamp(evaporationBase[tileId] + 0.45f * wet, 0.04f, 0.9f);
                heatCapacity[tileId] = Mathf.Clamp(heatCapacity[tileId] + 0.08f * wet, 0.20f, 0.60f);
                albedo[tileId] = Mathf.Clamp(albedo[tileId] - 0.04f * wet, 0.10f, 0.85f);
                if (ice > 0f)
                {
                    albedo[tileId] = Mathf.Lerp(albedo[tileId], 0.80f, ice);
                    evaporationBase[tileId] = Mathf.Lerp(evaporationBase[tileId], 0.03f, ice);
                }
            }
        }

        private const int SeasonalSamples = 8;
        private const int VanillaTicksPerYear = 3600000;

        private static void FitSeasonalHarmonic(PlanetTile tile, out float cosine, out float sine)
        {
            double a = 0, b = 0;
            for (int k = 0; k < SeasonalSamples; k++)
            {
                double phase = 2 * System.Math.PI * k / SeasonalSamples;
                float offset = global::Verse.GenTemperature.OffsetFromSeasonCycle(k * (VanillaTicksPerYear / SeasonalSamples), tile);
                a += offset * System.Math.Cos(phase); b += offset * System.Math.Sin(phase);
            }
            cosine = (float)(2 * a / SeasonalSamples); sine = (float)(2 * b / SeasonalSamples);
        }

        private static float HillRoughness(global::RimWorld.Planet.Hilliness hilliness)
        {
            switch (hilliness)
            {
                case global::RimWorld.Planet.Hilliness.SmallHills: return 0.10f;
                case global::RimWorld.Planet.Hilliness.LargeHills: return 0.22f;
                case global::RimWorld.Planet.Hilliness.Mountainous: return 0.38f;
                case global::RimWorld.Planet.Hilliness.Impassable: return 0.52f;
                default: return 0f;
            }
        }

        private static void BuildStaticForcing(
            int tileId,
            bool[] ocean,
            bool[] seaIce,
            bool[] underlyingOcean,
            float[] physicsSeaIceFraction,
            float[] rainfall,
            float[] elevation,
            float[] aerodynamicElevation,
            float[] baseTemperature,
            float[] latitudeRadians,
            float[] longitudeRadians,
            int[] neighborOffsets,
            int[] neighborIds,
            float[] neighborDirectionEast,
            float[] neighborDirectionNorth,
            float[] elevationGradientEast,
            float[] elevationGradientNorth,
            float[] oceanCurrentEast,
            float[] oceanCurrentNorth,
            float[] oceanCurrentHeat,
            float[] albedo,
            float[] heatCapacity,
            float[] surfaceFriction,
            float[] evaporationBase,
            float[] hillRoughness)
        {
            GlobalOceanCurrentSample current = BuildOceanCurrent(
                tileId,
                underlyingOcean,
                aerodynamicElevation,
                latitudeRadians,
                longitudeRadians,
                neighborOffsets,
                neighborIds,
                neighborDirectionEast,
                neighborDirectionNorth);
            oceanCurrentEast[tileId] = current.EastMetersPerSecond;
            oceanCurrentNorth[tileId] = current.NorthMetersPerSecond;
            oceanCurrentHeat[tileId] = current.ThermalOffsetCelsius;

            float gradientEast = 0f;
            float gradientNorth = 0f;
            float weight = 0f;
            int start = neighborOffsets[tileId];
            int end = neighborOffsets[tileId + 1];
            for (int i = start; i < end; i++)
            {
                int neighbor = neighborIds[i];
                if ((uint)neighbor >= (uint)elevation.Length)
                {
                    continue;
                }

                float delta = Mathf.Clamp((aerodynamicElevation[neighbor] - aerodynamicElevation[tileId]) / 2500f, -1.5f, 1.5f);
                gradientEast += neighborDirectionEast[i] * delta;
                gradientNorth += neighborDirectionNorth[i] * delta;
                weight += 1f;
            }

            if (weight > 0f)
            {
                gradientEast /= weight;
                gradientNorth /= weight;
            }

            elevationGradientEast[tileId] = gradientEast;
            elevationGradientNorth[tileId] = gradientNorth;

            float rain01 = Mathf.Clamp01(rainfall[tileId] / 2200f);
            float highland01 = Mathf.Clamp01(elevation[tileId] / 3200f);
            float terrainRoughness01 = Mathf.Clamp01(Mathf.Sqrt(gradientEast * gradientEast + gradientNorth * gradientNorth) * 3.5f);
            float cold01 = Mathf.Clamp01((-baseTemperature[tileId] + 2f) / 28f);
            float ice01 = Mathf.Clamp01(physicsSeaIceFraction[tileId]);
            if (underlyingOcean[tileId])
            {
                albedo[tileId] = Mathf.Lerp(0.08f, 0.72f, ice01);
                heatCapacity[tileId] = Mathf.Lerp(0.92f, 0.58f, ice01);
                surfaceFriction[tileId] = Mathf.Lerp(0.04f, 0.16f, ice01);
                evaporationBase[tileId] = Mathf.Lerp(1f, 0.03f, ice01);
                return;
            }

            albedo[tileId] = Mathf.Clamp(0.19f + cold01 * 0.28f + highland01 * 0.08f + (1f - rain01) * 0.07f, 0.16f, 0.58f);
            heatCapacity[tileId] = Mathf.Clamp(0.24f + rain01 * 0.16f + highland01 * 0.05f, 0.20f, 0.50f);

            surfaceFriction[tileId] = Mathf.Clamp(0.24f + hillRoughness[tileId] + terrainRoughness01 * 0.12f + rain01 * 0.07f, 0.20f, 0.85f);
            evaporationBase[tileId] = Mathf.Clamp(0.10f + rain01 * 0.55f - highland01 * 0.12f, 0.04f, 0.70f);
        }

        private static GlobalOceanCurrentSample BuildOceanCurrent(
            int tileId,
            bool[] underlyingOcean,
            float[] elevation,
            float[] latitudeRadians,
            float[] longitudeRadians,
            int[] neighborOffsets,
            int[] neighborIds,
            float[] neighborDirectionEast,
            float[] neighborDirectionNorth)
        {
            GlobalOceanCurrentSample sample = default(GlobalOceanCurrentSample);
            if (!underlyingOcean[tileId])
            {
                return sample;
            }

            float latitude = latitudeRadians[tileId];
            float longitude = longitudeRadians[tileId];
            float latDeg = latitude * Mathf.Rad2Deg;
            float absLatDeg = Mathf.Abs(latDeg);

            float hemisphereCoordinate = Mathf.Clamp(latDeg / 6f, -1f, 1f);
            float hemisphere = hemisphereCoordinate * (1.5f - 0.5f * hemisphereCoordinate * hemisphereCoordinate);
            float cosLat = Mathf.Max(0.15f, Mathf.Cos(latitude));

            float tradeBand = 1f - Mathf.Clamp01(absLatDeg / 28f);
            float westerlyBand = Bell(absLatDeg, 42f, 18f);
            float polarBand = Bell(absLatDeg, 72f, 12f);
            float subtropicalBand = Bell(absLatDeg, 28f, 18f);
            float subpolarBand = Bell(absLatDeg, 56f, 16f);
            float equatorialBand = 1f - Mathf.Clamp01(absLatDeg / 16f);
            float gyrePhase = Mathf.Sin(longitude * 2f + hemisphere * 0.65f);
            float basinPhase = Mathf.Sin(longitude + hemisphere * 0.85f);

            float east =
                -1.15f * tradeBand +
                0.95f * westerlyBand -
                0.35f * polarBand +
                0.25f * gyrePhase * cosLat;

            float north =
                hemisphere * 0.55f * Mathf.Sin(longitude * 2f) * Mathf.Clamp01((60f - absLatDeg) / 60f) +
                hemisphere * 0.20f * basinPhase * subtropicalBand;

            float coastTowardLandEast = 0f;
            float coastTowardLandNorth = 0f;
            float coastWeight = 0f;
            float landWest = 0f;
            float landEast = 0f;
            float landNorth = 0f;
            float landSouth = 0f;

            int start = neighborOffsets[tileId];
            int end = neighborOffsets[tileId + 1];
            for (int i = start; i < end; i++)
            {
                int neighbor = neighborIds[i];
                if ((uint)neighbor >= (uint)underlyingOcean.Length || underlyingOcean[neighbor])
                {
                    continue;
                }

                float dirEast = neighborDirectionEast[i];
                float dirNorth = neighborDirectionNorth[i];
                float shoreWeight = 1f + Mathf.Clamp01(Mathf.Max(0f, elevation[neighbor]) / 2200f) * 0.75f;

                coastTowardLandEast += dirEast * shoreWeight;
                coastTowardLandNorth += dirNorth * shoreWeight;
                coastWeight += shoreWeight;

                if (dirEast >= 0f)
                {
                    landEast += dirEast * shoreWeight;
                }
                else
                {
                    landWest += -dirEast * shoreWeight;
                }

                if (dirNorth >= 0f)
                {
                    landNorth += dirNorth * shoreWeight;
                }
                else
                {
                    landSouth += -dirNorth * shoreWeight;
                }
            }

            if (coastWeight > 0.001f)
            {
                float coastality = Mathf.Clamp01(coastWeight / 2.5f);
                float westernBoundary = Mathf.Clamp01((landWest - landEast * 0.35f) / 1.1f);
                float easternBoundary = Mathf.Clamp01((landEast - landWest * 0.35f) / 1.1f);
                float coastMeridionalBias = hemisphere * (westernBoundary - easternBoundary);

                north += coastMeridionalBias * (2.3f * subtropicalBand + 1.1f * subpolarBand);
                north += (landSouth - landNorth) * 0.25f * equatorialBand;
                east *= Mathf.Lerp(1f, 0.72f, coastality * 0.65f);

                float coastNormalEast = coastTowardLandEast / coastWeight;
                float coastNormalNorth = coastTowardLandNorth / coastWeight;
                float coastNormalMagnitude = Mathf.Sqrt(coastNormalEast * coastNormalEast + coastNormalNorth * coastNormalNorth);
                if (coastNormalMagnitude > 0.0001f)
                {
                    coastNormalEast /= coastNormalMagnitude;
                    coastNormalNorth /= coastNormalMagnitude;

                    float tangentEast = -coastNormalNorth;
                    float tangentNorth = coastNormalEast;
                    float tangentMeridional = tangentNorth * coastMeridionalBias;
                    if (tangentMeridional < 0f)
                    {
                        tangentEast = -tangentEast;
                        tangentNorth = -tangentNorth;
                    }

                    float alongCoastStrength = coastality * (1.35f * subtropicalBand + 0.75f * subpolarBand + 0.25f * equatorialBand);
                    east += tangentEast * alongCoastStrength;
                    north += tangentNorth * alongCoastStrength;
                }
            }

            float speed = Mathf.Sqrt(east * east + north * north);
            if (speed > 2.75f)
            {
                float scale = 2.75f / speed;
                east *= scale;
                north *= scale;
            }

            sample.EastMetersPerSecond = east;
            sample.NorthMetersPerSecond = north;
            sample.ThermalOffsetCelsius = Mathf.Clamp(
                north * hemisphere * 5.5f + gyrePhase * 2.2f + (coastWeight > 0.001f ? (landWest - landEast) * hemisphere * 0.9f : 0f),
                -8f,
                8f);
            return sample;
        }

        private static bool IsSeaIce(Tile tile)
        {
            return tile != null
                && tile.PrimaryBiome != null
                && tile.PrimaryBiome.defName == "SeaIce";
        }

        private static float SeaIceFractionForTile(Tile tile, bool permanentSeaIce, bool underlyingOcean, float absLatitudeDeg)
        {
            if (!underlyingOcean)
            {
                return 0f;
            }

            if (permanentSeaIce)
            {
                return 1f;
            }

            float temperature = tile != null ? tile.temperature : 20f;
            if (absLatitudeDeg >= 75f || (absLatitudeDeg >= 66f && temperature <= -9f) || (absLatitudeDeg >= 60f && temperature <= -18f))
            {
                return 1f;
            }

            if (absLatitudeDeg >= 60f)
            {
                return Mathf.Clamp01((-temperature - 6f) / 18f);
            }

            return 0f;
        }

        private static float Bell(float x, float center, float halfWidth)
        {
            float t = Mathf.Abs(x - center) / Mathf.Max(halfWidth, 0.001f);
            return Mathf.Clamp01(1f - t * t);
        }

        private static void TangentBasis(Vector3 normal, out Vector3 east, out Vector3 north)
        {
            float horiz = Mathf.Sqrt(normal.x * normal.x + normal.z * normal.z);
            if (horiz < 1e-6f)
            {
                east = Vector3.right;
                north = normal.y > 0f ? new Vector3(0f, 0f, -1f) : new Vector3(0f, 0f, 1f);
                return;
            }

            east = new Vector3(-normal.z, 0f, normal.x) / horiz;
            north = Vector3.Cross(east, normal).normalized;
        }
    }
}
