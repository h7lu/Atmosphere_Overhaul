using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.Simulation.Patches;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        internal sealed class WindPassableLoad
    {
        private const float TicksPerGameHour = 2500f;
        private const float StandardAirKelvin = 288.15f;
        private const float StandardDensity = 1.225f;
        private const float Gravity = 9.81f;

        private const int MaxElapsedTicks = 2500;
        private const int MessageCooldownTicks = 60000;
        private const int PlantListIntervalTicks = 2500;
        private const int MaxSampleCellsPerMember = 16;

        private const byte KindBuilding = 0;
        private const byte KindMinifiable = 1;
        private const byte KindTree = 2;
        private const byte KindCrop = 3;
        private const byte KindWild = 4;

        private const byte ActionNone = 0;
        private const byte ActionDamage = 1;
        private const byte ActionBlowOver = 2;
        private const byte ActionSalvage = 3;
        private const byte ActionUproot = 4;
        private const byte ActionSnap = 5;

                private sealed class MemberSet
        {
            public int Count;
            public Thing[] Things = new Thing[0];
            public byte[] Kinds = new byte[0];
            public float[] MaxHitPoints = new float[0];
            public float[] Exposure = new float[0];
            public float[] MoveBase = new float[0];
            public CompSingleFieldFan[] Fans = new CompSingleFieldFan[0];
            public CompPairedJet[] Jets = new CompPairedJet[0];
            public float[] LastLoad = new float[0];
            public float[] LastBreakSpeed = new float[0];
            public float[] LastMoveSpeed = new float[0];
            public float[] LastRiskPerHour = new float[0];
            public byte[] PendingAction = new byte[0];
            public float[] PendingAmount = new float[0];
            public float[] PendingDirX = new float[0];
            public float[] PendingDirZ = new float[0];
            public float[] PendingSpeed = new float[0];
            public float[] CachedHp = new float[0];
            public float[] CachedExposure = new float[0];
            public int[] Block = new int[0];
            public int[] RectMinX = new int[0], RectMinZ = new int[0], RectMaxX = new int[0], RectMaxZ = new int[0];
            public float[] MaxWidth = new float[0];
            public int[] ByCell;
            public int Cursor;
            public int RefreshCursor;

            public void Reset(int mapSize, int needed)
            {
                if (ByCell == null || ByCell.Length != mapSize) ByCell = new int[mapSize];
                for (int i = 0; i < ByCell.Length; i++) ByCell[i] = -1;
                Count = 0;
                if (Things.Length >= needed) return;
                int capacity = Mathf.Max(needed, Things.Length + Things.Length / 2, 128);
                Array.Resize(ref Things, capacity);
                Array.Resize(ref Kinds, capacity);
                Array.Resize(ref MaxHitPoints, capacity);
                Array.Resize(ref Exposure, capacity);
                Array.Resize(ref MoveBase, capacity);
                Array.Resize(ref Fans, capacity);
                Array.Resize(ref Jets, capacity);
                Array.Resize(ref LastLoad, capacity);
                Array.Resize(ref LastBreakSpeed, capacity);
                Array.Resize(ref LastMoveSpeed, capacity);
                Array.Resize(ref LastRiskPerHour, capacity);
                Array.Resize(ref PendingAction, capacity);
                Array.Resize(ref PendingAmount, capacity);
                Array.Resize(ref PendingDirX, capacity);
                Array.Resize(ref PendingDirZ, capacity);
                Array.Resize(ref PendingSpeed, capacity);
                Array.Resize(ref CachedHp, capacity);
                Array.Resize(ref CachedExposure, capacity);
                Array.Resize(ref Block, capacity);
                Array.Resize(ref RectMinX, capacity);
                Array.Resize(ref RectMinZ, capacity);
                Array.Resize(ref RectMaxX, capacity);
                Array.Resize(ref RectMaxZ, capacity);
                Array.Resize(ref MaxWidth, capacity);
            }

            public void ClearReadout()
            {
                for (int m = 0; m < Count; m++) LastLoad[m] = 0f;
            }

            public int Add(Thing thing, byte kind, float exposure, float moveBase, float effectiveExposure, int mapWidth)
            {
                int m = Count++;
                CellRect rect = thing.OccupiedRect();
                RectMinX[m] = rect.minX;
                RectMinZ[m] = rect.minZ;
                RectMaxX[m] = rect.maxX;
                RectMaxZ[m] = rect.maxZ;
                MaxWidth[m] = Mathf.Max(1, Mathf.Max(rect.Width, rect.Height));
                Block[m] = WindLoadField.BlockIndex(Mathf.Max(0, thing.Position.x), Mathf.Max(0, thing.Position.z), mapWidth);
                CachedHp[m] = thing.HitPoints;
                CachedExposure[m] = effectiveExposure;
                Things[m] = thing;
                Kinds[m] = kind;
                MaxHitPoints[m] = Mathf.Max(1f, thing.MaxHitPoints);
                Exposure[m] = exposure;
                MoveBase[m] = moveBase;
                Fans[m] = thing is ThingWithComps twc ? twc.GetComp<CompSingleFieldFan>() : null;
                Jets[m] = thing is ThingWithComps twc2 ? twc2.GetComp<CompPairedJet>() : null;
                LastLoad[m] = 0f;
                LastBreakSpeed[m] = 0f;
                LastMoveSpeed[m] = 0f;
                LastRiskPerHour[m] = 0f;
                PendingAction[m] = ActionNone;
                return m;
            }
        }

        private static readonly Dictionary<ThingDef, float> MassByDef = new Dictionary<ThingDef, float>();

                internal float LoadAt(int cell, int tick, int interval)
        {
            bool fresh = lastEvaluatedTick >= 0 && tick - lastEvaluatedTick <= 2 * Mathf.Max(1, interval);
            float load = SetLoad(buildings, cell, fresh, -1f);
            load = SetLoad(plants, cell, fresh, load);
            return SetLoad(wild, cell, fresh, load);
        }

        private static float SetLoad(MemberSet set, int cell, bool fresh, float load)
        {
            if (set.ByCell == null || (uint)cell >= (uint)set.ByCell.Length) return load;
            int m = set.ByCell[cell];
            if (m < 0 || m >= set.LastLoad.Length) return load;
            return Mathf.Max(load, fresh ? Mathf.Clamp01(set.LastLoad[m]) : 0f);
        }

        internal float RiskAt(int cell, int tick, int interval)
        {
            bool fresh = lastEvaluatedTick >= 0 && tick - lastEvaluatedTick <= 2 * Mathf.Max(1, interval);
            float risk = SetRisk(buildings, cell, fresh, -1f);
            risk = SetRisk(plants, cell, fresh, risk);
            return SetRisk(wild, cell, fresh, risk);
        }

        private static float SetRisk(MemberSet set, int cell, bool fresh, float risk)
        {
            if (set.ByCell == null || (uint)cell >= (uint)set.ByCell.Length) return risk;
            int m = set.ByCell[cell];
            if (m < 0 || m >= set.LastRiskPerHour.Length) return risk;
            return Mathf.Max(risk, fresh ? Mathf.Clamp01(set.LastRiskPerHour[m]) : 0f);
        }

        private readonly MemberSet buildings = new MemberSet();
        private readonly MemberSet plants = new MemberSet();
        private readonly MemberSet wild = new MemberSet();
        private int width;
        private int height;
        private int lastCheckTick = -1;
        private int lastEvaluatedTick = -1;
        private int lastPlantListTick = -1;
        private bool stormLastCheck;
        private int lastFurnitureMessageTick = -MessageCooldownTicks;
        private int lastTreeMessageTick = -MessageCooldownTicks;
        private int lastCropMessageTick = -MessageCooldownTicks;

                public void RebuildBuildings(Map map, LocalAtmosphereEngine engine, LocalAtmosphereSettings settings)
        {
            width = engine.Width;
            height = engine.Height;
            List<Thing> all = map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial);
            buildings.Reset(engine.Size, all.Count);
            float minFill = Mathf.Max(0.001f, settings.WindDamageMinFillPercent);
            float moveScale = Gravity * Mathf.Max(0f, settings.WindDamageFriction)
                / (0.5f * StandardDensity * Mathf.Max(0.01f, settings.WindDamageDragCoefficient));
            float[] obstacle = engine.ObstacleMask;
            for (int i = 0; i < all.Count; i++)
            {
                Building b = all[i] as Building;
                if (b == null || !b.Spawned) continue;
                ThingDef def = b.def;
                float fill = BuildingAtmosphereExtension.AirFill(def);
                if (!def.useHitPoints || fill < minFill || def.IsFrame || def.IsBlueprint) continue;

                bool openDoor = false;
                if (b is Building_Door door)
                {
                    if (!door.Open || settings.WindDamageOpenDoorFill <= 0f) continue;
                    openDoor = true;
                    fill = Mathf.Min(fill, settings.WindDamageOpenDoorFill);
                }

                if (def.HasComp(typeof(AtmosphereOverhaul.Buildings.CompAirVent))) continue;

                if (def.HasComp(typeof(CompPowerPlantWind))) continue;
                int index = map.cellIndices.CellToIndex(b.Position);
                if (!openDoor && ((uint)index >= (uint)obstacle.Length || obstacle[index] <= 0f)) continue;
                bool minifiable = def.Minifiable && !def.holdsRoof;
                float moveBase = 0f;
                if (minifiable)
                {
                    if (!MassByDef.TryGetValue(def, out float mass))
                    {
                        mass = b.GetStatValue(StatDefOf.Mass);
                        MassByDef[def] = mass;
                    }
                    moveBase = mass > 0f ? mass * AnchorFactor(def, settings) * moveScale : 0f;
                }
                int m = buildings.Add(b, minifiable ? KindMinifiable : KindBuilding, fill, moveBase, fill, width);
                CellRect occupied = b.OccupiedRect();
                for (int z = occupied.minZ; z <= occupied.maxZ; z++)
                    for (int x = occupied.minX; x <= occupied.maxX; x++)
                        if (x >= 0 && z >= 0 && x < width && z < height) buildings.ByCell[z * width + x] = m;
            }
        }

        private void RebuildPlants(Map map, LocalAtmosphereEngine engine, LocalAtmosphereSettings settings, int currentTick)
        {
            float plantFactor = Mathf.Max(0f, settings.WindDamagePlantExposureFactor);
            float wildExposure = Mathf.Max(0f, settings.WindDamageWildPlantExposure);
            lastPlantListTick = currentTick;
            List<Thing> all = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);
            int wildCount = 0;
            for (int i = 0; i < all.Count; i++)
            {
                Plant p = all[i] as Plant;
                if (p != null && p.def.plant != null && !p.def.plant.IsTree && !IsCultivated(p, map)) wildCount++;
            }
            plants.Reset(engine.Size, all.Count - wildCount);
            wild.Reset(engine.Size, wildCount);
            for (int i = 0; i < all.Count; i++)
            {
                Plant p = all[i] as Plant;
                if (p == null || !p.Spawned || !p.def.useHitPoints || p.def.plant == null) continue;
                int cell = map.cellIndices.CellToIndex(p.Position);
                if (p.def.plant.IsTree || IsCultivated(p, map))
                {
                    float exposure = p.def.plant.topWindExposure;
                    if (exposure <= 0f) continue;
                    plants.ByCell[cell] = plants.Add(p, p.def.plant.IsTree ? KindTree : KindCrop, exposure, 0f,
                        exposure * p.Growth * plantFactor, width);
                }
                else
                {

                    wild.ByCell[cell] = wild.Add(p, KindWild, 1f, 0f, p.Growth * wildExposure, width);
                }
            }
        }

        private static bool IsCultivated(Plant p, Map map)
        {
            if (!p.def.plant.Sowable) return false;
            if (map.zoneManager.ZoneAt(p.Position) is Zone_Growing) return true;
            Building edifice = p.Position.GetEdifice(map);
            return edifice != null && edifice.def.building != null && edifice.def.building.SupportsPlants;
        }

        private static float AnchorFactor(ThingDef def, LocalAtmosphereSettings settings)
        {
            TerrainAffordanceDef affordance = def.terrainAffordanceNeeded;
            if (affordance == TerrainAffordanceDefOf.Heavy) return Mathf.Max(0f, settings.WindDamageAnchorHeavy);
            if (affordance == TerrainAffordanceDefOf.Medium) return Mathf.Max(0f, settings.WindDamageAnchorMedium);
            return Mathf.Max(0f, settings.WindDamageAnchorLight);
        }

        public void Tick(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            WindLoadField field, LocalAtmosphereSettings settings, int currentTick)
        {
            if (settings.WindDamageEnabled <= 0f || settings.WindDamagePassablesEnabled <= 0f || engine == null) return;
            int interval = Mathf.Max(1, settings.WindDamageCheckIntervalTicks);
            if (lastCheckTick >= 0 && currentTick - lastCheckTick < interval) return;
            int elapsed = lastCheckTick >= 0 ? currentTick - lastCheckTick : interval;
            lastCheckTick = currentTick;
            if (elapsed <= 0) return;
            if (elapsed > MaxElapsedTicks) elapsed = MaxElapsedTicks;
            float hours = elapsed / TicksPerGameHour;
            width = engine.Width;
            height = engine.Height;

            if (lastPlantListTick < 0 || (stormLastCheck && currentTick - lastPlantListTick >= PlantListIntervalTicks))
                RebuildPlants(map, engine, settings, currentTick);

            field.EnsureBuilt(engine, patches, currentTick);
            float pressureRatio = SurfacePressureRatio(map);
            bool vacuumMap = ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum;
            float gust = Mathf.Max(0f, settings.WindDamageGustFactor);
            float stormSpeed = Mathf.Max(0f, settings.WindDamagePlantListStormSpeed);
            bool storm = field.MapMaxSq * gust * gust >= stormSpeed * stormSpeed;
            Evaluate(buildings, map, engine, patches, field, settings, currentTick, hours, pressureRatio, vacuumMap);
            Evaluate(plants, map, engine, patches, field, settings, currentTick, hours, pressureRatio, vacuumMap);

            bool wildEvaluated = stormLastCheck || storm;
            if (wildEvaluated)
                Evaluate(wild, map, engine, patches, field, settings, currentTick, hours, pressureRatio, vacuumMap);
            stormLastCheck = storm;
            lastEvaluatedTick = currentTick;

            int budget = Mathf.Max(1, settings.WindDamageMaxEventsPerCheck);
            bool furnitureHit = false, treeHit = false, cropHit = false;
            Apply(buildings, map, settings, ref budget, ref furnitureHit, ref treeHit, ref cropHit);
            Apply(plants, map, settings, ref budget, ref furnitureHit, ref treeHit, ref cropHit);
            if (wildEvaluated)
            {
                int wildBudget = Mathf.Max(1, settings.WindDamageMaxWildEventsPerCheck);
                bool ignored = false;
                Apply(wild, map, settings, ref wildBudget, ref ignored, ref ignored, ref ignored);
            }
            else
            {
                wild.ClearReadout();
            }

            if (furnitureHit && currentTick - lastFurnitureMessageTick >= MessageCooldownTicks)
            {
                lastFurnitureMessageTick = currentTick;
                Messages.Message("AO_WindDamage_Furniture".Translate(), MessageTypeDefOf.NegativeEvent, false);
            }
            if (treeHit && currentTick - lastTreeMessageTick >= MessageCooldownTicks)
            {
                lastTreeMessageTick = currentTick;
                Messages.Message("AO_WindDamage_Trees".Translate(), MessageTypeDefOf.NegativeEvent, false);
            }
            if (cropHit && currentTick - lastCropMessageTick >= MessageCooldownTicks)
            {
                lastCropMessageTick = currentTick;
                Messages.Message("AO_WindDamage_Crops".Translate(), MessageTypeDefOf.NegativeEvent, false);
            }
        }

        private void Evaluate(MemberSet set, Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            WindLoadField field, LocalAtmosphereSettings s, int tick, float hours, float pressureRatio, bool vacuumMap)
        {
            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            float[] obstacle = engine.ObstacleMask;
            if (vx == null || vz == null || obstacle == null) return;

            float gust = Mathf.Max(0f, s.WindDamageGustFactor);

            float baseSpeed = Mathf.Max(0f, s.WindDamagePassableBaseSpeed) * WindTransport.ToleranceFactor * 1.5f;
            float perHp = Mathf.Max(0f, s.WindDamagePassableSpeedPerHitPoint) * WindTransport.ToleranceFactor * 1.5f;
            float rate = Mathf.Max(0f, s.WindDamageRatePerHour);
            float chunkMin = Mathf.Clamp01(s.WindDamageChunkMin);
            float chunkMax = Mathf.Clamp(s.WindDamageChunkMax, chunkMin, 1f);
            float meanChunk = Mathf.Max(0.01f, 0.5f * (chunkMin + chunkMax));
            float uprootChance = Mathf.Clamp01(s.WindDamageUprootChance
                * (map.weatherManager != null && map.weatherManager.RainRate > 0.1f ? Mathf.Max(0f, s.WindDamageUprootRainMultiplier) : 1f));
            int seed = map.uniqueID;
            float plantExposure = Mathf.Max(0f, s.WindDamagePlantExposureFactor);
            float wildExposure = Mathf.Max(0f, s.WindDamageWildPlantExposure);
            float gustSq = gust * gust;
            float gustLoad = Mathf.Max(1.01f, s.WindDamageGustLoad);
            float densityMax = Mathf.Min(2f, AtmosphereMapComponent.MaxPressureRatio(map) * StandardAirKelvin / 150f);
            float boundScale = gustSq * densityMax;

            RefreshSlice(set, plantExposure, wildExposure);
            bool furnitureWindOn = AtmosphereOverhaulSettings.FurnitureWindDamage;
            float furnitureScale = AtmosphereOverhaulSettings.FurnitureWindScale;

            for (int m = 0; m < set.Count; m++)
            {
                set.LastLoad[m] = 0f;
                set.LastRiskPerHour[m] = 0f;
                float cachedHp = set.CachedHp[m];
                float cachedExposure = set.CachedExposure[m];
                if (cachedHp < 0f || cachedExposure <= 0f) continue;
                byte kind = set.Kinds[m];
                if (!furnitureWindOn && (kind == KindBuilding || kind == KindMinifiable)) continue;

                float bound = field.BoundAt(set.Block[m]) * boundScale;
                float cachedRating = Mathf.Max(0.1f, baseSpeed + perHp * cachedHp);
                float fs = kind == KindBuilding || kind == KindMinifiable ? furnitureScale : 1f;
                bool canBreak = cachedExposure * fs * bound > cachedRating * cachedRating;
                bool canMove = kind == KindMinifiable && set.MoveBase[m] > 0f
                    && bound * cachedExposure * fs * set.MaxWidth[m] > set.MoveBase[m];
                if (!canBreak && !canMove) continue;

                Thing thing = set.Things[m];
                if (thing == null || thing.Destroyed || !thing.Spawned)
                {
                    set.CachedHp[m] = -1f;
                    continue;
                }
                if ((set.Jets[m] != null && set.Jets[m].IsRunning) || (set.Fans[m] != null && set.Fans[m].IsRunning)) continue;
                if (AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, thing.Position)) continue;
                if (kind == KindBuilding && thing is Building_Door closedDoor && !closedDoor.Open) { set.CachedHp[m] = -1f; continue; }

                float exposure = set.Exposure[m];
                if (kind == KindTree || kind == KindCrop) exposure *= ((Plant)thing).Growth * plantExposure;
                else if (kind == KindWild) exposure = ((Plant)thing).Growth * wildExposure;
                float hp = thing.HitPoints;
                set.CachedHp[m] = hp;
                set.CachedExposure[m] = exposure;
                if (exposure <= 0f) continue;
                exposure *= fs;

                float rating = Mathf.Max(0.1f, baseSpeed + perHp * hp)
                    * Mathf.Max(0.01f, BuildingAtmosphereExtension.For(thing.def).windToleranceFactor);
                float ratingSq = rating * rating;

                float rejectSq = (kind == KindTree || kind == KindCrop || kind == KindWild)
                    ? ratingSq / Mathf.Max(1e-6f, exposure * boundScale) : 0f;

                float bestSpeedSq = 0f, dirX = 0f, dirZ = 0f;
                int bestCell = -1;
                int sampled = 0;
                for (int cz = set.RectMinZ[m]; cz <= set.RectMaxZ[m] && sampled < MaxSampleCellsPerMember; cz++)
                for (int cx = set.RectMinX[m]; cx <= set.RectMaxX[m] && sampled < MaxSampleCellsPerMember; cx++)
                {
                    sampled++;
                    if (cx < 0 || cz < 0 || cx >= width || cz >= height) continue;
                    int idx = cz * width + cx;
                    if (obstacle[idx] <= 0f) continue;
                    float ux = vx[idx], uz = vz[idx];
                    patches.TryBlendVelocity(idx, ref ux, ref uz);
                    float speedSq = ux * ux + uz * uz;
                    if (speedSq < 1e-4f || speedSq < rejectSq || speedSq <= bestSpeedSq) continue;
                    bestSpeedSq = speedSq;
                    bestCell = idx;
                    float inv = 1f / Mathf.Sqrt(speedSq);
                    dirX = ux * inv;
                    dirZ = uz * inv;
                }
                if (bestCell < 0) continue;

                float kelvin = engine.TryGetTemperatureSnapshot(bestCell, out float celsius) ? celsius + 273.15f : StandardAirKelvin;

                float airPressure = VacuumEnvironment.LocalPressureRatio(engine, bestCell);
                float density = Mathf.Clamp(airPressure * StandardAirKelvin / Mathf.Max(150f, kelvin), 0f, 2f);
                float bestSpeed = Mathf.Sqrt(bestSpeedSq) * gust;
                float bestQ = density * bestSpeed * bestSpeed;
                if (bestQ <= 0f) continue;

                float breakLoad = exposure * bestQ / ratingSq;
                set.LastBreakSpeed[m] = rating / Mathf.Sqrt(Mathf.Max(1e-6f, exposure * density));

                float moveLoad = 0f;
                set.LastMoveSpeed[m] = 0f;
                if (kind == KindMinifiable && set.MoveBase[m] > 0f)
                {
                    IntVec2 size = thing.RotatedSize;
                    float facingWidth = Mathf.Abs(dirX) >= Mathf.Abs(dirZ) ? size.z : size.x;
                    float moveSq = set.MoveBase[m] / Mathf.Max(1e-4f, exposure * Mathf.Max(1f, facingWidth));
                    moveLoad = bestQ / moveSq;
                    set.LastMoveSpeed[m] = Mathf.Sqrt(moveSq / Mathf.Max(1e-6f, density));
                }

                set.LastLoad[m] = Mathf.Max(breakLoad, moveLoad);
                float breakHazard = breakLoad > 1f ? rate * (breakLoad - 1f) / meanChunk : 0f;
                float moveHazard = moveLoad > 1f ? rate * (moveLoad - 1f) / meanChunk : 0f;
                set.LastRiskPerHour[m] = 1f - Mathf.Exp(-(breakHazard + moveHazard));
                if (breakHazard <= 0f && moveHazard <= 0f) continue;

                int cell = thing.Position.z * width + thing.Position.x;
                byte action = ActionNone;
                float amount = 0f;
                if (moveHazard > 0f && (moveLoad >= gustLoad || WindStructuralLoad.Hash01(seed, cell, tick, 0x3C6EF372u) < 1f - Mathf.Exp(-moveHazard * hours)))
                {
                    action = ActionBlowOver;
                    float tumble = Mathf.Lerp(Mathf.Clamp01(s.WindDamageTumbleDamageMin),
                        Mathf.Clamp01(s.WindDamageTumbleDamageMax), WindStructuralLoad.Hash01(seed, cell, tick, 0x1B873593u));
                    amount = tumble * set.MaxHitPoints[m];
                }
                else if (breakHazard > 0f && (breakLoad >= gustLoad || WindStructuralLoad.Hash01(seed, cell, tick, 0x51ED27u) < 1f - Mathf.Exp(-breakHazard * hours)))
                {
                    amount = Mathf.Lerp(chunkMin, chunkMax, WindStructuralLoad.Hash01(seed, cell, tick, 0xA3C59Bu)) * set.MaxHitPoints[m];
                    if (breakLoad >= gustLoad) amount = Mathf.Max(amount, hp);
                    action = ActionDamage;
                    if (amount >= hp)
                    {
                        float roll = WindStructuralLoad.Hash01(seed, cell, tick, 0x7F4A7C15u);
                        if (kind == KindMinifiable && roll < Mathf.Clamp01(s.WindDamageSalvageChance)) action = ActionSalvage;
                        else if (kind == KindTree) action = thing.def.Minifiable && roll < uprootChance ? ActionUproot : ActionSnap;
                    }
                }
                if (action == ActionNone) continue;
                set.PendingAction[m] = action;
                set.PendingAmount[m] = amount;
                set.PendingDirX[m] = dirX;
                set.PendingDirZ[m] = dirZ;
                set.PendingSpeed[m] = bestSpeed;
            }
        }

                private static void RefreshSlice(MemberSet set, float plantExposure, float wildExposure)
        {
            if (set.Count == 0) return;
            int per = (set.Count + WindStructuralLoad.RefreshSlices - 1) / WindStructuralLoad.RefreshSlices;
            int start = set.RefreshCursor;
            int end = Mathf.Min(set.Count, start + per);
            for (int m = start; m < end; m++)
            {
                if (set.CachedHp[m] < 0f) continue;
                Thing thing = set.Things[m];
                if (thing == null || thing.Destroyed || !thing.Spawned)
                {
                    set.CachedHp[m] = -1f;
                    continue;
                }
                set.CachedHp[m] = thing.HitPoints;
                byte kind = set.Kinds[m];
                if (kind == KindTree || kind == KindCrop) set.CachedExposure[m] = set.Exposure[m] * ((Plant)thing).Growth * plantExposure;
                else if (kind == KindWild) set.CachedExposure[m] = ((Plant)thing).Growth * wildExposure;
            }
            set.RefreshCursor = end >= set.Count ? 0 : end;
        }

        private void Apply(MemberSet set, Map map, LocalAtmosphereSettings s, ref int budget,
            ref bool furnitureHit, ref bool treeHit, ref bool cropHit)
        {
            DamageDef damageDef = WindStructuralLoad.WindLoadDamageDef;
            int count = set.Count;
            for (int n = 0; n < count && budget > 0; n++)
            {
                int m = (set.Cursor + n) % count;
                byte action = set.PendingAction[m];
                if (action == ActionNone) continue;
                set.PendingAction[m] = ActionNone;
                Thing thing = set.Things[m];
                if (thing == null || thing.Destroyed || !thing.Spawned || damageDef == null) continue;
                budget--;
                IntVec3 position = thing.Position;
                byte kind = set.Kinds[m];
                bool home = map.areaManager.Home[position];
                switch (action)
                {
                    case ActionBlowOver:
                    case ActionSalvage:
                        if (!(thing is Building building) || !CanMinify(building))
                        {
                            ApplyDamage(map, thing, damageDef, set.PendingAmount[m], s);
                            break;
                        }
                        int hp = action == ActionSalvage
                            ? Mathf.Max(1, Mathf.RoundToInt(set.MaxHitPoints[m] * Mathf.Clamp01(s.WindDamageSalvageHitPointFraction)))
                            : Mathf.Max(1, thing.HitPoints - Mathf.RoundToInt(set.PendingAmount[m]));
                        thing.HitPoints = Mathf.Min(thing.HitPoints, hp);
                        MinifiedThing minified = building.MakeMinified();
                        if (minified != null) PlaceDownwind(map, minified, position, set.PendingDirX[m], set.PendingDirZ[m], set.PendingSpeed[m], s);
                        break;
                    case ActionUproot:
                        Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_WindDamage, map);
                        MinifiedThing tree = thing.MakeMinified();
                        if (tree != null) PlaceDownwind(map, tree, position, set.PendingDirX[m], set.PendingDirZ[m], set.PendingSpeed[m], s);
                        break;
                    case ActionSnap:
                        Plant plant = (Plant)thing;
                        ThingDef timberDef = plant.def.plant.harvestedThingDef;
                        int yield = timberDef != null ? plant.YieldNow() : 0;
                        plant.TakeDamage(new DamageInfo(damageDef, plant.HitPoints));
                        Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_WindDamage, map);
                        if (plant.Destroyed && yield > 0)
                            DropNear(map, timberDef, GenMath.RoundRandom(yield * Mathf.Max(0f, s.WindDamageFallenTimberFraction)), position);
                        break;
                    default:
                        ApplyDamage(map, thing, damageDef, set.PendingAmount[m], s);
                        break;
                }
                set.CachedHp[m] = thing.Destroyed || !thing.Spawned ? -1f : thing.HitPoints;
                if (kind == KindMinifiable || kind == KindBuilding) { if (thing.Faction == Faction.OfPlayer) furnitureHit = true; }
                else if (kind == KindTree) { if (home) treeHit = true; }
                else if (map.zoneManager.ZoneAt(position) is Zone_Growing) cropHit = true;
            }
            if (count > 0) set.Cursor = (set.Cursor + 1) % count;
        }

        private static void ApplyDamage(Map map, Thing thing, DamageDef damageDef, float pending, LocalAtmosphereSettings s)
        {
            float amount = Mathf.Max(1f, Mathf.Floor(pending));
            bool refund = thing is Building && amount >= thing.HitPoints && !thing.def.leaveResourcesWhenKilled;
            List<ThingDefCountClass> costs = refund ? thing.CostListAdjusted() : null;
            IntVec3 position = thing.Position;
            ThingDef def = thing.def;
            thing.TakeDamage(new DamageInfo(damageDef, amount));
            Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_WindDamage, map);
            if (refund && thing.Destroyed) WindStructuralLoad.DropRefund(map, def, costs, position, s.WindDamageRefundFraction);
        }

        private static bool CanMinify(Building building)
        {
            if (!building.def.Minifiable || building.def.holdsRoof || !building.Spawned) return false;
            if (building.def.building != null && building.def.building.SupportsPlants) return false;
            if (building is IThingHolder holder)
            {
                ThingOwner held = holder.GetDirectlyHeldThings();
                if (held != null && held.Count > 0) return false;
            }
            return true;
        }

        private void PlaceDownwind(Map map, Thing item, IntVec3 origin, float dirX, float dirZ, float speed, LocalAtmosphereSettings s)
        {
            int cells = Mathf.Clamp(Mathf.RoundToInt(speed * Mathf.Max(0f, s.WindDamageCarryCellsPerSpeed)), 0, 3);
            IntVec3 target = new IntVec3(origin.x + Mathf.RoundToInt(dirX * cells), 0, origin.z + Mathf.RoundToInt(dirZ * cells));
            if (!target.InBounds(map)) target = origin;
            if (!GenPlace.TryPlaceThing(item, target, map, ThingPlaceMode.Near, out Thing placed)
                && !GenPlace.TryPlaceThing(item, origin, map, ThingPlaceMode.Near, out placed))
            {
                item.Destroy();
                return;
            }
            if (placed != null && placed.Spawned && !map.areaManager.Home[placed.Position])
                placed.SetForbidden(true, false);
        }

        private static void DropNear(Map map, ThingDef def, int count, IntVec3 position)
        {
            if (def == null || count <= 0) return;
            bool forbid = !map.areaManager.Home[position];
            while (count > 0)
            {
                Thing thing = ThingMaker.MakeThing(def);
                int stack = Mathf.Min(count, Mathf.Max(1, def.stackLimit));
                thing.stackCount = stack;
                count -= stack;
                if (GenPlace.TryPlaceThing(thing, position, map, ThingPlaceMode.Near, out Thing placed) && forbid && placed != null)
                    placed.SetForbidden(true, false);
            }
        }

        private float SurfacePressureRatio(Map map)
        {

            return AtmosphereMapComponent.AmbientPressureRatio(map);
        }
    }
}
