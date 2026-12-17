using System;
using System.Collections;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation.Patches
{
    public enum TemporalPatchRegion : byte
    {
        Outside = 0,
        Halo = 1,
        Coupling = 2,
        Core = 3
    }

        public sealed class TemporalPatchTopology
    {
        internal TemporalPatchTopology(int width, int height, BitArray seeds, BitArray core,
            BitArray coupling, BitArray halo, byte[] region, float[] coreWeight,
            int[] activeCells, int[] mapIndexToSlot, int[] componentBySlot, int componentCount)
        {
            Width = width;
            Height = height;
            Seeds = seeds;
            Core = core;
            Coupling = coupling;
            Halo = halo;
            Region = region;
            CoreWeight = coreWeight;
            ActiveCells = activeCells;
            MapIndexToSlot = mapIndexToSlot;
            ComponentBySlot = componentBySlot;
            ComponentCount = componentCount;
        }

        public int Width { get; private set; }
        public int Height { get; private set; }
        public int Size { get { return Width * Height; } }
        public BitArray Seeds { get; private set; }
        public BitArray Core { get; private set; }
        public BitArray Coupling { get; private set; }
        public BitArray Halo { get; private set; }
        public byte[] Region { get; private set; }
        public float[] CoreWeight { get; private set; }
        public int[] ActiveCells { get; private set; }
        public int[] MapIndexToSlot { get; private set; }
        public int[] ComponentBySlot { get; private set; }
        public int ComponentCount { get; private set; }
        internal float[] FaceOpenX { get; set; }
        internal float[] FaceOpenZ { get; set; }
        public float ActiveFraction { get { return Size > 0 ? ActiveCells.Length / (float)Size : 0f; } }

        public bool TryGetSlot(int mapIndex, out int slot)
        {
            if ((uint)mapIndex >= (uint)MapIndexToSlot.Length)
            {
                slot = -1;
                return false;
            }
            slot = MapIndexToSlot[mapIndex];
            return slot >= 0;
        }
    }

    public static class TemporalPatchMaskBuilder
    {
        public static TemporalPatchTopology Build(int width, int height, BitArray seeds,
            float[] obstacleMask, float[] faceOpenX, float[] faceOpenZ,
            int footprintSize, int couplingWidth, int haloWidth)
        {
            int size = checked(width * height);
            if (seeds == null || seeds.Length != size) throw new ArgumentException("Seed mask size mismatch.", "seeds");
            if (obstacleMask == null || obstacleMask.Length < size) throw new ArgumentException("Obstacle mask size mismatch.", "obstacleMask");

            BitArray seedCopy = new BitArray(seeds);
            BitArray core = new BitArray(size);
            int lower = Math.Max(0, footprintSize / 2);
            int upper = Math.Max(0, footprintSize - lower - 1);
            for (int seed = 0; seed < size; seed++)
            {
                if (!seedCopy[seed]) continue;
                int sx = seed % width;
                int sz = seed / width;
                for (int z = Math.Max(0, sz - lower); z <= Math.Min(height - 1, sz + upper); z++)
                {
                    int row = z * width;
                    for (int x = Math.Max(0, sx - lower); x <= Math.Min(width - 1, sx + upper); x++)
                    {
                        int index = row + x;
                        if (obstacleMask[index] > 0f) core[index] = true;
                    }
                }
            }

            BitArray coupling = DilateOpen(core, width, height, obstacleMask, faceOpenX, faceOpenZ,
                Math.Max(0, couplingWidth));
            BitArray halo = DilateOpen(coupling, width, height, obstacleMask, faceOpenX, faceOpenZ,
                Math.Max(0, haloWidth));

            byte[] region = new byte[size];
            float[] weight = new float[size];
            int[] distanceFromCore = ComputeOpenDistance(core, coupling, width, height,
                obstacleMask, faceOpenX, faceOpenZ);
            List<int> active = new List<int>();
            int[] slotByMap = new int[size];
            for (int i = 0; i < size; i++) slotByMap[i] = -1;
            for (int i = 0; i < size; i++)
            {
                if (!halo[i]) continue;
                if (core[i])
                {
                    region[i] = (byte)TemporalPatchRegion.Core;
                    weight[i] = 1f;
                }
                else if (coupling[i])
                {
                    region[i] = (byte)TemporalPatchRegion.Coupling;
                    float t = 1f - distanceFromCore[i] / (float)Math.Max(1, couplingWidth + 1);
                    t = Math.Max(0f, Math.Min(1f, t));
                    weight[i] = t * t * (3f - 2f * t);
                }
                else
                {
                    region[i] = (byte)TemporalPatchRegion.Halo;
                }
                slotByMap[i] = active.Count;
                active.Add(i);
            }

            int[] componentBySlot = new int[active.Count];
            for (int i = 0; i < componentBySlot.Length; i++) componentBySlot[i] = -1;
            int componentCount = LabelComponents(active, slotByMap, componentBySlot, width, height,
                faceOpenX, faceOpenZ);

            TemporalPatchTopology topology = new TemporalPatchTopology(width, height, seedCopy, core, coupling, halo,
                region, weight, active.ToArray(), slotByMap, componentBySlot, componentCount);
            topology.FaceOpenX = faceOpenX;
            topology.FaceOpenZ = faceOpenZ;
            return topology;
        }

        private static BitArray DilateOpen(BitArray source, int width, int height, float[] obstacle,
            float[] faceX, float[] faceZ, int steps)
        {
            BitArray result = new BitArray(source);
            List<int> frontier = new List<int>();
            for (int i = 0; i < source.Length; i++) if (source[i]) frontier.Add(i);
            for (int step = 0; step < steps && frontier.Count > 0; step++)
            {
                List<int> next = new List<int>();
                for (int n = 0; n < frontier.Count; n++)
                {
                    int i = frontier[n];
                    VisitNeighbors(i, width, height, faceX, faceZ, delegate(int j)
                    {
                        if (!result[j] && obstacle[j] > 0f)
                        {
                            result[j] = true;
                            next.Add(j);
                        }
                    });
                }
                frontier = next;
            }
            return result;
        }

        private static int[] ComputeOpenDistance(BitArray source, BitArray limit, int width, int height,
            float[] obstacle, float[] faceX, float[] faceZ)
        {
            int[] distance = new int[source.Length];
            for (int i = 0; i < distance.Length; i++) distance[i] = int.MaxValue;
            Queue<int> queue = new Queue<int>();
            for (int i = 0; i < source.Length; i++) if (source[i]) { distance[i] = 0; queue.Enqueue(i); }
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                VisitNeighbors(i, width, height, faceX, faceZ, delegate(int j)
                {
                    if (limit[j] && obstacle[j] > 0f && distance[j] == int.MaxValue)
                    {
                        distance[j] = distance[i] + 1;
                        queue.Enqueue(j);
                    }
                });
            }
            return distance;
        }

        private static int LabelComponents(List<int> active, int[] slotByMap, int[] labels,
            int width, int height, float[] faceX, float[] faceZ)
        {
            int component = 0;
            Queue<int> queue = new Queue<int>();
            for (int slot = 0; slot < active.Count; slot++)
            {
                if (labels[slot] >= 0) continue;
                labels[slot] = component;
                queue.Enqueue(active[slot]);
                while (queue.Count > 0)
                {
                    int mapIndex = queue.Dequeue();
                    VisitNeighbors(mapIndex, width, height, faceX, faceZ, delegate(int neighbor)
                    {
                        int neighborSlot = slotByMap[neighbor];
                        if (neighborSlot >= 0 && labels[neighborSlot] < 0)
                        {
                            labels[neighborSlot] = component;
                            queue.Enqueue(neighbor);
                        }
                    });
                }
                component++;
            }
            return component;
        }

        private static void VisitNeighbors(int index, int width, int height, float[] faceX,
            float[] faceZ, Action<int> visitor)
        {
            int x = index % width;
            int z = index / width;
            if (x > 0 && IsOpen(faceX, index - 1)) visitor(index - 1);
            if (x + 1 < width && IsOpen(faceX, index)) visitor(index + 1);
            if (z > 0 && IsOpen(faceZ, index - width)) visitor(index - width);
            if (z + 1 < height && IsOpen(faceZ, index)) visitor(index + width);
        }

        private static bool IsOpen(float[] faces, int index)
        {
            return faces == null || (uint)index >= (uint)faces.Length || faces[index] > 0f;
        }
    }
}
