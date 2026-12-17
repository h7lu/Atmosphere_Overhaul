using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Patches;
using AtmosphereOverhaul.Pawns;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Plants
{
        public sealed class SoilWaterMapComponent : MapComponent
    {
        public const float RootZoneMm = 100f;
        public const float WateringThresholdFraction = 0.3f;
        public const float WiltingFraction = 0.2f;
        public const float FullSupplyFraction = 0.5f;
        public const float WaterTableFraction = 0.8f;
        public const int WaterTableRadius = 2;
        public const float BareSoilEvaporationMmPerDay = 0.3f;
        public const int SliceCount = 8;
        public const int SliceIntervalTicks = 250;
        public const int FluxIntervalTicks = 30;
        public const int BreathIntervalTicks = 60;
                public const float OutdoorMixingFactor = 0.01f;
                public const float BreathWaterKgPerDay = 0.35f;

        private float[] soil;
        private float[] capacity;
        private byte[] waterTerrain;
        private bool initialized;
        private int slice;
        private int lastFluxTick = -1;
        private int lastBreathTick = -1;

        internal float[] dayO2PercentPerTick;
        internal float[] respO2PercentPerTick;
        internal float[] dayWaterKgPerTick;
        internal float[] vaporHpaPerKg;

        private float[] batchO2;
        private float[] batchVapor;
        private float[] batchTemp;
        private readonly List<int> touched = new List<int>();
        private readonly List<IntVec3> dryCells = new List<IntVec3>();
        private int dryCellsTick = -99999;

        private AtmosphereMapComponent atmosphere;

        private readonly List<CompMoisturePumpWater> pumps = new List<CompMoisturePumpWater>();
        private readonly List<float> pumpRadii = new List<float>();
        private short[] pumpCover;
        private bool pumpCoverDirty;

        public SoilWaterMapComponent(Map map) : base(map) { }

        internal void RegisterPump(CompMoisturePumpWater pump)
        {
            float radius = pump.Radius;
            int k = pumps.IndexOf(pump);
            if (k < 0) { pumps.Add(pump); pumpRadii.Add(radius); pumpCoverDirty = true; }
            else if (Mathf.Abs(pumpRadii[k] - radius) > 0.01f) { pumpRadii[k] = radius; pumpCoverDirty = true; }
        }

        internal void UnregisterPump(CompMoisturePumpWater pump)
        {
            int k = pumps.IndexOf(pump);
            if (k < 0) return;
            pumps.RemoveAt(k); pumpRadii.RemoveAt(k);
            pumpCoverDirty = true;
        }

        private void RebuildPumpCover()
        {
            pumpCoverDirty = false;
            int n = Cells;
            if (pumpCover == null || pumpCover.Length != n) pumpCover = new short[n];
            else System.Array.Clear(pumpCover, 0, n);
            for (int k = 0; k < pumps.Count; k++)
            {
                if (pumpRadii[k] <= 0f || !pumps[k].parent.Spawned) continue;
                int cells = GenRadial.NumCellsInRadius(Mathf.Min(pumpRadii[k], GenRadial.MaxRadialPatternRadius));
                IntVec3 origin = pumps[k].parent.Position;
                for (int j = 0; j < cells; j++)
                {
                    IntVec3 c = origin + GenRadial.RadialPattern[j];
                    if (!c.InBounds(map)) continue;
                    int i = map.cellIndices.CellToIndex(c);
                    if (pumpCover[i] == 0) pumpCover[i] = (short)(k + 1);
                }
            }
        }

        private static readonly Dictionary<int, SoilWaterMapComponent> cache = new Dictionary<int, SoilWaterMapComponent>();

                public static void Forget(Map map) { if (map != null) cache.Remove(map.uniqueID); }
        public static void ClearAll() { cache.Clear(); }

        public static SoilWaterMapComponent For(Map map)
        {
            if (map == null) return null;
            if (cache.TryGetValue(map.uniqueID, out SoilWaterMapComponent c) && c.map == map) return c;
            c = map.GetComponent<SoilWaterMapComponent>();
            if (c != null) cache[map.uniqueID] = c;
            return c;
        }

                public bool Active
        {
            get
            {
                if (atmosphere == null) atmosphere = AtmosphereComponentCache.Get(map);
                return atmosphere != null && atmosphere.Engine != null && map.Biome != null && !map.Biome.inVacuum;
            }
        }

        private int Cells => map.cellIndices.NumGridCells;

        private void EnsureArrays()
        {
            int n = Cells;
            if (soil == null || soil.Length != n) soil = new float[n];
            if (capacity == null || capacity.Length != n) capacity = new float[n];
            if (waterTerrain == null || waterTerrain.Length != n) waterTerrain = new byte[n];
            if (dayO2PercentPerTick == null || dayO2PercentPerTick.Length != n)
            {
                dayO2PercentPerTick = new float[n];
                respO2PercentPerTick = new float[n];
                dayWaterKgPerTick = new float[n];
                vaporHpaPerKg = new float[n];
                batchO2 = new float[n];
                batchVapor = new float[n];
                batchTemp = new float[n];
            }
        }

                public CompRefuelable TankAt(int index)
        {
            Building b = (uint)index < (uint)Cells ? map.edificeGrid[index] : null;
            return b != null ? GrowerWaterTank.TankOf(b) : null;
        }

        public float HeldMm(int index)
        {
            if (soil == null || (uint)index >= (uint)soil.Length) return 0f;
            CompRefuelable tank = TankAt(index);
            if (tank != null) return tank.FuelPercentOfMax * CapacityMm(index);
            return soil[index];
        }
        public float CapacityMm(int index) => capacity != null && (uint)index < (uint)capacity.Length ? capacity[index] : 0f;

                public float Supply(int index)
        {
            float cap = CapacityMm(index);
            if (cap <= 0.01f) return 1f;
            return Mathf.InverseLerp(WiltingFraction, FullSupplyFraction, HeldMm(index) / cap);
        }

                public float AddWater(int index, float mm)
        {
            float cap = CapacityMm(index);
            if (cap <= 0f || mm <= 0f) return 0f;
            CompRefuelable tank = TankAt(index);
            if (tank != null)
            {
                float roomUnits = tank.Props.fuelCapacity - tank.Fuel;
                float units = Mathf.Min(roomUnits, mm / WorkGiver_WaterPlants.MmPerUnit);
                if (units <= 0f) return 0f;
                tank.Refuel(units);
                return units * WorkGiver_WaterPlants.MmPerUnit;
            }
            float room = cap - soil[index];
            float add = Mathf.Min(room, mm);
            if (add <= 0f) return 0f;
            soil[index] += add;
            return add;
        }

        public void ClearPlantRates(int index)
        {
            if (dayO2PercentPerTick == null || (uint)index >= (uint)dayO2PercentPerTick.Length) return;
            dayO2PercentPerTick[index] = 0f;
            respO2PercentPerTick[index] = 0f;
            dayWaterKgPerTick[index] = 0f;
        }

                public List<IntVec3> DryPlantCells()
        {
            int now = Find.TickManager.TicksGame;
            if (now - dryCellsTick < SliceIntervalTicks) return dryCells;
            dryCellsTick = now;
            dryCells.Clear();
            if (!Active || soil == null) return dryCells;
            List<Zone> zones = map.zoneManager.AllZones;
            for (int z = 0; z < zones.Count; z++)
            {
                if (!(zones[z] is Zone_Growing zone) || !WateringToggle.Allowed(zone)) continue;
                List<IntVec3> cells = zone.Cells;
                for (int k = 0; k < cells.Count; k++) TryAddDry(cells[k]);
            }
            return dryCells;
        }

        private void TryAddDry(IntVec3 c)
        {
            int i = map.cellIndices.CellToIndex(c);
            float cap = capacity[i];
            if (cap <= 0f || soil[i] >= WateringThresholdFraction * cap || TankAt(i) != null) return;
            Plant plant = c.GetPlant(map);
            if (plant == null || plant.Destroyed || plant.Growth <= 0f) return;
            dryCells.Add(c);
        }

        public override void MapComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if ((now + map.uniqueID) % FluxIntervalTicks != 0) return;
            if (!Active) return;
            EnsureArrays();
            if (!initialized) InitializeAll();

            if ((now + map.uniqueID) % SliceIntervalTicks == 0) UpdateSlice();
            ApplyFluxes(now);
        }

        private void InitializeAll()
        {
            initialized = true;
            int n = Cells;
            for (int i = 0; i < n; i++) waterTerrain[i] = IsWaterTerrain(map.terrainGrid.TerrainAt(i)) ? (byte)1 : (byte)0;
            float rain = map.TileInfo != null ? map.TileInfo.rainfall : 1000f;
            float start = 0.4f + 0.5f * Mathf.Clamp01(rain / 2000f);
            for (int i = 0; i < n; i++)
            {
                capacity[i] = ComputeCapacity(i);
                soil[i] = capacity[i] * start;
            }
        }

                public void Notify_TerrainChanged(IntVec3 c)
        {
            if (waterTerrain == null || !c.InBounds(map)) return;
            int i = map.cellIndices.CellToIndex(c);
            waterTerrain[i] = IsWaterTerrain(map.terrainGrid.TerrainAt(i)) ? (byte)1 : (byte)0;
        }

        private static bool IsWaterTerrain(TerrainDef t) => t != null && t.IsWater;

        private float ComputeCapacity(int i)
        {
            Building edifice = map.edificeGrid[i];
            if (edifice != null && edifice.def.building != null && edifice.def.building.SupportsPlants) return RootZoneMm;
            TerrainDef t = map.terrainGrid.TerrainAt(i);
            if (t == null || t.IsWater) return 0f;
            AtmosphereTerrainExtension ext = t.GetModExtension<AtmosphereTerrainExtension>();
            if (ext != null && ext.soilWaterCapacityMm >= 0f) return ext.soilWaterCapacityMm;
            return RootZoneMm * Mathf.Max(0f, t.fertility);
        }

        private static bool AlwaysWet(TerrainDef t)
        {
            if (t == null) return false;
            AtmosphereTerrainExtension ext = t.GetModExtension<AtmosphereTerrainExtension>();
            if (ext != null && ext.alwaysWetSoil >= 0) return ext.alwaysWetSoil > 0;
            string n = t.defName;
            return n.Contains("Marsh") || n.Contains("Mud");
        }

        private bool NearWater(IntVec3 c)
        {
            int w = map.Size.x, h = map.Size.z;
            for (int dz = -WaterTableRadius; dz <= WaterTableRadius; dz++)
            {
                int z = c.z + dz;
                if (z < 0 || z >= h) continue;
                for (int dx = -WaterTableRadius; dx <= WaterTableRadius; dx++)
                {
                    int x = c.x + dx;
                    if (x < 0 || x >= w) continue;
                    if (waterTerrain[z * w + x] != 0) return true;
                }
            }
            return false;
        }

                private void UpdateSlice()
        {
            int n = Cells;
            float dtTicks = SliceIntervalTicks * SliceCount;
            float rainMm = GlobalMapWeather.RainMmPerHour(map) * dtTicks / GenDate.TicksPerHour;
            float evapMm = BareSoilEvaporationMmPerDay * dtTicks / GenDate.TicksPerDay;
            CellIndices indices = map.cellIndices;
            RoofGrid roofs = map.roofGrid;
            if (pumpCoverDirty) RebuildPumpCover();
            short[] cover = pumps.Count > 0 ? pumpCover : null;
            for (int i = slice; i < n; i += SliceCount)
            {
                float cap = ComputeCapacity(i);
                capacity[i] = cap;
                if (cap <= 0f) { soil[i] = 0f; continue; }
                float held = soil[i];
                bool roofed = roofs.Roofed(i);
                if (!roofed) held += rainMm;
                if (dayWaterKgPerTick[i] <= 0f && held > 0f) held -= Mathf.Min(held, evapMm);
                IntVec3 c = indices.IndexToCell(i);
                int owner = cover != null ? cover[i] : 0;
                if (owner > 0)
                {

                    CompMoisturePumpWater pump = pumps[owner - 1];
                    float floor = pump.Props.soilFloorFraction * cap;
                    if (held > floor)
                    {
                        float drained = (held - floor) * (1f - Mathf.Exp(-dtTicks / (Mathf.Max(0.01f, pump.Props.drainDays) * GenDate.TicksPerDay)));
                        held -= drained;
                        pump.Credit(drained);
                    }
                }
                else if (AlwaysWet(map.terrainGrid.TerrainAt(i))) held = cap;
                else if (held < WaterTableFraction * cap && NearWater(c)) held = WaterTableFraction * cap;
                soil[i] = Mathf.Clamp(held, 0f, cap);
            }
            slice = (slice + 1) % SliceCount;
            atmosphere?.SetSoilOverlayDirty();
        }

        private static bool IsDay(Map map)
        {
            float d = GenLocalDate.DayPercent(map);
            return d >= 0.25f && d <= 0.8f;
        }

        private void ApplyFluxes(int now)
        {
            if (lastFluxTick < 0) { lastFluxTick = now; lastBreathTick = now; return; }
            int dt = now - lastFluxTick;
            if (dt <= 0) return;
            lastFluxTick = now;
            bool day = IsDay(map);
            float latent = atmosphere.LatentHeatPerVaporUnit;
            touched.Clear();
            int n = Cells;
            for (int i = 0; i < n; i++)
            {
                float resp = respO2PercentPerTick[i];
                float dayO2 = dayO2PercentPerTick[i];
                float water = dayWaterKgPerTick[i];
                if (resp == 0f && dayO2 == 0f && water == 0f) continue;
                float o2 = resp * dt;
                float vapor = 0f;
                if (day)
                {
                    o2 += dayO2 * dt;
                    float kg = water * dt;
                    if (capacity[i] > 0f)
                    {
                        CompRefuelable tank = TankAt(i);
                        if (tank != null)
                        {

                            float units = Mathf.Min(tank.Fuel, kg / WorkGiver_WaterPlants.MmPerUnit);
                            if (units > 0f) tank.ConsumeFuel(units);
                            kg = units * WorkGiver_WaterPlants.MmPerUnit;
                        }
                        else
                        {
                            if (kg > soil[i]) kg = soil[i];
                            soil[i] -= kg;
                        }
                    }
                    vapor = kg * vaporHpaPerKg[i];
                }
                if (o2 == 0f && vapor == 0f) continue;
                if (batchO2[i] == 0f && batchVapor[i] == 0f) touched.Add(i);
                batchO2[i] += o2;
                batchVapor[i] += vapor;
                batchTemp[i] -= vapor * latent;
            }

            int breathDt = now - lastBreathTick;
            if (breathDt >= BreathIntervalTicks)
            {
                lastBreathTick = now;
                AddBreathing(breathDt);
            }

            if (touched.Count > 0) atmosphere.EnqueuePlantFluxBatch(touched, batchO2, batchVapor, batchTemp);
        }

                private void AddBreathing(int dt)
        {
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            CellIndices indices = map.cellIndices;
            for (int p = 0; p < pawns.Count; p++)
            {
                Pawn pawn = pawns[p];
                if (pawn.Dead || pawn.RaceProps == null || !pawn.RaceProps.IsFlesh) continue;
                if (pawn.IsMutant && pawn.mutant?.Def != null && !pawn.mutant.Def.breathesAir) continue;
                if (BreathingGear.SupplyingNow(pawn)) continue;
                int i = indices.CellToIndex(pawn.Position);
                if (!PlantGasExchange.TryCellAir(map, atmosphere, i, out float celsius, out float hpa, out _, out _)) continue;
                float metabolism = PlantGasExchange.Metabolism(pawn);
                float mix = map.roofGrid.Roofed(i) ? 1f : OutdoorMixingFactor;
                float m3 = BreathingGear.HumanOxygenM3PerHour * metabolism * dt / GenDate.TicksPerHour;
                float o2 = -PlantGasExchange.PercentPerM3(hpa) * m3 * mix;
                float vapor = BreathWaterKgPerDay * metabolism * dt / GenDate.TicksPerDay * WaterMath.HpaCellPerKg(celsius) * mix;
                if (batchO2[i] == 0f && batchVapor[i] == 0f) touched.Add(i);
                batchO2[i] += o2;
                batchVapor[i] += vapor;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref initialized, "aoSoilInitialized", false);
            if (Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.Saving) EnsureArrays();
            if (initialized && soil != null)
            {
                MapExposeUtility.ExposeUshort(map,
                    c => (ushort)Mathf.Clamp(Mathf.RoundToInt(soil[map.cellIndices.CellToIndex(c)] * 100f), 0, ushort.MaxValue),
                    (c, v) => soil[map.cellIndices.CellToIndex(c)] = v / 100f,
                    "aoSoilWater");
            }
            if (Scribe.mode == LoadSaveMode.PostLoadInit && initialized && soil != null)
            {
                int n = Cells;
                for (int i = 0; i < n; i++)
                {
                    waterTerrain[i] = IsWaterTerrain(map.terrainGrid.TerrainAt(i)) ? (byte)1 : (byte)0;
                    capacity[i] = ComputeCapacity(i);
                }
            }
        }
    }
}
