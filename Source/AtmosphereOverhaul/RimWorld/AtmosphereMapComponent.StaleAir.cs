using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed partial class AtmosphereMapComponent
    {
        public const int CaveFreshCells = 6;
        public const int CaveDeepCells = 30;
        public const int CaveDeepOxygenPercent = 8;
        public const int SealedOxygenPercent = 6;

        private bool staleAirSeedPending;

                internal bool[] BuildHomeAirProtection()
        {
            if (engine == null || map.areaManager == null || map.areaManager.Home == null) return null;
            CellIndices indices = map.cellIndices;
            bool[] protect = new bool[engine.Size];
            var seen = new HashSet<Room>();
            foreach (IntVec3 c in map.areaManager.Home.ActiveCells)
            {
                if (!c.InBounds(map)) continue;
                protect[indices.CellToIndex(c)] = true;
                Room room = c.GetRoom(map);
                if (room == null || room.TouchesMapEdge || room.PsychologicallyOutdoors || !seen.Add(room)) continue;
                foreach (IntVec3 rc in room.Cells) protect[indices.CellToIndex(rc)] = true;
            }
            return protect;
        }

                internal void SeedLegacyRoomTemperatures()
        {
            if (engine == null || VacuumEnvironment.IsVacuumMap(map)) return;
            CellIndices indices = map.cellIndices;
            float[] mask = engine.ObstacleMask;
            var byRoom = new Dictionary<Room, float>();
            int seeded = 0;
            for (int i = 0; i < engine.Size; i++)
            {
                if (mask[i] <= 0f) continue;
                Room room = indices.IndexToCell(i).GetRoom(map);
                if (room == null || room.UsesOutdoorTemperature) continue;
                float celsius;
                if (!byRoom.TryGetValue(room, out celsius))
                {
                    celsius = room.TempTracker != null ? VanillaRoomTemperature(room.TempTracker) : float.NaN;
                    byRoom[room] = celsius;
                }
                if (float.IsNaN(celsius) || celsius < -200f || celsius > 1000f) continue;
                engine.SeedCellTemperature(i, celsius);
                seeded++;
            }
            if (Prefs.DevMode)
                Log.Message("[AtmosphereOverhaul] Old save: " + seeded + " room cells started at the saved room temperature (" + byRoom.Count + " rooms).");
        }

        internal void SeedStaleAir(out int caveCells, out int sealedCells, bool[] protect = null)
        {
            caveCells = sealedCells = 0;
            if (engine == null || VacuumEnvironment.IsVacuumMap(map)) return;
            int n = engine.Size;
            CellIndices indices = map.cellIndices;
            float[] mask = engine.ObstacleMask;
            int baseO2 = Mathf.RoundToInt(settings != null ? settings.OxygenPercent : LocalAtmosphereSettings.DefaultOxygenPercent);
            int[] oxygen = new int[n];
            for (int i = 0; i < n; i++) oxygen[i] = baseO2;

            int[] dist = new int[n];
            var queue = new Queue<int>();
            for (int i = 0; i < n; i++)
            {
                dist[i] = int.MaxValue;
                if (mask[i] <= 0f) continue;
                if (!indices.IndexToCell(i).Roofed(map)) { dist[i] = 0; queue.Enqueue(i); }
            }
            int width = map.Size.x;
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % width, z = i / width;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= width || nz >= map.Size.z) continue;
                    int j = nz * width + nx;
                    if (mask[j] <= 0f || dist[j] != int.MaxValue) continue;
                    dist[j] = dist[i] + 1;
                    queue.Enqueue(j);
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (mask[i] <= 0f) continue;
                RoofDef roof = map.roofGrid.RoofAt(i);
                if (roof == null || !roof.isNatural) continue;
                float t = dist[i] == int.MaxValue ? 1f : Mathf.Clamp01((dist[i] - CaveFreshCells) / (float)(CaveDeepCells - CaveFreshCells));
                t = t * t * (3f - 2f * t);
                int o2 = Mathf.RoundToInt(Mathf.Lerp(baseO2, CaveDeepOxygenPercent, t));
                if (o2 < oxygen[i]) { oxygen[i] = o2; caveCells++; }
            }

            var seen = new HashSet<Room>();
            for (int i = 0; i < n; i++)
            {
                if (mask[i] <= 0f) continue;
                Room room = indices.IndexToCell(i).GetRoom(map);
                if (room == null || !seen.Add(room) || !SealedStructure(room)) continue;
                foreach (IntVec3 c in room.Cells)
                {
                    int j = indices.CellToIndex(c);
                    if (mask[j] <= 0f || oxygen[j] <= SealedOxygenPercent) continue;
                    oxygen[j] = SealedOxygenPercent;
                    sealedCells++;
                }
            }

            if (protect != null)
                for (int i = 0; i < n; i++)
                    if (protect[i]) oxygen[i] = baseO2;

            for (int i = 0; i < n; i++)
                if (oxygen[i] != baseO2) engine.SeedCellOxygen(i, oxygen[i]);
            if (Prefs.DevMode)
                Log.Message("[AtmosphereOverhaul] Stale air on a new map: " + caveCells + " cave cells (down to " + CaveDeepOxygenPercent
                    + "% O2), " + sealedCells + " sealed-structure cells (" + SealedOxygenPercent + "% O2).");
        }

        private bool SealedStructure(Room room)
        {
            if (room.TouchesMapEdge || room.OpenRoofCount > 0 || room.PsychologicallyOutdoors) return false;
            bool constructed = false;
            foreach (IntVec3 c in room.BorderCells)
            {
                if (!c.InBounds(map)) continue;
                Building b = c.GetEdifice(map);
                if (b != null && b.def.building != null && !b.def.building.isNaturalRock) { constructed = true; break; }
            }
            if (!constructed) return false;
            foreach (Thing t in room.ContainedAndAdjacentThings)
                if (t.Faction != null && t.Faction.def.humanlikeFaction) return false;
            return true;
        }
    }
}
