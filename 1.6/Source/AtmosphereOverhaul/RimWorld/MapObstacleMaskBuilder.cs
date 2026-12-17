using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed class MapObstacleMaskBuilder
    {
#if RW17
        // Scoped to a preflighted rebuild. Never change the player's command
        // to service an older interval.
        internal Dictionary<int, float> ServedVents;

        private static bool Passable(Building edifice, Dictionary<int, float> limits)
        {
            if (limits != null && edifice != null && edifice.def.Fillage == FillCategory.Full &&
                limits.TryGetValue(edifice.thingIDNumber, out var limit)) return limit > 0f;
            return AirCanMoveThrough(edifice);
        }
#endif
        public void Rebuild(Map map, LocalAtmosphereEngine engine)
        {
            Building[] edifices = map.edificeGrid.InnerArray;
            float[] mask = engine.ObstacleMask;
            float[] roofMask = engine.RoofMask;
            float[] waterMask = engine.WaterMask;
            float[] dampingMask = engine.DampingMask;
            float[] faceOpenX = engine.FaceOpenX;
            float[] faceOpenZ = engine.FaceOpenZ;
            float[] groundAlbedo = engine.GroundAlbedo;
            float[] groundThermalRate = engine.GroundThermalRate;
            float[] groundMinTemp = engine.GroundMinTemp;
            float[] groundMaxTemp = engine.GroundMaxTemp;
            float[] groundTemperature = engine.GroundTemperature;
            float[] roofAlbedo = engine.RoofAlbedo;
            float[] roofThermalRate = engine.RoofThermalRate;
            int width = engine.Width;
            int height = engine.Height;
            bool orbit = VacuumEnvironment.IsVacuumMap(map);

            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = z * width + x;
                    IntVec3 cell = new IntVec3(x, 0, z);
                    Building edifice = edifices[index];
                    TerrainDef terrain = map.terrainGrid.TerrainAt(cell);
#if RW17
                    mask[index] = Passable(edifice, ServedVents) ? 1f : 0f;
#else
                    mask[index] = AirCanMoveThrough(edifices[index]) ? 1f : 0f;
#endif
                    bool voidTerrain = terrain != null && terrain.exposesToVacuum;
                    RoofDef roof = map.roofGrid.RoofAt(cell);
                    roofMask[index] = roof != null ? 1f : 0f;
                    waterMask[index] = terrain != null && terrain.IsWater ? 1f : 0f;

                    dampingMask[index] = voidTerrain && mask[index] > 0f ? 0f : ComputeDampingScale(cell, map, edifice, mask[index]);

                    GroundResolved gr = GroundMaterialTable.ResolveGround(terrain);
                    groundAlbedo[index] = gr.Albedo;
                    groundThermalRate[index] = gr.ThermalRate;
                    groundMinTemp[index] = gr.MinTemp;
                    groundMaxTemp[index] = gr.MaxTemp;
                    if (gr.MinTemp == gr.MaxTemp)
                    {
                        groundTemperature[index] = gr.MinTemp;
                    }
                    else if (groundTemperature[index] < gr.MinTemp)
                    {
                        groundTemperature[index] = gr.MinTemp;
                    }
                    else if (groundTemperature[index] > gr.MaxTemp)
                    {
                        groundTemperature[index] = gr.MaxTemp;
                    }

                    GroundMaterialTable.LookupRoof(roof, out float rAlb, out float rRate);
                    roofAlbedo[index] = rAlb;
                    if (orbit && roof != null && !roof.isNatural) rRate = 0f;
                    roofThermalRate[index] = rRate;
                }
            }

            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = z * width + x;
                    faceOpenX[index] = x < width - 1 ? mask[index] * mask[index + 1] : 0f;
                    faceOpenZ[index] = z < height - 1 ? mask[index] * mask[index + width] : 0f;
                }
            }

            BuildVents(map, engine, edifices, mask, roofMask, dampingMask, faceOpenX, faceOpenZ);
        }

                private void BuildVents(Map map, LocalAtmosphereEngine engine, Building[] edifices, float[] mask, float[] roofMask,
            float[] dampingMask, float[] faceOpenX, float[] faceOpenZ)
        {
            int width = engine.Width;
            var cells = new List<int>();
            var axisX = new List<bool>();
            var limits = new List<float>();
            foreach (Building b in AllVentCandidates(map))
            {
                CompAirVent comp = b.GetComp<CompAirVent>();
                if (comp == null) continue;
#if RW17
                float limit = ServedVents != null && ServedVents.TryGetValue(b.thingIDNumber, out var served)
                    ? served : comp.IsOpen ? comp.SpeedLimit : 0f;
                if (limit <= 0) continue;
#else
                if (!comp.IsOpen) continue;
                float limit = comp.SpeedLimit;
#endif
                int index = map.cellIndices.CellToIndex(b.Position);
                if ((uint)index >= (uint)mask.Length) continue;
                bool alongX = b.Rotation.FacingCell.x != 0;

                if (edifices[index] != b && IsWallMount(b, edifices[index]))
                {
                    mask[index] = 1f;
                    if (alongX)
                    {
                        int x = index % width;
                        faceOpenX[index] = x < width - 1 ? mask[index + 1] : 0f;
                        if (x > 0) faceOpenX[index - 1] = mask[index - 1];
                    }
                    else
                    {
                        faceOpenZ[index] = index + width < mask.Length ? mask[index + width] : 0f;
                        if (index - width >= 0) faceOpenZ[index - width] = mask[index - width];
                    }
                }
                else if (edifices[index] != b || mask[index] <= 0f) continue;
                cells.Add(index);
                axisX.Add(alongX);
                limits.Add(limit);
                roofMask[index] = 1f;
                dampingMask[index] = 0.001f;

                if (alongX)
                {
                    faceOpenZ[index] = 0f;
                    if (index - width >= 0) faceOpenZ[index - width] = 0f;
                }
                else
                {
                    faceOpenX[index] = 0f;
                    if (index % width > 0) faceOpenX[index - 1] = 0f;
                }
            }

            LocalAtmosphereEngine.VentCells previous = engine.Vents;
            int n = cells.Count;
            var next = new LocalAtmosphereEngine.VentCells
            {
                Count = n, Cell = cells.ToArray(), AxisX = axisX.ToArray(), Limit = limits.ToArray(),
                Face = new int[2 * n], Conductance = new float[2 * n]
            };
            for (int k = 0; k < n; k++)
            {
                int i = next.Cell[k];
                next.Face[2 * k] = next.AxisX[k] ? (i % width > 0 ? i - 1 : -1) : (i - width >= 0 ? i - width : -1);
                next.Face[2 * k + 1] = i;
                int old = -1;
                if (previous != null)
                    for (int m = 0; m < previous.Count; m++)
                        if (previous.Cell[m] == i && previous.AxisX[m] == next.AxisX[k]) { old = m; break; }
                for (int s = 0; s < 2; s++)
                    next.Conductance[2 * k + s] = old >= 0 ? previous.Conductance[2 * old + s] : LocalAtmosphereEngine.VentInitialConductance;
            }
            engine.Vents = n > 0 ? next : null;
        }

                private static bool IsWallMount(Building vent, Building edifice)
        {
            if (edifice == null || vent.def.building == null || vent.def.building.isEdifice) return false;
            return edifice.def.Fillage == FillCategory.Full && !(edifice is Building_Door);
        }

        internal static IEnumerable<Building> AllVentCandidates(Map map)
        {
            List<Building> all = map.listerBuildings.allBuildingsColonist;
            for (int i = 0; i < all.Count; i++) if (all[i].def.HasComp(typeof(CompAirVent))) yield return all[i];
            List<Building> other = map.listerBuildings.allBuildingsNonColonist;
            for (int i = 0; i < other.Count; i++) if (other[i].def.HasComp(typeof(CompAirVent))) yield return other[i];
        }

