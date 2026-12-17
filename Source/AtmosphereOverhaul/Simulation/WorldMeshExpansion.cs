using System;
using System.Collections.Generic;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public static class WorldMeshExpansion
    {
                public sealed class Grid
        {
            public Vector3[] Verts;
            public int[] VertOffsets;
            public int[] NeighborOffsets;
            public int[] NeighborIds;
            public int TileCount { get { return VertOffsets.Length; } }

            public int VertexEnd(int tile) { return tile + 1 < VertOffsets.Length ? VertOffsets[tile + 1] : Verts.Length; }
            public int NeighborEnd(int tile) { return tile + 1 < NeighborOffsets.Length ? NeighborOffsets[tile + 1] : NeighborIds.Length; }
        }

        public static Vector3 Direction(Grid grid, int tile)
        {
            Vector3 sum = Vector3.zero;
            int end = grid.VertexEnd(tile);
            for (int i = grid.VertOffsets[tile]; i < end; i++) sum += grid.Verts[i];
            return sum.normalized;
        }

        public static Vector3[] Directions(Grid grid)
        {
            var result = new Vector3[grid.TileCount];
            for (int t = 0; t < result.Length; t++) result[t] = Direction(grid, t);
            return result;
        }

        private const float CellSize = 0.004f, Tolerance = 0.0012f;

        private static long Key(int x, int y, int z)
        {
            return ((long)(x + 4096) << 40) | ((long)(y + 4096) << 20) | (long)(z + 4096);
        }

                public static int[] MatchTiles(Vector3[] oldDirections, Vector3[] fullDirections, out float maxError)
        {
            maxError = 0f;
            int full = fullDirections.Length;
            var head = new Dictionary<long, int>(full);
            var next = new int[full];
            for (int f = 0; f < full; f++)
            {
                Vector3 d = fullDirections[f];
                long key = Key(Mathf.FloorToInt(d.x / CellSize), Mathf.FloorToInt(d.y / CellSize), Mathf.FloorToInt(d.z / CellSize));
                int previous;
                next[f] = head.TryGetValue(key, out previous) ? previous : -1;
                head[key] = f;
            }

            var result = new int[oldDirections.Length];
            var taken = new bool[full];
            for (int i = 0; i < oldDirections.Length; i++)
            {
                Vector3 d = oldDirections[i];
                int cx = Mathf.FloorToInt(d.x / CellSize), cy = Mathf.FloorToInt(d.y / CellSize), cz = Mathf.FloorToInt(d.z / CellSize);
                int best = -1; float bestDistance = float.MaxValue;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            int f;
                            if (!head.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out f)) continue;
                            for (; f >= 0; f = next[f])
                            {
                                float distance = (fullDirections[f] - d).magnitude;
                                if (distance < bestDistance) { bestDistance = distance; best = f; }
                            }
                        }
                if (best < 0 || bestDistance > Tolerance || taken[best]) return null;
                taken[best] = true;
                result[i] = best;
                if (bestDistance > maxError) maxError = bestDistance;
            }
            return result;
        }

                public static Grid Reorder(Grid full, int[] oldToFull, out int[] newToFull, out int[] fullToNew)
        {
            int count = full.TileCount, old = oldToFull.Length;
            newToFull = new int[count];
            fullToNew = new int[count];
            for (int f = 0; f < count; f++) fullToNew[f] = -1;
            for (int i = 0; i < old; i++) { newToFull[i] = oldToFull[i]; fullToNew[oldToFull[i]] = i; }
            int nextId = old;
            for (int f = 0; f < count; f++)
                if (fullToNew[f] < 0) { fullToNew[f] = nextId; newToFull[nextId] = f; nextId++; }
            if (nextId != count) throw new InvalidOperationException("renumbering lost tiles: " + nextId + " of " + count);

            var result = new Grid
            {
                Verts = new Vector3[full.Verts.Length],
                VertOffsets = new int[count],
                NeighborOffsets = new int[count],
                NeighborIds = new int[full.NeighborIds.Length]
            };
            int vertexAt = 0, neighborAt = 0;
            for (int t = 0; t < count; t++)
            {
                int source = newToFull[t];
                result.VertOffsets[t] = vertexAt;
                for (int v = full.VertOffsets[source], end = full.VertexEnd(source); v < end; v++) result.Verts[vertexAt++] = full.Verts[v];
                result.NeighborOffsets[t] = neighborAt;
                for (int n = full.NeighborOffsets[source], end = full.NeighborEnd(source); n < end; n++)
                    result.NeighborIds[neighborAt++] = fullToNew[full.NeighborIds[n]];
            }
            return result;
        }

                public static string Validate(Grid grid)
        {
            int count = grid.TileCount;
            for (int t = 0; t < count; t++)
            {
                int corners = grid.VertexEnd(t) - grid.VertOffsets[t];
                int neighbors = grid.NeighborEnd(t) - grid.NeighborOffsets[t];
                if (corners != 5 && corners != 6) return "tile " + t + " has " + corners + " corners";
                if (neighbors != corners) return "tile " + t + " has " + neighbors + " neighbours for " + corners + " corners";
                for (int n = grid.NeighborOffsets[t], end = grid.NeighborEnd(t); n < end; n++)
                {
                    int other = grid.NeighborIds[n];
                    if ((uint)other >= (uint)count || other == t) return "tile " + t + " has neighbour " + other;
                    bool back = false;
                    for (int m = grid.NeighborOffsets[other], end2 = grid.NeighborEnd(other); m < end2; m++)
                        if (grid.NeighborIds[m] == t) { back = true; break; }
                    if (!back) return "tile " + other + " does not list " + t + " back";
                }
            }
            return null;
        }
    }
}
