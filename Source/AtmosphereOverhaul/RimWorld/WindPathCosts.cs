using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using Unity.Collections;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed class WindPathCosts : MapComponent
    {
        private const int Octants = 8;

        private sealed class Customizer : PathRequest.IPathGridCustomizer
        {
            public NativeArray<ushort> Grid;
            public NativeArray<ushort> GetOffsetGrid() => Grid;
        }

        private static readonly Vector2[] Directions =
        {
            new Vector2(0f, 1f), new Vector2(0.7071f, 0.7071f), new Vector2(1f, 0f), new Vector2(0.7071f, -0.7071f),
            new Vector2(0f, -1f), new Vector2(-0.7071f, -0.7071f), new Vector2(-1f, 0f), new Vector2(-0.7071f, 0.7071f)
        };

        private static readonly List<WindPathCosts> Allocated = new List<WindPathCosts>();

        private struct PendingDispose
        {
            public NativeArray<ushort> Buffer;
            public int Frame;
        }

        private static readonly List<PendingDispose> Pending = new List<PendingDispose>();
        private const int DisposeDelayFrames = 3;

                private sealed class DestinationEntry
        {
            public int Key = -1;
            public NativeArray<ushort> Grid;
            public Customizer Customizer;
            public int BuiltTick = int.MinValue / 2;
            public int LastUsedTick = int.MinValue / 2;
        }

        private const float Tan22 = 0.41421356f;
        private const int ReuseGuardTicks = 2;

        private DestinationEntry[] destinations = new DestinationEntry[0];
        private int buildsTick = -1;
        private int buildsThisTick;

        public int DestinationHits { get; private set; }
        public int DestinationBuilds { get; private set; }
        public int DestinationFallbacks { get; private set; }

        private readonly NativeArray<ushort>[] buffers = new NativeArray<ushort>[Octants * 2];
        private readonly Customizer[] customizers = new Customizer[Octants * 2];
        private readonly int[] active = new int[Octants];
        private bool allocated;
        private int cells;
        private int refreshOctant;
        private int refreshRow;
        private bool windy;
        private AtmosphereMapComponent atmosphere;

        public int CompletedSwaps { get; private set; }

        public WindPathCosts(Map map) : base(map)
        {
        }

        private AtmosphereMapComponent Atmosphere
        {
            get
            {
                if (atmosphere == null) atmosphere = map.GetComponent<AtmosphereMapComponent>();
                return atmosphere;
            }
        }

                internal PathRequest.IPathGridCustomizer CustomizerFor(IntVec3 start, IntVec3 dest)
        {
            if (!allocated || !windy) return null;
            int dx = dest.x - start.x, dz = dest.z - start.z;
            if (dx == 0 && dz == 0) return null;
            LocalAtmosphereSettings s = Atmosphere != null ? Atmosphere.Settings : null;
            if (s != null && s.WindRouteDestinationGrids > 0f && destinations.Length > 0)
            {
                float min = Mathf.Max(0f, s.WindRouteDestinationMinDistance);
                if (dx * dx + dz * dz >= min * min)
                {
                    PathRequest.IPathGridCustomizer destination = DestinationCustomizer(dest, s);
                    if (destination != null) return destination;
                    DestinationFallbacks++;
                }
            }
            int octant = OctantOf(dx, dz);
            return customizers[octant * 2 + active[octant]];
        }

                private PathRequest.IPathGridCustomizer DestinationCustomizer(IntVec3 dest, LocalAtmosphereSettings s)
        {
            int now = GenTicks.TicksGame;
            int block = Mathf.Max(1, Mathf.RoundToInt(s.WindRouteDestinationBlock));
            int bx = dest.x / block, bz = dest.z / block;
            int key = bz * 65536 + bx;
            int maxAge = Mathf.Max(Octants, Mathf.RoundToInt(s.WindRouteRefreshTicks));

            DestinationEntry found = null;
            for (int i = 0; i < destinations.Length; i++)
                if (destinations[i].Key == key) { found = destinations[i]; break; }
            if (found != null && now - found.BuiltTick <= maxAge)
            {
                found.LastUsedTick = now;
                DestinationHits++;
                return found.Customizer;
            }

            if (buildsTick != now)
            {
                buildsTick = now;
                buildsThisTick = 0;
            }
            DestinationEntry victim = null;
            if (buildsThisTick < Mathf.Max(0, Mathf.RoundToInt(s.WindRouteMaxBuildsPerTick)))
            {
                for (int i = 0; i < destinations.Length; i++)
                {
                    DestinationEntry e = destinations[i];
                    if (now - e.LastUsedTick < ReuseGuardTicks) continue;
                    if (victim == null || e.LastUsedTick < victim.LastUsedTick) victim = e;
                }
            }
            if (victim == null)
            {

                if (found != null)
                {
                    found.LastUsedTick = now;
                    return found.Customizer;
                }
                return null;
            }
            if (found != null && found != victim) found.Key = -1;
            int cx = Mathf.Min(map.Size.x - 1, bx * block + block / 2);
            int cz = Mathf.Min(map.Size.z - 1, bz * block + block / 2);
            BuildDestinationGrid(victim.Grid, cx, cz);
            victim.Key = key;
            victim.BuiltTick = now;
            victim.LastUsedTick = now;
            victim.Customizer = new Customizer { Grid = victim.Grid };
            buildsThisTick++;
            DestinationBuilds++;
            return victim.Customizer;
        }

                private void BuildDestinationGrid(NativeArray<ushort> target, int cx, int cz)
        {
            int width = map.Size.x, height = map.Size.z;
            for (int z = 0; z < height; z++)
            {
                int row = z * width;
                float vz = cz - z;
                int runStart = 0;
                int runOctant = OctantFast(cx, vz);
                for (int x = 1; x <= width; x++)
                {
                    int o = x < width ? OctantFast(cx - x, vz) : -1;
                    if (o == runOctant) continue;
                    NativeArray<ushort>.Copy(buffers[runOctant * 2 + active[runOctant]], row + runStart, target, row + runStart, x - runStart);
                    runStart = x;
                    runOctant = o;
                }
            }
        }

                private static int OctantFast(float vx, float vz)
        {
            float ax = vx < 0f ? -vx : vx, az = vz < 0f ? -vz : vz;
            if (ax <= Tan22 * az) return vz >= 0f ? 0 : 4;
            if (az <= Tan22 * ax) return vx >= 0f ? 2 : 6;
            if (vx >= 0f) return vz >= 0f ? 1 : 3;
            return vz >= 0f ? 7 : 5;
        }

        internal static int OctantOf(float dx, float dz)
        {
            float degrees = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            return ((Mathf.RoundToInt(degrees / 45f) % Octants) + Octants) % Octants;
        }

        public override void MapComponentTick()
        {
            if (Pending.Count > 0) DisposePending(false);
            AtmosphereMapComponent component = Atmosphere;
            LocalAtmosphereSettings s = component != null ? component.Settings : null;
            LocalAtmosphereEngine engine = component != null ? component.Engine : null;
            if (s == null || engine == null || s.WindRouteEnabled <= 0f || s.WindWalkEnabled <= 0f)
            {
                windy = false;
                return;
            }
            float calm = Mathf.Max(0f, s.WindWalkCalmSpeed);
            windy = component.WindField.MapMaxSq >= calm * calm;
            if (!windy) return;
            if (engine.Width * engine.Height != map.cellIndices.NumGridCells) return;
            if (!allocated) Allocate();

            int height = engine.Height;
            int refreshTicks = Mathf.Max(Octants, Mathf.RoundToInt(s.WindRouteRefreshTicks));
            int rowsPerTick = Mathf.Max(1, Mathf.CeilToInt(Octants * height / (float)refreshTicks));
            int rowEnd = Mathf.Min(height, refreshRow + rowsPerTick);
            ComputeRows(engine, component, s, refreshOctant, refreshRow, rowEnd);
            refreshRow = rowEnd;
            if (refreshRow < height) return;

            active[refreshOctant] ^= 1;
            CompletedSwaps++;
            if (map.pathFinder != null && map.pathFinder.MapData != null) map.pathFinder.MapData.Notify_CellDelta(IntVec3.Zero);
            refreshRow = 0;
            refreshOctant = (refreshOctant + 1) % Octants;
        }

        private void ComputeRows(LocalAtmosphereEngine engine, AtmosphereMapComponent component, LocalAtmosphereSettings s,
            int octant, int rowStart, int rowEnd)
        {
            NativeArray<ushort> target = buffers[octant * 2 + (active[octant] ^ 1)];
            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            float[] obstacle = engine.ObstacleMask;
            int width = engine.Width;
            if (vx == null || vz == null || obstacle == null)
            {
                for (int i = rowStart * width; i < rowEnd * width; i++) target[i] = 0;
                return;
            }
            Vector2 d = Directions[octant];
            float calmSq = Mathf.Max(0f, s.WindWalkCalmSpeed);
            calmSq *= calmSq;
            float knock = Mathf.Max(1f, s.WindTransportPawnKnockdownSpeed);
            float headLoss = Mathf.Max(0f, s.WindWalkHeadwindLoss);
            float tailGain = Mathf.Max(0f, s.WindWalkTailwindGain);
            float crossLoss = Mathf.Max(0f, s.WindWalkCrosswindLoss);
            float minFactor = Mathf.Max(0.01f, s.WindWalkMinFactor);
            float maxFactor = Mathf.Max(1f, s.WindWalkMaxFactor);
            float moveTicks = Mathf.Max(1f, s.WindRouteMoveTicks);
            float maxOffset = Mathf.Clamp(s.WindRouteMaxOffset, 0f, 9000f);
            float pressureRatio = component.WindTransport.SurfacePressureRatio(map);
            bool vacuumMap = ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum;

            for (int z = rowStart; z < rowEnd; z++)
            {
                int row = z * width;
                for (int x = 0; x < width; x++)
                {
                    int i = row + x;
                    float ux = vx[i], uz = vz[i];
                    float sq = ux * ux + uz * uz;
                    if (sq < calmSq || obstacle[i] <= 0f)
                    {
                        target[i] = 0;
                        continue;
                    }
                    float along = ux * d.x + uz * d.y;
                    float rho = WindTransport.StandardDensity * WindTransport.LocalDensityRatio(map, engine, i, pressureRatio, vacuumMap);
                    if (rho < 0.005f)
                    {
                        target[i] = 0;
                        continue;
                    }

                    float uk = knock * Mathf.Sqrt(WindTransport.StandardDensity / rho);
                    float across = Mathf.Abs(ux * d.y - uz * d.x);
                    float qa = (along / uk) * (along / uk);
                    float qc = (across / uk) * (across / uk);
                    float f = along < 0f ? 1f - headLoss * qa : 1f + tailGain * Mathf.Min(qa, 1f);
                    f *= 1f - crossLoss * Mathf.Min(qc, 1f);
                    f = Mathf.Clamp(f, minFactor, maxFactor);
                    float extra = moveTicks * (1f / f - 1f);
                    target[i] = extra <= 0.5f ? (ushort)0 : (ushort)Mathf.Min(maxOffset, Mathf.Round(extra));
                }
            }
        }

        private void Allocate()
        {

            List<Map> maps = Find.Maps;
            for (int i = Allocated.Count - 1; i >= 0; i--)
            {
                WindPathCosts other = Allocated[i];
                if (other == this) continue;
                if (maps == null || !maps.Contains(other.map)) other.Release(false);
            }
            DisposePending(false);
            cells = map.cellIndices.NumGridCells;
            for (int i = 0; i < buffers.Length; i++)
            {
                buffers[i] = new NativeArray<ushort>(cells, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                customizers[i] = new Customizer { Grid = buffers[i] };
            }
            for (int i = 0; i < Octants; i++) active[i] = 0;
            LocalAtmosphereSettings settings = Atmosphere != null ? Atmosphere.Settings : null;
            int destinationCount = settings != null ? Mathf.Clamp(Mathf.RoundToInt(settings.WindRouteDestinationCache), 0, 64) : 0;
            destinations = new DestinationEntry[destinationCount];
            for (int i = 0; i < destinationCount; i++)
                destinations[i] = new DestinationEntry { Grid = new NativeArray<ushort>(cells, Allocator.Persistent, NativeArrayOptions.ClearMemory) };
            refreshOctant = 0;
            refreshRow = 0;
            allocated = true;
            Allocated.Add(this);
        }

        private void Release(bool deferred)
        {
            if (!allocated) return;
            allocated = false;
            windy = false;
            for (int i = 0; i < buffers.Length; i++)
            {
                if (buffers[i].IsCreated)
                {
                    if (deferred) Pending.Add(new PendingDispose { Buffer = buffers[i], Frame = Time.frameCount });
                    else buffers[i].Dispose();
                }
                buffers[i] = default(NativeArray<ushort>);
                customizers[i] = null;
            }
            for (int i = 0; i < destinations.Length; i++)
            {
                NativeArray<ushort> grid = destinations[i].Grid;
                if (!grid.IsCreated) continue;
                if (deferred) Pending.Add(new PendingDispose { Buffer = grid, Frame = Time.frameCount });
                else grid.Dispose();
            }
            destinations = new DestinationEntry[0];
            Allocated.Remove(this);
        }

                internal static void ReleaseAll()
        {
            for (int i = Allocated.Count - 1; i >= 0; i--) Allocated[i].Release(false);
            DisposePending(true);
        }

        private static void DisposePending(bool all)
        {
            int frame = Time.frameCount;
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                if (!all && frame - Pending[i].Frame < DisposeDelayFrames) continue;
                if (Pending[i].Buffer.IsCreated) Pending[i].Buffer.Dispose();
                Pending.RemoveAt(i);
            }
        }

        public override void MapRemoved()
        {
            base.MapRemoved();
            Release(true);
        }
    }
}
