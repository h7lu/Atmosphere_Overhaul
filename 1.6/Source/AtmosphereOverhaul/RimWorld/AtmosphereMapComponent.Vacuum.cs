using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed partial class AtmosphereMapComponent
    {
        private float maxStoredPressurePa;

                internal static float MaxPressureRatio(Map map)
        {
            AtmosphereMapComponent c = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            if (c == null) return 1f;
            return Mathf.Max(0f, c.AmbientSurfacePressurePa + Mathf.Max(0f, c.maxStoredPressurePa)) / AtmosphereColorUtility.StandardPressurePascals;
        }

                private void ApplyMapAmbientOverrides()
        {
            float ratio = engine != null ? engine.AmbientSurfacePressurePa / AtmosphereColorUtility.StandardPressurePascals
                : AmbientPressureRatio(map);
            ratio = Mathf.Clamp(ratio, 0f, 2f);
            settings.GroundOutdoorCouplingRate *= ratio;
            settings.GroundAirConductionRate *= ratio;
            if (VacuumEnvironment.IsVacuumMap(map))
            {
                settings.OxygenPercent = Mathf.RoundToInt(VacuumEnvironment.AmbientOxygenPercent);
                settings.GroundSkyRadiativeTemperatureCelsius = VacuumEnvironment.AmbientFor(map);
                settings.AmbientRelativeHumidity = 0f;
            }
        }

        private void RefreshMaxStoredPressure()
        {
            LocalAtmosphereEngine e = engine;
            maxStoredPressurePa = e != null ? e.MaxStoredPressurePa() : 0f;
        }

        private static readonly AccessTools.FieldRef<RoomTempTracker, float> VanillaRoomTemperature =
            AccessTools.FieldRefAccess<RoomTempTracker, float>("temperatureInt");

                internal int SeedSealedRoomsFromVanilla()
        {
            if (engine == null || !VacuumEnvironment.IsVacuumMap(map)) return 0;
            int seeded = 0;
            lock (engineLock)
            {

                engine.AmbientSurfacePressurePa = ComputeAmbientSurfacePressure();
                CellIndices indices = map.cellIndices;

                for (int i = 0; i < engine.Size; i++)
                {
                    IntVec3 c = indices.IndexToCell(i);
                    Room room = c.GetRoom(map);
                    if (!SealedRoom(room)) continue;
                    float vanillaVacuum;
                    Patches.VacuumCompatView.UseVanilla = true;
                    try { vanillaVacuum = room.Vacuum; } finally { Patches.VacuumCompatView.UseVanilla = false; }
                    float pressure = AtmosphereColorUtility.StandardPressurePascals * (1f - Mathf.Clamp01(vanillaVacuum));
                    int oxygen = Mathf.RoundToInt(LocalAtmosphereSettings.DefaultOxygenPercent);
                    float celsius = room.TempTracker != null ? VanillaRoomTemperature(room.TempTracker) : 20f;
                    engine.SeedCellAir(i, pressure, celsius, 0f, oxygen);
                    seeded++;
                }
            }
            if (Prefs.DevMode) Log.Message("[AtmosphereOverhaul] Vacuum map: " + seeded + " sealed-room cells seeded from vanilla room vacuum.");
            return seeded;
        }

        private static bool SealedRoom(Room room)
        {
            return room != null && !room.TouchesMapEdge && !room.UsesOutdoorTemperature && !room.ExposedToSpace && !room.IsDoorway;
        }

                internal sealed class ShipAir
        {
            public float PressurePa = AtmosphereColorUtility.StandardPressurePascals, Celsius = 20f, Vapor, Oxygen = 21f;
        }

                internal const float ShipLandingPressureRelax = 0.5f;

        private readonly List<KeyValuePair<List<IntVec3>, ShipAir>> pendingShipAir = new List<KeyValuePair<List<IntVec3>, ShipAir>>();

                internal ShipAir MeasureShipAir(IEnumerable<IntVec3> cells)
        {
            if (engine == null) return null;
            List<IntVec3> cellList = new List<IntVec3>(cells);
            byte[] airState = AirComponentState(cellList);
            double p = 0, t = 0, v = 0, o = 0; int n = 0;
            foreach (IntVec3 c in cellList)
            {
                if (!c.InBounds(map) || !SealedRoom(c.GetRoom(map)) || airState[map.cellIndices.CellToIndex(c)] != 1) continue;
                float pa, celsius, vapor; byte oxygen;
                if (!TryGetStaticPressurePascals(c, out pa)) continue;
                if (!AtmosphereInterface.TryGetTemperature(map, c, out celsius)) celsius = 20f;
                if (!AtmosphereInterface.TryGetAbsoluteVapor(map, c, out vapor)) vapor = 0f;
                if (!AtmosphereInterface.TryGetOxygenPercent(map, c, out oxygen)) oxygen = 21;
                p += pa; t += celsius; v += vapor; o += oxygen; n++;
            }
            if (n == 0)
            {
                if (Prefs.DevMode) Log.Message("[AtmosphereOverhaul] Gravship launch: no sealed interior cells found; the ship will land with 1 atm, 21% O2, 20 C.");
                return null;
            }
            if (Prefs.DevMode)
                Log.Message("[AtmosphereOverhaul] Gravship launch: " + n + " sealed cells, mean " + (p / n / 100.0).ToString("0.0") + " hPa, "
                    + (t / n).ToString("0.0") + " C, " + (o / n).ToString("0") + "% O2.");
            return new ShipAir { PressurePa = (float)(p / n), Celsius = (float)(t / n), Vapor = (float)(v / n), Oxygen = (float)(o / n) };
        }

                private byte[] AirComponentState(List<IntVec3> starts)
        {
            int width = map.Size.x, height = map.Size.z, size = map.cellIndices.NumGridCells;
            byte[] state = new byte[size];
            bool[] seen = new bool[size];
            var stack = new Stack<int>();
            var members = new List<int>();
            Building[] edifices = map.edificeGrid.InnerArray;
            foreach (IntVec3 start in starts)
            {
                if (!start.InBounds(map)) continue;
                int first = map.cellIndices.CellToIndex(start);
                if (seen[first] || !MapObstacleMaskBuilder.AirCanMoveThrough(edifices[first])) continue;
                members.Clear();
                bool open = false;
                seen[first] = true;
                stack.Push(first);
                while (stack.Count > 0)
                {
                    int i = stack.Pop();
                    members.Add(i);
                    int x = i % width, z = i / width;
                    if (!open && (x == 0 || z == 0 || x == width - 1 || z == height - 1 || map.roofGrid.RoofAt(i) == null
                        || map.terrainGrid.TerrainAt(i).exposesToVacuum)) open = true;
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = d == 0 ? x - 1 : d == 1 ? x + 1 : x, nz = d == 2 ? z - 1 : d == 3 ? z + 1 : z;
                        if (nx < 0 || nz < 0 || nx >= width || nz >= height) continue;
                        int n = nz * width + nx;
                        if (seen[n] || !MapObstacleMaskBuilder.AirCanMoveThrough(edifices[n])) continue;
                        seen[n] = true;
                        stack.Push(n);
                    }
                }
                byte value = open ? (byte)2 : (byte)1;
                for (int k = 0; k < members.Count; k++) state[members[k]] = value;
            }
            return state;
        }

                internal void SeedShipAir(List<IntVec3> cells, ShipAir air)
        {
            if (cells == null || cells.Count == 0) return;
            if (air == null) air = new ShipAir();
            if (engine == null) { pendingShipAir.Add(new KeyValuePair<List<IntVec3>, ShipAir>(cells, air)); return; }
#if RW17
            // Legacy seeds the hull air after the handoff.
            if (recovery != null && RecoveryFallbackEligible)
            {
                pendingShipAir.Add(new KeyValuePair<List<IntVec3>, ShipAir>(cells, air));
                NoteRecoveryFallback("gravship hull air");
                return;
            }
#endif
            if (map.regionAndRoomUpdater != null) map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
            int seeded = 0;
            lock (engineLock)
            {
                engine.AmbientSurfacePressurePa = ComputeAmbientSurfacePressure();

                float landingPa = air.PressurePa + (engine.AmbientSurfacePressurePa - air.PressurePa) * ShipLandingPressureRelax;
                CellIndices indices = map.cellIndices;
                byte[] airState = AirComponentState(cells);
                int ambientOxygen = VacuumEnvironment.IsVacuumMap(map) ? Mathf.RoundToInt(VacuumEnvironment.AmbientOxygenPercent) : Mathf.RoundToInt(LocalAtmosphereSettings.DefaultOxygenPercent);
                foreach (IntVec3 c in cells)
                {
                    if (!c.InBounds(map)) continue;
                    int cellIndex = indices.CellToIndex(c);
                    if (airState[cellIndex] == 2)
                    {
                        engine.SeedCellAir(cellIndex, engine.AmbientSurfacePressurePa, map.mapTemperature.OutdoorTemp, 0f, ambientOxygen);
                        continue;
                    }
                    if (!SealedRoom(c.GetRoom(map)) || airState[cellIndex] != 1) continue;
                    engine.SeedCellAir(indices.CellToIndex(c), landingPa, air.Celsius, air.Vapor, Mathf.RoundToInt(air.Oxygen));
                    seeded++;
                }
            }
            if (Prefs.DevMode)
                Log.Message("[AtmosphereOverhaul] Gravship air seeded: " + seeded + " of " + cells.Count + " ship cells at "
                    + (air.PressurePa / 100f).ToString("0.0") + " hPa, " + air.Celsius.ToString("0.0") + " C, " + air.Oxygen.ToString("0") + "% O2 (ambient "
                    + (engine.AmbientSurfacePressurePa / 100f).ToString("0.0") + " hPa).");
        }

        private void ApplyPendingShipAir()
        {
            if (engine == null || pendingShipAir.Count == 0) return;
            var pending = new List<KeyValuePair<List<IntVec3>, ShipAir>>(pendingShipAir);
            pendingShipAir.Clear();
            foreach (var entry in pending) SeedShipAir(entry.Key, entry.Value);
        }
    }
}