#if RW17
        // Project only the receiver mask, without changing the engine. API
        // overrides must be ruled out by the caller. Assert the full rebuild
        // agrees before paying the queued original cells.
        internal static float[] PreviewRecoveryMask(Map map, Dictionary<int, float> limits = null)
        {
            Building[] edifices = map.edificeGrid.InnerArray;
            var result = new float[edifices.Length];
            for (int i = 0; i < edifices.Length; i++)
                result[i] = Passable(edifices[i], limits) ? 1f : 0f;
            foreach (Building vent in AllVentCandidates(map))
            {
                if (limits != null && limits.TryGetValue(vent.thingIDNumber, out var limit)
                    ? limit <= 0f : vent.GetComp<CompAirVent>()?.IsOpen != true) continue;
                int cell = map.cellIndices.CellToIndex(vent.Position);
                if (edifices[cell] != vent && IsWallMount(vent, edifices[cell])) result[cell] = 1f;
            }
            return result;
        }
#endif
        internal static bool AirCanMoveThrough(Building edifice)
        {
            if (edifice == null || edifice.def.Fillage != FillCategory.Full)
            {
                return true;
            }

            if (edifice.def.HasComp(typeof(CompAirVent)))
            {
                CompAirVent vent = edifice.GetComp<CompAirVent>();
                return vent != null && vent.IsOpen;
            }

            if (BuildingAtmosphereExtension.For(edifice.def).airPassable) return true;

            Building_Door door = edifice as Building_Door;
            if (door != null)
            {

                return door.Open && door.ExchangeVacuum;
            }

            return false;
        }

        private float ComputeDampingScale(IntVec3 cell, Map map, Building edifice, float airMask)
        {
            if (airMask <= 0f)
            {
                return 1f;
            }

            float dampingScale = 0.001f;
            if (edifice != null)
            {
                float fillPercent = Mathf.Clamp01(BuildingAtmosphereExtension.AirFill(edifice.def));
                dampingScale += fillPercent * 1.6f;
            }

            Plant plant = cell.GetPlant(map);
            if (plant != null)
            {
                float growth = Mathf.Clamp01(plant.Growth);
                float fillPercent = Mathf.Clamp01(plant.def.fillPercent);
                dampingScale += growth * fillPercent * 0.8f;
            }

            return Mathf.Clamp(dampingScale, 0, 1.9f);
        }
    }
}
