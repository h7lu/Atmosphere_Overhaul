using System;
using System.Collections.Generic;
using System.Diagnostics;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Unity.Collections;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{

    [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.GenerateFromScribe))]
    internal static class WorldGenerator_GenerateFromScribe_ExpandWorldPatch
    {

        private static void Prefix(string seedString) => WorldExpansion.Run(seedString);
    }

    internal static class WorldExpansion
    {
        private const float OceanElevation = -500f;

        private static readonly AccessTools.FieldRef<PlanetLayer, float> ViewAngle = AccessTools.FieldRefAccess<PlanetLayer, float>("viewAngle");
        private static readonly AccessTools.FieldRef<PlanetLayer, NativeArray<Vector3>> Verts = AccessTools.FieldRefAccess<PlanetLayer, NativeArray<Vector3>>("verts");
        private static readonly AccessTools.FieldRef<PlanetLayer, NativeArray<int>> VertOffsets = AccessTools.FieldRefAccess<PlanetLayer, NativeArray<int>>("tileIDToVerts_offsets");
        private static readonly AccessTools.FieldRef<PlanetLayer, NativeArray<int>> NeighborOffsets = AccessTools.FieldRefAccess<PlanetLayer, NativeArray<int>>("tileIDToNeighbors_offsets");
        private static readonly AccessTools.FieldRef<PlanetLayer, NativeArray<PlanetTile>> NeighborValues = AccessTools.FieldRefAccess<PlanetLayer, NativeArray<PlanetTile>>("tileIDToNeighbors_values");
        private static readonly AccessTools.FieldRef<WorldGrid, float> SurfaceViewAngle = AccessTools.FieldRefAccess<WorldGrid, float>("surfaceViewAngle");

        internal static void Run(string seedString)
        {
            try
            {
                World world = Find.World;
                WorldGrid grid = world?.grid;
                SurfaceLayer surface = grid?.Surface;
                if (surface == null || !surface.IsRootSurface || !grid.HasWorldData || surface.Tiles.Count != surface.TilesCount) return;
                if (surface.ViewAngle >= 179.9f)
                {

                    if (world.info.planetCoverage < 0.9999f)
                        Log.Message("[AtmosphereOverhaul] World has a full mesh with planet coverage " + world.info.planetCoverage.ToStringPercent() + " (island terrain); left as it is.");
                    else
                        Repair(world, surface);
                    return;
                }
                Expand(world, grid, surface, seedString);
            }
            catch (Exception ex)
            {
                Log.Error("[AtmosphereOverhaul] World expansion could not start: " + ex);
            }
        }

        private static void Expand(World world, WorldGrid grid, SurfaceLayer surface, string seedString)
        {
            var clock = Stopwatch.StartNew();
            int oldCount = surface.TilesCount;
            float oldViewAngle = surface.ViewAngle, oldCoverage = world.info.planetCoverage, oldSurfaceViewAngle = grid.SurfaceViewAngle;
            byte[] oldFeatures = surface.tileFeature;
            Log.Message("[AtmosphereOverhaul] Expanding a world with planet coverage " + oldCoverage.ToStringPercent() + " (" + oldCount
                + " tiles, view angle " + oldViewAngle.ToString("F1") + ") to the full globe.");

            var oldDirections = new Vector3[oldCount];
            for (int i = 0; i < oldCount; i++) oldDirections[i] = surface.GetTileCenter(i).normalized;

            bool meshReplaced = false;
            try
            {
                meshReplaced = true;
                float maxError = RenumberMesh(surface, oldDirections, oldCount);
                int count = surface.TilesCount;

                var features = new byte[count * 2];
                for (int i = 0; i < features.Length; i++) features[i] = 0xFF;
                if (oldFeatures != null) Buffer.BlockCopy(oldFeatures, 0, features, 0, Math.Min(oldFeatures.Length, oldCount * 2));
                surface.tileFeature = features;

                AddOceanTiles(world, grid, surface, seedString, oldCount);

                world.info.planetCoverage = 1f;
                SurfaceViewAngle(grid) = 180f;
                Log.Message("[AtmosphereOverhaul] World expansion done: " + (count - oldCount) + " new ocean tiles (" + count + " in all), twin match error "
                    + maxError.ToString("E1") + ", " + clock.Elapsed.TotalSeconds.ToString("F1") + " s.");
                float percent = oldCoverage * 100f;
                LongEventHandler.ExecuteWhenFinished(() =>
                {
                    if (Find.LetterStack != null)
                        Find.LetterStack.ReceiveLetter("AO_WorldExpandedLabel".Translate(), "AO_WorldExpandedText".Translate(percent.ToString("F0")), LetterDefOf.NeutralEvent);
                });
            }
            catch (Exception ex)
            {
                Log.Error("[AtmosphereOverhaul] World expansion failed, keeping the original partial world: " + ex);
                try
                {
                    while (surface.Tiles.Count > oldCount) surface.Tiles.RemoveAt(surface.Tiles.Count - 1);
                    surface.tileFeature = oldFeatures;
                    world.info.planetCoverage = oldCoverage;
                    SurfaceViewAngle(grid) = oldSurfaceViewAngle;
                    if (meshReplaced) { ViewAngle(surface) = oldViewAngle; surface.InitializeLayer(); }
                }
                catch (Exception rollback)
                {
                    Log.Error("[AtmosphereOverhaul] Rollback of the world expansion failed too; the world may be unusable: " + rollback);
                }
            }
        }

        private static void AddOceanTiles(World world, WorldGrid grid, SurfaceLayer surface, string seedString, int firstNew)
        {
            int count = surface.TilesCount;
            var factory = (Func<PlanetTile, Tile>)AccessTools.Method(typeof(PlanetLayer), "GetOrCreateTileFactoryMethod").Invoke(surface, null);
            for (int id = firstNew; id < count; id++)
            {
                Tile placeholder = factory(new PlanetTile(id, surface));
                placeholder.PrimaryBiome = BiomeDefOf.Ocean;
                placeholder.elevation = OceanElevation;
                surface.Tiles.Add(placeholder);
            }

            world.info.planetCoverage = 1f;
            SurfaceViewAngle(grid) = 180f;
            var step = new WorldGenStep_Terrain();
            Func<PlanetTile, PlanetLayer, Tile> generate = AccessTools.MethodDelegate<Func<PlanetTile, PlanetLayer, Tile>>(
                AccessTools.Method(typeof(WorldGenStep_Terrain), "GenerateTileFor"), step);
            Rand.PushState();
            try
            {
                Rand.Seed = Gen.HashCombineInt(GenText.StableStringHash(seedString), step.SeedPart);
                AccessTools.Method(typeof(WorldGenStep_Terrain), "SetupElevationNoise").Invoke(step, new object[] { surface });
                AccessTools.Method(typeof(WorldGenStep_Terrain), "SetupTemperatureOffsetNoise").Invoke(step, null);
                AccessTools.Method(typeof(WorldGenStep_Terrain), "SetupRainfallNoise").Invoke(step, null);
                AccessTools.Method(typeof(WorldGenStep_Terrain), "SetupHillinessNoise").Invoke(step, null);
                AccessTools.Method(typeof(WorldGenStep_Terrain), "SetupSwampinessNoise").Invoke(step, null);
                for (int id = firstNew; id < count; id++)
                {
                    Tile generated = generate(new PlanetTile(id, surface), surface);
                    generated.PrimaryBiome = BiomeDefOf.Ocean;
                    generated.elevation = OceanElevation;
                    generated.hilliness = Hilliness.Flat;
                    generated.swampiness = 0f;
                    surface.Tiles[id] = generated;
                }
            }
            finally { Rand.PopState(); }
        }

        private static float RenumberMesh(SurfaceLayer surface, Vector3[] oldDirections, int oldCount)
        {
            ViewAngle(surface) = 180f;
            surface.InitializeLayer();
            WorldMeshExpansion.Grid full = ReadGrid(surface);
            int[] oldToFull = WorldMeshExpansion.MatchTiles(oldDirections, WorldMeshExpansion.Directions(full), out float maxError);
            if (oldToFull == null) throw new InvalidOperationException("the old tiles do not all have a twin on the full sphere");
            WorldMeshExpansion.Grid combined = WorldMeshExpansion.Reorder(full, oldToFull, out _, out _);
            string problem = WorldMeshExpansion.Validate(combined);
            if (problem != null) throw new InvalidOperationException("renumbered grid is unsound: " + problem);
            if (combined.TileCount <= oldCount) throw new InvalidOperationException("the full sphere is not larger than the cap");
            WriteGrid(surface, combined);
            return maxError;
        }

        private const int MinimumExpandedTail = 500;

        private static bool IsNewOceanTile(Tile tile)
        {
            return tile != null && Mathf.Abs(tile.elevation - OceanElevation) < 0.5f && tile.hilliness == Hilliness.Flat;
        }

        private static void Repair(World world, SurfaceLayer surface)
        {
            int total = surface.TilesCount;
            List<Tile> tiles = surface.Tiles;
            if (tiles == null || tiles.Count != total) return;
            int start = total;
            while (start > 0 && IsNewOceanTile(tiles[start - 1])) start--;
            if (total - start < MinimumExpandedTail) return;
            int capCount = start;
            var clock = Stopwatch.StartNew();
            Log.Message("[AtmosphereOverhaul] Expanded world found: tiles " + capCount + ".." + (total - 1) + " are the ocean added by the expansion; restoring the expansion's tile numbering.");
            try
            {
                if (!TryBuildCap(surface, capCount, total, out float capAngle))
                {
                    Log.Warning("[AtmosphereOverhaul] No planet coverage gives a cap of " + capCount + " tiles; the world is left as vanilla loaded it.");
                    ViewAngle(surface) = 180f; surface.InitializeLayer();
                    return;
                }
                var directions = new Vector3[capCount];
                for (int i = 0; i < capCount; i++) directions[i] = surface.GetTileCenter(i).normalized;
                float error = RenumberMesh(surface, directions, capCount);
                Log.Message("[AtmosphereOverhaul] Expansion numbering restored (cap of " + capCount + " tiles, view angle " + capAngle.ToString("F1")
                    + ", twin match error " + error.ToString("E1") + ", " + clock.Elapsed.TotalSeconds.ToString("F1") + " s).");
            }
            catch (Exception ex)
            {
                Log.Error("[AtmosphereOverhaul] Restoring the expansion numbering failed; the world is left as vanilla loaded it: " + ex);
                try { ViewAngle(surface) = 180f; surface.InitializeLayer(); }
                catch (Exception rollback) { Log.Error("[AtmosphereOverhaul] Rollback failed too; the world may be unusable: " + rollback); }
            }
        }

        private static bool TryBuildCap(SurfaceLayer surface, int capCount, int totalCount, out float angle)
        {
            double estimate = Math.Acos(Math.Max(-1.0, Math.Min(1.0, 1.0 - 2.0 * capCount / totalCount))) / Math.PI;
            int centre = (int)Math.Round(estimate * 100.0);
            var percents = new List<int>();
            for (int d = 0; d <= 3; d++) { percents.Add(centre + d); if (d > 0) percents.Add(centre - d); }
            percents.AddRange(new[] { 30, 50, 5, 10, 20, 40, 60, 70, 80, 90, 99 });
            var tried = new HashSet<int>();
            foreach (int percent in percents)
            {
                if (percent < 1 || percent > 99 || !tried.Add(percent)) continue;
                angle = (percent / 100f) * 180f;
                ViewAngle(surface) = angle;
                surface.InitializeLayer();
                if (surface.TilesCount == capCount) return true;
            }
            angle = 0f;
            return false;
        }

        private static WorldMeshExpansion.Grid ReadGrid(PlanetLayer layer)
        {
            return new WorldMeshExpansion.Grid
            {
                Verts = layer.UnsafeVerts.ToArray(),
                VertOffsets = layer.UnsafeTileIDToVerts_offsets.ToArray(),
                NeighborOffsets = layer.UnsafeTileIDToNeighbors_offsets.ToArray(),
                NeighborIds = ToIds(layer.UnsafeTileIDToNeighbors_values)
            };
        }

        private static int[] ToIds(NativeArray<PlanetTile> values)
        {
            var result = new int[values.Length];
            for (int i = 0; i < result.Length; i++) result[i] = values[i].tileId;
            return result;
        }

        private static void WriteGrid(PlanetLayer layer, WorldMeshExpansion.Grid grid)
        {
            var neighbors = new PlanetTile[grid.NeighborIds.Length];
            for (int i = 0; i < neighbors.Length; i++) neighbors[i] = new PlanetTile(grid.NeighborIds[i], layer.LayerID);
            Replace(ref Verts(layer), grid.Verts);
            Replace(ref VertOffsets(layer), grid.VertOffsets);
            Replace(ref NeighborOffsets(layer), grid.NeighborOffsets);
            Replace(ref NeighborValues(layer), neighbors);
        }

        private static void Replace<T>(ref NativeArray<T> array, T[] values) where T : unmanaged
        {
            NativeArray<T> replacement = new NativeArray<T>(values, Allocator.Persistent);
            if (array.IsCreated) array.Dispose();
            array = replacement;
        }
    }
}
