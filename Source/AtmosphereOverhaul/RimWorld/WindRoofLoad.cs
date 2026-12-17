using System;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.Simulation.Patches;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        internal sealed class WindRoofLoad
    {
        private const float StandardAirKelvin = 288.15f;
        private const float StandardDensity = 1.225f;
        private const float RoofSupportDistance = 6.9f;
        private const float TicksPerGameHour = 2500f;
        private const int MaxElapsedTicks = 2500;
        private const int MessageCooldownTicks = 60000;
        private const int MaxActiveEffects = 96;
        private const int AmbientStride = 4;

        private static readonly int[] DirX = { 1, -1, 0, 0 };
        private static readonly int[] DirZ = { 0, 0, 1, -1 };

        private struct ActiveEffect
        {
            public Effecter Effecter;
            public IntVec3 Cell;
            public int EndTick;
        }

        private struct Uplift
        {
            public float Value;
            public bool Crush;
            public float WindSpeed;
            public float DirX, DirZ;
        }

        private int count;
        private int[] cellIndex = new int[0];
        private float[] support = new float[0];

        private float[] windResist = new float[0];
        private int[] edgeSample = new int[0];
        private bool[] hasEdge = new bool[0];
        private bool[] isCorner = new bool[0];
        private int[] block = new int[0];
        private float[] pendingSpeed = new float[0];
        private float[] pendingDirX = new float[0];
        private float[] pendingDirZ = new float[0];
        private int[] pending = new int[0];
        private bool[] pendingCrush = new bool[0];
        private int pendingCount;

        private int[] memberByCell;
        private float[] distance;
        private int width;
        private int height;
        private int lastCheckTick = -1;
        private int lastMessageTick = -MessageCooldownTicks;

        private readonly ActiveEffect[] effects = new ActiveEffect[MaxActiveEffects];
        private readonly System.Collections.Generic.List<IntVec3> collapseCells = new System.Collections.Generic.List<IntVec3>();
        private int effectCount;

                public void Rebuild(Map map, LocalAtmosphereEngine engine, LocalAtmosphereSettings settings)
        {
            width = engine.Width;
            height = engine.Height;
            int size = engine.Size;
            if (memberByCell == null || memberByCell.Length != size)
            {
                memberByCell = new int[size];
                distance = new float[size];
                for (int i = 0; i < size; i++) memberByCell[i] = -1;
                count = 0;
            }
            for (int i = 0; i < count; i++) memberByCell[cellIndex[i]] = -1;
            count = 0;

            float[] roofMask = engine.RoofMask;
            float[] obstacle = engine.ObstacleMask;
            RoofGrid roofGrid = map.roofGrid;

            int newCount = 0;
            for (int i = 0; i < size; i++)
            {
                if (roofMask[i] > 0.5f && IsConstructed(roofGrid.RoofAt(i))) newCount++;
            }
            if (newCount == 0) return;
            EnsureCapacity(newCount);

            Building[] edifices = map.edificeGrid.InnerArray;
            const float far = 1e6f;
            for (int i = 0; i < size; i++)
            {
                Building b = edifices[i];
                distance[i] = b != null && b.def.holdsRoof ? 0f : far;
            }
            const float diagonal = 1.4142f;
            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = z * width + x;
                    float d = distance[i];
                    if (roofMask[i] <= 0.5f && d != 0f) continue;
                    if (x > 0 && distance[i - 1] + 1f < d) d = distance[i - 1] + 1f;
                    if (z > 0)
                    {
                        if (distance[i - width] + 1f < d) d = distance[i - width] + 1f;
                        if (x > 0 && distance[i - width - 1] + diagonal < d) d = distance[i - width - 1] + diagonal;
                        if (x < width - 1 && distance[i - width + 1] + diagonal < d) d = distance[i - width + 1] + diagonal;
                    }
                    distance[i] = d;
                }
            }
            for (int z = height - 1; z >= 0; z--)
            {
                for (int x = width - 1; x >= 0; x--)
                {
                    int i = z * width + x;
                    float d = distance[i];
                    if (roofMask[i] <= 0.5f && d != 0f) continue;
                    if (x < width - 1 && distance[i + 1] + 1f < d) d = distance[i + 1] + 1f;
                    if (z < height - 1)
                    {
                        if (distance[i + width] + 1f < d) d = distance[i + width] + 1f;
                        if (x < width - 1 && distance[i + width + 1] + diagonal < d) d = distance[i + width + 1] + diagonal;
                        if (x > 0 && distance[i + width - 1] + diagonal < d) d = distance[i + width - 1] + diagonal;
                    }
                    distance[i] = d;
                }
            }

            float minSupport = Mathf.Clamp01(settings.WindDamageRoofMinSupport);
            for (int i = 0; i < size; i++)
            {
                if (roofMask[i] <= 0.5f || !IsConstructed(roofGrid.RoofAt(i))) continue;
                int m = count++;
                int x = i % width;
                int z = i / width;
                cellIndex[m] = i;
                memberByCell[i] = m;
                block[m] = WindLoadField.BlockIndex(x, z, width);
                support[m] = Mathf.Lerp(1f, minSupport, Mathf.Clamp01(distance[i] / RoofSupportDistance));
                float neighbour = 0f;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = x + dx, nz = z + dz;
                        if (nx < 0 || nz < 0 || nx >= width || nz >= height) continue;
                        RoofDef r = roofGrid.RoofAt(nz * width + nx);
                        if (r == null) continue;
                        neighbour += (dx == 0 || dz == 0 ? 1f : 0.5f) * (r.isThickRoof ? 2f : 1f);
                    }

                float roofed = neighbour / 6f;
                support[m] = Mathf.Max(support[m], Mathf.Min(1f, roofed)) * (1f + roofed);

                TerrainDef ground = map.terrainGrid.TerrainAt(map.cellIndices.IndexToCell(i));
                float tolerance = VacuumEnvironment.RoofTolerancePa(ground);
                if (tolerance > 0f)
                {
                    float rating = Mathf.Max(0.1f, settings.WindDamageRoofRatingSpeed);
                    float q = 0.5f * StandardDensity * rating * rating;
                    float needed = Mathf.Max(0f, settings.WindDamageRoofPressureScale) * tolerance - Mathf.Max(0f, settings.WindDamageRoofDeadLoadPa);
                    float weakest = q * Mathf.Max(0.01f, minSupport);
                    support[m] *= Mathf.Max(1f, needed / weakest);
                }
                else support[m] *= VacuumEnvironment.RoofStrengthScale(ground);

                windResist[m] = VacuumEnvironment.RoofWindFactor(ground) * RoofWindStrength;

                bool edge = false;
                for (int d = 0; d < 4; d++)
                {
                    int sample = -1;
                    for (int k = 1; k <= 3; k++)
                    {
                        int nx = x + DirX[d] * k;
                        int nz = z + DirZ[d] * k;
                        if (nx < 0 || nz < 0 || nx >= width || nz >= height) break;
                        int ni = nz * width + nx;
                        if (roofMask[ni] > 0.5f) break;
                        if (obstacle[ni] > 0f) { sample = ni; break; }
                    }
                    edgeSample[m * 4 + d] = sample;
                    if (sample >= 0) edge = true;
                }
                hasEdge[m] = edge;
                isCorner[m] = (edgeSample[m * 4] >= 0 || edgeSample[m * 4 + 1] >= 0)
                    && (edgeSample[m * 4 + 2] >= 0 || edgeSample[m * 4 + 3] >= 0);
            }
        }

        private static bool IsConstructed(RoofDef roof)
        {
            if (roof == null || roof.isNatural) return false;

            BuildingAtmosphereExtension ext = roof.GetModExtension<BuildingAtmosphereExtension>();
            return ext == null || ext.pressureToleranceFactor < 1000f;
        }

        public void Tick(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            WindLoadField field, LocalAtmosphereSettings s, int tick)
        {
            if (s.WindDamageEnabled <= 0f || s.WindDamageRoofsEnabled <= 0f || count == 0 || engine == null) return;
            bool roofWind = AtmosphereOverhaulSettings.RoofWindDamage;
            if (!roofWind && !AtmosphereOverhaulSettings.RoofPressureDamage) return;
            int interval = Mathf.Max(1, s.WindDamageCheckIntervalTicks);
            if (lastCheckTick >= 0 && tick - lastCheckTick < interval) return;
            int elapsed = lastCheckTick >= 0 ? tick - lastCheckTick : interval;
            lastCheckTick = tick;
            if (elapsed <= 0) return;
            if (elapsed > MaxElapsedTicks) elapsed = MaxElapsedTicks;
            float hours = elapsed / TicksPerGameHour;
            if (engine.VelocityXSnapshot == null || engine.VelocityZSnapshot == null) return;

            field.EnsureBuilt(engine, patches, tick);
            float pressureRatio = SurfacePressureRatio(map);
            bool vacuumMap = ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum;
            float gust = RoofGust(s);
            float gustSq = gust * gust;
            float densityMax = Mathf.Min(2f, AtmosphereMapComponent.MaxPressureRatio(map) * StandardAirKelvin / 150f);
            float halfRho = 0.5f * StandardDensity;
            float rating = Mathf.Max(0.1f, s.WindDamageRoofRatingSpeed);
            float qRoof = halfRho * rating * rating;
            float windScale = AtmosphereOverhaulSettings.RoofWindScale;
            float cIn = roofWind ? Mathf.Max(0f, s.WindDamageRoofUnderCoefficient) * windScale : 0f;
            float cEdge = roofWind ? Mathf.Max(0f, s.WindDamageRoofEdgeCoefficient) * windScale : 0f;
            float cCorner = roofWind ? Mathf.Max(cEdge, s.WindDamageRoofCornerCoefficient * windScale) : 0f;
            float rate = Mathf.Max(0f, s.WindDamageRoofRatePerHour);
            float dead = Mathf.Max(0f, s.WindDamageRoofDeadLoadPa);
            float ambientDyn = AmbientDynamicPa(engine);
            float ambientK = AmbientKelvin(s);
            int seed = map.uniqueID;

            pendingCount = 0;
            float gustLoad = Mathf.Max(1.01f, s.WindDamageGustLoad);
            for (int m = 0; m < count; m++)
            {
                int i = cellIndex[m];
                float dp = Overpressure(map, engine, patches, s, i, ambientDyn, ambientK, pressureRatio, vacuumMap);

                float qBound = halfRho * gustSq * densityMax * field.BoundAt(block[m]);
                float capacity = qRoof * support[m];
                float cEdgeHere = isCorner[m] ? cCorner : (hasEdge[m] ? cEdge : 0f);
                if ((cIn + cEdgeHere) * qBound / windResist[m] + Mathf.Max(0f, dp) <= capacity + dead && (dp >= 0f || dead - dp <= capacity)) { lastRisk[m] = 0f; continue; }

                Uplift u = default(Uplift);
                ComputeUplift(m, dp, map, engine, patches, gustSq, halfRho, cIn, cEdgeHere, pressureRatio, vacuumMap, ref u);
                float load = RoofLoad(u.Value, dp, capacity, dead, out u.Crush);
                if (load <= 1f) { lastRisk[m] = 0f; continue; }
                float hazard = rate * (load - 1f);
                lastRisk[m] = 1f - Mathf.Exp(-hazard);
                float probability = 1f - Mathf.Exp(-hazard * hours);
                if (load < gustLoad && WindStructuralLoad.Hash01(seed, i, tick, 0x6E624EB7u) >= probability) continue;
                pending[pendingCount++] = m;
                pendingSpeed[m] = u.WindSpeed;
                pendingDirX[m] = u.DirX;
                pendingDirZ[m] = u.DirZ;
                pendingCrush[m] = u.Crush;
            }
            lastRiskTick = tick;
            if (pendingCount == 0) return;

            ApplyRemovals(map, s, tick);
        }

        private void ApplyRemovals(Map map, LocalAtmosphereSettings s, int tick)
        {
            int cap = Mathf.Max(1, s.WindDamageMaxRoofEventsPerCheck);
            int effectCap = Mathf.Max(0, s.WindDamageMaxRoofEffectsPerCheck);
            int maxCarry = Mathf.Max(0, Mathf.RoundToInt(s.WindDamageRoofDebrisCarryCells));
            int effectTicks = Mathf.Max(1, s.WindDamageRoofEffectTicks);
            int start = (int)(WindStructuralLoad.Hash01(map.uniqueID, pendingCount, tick, 0x2545F491u) * pendingCount) % pendingCount;
            int removed = 0, started = 0;
            bool homeHit = false;
            IntVec3 homeCell = IntVec3.Invalid;
            for (int n = 0; n < pendingCount && removed < cap; n++)
            {
                int m = pending[(start + n) % pendingCount];
                int ci = cellIndex[m];
                RoofDef roof = map.roofGrid.RoofAt(ci);
                if (!IsConstructed(roof)) continue;
                IntVec3 cell = map.cellIndices.IndexToCell(ci);
                if (AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, cell)) continue;
                removed++;
                if (pendingCrush[m])
                {

                    collapseCells.Add(cell);
                    if (!homeHit && map.areaManager.Home[cell]) { homeHit = true; homeCell = cell; }
                    continue;
                }

                map.roofGrid.SetRoof(cell, null);
                Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_WindDamage, map);
                if (roof.filthLeaving != null)
                {
                    int carry = Mathf.Clamp(Mathf.RoundToInt(pendingSpeed[m] * 0.05f), 0, maxCarry);
                    IntVec3 target = new IntVec3(cell.x + Mathf.RoundToInt(pendingDirX[m] * carry), 0,
                        cell.z + Mathf.RoundToInt(pendingDirZ[m] * carry));
                    if (!target.InBounds(map)) target = cell;
                    int filthCount = 1 + (int)(WindStructuralLoad.Hash01(map.uniqueID, ci, tick, 0x9E3779B9u) * 3f);
                    FilthMaker.TryMakeFilth(target, map, roof.filthLeaving, filthCount);
                }
                if (started < effectCap && StartEffect(cell, tick + effectTicks)) started++;
                if (!homeHit && map.areaManager.Home[cell]) { homeHit = true; homeCell = cell; }
            }

            if (collapseCells.Count > 0) RoofCollapserImmediate.DropRoofInCells(collapseCells, map);
            collapseCells.Clear();

            if (homeHit && tick - lastMessageTick >= MessageCooldownTicks)
            {
                lastMessageTick = tick;
                Messages.Message("AO_WindDamage_Roofs".Translate(), new LookTargets(new global::RimWorld.Planet.GlobalTargetInfo(homeCell, map)),
                    MessageTypeDefOf.NegativeEvent, false);
            }
        }

                private float Overpressure(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            LocalAtmosphereSettings s, int i, float ambientDyn, float ambientK, float pressureRatio, bool vacuumMap)
        {
            if (!AtmosphereOverhaulSettings.RoofPressureDamage) return 0f;
            float p = engine.PressureSnapshot[i];
            patches.TryGetPressure(i, p, out p);
            float t = engine.Temperature.Snapshot[i];
            patches.TryGetTemperature(i, t, out t);

            float baseline = engine.AmbientSurfacePressurePa
                * (Mathf.Max(1f, t + 273.15f) / ambientK - 1f);
            float dyn = p * AtmosphereColorUtility.SolverPressureToPascals - baseline;
            float pScale = s.WindDamageRoofPressureScale * AtmosphereOverhaulSettings.RoofPressureScale;
            float dp = (dyn - ambientDyn) * pScale;

            if (engine.CompressibleActive) dp = (engine.StoredPressureAt(i) - ambientDyn) * pScale;
            if (dp < 0f)
            {

                float stored = engine.StoredPressureAt(i);
                dp = Mathf.Min(0f, stored) * pScale;
            }

            return dp;
        }

        private void ComputeUplift(int m, float dp, Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            float gustSq, float halfRho, float cIn, float cEdge, float pressureRatio, bool vacuumMap, ref Uplift u)
        {
            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            int i = cellIndex[m];

            float ux = vx[i], uz = vz[i];
            patches.TryBlendVelocity(i, ref ux, ref uz);
            float cellSq = ux * ux + uz * uz;
            float qCell = cellSq > 1e-4f ? Density(engine, map, i, pressureRatio, vacuumMap) * cellSq * gustSq : 0f;
            float bestSq = cellSq, bestX = ux, bestZ = uz;

            float edgeSq = 0f;
            int edgeCell = -1;
            int baseSlot = m * 4;
            for (int d = 0; d < 4; d++)
            {
                int c = edgeSample[baseSlot + d];
                if (c < 0) continue;
                float wx = vx[c], wz = vz[c];
                patches.TryBlendVelocity(c, ref wx, ref wz);
                float sq = wx * wx + wz * wz;
                if (sq > edgeSq) { edgeSq = sq; edgeCell = c; }
                if (sq > bestSq) { bestSq = sq; bestX = wx; bestZ = wz; }
            }
            float qEdge = edgeSq > 1e-4f && edgeCell >= 0
                ? Density(engine, map, edgeCell, pressureRatio, vacuumMap) * edgeSq * gustSq : 0f;

            u.Value = halfRho * (cIn * qCell + cEdge * qEdge) / Mathf.Max(0.01f, windResist[m]) + Mathf.Max(0f, dp);

            AtmosphereMapComponent atmosphere = map.GetComponent<AtmosphereMapComponent>();
            if (atmosphere != null)
            {
                float density = Density(engine, map, i, pressureRatio, vacuumMap);
                if (atmosphere.TryTornadoOverRoof(i, density, out float tornadoSq, out float outsideDp))
                {
                    u.Value += halfRho * cIn * density * tornadoSq * gustSq / Mathf.Max(0.01f, windResist[m]) + Mathf.Max(0f, -outsideDp);
                    if (tornadoSq > bestSq) bestSq = tornadoSq;
                }
            }
            u.WindSpeed = Mathf.Sqrt(bestSq);
            float norm = Mathf.Sqrt(bestX * bestX + bestZ * bestZ);
            u.DirX = norm > 1e-4f ? bestX / norm : 0f;
            u.DirZ = norm > 1e-4f ? bestZ / norm : 0f;
        }

                private static float RoofLoad(float lift, float dp, float capacity, float dead, out bool crush)
        {
            float liftLoad = lift / Mathf.Max(1f, capacity + dead);
            float crushLoad = dp < 0f ? (dead - dp) / Mathf.Max(1f, capacity) : 0f;
            crush = crushLoad > liftLoad;
            return Mathf.Max(liftLoad, crushLoad);
        }

                private static float RoofGust(LocalAtmosphereSettings s)
        {
            return Mathf.Max(0f, s.WindDamageGustFactor) * Mathf.Max(0f, s.WindDamageRoofGustFactor);
        }

                private float Density(LocalAtmosphereEngine engine, Map map, int index, float pressureRatio, bool vacuumMap)
        {
            float kelvin = engine.TryGetTemperatureSnapshot(index, out float celsius) ? celsius + 273.15f : StandardAirKelvin;

            float air = VacuumEnvironment.LocalPressureRatio(engine, index);
            return Mathf.Clamp(air * StandardAirKelvin / Mathf.Max(150f, kelvin), 0f, 2f);
        }

                private float AmbientDynamicPa(LocalAtmosphereEngine engine)
        {
            float[] pressure = engine.PressureSnapshot;
            float[] roofMask = engine.RoofMask;
            float[] obstacle = engine.ObstacleMask;
            if (pressure == null || roofMask == null || obstacle == null) return 0f;
            double sum = 0d;
            int n = 0;
            for (int z = 0; z < height; z += AmbientStride)
            {
                int x0 = ((z / AmbientStride) & 1) * (AmbientStride / 2);
                for (int x = x0; x < width; x += AmbientStride)
                {
                    int i = z * width + x;
                    if (roofMask[i] > 0.5f || obstacle[i] <= 0f) continue;
                    sum += pressure[i];
                    n++;
                }
            }
            return n > 0 ? (float)(sum / n) * AtmosphereColorUtility.SolverPressureToPascals : 0f;
        }

        private static float AmbientKelvin(LocalAtmosphereSettings s)
        {
            float k = s.AmbientTemperatureCelsius + 273.15f;
            return k <= 0.01f ? 273.15f : k;
        }

        private float SurfacePressureRatio(Map map)
        {

            return AtmosphereMapComponent.AmbientPressureRatio(map);
        }

        private bool StartEffect(IntVec3 cell, int endTick)
        {
            EffecterDef def = EffecterDefOf.ImpactDustCloud;
            if (def == null || effectCount >= effects.Length) return false;
            effects[effectCount].Effecter = def.Spawn();
            effects[effectCount].Cell = cell;
            effects[effectCount].EndTick = endTick;
            effectCount++;
            return true;
        }
        public void TickEffects(Map map, int tick)
        {
            if (effectCount == 0) return;
            for (int n = effectCount - 1; n >= 0; n--)
            {
                TargetInfo target = new TargetInfo(effects[n].Cell, map);
                effects[n].Effecter.EffectTick(target, target);
                if (tick < effects[n].EndTick) continue;
                effects[n].Effecter.Cleanup();
                effectCount--;
                effects[n] = effects[effectCount];
                effects[effectCount] = default(ActiveEffect);
            }
        }

                internal const float RoofWindStrength = 0.49f;

        private float[] lastRisk = new float[0];
        private int lastRiskTick = -1;

                internal float RiskAt(Map map, int cell, int tick, int interval)
        {
            if (map == null || (uint)cell >= (uint)(map.Size.x * map.Size.z)) return -1f;
            if (map.roofGrid.RoofAt(cell) == null) return -1f;
            if (memberByCell == null || (uint)cell >= (uint)memberByCell.Length) return 0f;
            int m = memberByCell[cell];
            if (m < 0 || m >= count || cellIndex[m] != cell || m >= lastRisk.Length) return 0f;
            if (lastRiskTick < 0 || tick - lastRiskTick > 2 * Mathf.Max(1, interval)) return 0f;
            return Mathf.Clamp01(lastRisk[m]);
        }

        private void EnsureCapacity(int needed)
        {
            if (cellIndex.Length >= needed) return;
            int capacity = Mathf.Max(needed, cellIndex.Length + cellIndex.Length / 2, 256);
            Array.Resize(ref cellIndex, capacity);
            Array.Resize(ref lastRisk, capacity);
            Array.Resize(ref support, capacity);
            Array.Resize(ref windResist, capacity);
            Array.Resize(ref edgeSample, capacity * 4);
            Array.Resize(ref hasEdge, capacity);
            Array.Resize(ref isCorner, capacity);
            Array.Resize(ref block, capacity);
            Array.Resize(ref pendingSpeed, capacity);
            Array.Resize(ref pendingDirX, capacity);
            Array.Resize(ref pendingDirZ, capacity);
            Array.Resize(ref pending, capacity);
            Array.Resize(ref pendingCrush, capacity);
        }
    }
}
