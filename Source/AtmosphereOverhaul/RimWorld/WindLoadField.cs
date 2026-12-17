using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.Simulation.Patches;
using UnityEngine;

namespace AtmosphereOverhaul.RimWorld
{
        internal sealed class WindLoadField
    {
        public const int BlockShift = 3;

        private int width;
        private int height;
        private int blocksX;
        private int blocksZ;
        private float[] raw = new float[0];
        private float[] dilated = new float[0];
        private int builtTick = int.MinValue;

        public float MapMaxSq { get; private set; }

        public static int BlockIndex(int x, int z, int mapWidth)
        {
            return (z >> BlockShift) * ((mapWidth + (1 << BlockShift) - 1) >> BlockShift) + (x >> BlockShift);
        }

        public float BoundAt(int block)
        {
            return (uint)block < (uint)dilated.Length ? dilated[block] : float.MaxValue;
        }

        public void EnsureBuilt(LocalAtmosphereEngine engine, TemporalPatchManager patches, int tick)
        {
            if (builtTick == tick) return;
            builtTick = tick;
            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            width = engine.Width;
            height = engine.Height;
            blocksX = (width + (1 << BlockShift) - 1) >> BlockShift;
            blocksZ = (height + (1 << BlockShift) - 1) >> BlockShift;
            int blocks = blocksX * blocksZ;
            if (raw.Length != blocks)
            {
                raw = new float[blocks];
                dilated = new float[blocks];
            }
            System.Array.Clear(raw, 0, blocks);
            MapMaxSq = 0f;
            if (vx == null || vz == null) return;

            for (int z = 0; z < height; z++)
            {
                int row = z * width;
                int blockRow = (z >> BlockShift) * blocksX;
                for (int x = 0; x < width; x++)
                {
                    int i = row + x;
                    float s = vx[i] * vx[i] + vz[i] * vz[i];
                    int b = blockRow + (x >> BlockShift);
                    if (s > raw[b]) raw[b] = s;
                }
            }

            TemporalPatchSnapshot patch = patches != null ? patches.PublishedSnapshot : null;
            if (patch != null && patch.Topology != null && patch.VelocityX != null && patch.VelocityZ != null)
            {
                int[] cells = patch.Topology.ActiveCells;
                int n = Mathf.Min(cells.Length, Mathf.Min(patch.VelocityX.Length, patch.VelocityZ.Length));
                for (int slot = 0; slot < n; slot++)
                {
                    int index = cells[slot];
                    if ((uint)index >= (uint)(width * height)) continue;
                    float s = patch.VelocityX[slot] * patch.VelocityX[slot] + patch.VelocityZ[slot] * patch.VelocityZ[slot];
                    int b = ((index / width) >> BlockShift) * blocksX + ((index % width) >> BlockShift);
                    if (s > raw[b]) raw[b] = s;
                }
            }

            for (int bz = 0; bz < blocksZ; bz++)
            {
                for (int bx = 0; bx < blocksX; bx++)
                {
                    float m = 0f;
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        int z = bz + dz;
                        if (z < 0 || z >= blocksZ) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = bx + dx;
                            if (x < 0 || x >= blocksX) continue;
                            float v = raw[z * blocksX + x];
                            if (v > m) m = v;
                        }
                    }
                    dilated[bz * blocksX + bx] = m;
                    if (m > MapMaxSq) MapMaxSq = m;
                }
            }
        }
    }
}
