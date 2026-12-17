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
        internal sealed class WindStructuralLoad
    {
        private const float TicksPerGameHour = 2500f;
        private const float StandardAirKelvin = 288.15f;
        private const int NeighbourAir = -1;
        private const int NeighbourAnchor = -2;
        private const int MaxElapsedTicks = 2500;
        private const int MessageCooldownTicks = 60000;

        private static readonly int[] DirX = { 1, -1, 0, 0 };
        private static readonly int[] DirZ = { 0, 0, 1, -1 };

        private static DamageDef windLoadDamageDef;
        private static bool windLoadDamageDefResolved;

        private int count;
        private int[] cellIndex = new int[0];
        private Building[] building = new Building[0];
        private int[] neighbour = new int[0];
        private byte[] faces = new byte[0];
        private bool[] isDoor = new bool[0];
        private float[] maxHitPoints = new float[0];
        private float[] ratingQ = new float[0];

        private float[] windQScale = new float[0];
        private float[] pressureQScale = new float[0];
        private float[] hpFraction = new float[0];
        private float[] strength = new float[0];
        private float[] strengthNext = new float[0];
        private float[] demand = new float[0];
        private float[] lastLoad = new float[0];
        private float[] causeHpa = new float[0];
        private float[] lastCapacity = new float[0];
        private float[] lastRiskPerHour = new float[0];
        private float[] pendingDamage = new float[0];
        private CompSingleFieldFan[] ownFan = new CompSingleFieldFan[0];
        private CompPairedJet[] ownJet = new CompPairedJet[0];
        private int[] blockOf = new int[0];
        private int[] approach = new int[0];

        internal const int MaxChainLayers = 3;
        private int chainCount;
        private int[] chainStart = new int[0];
        private int[] chainLength = new int[0];
        private int[] chainCellA = new int[0];
        private int[] chainCellB = new int[0];
        private int[] chainMembers = new int[0];
        private float[] chainQ = new float[0];
        private float[] chainLoad = new float[0];
        private int[] memberChain = new int[0];
        private float[] pressureLoad = new float[0];
        private const float PressureLessonLoad = 0.6f;
        private readonly int[] chainWalk = new int[MaxChainLayers];
        private readonly float[] idealScratch = new float[MaxChainLayers];
        private readonly float[] idealStrength = new float[MaxChainLayers + 1];
        private float idealBeta = -1f;
        private const float StandardDensity = 1.225f;
        private const float PressureHoldOffsetHpa = 150f;
        private const float PressureHoldOffsetQ = 2f * PressureHoldOffsetHpa * 100f / StandardDensity;
        internal const int RefreshSlices = 4;
        private int refreshCursor;

        private int[] memberByCell;
        private float[] warmStrengthByCell;
        private int width;
        private int height;
        private bool fieldStale = true;
        private int lastCheckTick = -1;
        private int lastActiveCheckTick = -1;
        private int lastMessageTick = -MessageCooldownTicks;
        private int applyCursor;
        private int lastElapsedTicks = 30;
        private float[] chainSmooth = new float[0];
        private const float PressureWindowTicks = 120f;

                public void Rebuild(Map map, LocalAtmosphereEngine engine, LocalAtmosphereSettings settings)
        {
            width = engine.Width;
            height = engine.Height;
            int size = engine.Size;
            if (memberByCell == null || memberByCell.Length != size)
            {
                memberByCell = new int[size];
                warmStrengthByCell = new float[size];
                for (int i = 0; i < size; i++) memberByCell[i] = -1;
                count = 0;
            }

            for (int i = 0; i < count; i++)
            {
                warmStrengthByCell[cellIndex[i]] = strength[i];
                memberByCell[cellIndex[i]] = -1;
            }

            Building[] edifices = map.edificeGrid.InnerArray;
            float[] obstacle = engine.ObstacleMask;

            int newCount = 0;
            for (int index = 0; index < size; index++)
            {
                if (IsMember(edifices[index], obstacle[index])) newCount++;
            }
            EnsureCapacity(newCount);

            count = 0;
            for (int index = 0; index < size; index++)
            {
                Building b = edifices[index];
                if (!IsMember(b, obstacle[index])) continue;
                int m = count++;
                float hp = Mathf.Max(1f, b.MaxHitPoints);
                cellIndex[m] = index;
                building[m] = b;
                isDoor[m] = b is Building_Door;
                maxHitPoints[m] = hp;
                hpFraction[m] = Mathf.Clamp01(b.HitPoints / hp);
                BuildingAtmosphereExtension ext = BuildingAtmosphereExtension.For(b.def);
                float windFactor = Mathf.Max(0.01f, ext.windToleranceFactor);
                TerrainDef ground = map.terrainGrid.TerrainAt(map.cellIndices.IndexToCell(index));

                windQScale[m] = windFactor * windFactor * VacuumEnvironment.WallWindFactor(ground) * WallWindStrength * WallResistance;

                pressureQScale[m] = windQScale[m] / Mathf.Max(0.01f, ext.pressureToleranceFactor
                    * VacuumEnvironment.WallPressureFactor(ground) * WallResistance);
                ratingQ[m] = RatingSq(settings, b.HitPoints) * windQScale[m];
                float warm = warmStrengthByCell[index];
                strength[m] = warm > 0f ? warm : hpFraction[m];
                demand[m] = 0f;
                lastLoad[m] = 0f;
                causeHpa[m] = 0f;
                lastCapacity[m] = 1f;
                lastRiskPerHour[m] = 0f;
                pendingDamage[m] = 0f;
                ownFan[m] = b.GetComp<CompSingleFieldFan>();
                ownJet[m] = b.GetComp<CompPairedJet>();
                memberByCell[index] = m;
            }
            Array.Clear(warmStrengthByCell, 0, size);

            for (int m = 0; m < count; m++)
            {
                int index = cellIndex[m];
                int x = index % width;
                int z = index / width;
                byte faceBits = 0;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + DirX[d];
                    int nz = z + DirZ[d];
                    int slot = m * 4 + d;
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                    {
                        neighbour[slot] = NeighbourAnchor;
                        continue;
                    }
                    int nIndex = nz * width + nx;
                    if (memberByCell[nIndex] >= 0)
                    {
                        neighbour[slot] = memberByCell[nIndex];
                    }
                    else if (obstacle[nIndex] > 0f)
                    {
                        neighbour[slot] = NeighbourAir;
                        faceBits |= (byte)(1 << d);
                    }
                    else
                    {

                        neighbour[slot] = NeighbourAnchor;
                    }
                }
                faces[m] = faceBits;
                blockOf[m] = WindLoadField.BlockIndex(x, z, width);

                for (int d = 0; d < 4; d++)
                {
                    for (int dist = 1; dist <= 3; dist++)
                    {
                        int slot = m * 12 + d * 3 + dist - 1;
                        approach[slot] = -1;
                        if ((faceBits & (1 << d)) == 0) continue;
                        int sx = x + DirX[d] * dist;
                        int sz = z + DirZ[d] * dist;
                        if (sx < 0 || sz < 0 || sx >= width || sz >= height) continue;
                        int s = sz * width + sx;
                        if (obstacle[s] <= 0f) continue;
                        if (dist > 1 && approach[slot - 1] < 0) continue;
                        approach[slot] = s;
                    }
                }
            }

            BuildChains();
        }

                private void BuildChains()
        {
            chainCount = 0;
            Array.Clear(chainSmooth, 0, chainSmooth.Length);
            int memberSlots = 0;
            if (memberChain.Length < count * 2) Array.Resize(ref memberChain, Mathf.Max(count * 2, 512));
            for (int i = 0; i < count * 2; i++) memberChain[i] = -1;
            for (int m = 0; m < count; m++)
            {
                for (int axis = 0; axis < 2; axis++)
                {

                    int startBit = axis == 0 ? 1 << 1 : 1 << 3;
                    int forward = axis == 0 ? 0 : 2;
                    int sideways = axis == 0 ? 0xC : 0x3;
                    if ((faces[m] & startBit) == 0) continue;
                    int length = 0;
                    int cur = m;
                    bool valid = false;
                    while (true)
                    {
                        if ((faces[cur] & sideways) != 0) break;
                        chainWalk[length++] = cur;
                        int next = neighbour[cur * 4 + forward];
                        if (next == NeighbourAir) { valid = true; break; }
                        if (next < 0 || length >= MaxChainLayers) break;
                        cur = next;
                    }
                    if (!valid) continue;

                    EnsureChainCapacity(chainCount + 1, memberSlots + length);
                    int c = chainCount++;
                    int step = axis == 0 ? 1 : width;
                    chainStart[c] = memberSlots;
                    chainLength[c] = length;
                    chainCellA[c] = cellIndex[m] - step;
                    chainCellB[c] = cellIndex[chainWalk[length - 1]] + step;
                    for (int k = 0; k < length; k++)
                    {
                        chainMembers[memberSlots++] = chainWalk[k];
                        memberChain[chainWalk[k] * 2 + axis] = c;
                    }
                }
            }
        }

        private void EnsureChainCapacity(int chains, int slots)
        {
            if (chainStart.Length < chains)
            {
                int capacity = Mathf.Max(chains, chainStart.Length + chainStart.Length / 2, 256);
                Array.Resize(ref chainStart, capacity);
                Array.Resize(ref chainLength, capacity);
                Array.Resize(ref chainCellA, capacity);
                Array.Resize(ref chainCellB, capacity);
                Array.Resize(ref chainQ, capacity);
                Array.Resize(ref chainSmooth, capacity);
                Array.Resize(ref chainLoad, capacity);
            }
            if (chainMembers.Length < slots)
                Array.Resize(ref chainMembers, Mathf.Max(slots, chainMembers.Length + chainMembers.Length / 2, 512));
        }

                private float ChainHoldSum(int c)
        {
            float sum = 0f;
            int start = chainStart[c], end = start + chainLength[c];
            for (int s = start; s < end; s++)
            {
                int m = chainMembers[s];
                if (hpFraction[m] > 0f) sum += ratingQ[m] / pressureQScale[m] + PressureHoldOffsetQ * (windQScale[m] / pressureQScale[m]) * hpFraction[m];
            }
            return sum;
        }

                private float IdealChainStrength(int n, float beta)
        {
            if (beta != idealBeta)
            {
                idealBeta = beta;
                float c = beta * 0.25f;
                for (int layers = 1; layers <= MaxChainLayers; layers++)
                {
                    float[] k = idealScratch;
                    for (int i = 0; i < layers; i++) k[i] = 1f;
                    for (int it = 0; it < 200; it++)
                        for (int i = 0; i < layers; i++)
                        {
                            float sum = 2f * k[i];
                            if (i > 0) sum += k[i - 1];
                            if (i < layers - 1) sum += k[i + 1];
                            k[i] = 1f + c * sum;
                        }
                    float mean = 0f;
                    for (int i = 0; i < layers; i++) mean += k[i];
                    idealStrength[layers] = mean / layers;
                }
            }
            return idealStrength[n];
        }

                private void ComputeChainLoads(float beta, float exponent, float minCapacity)
        {
            for (int m = 0; m < count; m++) pressureLoad[m] = 0f;
            for (int c = 0; c < chainCount; c++)
            {
                chainLoad[c] = 0f;
                float q = chainQ[c];
                if (q <= 0f) continue;
                int n = chainLength[c];
                int start = chainStart[c], end = start + n;
                float kSum = 0f, hSum = 0f;
                for (int s = start; s < end; s++)
                {
                    int m = chainMembers[s];
                    kSum += strength[m];
                    hSum += hpFraction[m];
                }
                float holdSum = ChainHoldSum(c);
                if (holdSum <= 0f || hSum <= 0f) continue;
                float ratio = (kSum / n) / ((hSum / n) * IdealChainStrength(n, beta));
                float support = ratio > 0f ? Mathf.Pow(ratio, exponent) : 0f;
                if (support < minCapacity) support = minCapacity;
                float load = q / (support * holdSum);
                chainLoad[c] = load;
                for (int s = start; s < end; s++)
                {
                    int m = chainMembers[s];
                    if (load > pressureLoad[m]) pressureLoad[m] = load;
                }
            }
        }

        private static float RatingSq(LocalAtmosphereSettings settings, float hitPoints)
        {
            float rating = Mathf.Max(0.1f, Mathf.Max(0f, settings.WindDamageBaseSpeed)
                + Mathf.Max(0f, settings.WindDamageSpeedPerHitPoint) * Mathf.Max(0f, hitPoints));
            return rating * rating;
        }

        private static bool IsMember(Building b, float obstacle)
        {
            if (b == null || obstacle > 0f) return false;
            ThingDef def = b.def;
            if (!def.useHitPoints) return false;
            if (def.building != null && def.building.isNaturalRock) return false;
            return true;
        }

                public void Tick(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            WindLoadField field, LocalAtmosphereSettings settings, int currentTick)
        {
            if (settings.WindDamageEnabled <= 0f || count == 0 || engine == null) return;
            int interval = Mathf.Max(1, settings.WindDamageCheckIntervalTicks);
            if (lastCheckTick >= 0 && currentTick - lastCheckTick < interval) return;
            int elapsed = lastCheckTick >= 0 ? currentTick - lastCheckTick : interval;
            lastCheckTick = currentTick;
            if (elapsed <= 0) return;
            if (elapsed > MaxElapsedTicks) elapsed = MaxElapsedTicks;
            lastElapsedTicks = elapsed;
            float hours = elapsed / TicksPerGameHour;

            float minCapacity = Mathf.Clamp(settings.WindDamageMinCapacity, 0.01f, 1f);
            field.EnsureBuilt(engine, patches, currentTick);
            RefreshHitPointsSlice(settings);
            if (!ComputeDemand(map, engine, patches, field, settings, minCapacity))
            {
                fieldStale = true;
                return;
            }

            RefreshHitPoints(settings);
            int sweeps = fieldStale ? Mathf.Max(1, settings.WindDamageStormStartSweeps) : 1;
            float beta = Mathf.Clamp(settings.WindDamageShareBeta, 0f, 0.95f);
            for (int s = 0; s < sweeps; s++) Sweep(beta, Mathf.Clamp01(settings.WindDamageDoorShare));
            fieldStale = false;
            lastActiveCheckTick = currentTick;

            float lineStrength = 1f / (1f - beta * 0.5f);
            float exponent = Mathf.Max(0.1f, settings.WindDamageCapacityExponent);
            float chunkMin = Mathf.Clamp01(settings.WindDamageChunkMin);
            float chunkMax = Mathf.Clamp(settings.WindDamageChunkMax, chunkMin, 1f);
            float meanChunk = Mathf.Max(0.01f, 0.5f * (chunkMin + chunkMax));
            float rate = Mathf.Max(0f, settings.WindDamageRatePerHour);
            int mapSeed = map.uniqueID;
            Building firstHit = null;
            float firstHitHpa = 0f;

            ComputeChainLoads(beta, exponent, minCapacity);
            float gustLoad = Mathf.Max(1.01f, settings.WindDamageGustLoad);

            for (int m = 0; m < count; m++)
            {
                float q = demand[m];
                float pLoad = pressureLoad[m];
                if ((q <= 0f && pLoad <= 0f) || hpFraction[m] <= 0f)
                {
                    lastLoad[m] = 0f;
                    lastRiskPerHour[m] = 0f;
                    continue;
                }

                if (AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, map.cellIndices.IndexToCell(cellIndex[m])))
                {
                    lastLoad[m] = 0f;
                    lastRiskPerHour[m] = 0f;
                    pendingDamage[m] = 0f;
                    continue;
                }
                float k = strength[m] / lineStrength;
                float capacity = k > 0f ? Mathf.Pow(k, exponent) : 0f;
                if (capacity < minCapacity) capacity = minCapacity;

                float load = q / (ratingQ[m] * capacity) + pLoad;
                lastLoad[m] = load;

                if (pLoad >= PressureLessonLoad && building[m] != null && building[m].Faction == Faction.OfPlayer)
                    Tutorial.AtmosphereLessons.Teach(VacuumEnvironment.IsVacuumMap(map)
                        ? Tutorial.AtmosphereLessonDefOf.AO_Lesson_HullPressure : Tutorial.AtmosphereLessonDefOf.AO_Lesson_PressureOnWalls, map);
                lastCapacity[m] = capacity;
                causeHpa[m] = pLoad > q / (ratingQ[m] * capacity) ? ChainHpa(m, engine) : 0f;

                if (isDoor[m] && load >= DoorBlowOpenLoad && TryBlowDoorOpen(building[m] as Building_Door, load, mapSeed, cellIndex[m], currentTick))
                {
                    lastRiskPerHour[m] = 0f;
                    continue;
                }
                if (load <= 1f)
                {
                    lastRiskPerHour[m] = 0f;
                    continue;
                }
                float hazard = rate * (load - 1f) / meanChunk;
                lastRiskPerHour[m] = 1f - Mathf.Exp(-hazard);
                float probability = 1f - Mathf.Exp(-hazard * hours);
                int cell = cellIndex[m];

                if (load >= gustLoad) { pendingDamage[m] += maxHitPoints[m]; continue; }
                if (Hash01(mapSeed, cell, currentTick, 0x51ED27u) >= probability) continue;
                float chunk = Mathf.Lerp(chunkMin, chunkMax, Hash01(mapSeed, cell, currentTick, 0xA3C59Bu));
                pendingDamage[m] += chunk * maxHitPoints[m];
            }

            int maxEvents = Mathf.Max(1, settings.WindDamageMaxEventsPerCheck);
            DamageDef damageDef = WindLoadDamageDef;
            int applied = 0;
            for (int n = 0; n < count && applied < maxEvents; n++)
            {
                int m = (applyCursor + n) % count;
                float pending = pendingDamage[m];
                if (pending < 1f) continue;
                Building b = building[m];
                pendingDamage[m] = 0f;
                if (b == null || b.Destroyed || !b.Spawned || damageDef == null) continue;
                float amount = Mathf.Floor(pending);
                bool refund = amount >= b.HitPoints && !b.def.leaveResourcesWhenKilled;
                List<ThingDefCountClass> costs = refund ? b.CostListAdjusted() : null;
                IntVec3 position = b.Position;
                b.TakeDamage(new DamageInfo(damageDef, amount));
                applied++;
                Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_WindDamage, map);
                if (refund && b.Destroyed) DropRefund(map, b.def, costs, position, settings.WindDamageRefundFraction);
                float hpNow = b.Destroyed || !b.Spawned ? 0f : b.HitPoints;
                hpFraction[m] = Mathf.Clamp01(hpNow / maxHitPoints[m]);
                ratingQ[m] = RatingSq(settings, hpNow) * windQScale[m];
                if (firstHit == null && b.Faction == Faction.OfPlayer) { firstHit = b; firstHitHpa = causeHpa[m]; }
            }
            if (count > 0) applyCursor = (applyCursor + 1) % count;

            if (firstHit != null && currentTick - lastMessageTick >= MessageCooldownTicks)
            {
                lastMessageTick = currentTick;

                TaggedString why = firstHitHpa >= 1f
                    ? "AO_WindDamage_MessagePressure".Translate(firstHit.LabelCap, Mathf.RoundToInt(firstHitHpa))
                    : "AO_WindDamage_MessageWind".Translate(firstHit.LabelCap);
                Messages.Message(why, new LookTargets(firstHit), MessageTypeDefOf.NegativeEvent, false);
            }
        }

                private float ChainHpa(int m, LocalAtmosphereEngine engine)
        {
            int best = -1;
            float bestLoad = 0f;
            for (int axis = 0; axis < 2; axis++)
            {
                int c = memberChain[m * 2 + axis];
                if (c >= 0 && chainLoad[c] > bestLoad) { bestLoad = chainLoad[c]; best = c; }
            }
            if (best < 0) return 0f;
            return Mathf.Abs(engine.StoredPressureAt(chainCellA[best]) - engine.StoredPressureAt(chainCellB[best])) / 100f;
        }

                internal float LoadAt(int cell, int tick, int interval)
        {
            if (memberByCell == null || (uint)cell >= (uint)memberByCell.Length) return -1f;
            int m = memberByCell[cell];
            if (m < 0 || m >= count) return -1f;
            if (lastActiveCheckTick < 0 || tick - lastActiveCheckTick > 2 * Mathf.Max(1, interval)) return 0f;
            return Mathf.Clamp01(lastLoad[m]);
        }

                internal float RiskAt(int cell, int tick, int interval)
        {
            if (memberByCell == null || (uint)cell >= (uint)memberByCell.Length) return -1f;
            int m = memberByCell[cell];
            if (m < 0 || m >= count) return -1f;
            if (lastActiveCheckTick < 0 || tick - lastActiveCheckTick > 2 * Mathf.Max(1, interval)) return 0f;
            return Mathf.Clamp01(lastRiskPerHour[m]);
        }

                internal const float WallWindStrength = 1.6f;

        internal const float WallResistance = 1.2f;

        private const float DoorBlowOpenLoad = 0.6f;
        private const int DoorBlowOpenTicks = 300;
        private static readonly System.Reflection.MethodInfo DoorOpenMethod = HarmonyLib.AccessTools.Method(typeof(Building_Door), "DoorOpen");

                private static bool OrdinaryDoor(Building_Door door)
        {
            ThingDef def = door.def;
            if (def.defName == "Door") return true;
            return def.thingClass == typeof(Building_Door) && door.GetComp<CompPowerTrader>() == null
                && !def.defName.Contains("Auto") && !def.defName.Contains("Security");
        }

                private static bool TryBlowDoorOpen(Building_Door door, float load, int mapSeed, int cell, int tick)
        {
            if (door == null || door.Destroyed || !door.Spawned || door.Open || DoorOpenMethod == null) return false;
            if (door.Faction != Faction.OfPlayer || door.IsForbidden(Faction.OfPlayer)) return false;
            if (door is Building_VacBarrier) return false;
            if (!OrdinaryDoor(door)) return false;
            float chance = Mathf.Clamp01((load - DoorBlowOpenLoad) / DoorBlowOpenLoad);
            if (Hash01(mapSeed, cell, tick, 0x7D00B1u) >= chance) return false;
            DoorOpenMethod.Invoke(door, new object[] { DoorBlowOpenTicks });
            return true;
        }

                internal static void DropRefund(Map map, ThingDef def, List<ThingDefCountClass> costs,
            IntVec3 position, float fraction)
        {
            if (costs == null || fraction <= 0f || !position.InBounds(map)) return;
            bool forbid = !map.areaManager.Home[position] && !def.forceLeavingsAllowed;
            List<ThingDef> blacklist = def.building != null ? def.building.leavingsBlacklist : null;
            for (int i = 0; i < costs.Count; i++)
            {
                ThingDefCountClass cost = costs[i];
                if (cost.thingDef == null || (blacklist != null && blacklist.Contains(cost.thingDef))) continue;
                int countToDrop = GenMath.RoundRandom(cost.count * fraction);
                if (countToDrop <= 0) continue;
                Thing thing = ThingMaker.MakeThing(cost.thingDef);
                thing.stackCount = countToDrop;
                if (GenPlace.TryPlaceThing(thing, position, map, ThingPlaceMode.Near, out Thing placed) && forbid && placed != null)
                    placed.SetForbidden(true, false);
            }
        }

                private bool ComputeDemand(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            WindLoadField field, LocalAtmosphereSettings settings, float minCapacity)
        {

            float pressureRatio = SurfacePressureRatio(map);
            bool vacuumMap = ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum;
            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            if (vx == null || vz == null) return false;
            float glancing = Mathf.Clamp01(settings.WindDamageGlancingFactor);
            float gust = Mathf.Max(0f, settings.WindDamageGustFactor);
            float gustSq = gust * gust;
            float densityMax = Mathf.Min(2f, AtmosphereMapComponent.MaxPressureRatio(map) * StandardAirKelvin / 150f);
            float boundScale = gustSq * densityMax;
            bool possible = false;

            float pressureScale = Mathf.Max(0f, settings.WindDamageWallPressureScale) * AtmosphereOverhaulSettings.WallPressureScale;
            float wallWindScale = AtmosphereOverhaulSettings.WallWindScale;
            bool wallWind = wallWindScale > 0f;
            boundScale *= wallWindScale;
            float pressureBlend = 1f - Mathf.Exp(-Mathf.Max(1, lastElapsedTicks) / PressureWindowTicks);
            for (int m = 0; m < count; m++) pressureLoad[m] = 0f;
            for (int c = 0; c < chainCount; c++)
            {
                chainQ[c] = 0f;
                if (pressureScale <= 0f) continue;
                float instant = 2f * pressureScale * Mathf.Abs(engine.StoredPressureAt(chainCellA[c]) - engine.StoredPressureAt(chainCellB[c])) / StandardDensity;

                chainSmooth[c] += (instant - chainSmooth[c]) * pressureBlend;
                float q = chainSmooth[c];
                chainQ[c] = q;
                float holdSum = ChainHoldSum(c);
                float bound = holdSum > 0f ? q / (minCapacity * holdSum) : 0f;
                if (bound > 1f) possible = true;
                int start = chainStart[c], end = start + chainLength[c];
                for (int s = start; s < end; s++)
                    if (bound > pressureLoad[chainMembers[s]]) pressureLoad[chainMembers[s]] = bound;
            }

            for (int m = 0; m < count; m++)
            {
                demand[m] = 0f;
                byte faceBits = faces[m];
                if (faceBits == 0 || !wallWind) continue;

                float threshold = ratingQ[m] * minCapacity * Mathf.Max(0f, 1f - pressureLoad[m]);

                if (field.BoundAt(blockOf[m]) * boundScale <= threshold
                    || (ownJet[m] != null && ownJet[m].IsRunning) || (ownFan[m] != null && ownFan[m].IsRunning))
                    continue;

                float bestEffSq = 0f;
                int bestCell = -1;
                int baseSlot = m * 12;
                for (int d = 0; d < 4; d++)
                {
                    if ((faceBits & (1 << d)) == 0) continue;

                    for (int k = 0; k < 3; k++)
                    {
                        int c = approach[baseSlot + d * 3 + k];
                        if (c < 0) break;
                        float ux = vx[c];
                        float uz = vz[c];
                        patches.TryBlendVelocity(c, ref ux, ref uz);
                        float speedSq = ux * ux + uz * uz;
                        if (speedSq < 1e-4f) continue;
                        float speed = Mathf.Sqrt(speedSq);

                        float facing = -(DirX[d] * ux + DirZ[d] * uz) / speed;
                        if (facing < 0f) facing = 0f;
                        float effective = speed * (glancing + (1f - glancing) * facing);
                        float effSq = effective * effective;
                        if (effSq > bestEffSq)
                        {
                            bestEffSq = effSq;
                            bestCell = c;
                        }
                    }
                }
                if (bestCell < 0) continue;
                float kelvin = engine.TryGetTemperatureSnapshot(bestCell, out float celsius) ? celsius + 273.15f : StandardAirKelvin;

                float airPressure = VacuumEnvironment.LocalPressureRatio(engine, bestCell);
                float density = Mathf.Clamp(airPressure * StandardAirKelvin / Mathf.Max(150f, kelvin), 0f, 2f);
                float q = density * gustSq * bestEffSq * wallWindScale;
                demand[m] = q;
                if (q > threshold) possible = true;
            }
            return possible;
        }

        private float SurfacePressureRatio(Map map)
        {

            return AtmosphereMapComponent.AmbientPressureRatio(map);
        }

                private void RefreshHitPointsSlice(LocalAtmosphereSettings settings)
        {
            if (count == 0) return;
            int per = (count + RefreshSlices - 1) / RefreshSlices;
            int start = refreshCursor;
            int end = Mathf.Min(count, start + per);
            RefreshRange(settings, start, end);
            refreshCursor = end >= count ? 0 : end;
        }

                private void RefreshHitPoints(LocalAtmosphereSettings settings)
        {
            RefreshRange(settings, 0, count);
        }

        private void RefreshRange(LocalAtmosphereSettings settings, int start, int end)
        {
            float baseSpeed = Mathf.Max(0f, settings.WindDamageBaseSpeed);
            float perHp = Mathf.Max(0f, settings.WindDamageSpeedPerHitPoint);
            for (int m = start; m < end; m++)
            {
                Building b = building[m];
                bool alive = b != null && !b.Destroyed && b.Spawned;
                float hp = alive ? b.HitPoints : 0f;
                hpFraction[m] = Mathf.Clamp01(hp / maxHitPoints[m]);
                float rating = Mathf.Max(0.1f, baseSpeed + perHp * hp);
                ratingQ[m] = rating * rating * windQScale[m];
            }
        }

                private void Sweep(float beta, float doorShare)
        {
            float anchor = 1f / (1f - beta);
            float quarterBeta = beta * 0.25f;
            for (int m = 0; m < count; m++)
            {
                float h = hpFraction[m];
                if (h <= 0f)
                {
                    strengthNext[m] = 0f;
                    continue;
                }
                float sum = 0f;
                int baseSlot = m * 4;
                for (int d = 0; d < 4; d++)
                {
                    int n = neighbour[baseSlot + d];
                    if (n >= 0) sum += isDoor[n] ? strength[n] * doorShare : strength[n];
                    else if (n == NeighbourAnchor) sum += anchor;
                }
                strengthNext[m] = h + quarterBeta * sum;
            }
            float[] swap = strength;
            strength = strengthNext;
            strengthNext = swap;
        }

        internal static DamageDef WindLoadDamageDef
        {
            get
            {
                if (!windLoadDamageDefResolved)
                {
                    windLoadDamageDef = DefDatabase<DamageDef>.GetNamedSilentFail("AO_WindLoad");
                    windLoadDamageDefResolved = true;
                    if (windLoadDamageDef == null)
                        Log.Error("[AtmosphereOverhaul] DamageDef AO_WindLoad is missing; wind damage is disabled.");
                }
                return windLoadDamageDef;
            }
        }

        internal static float Hash01(int seed, int cell, int tick, uint salt)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ (uint)cell * 0x85EBCA77u ^ (uint)tick * 0xC2B2AE3Du ^ salt;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (h >> 8) * (1f / 16777216f);
            }
        }

        private void EnsureCapacity(int needed)
        {
            if (cellIndex.Length >= needed) return;
            int capacity = Mathf.Max(needed, cellIndex.Length + cellIndex.Length / 2, 256);
            Array.Resize(ref cellIndex, capacity);
            Array.Resize(ref building, capacity);
            Array.Resize(ref neighbour, capacity * 4);
            Array.Resize(ref faces, capacity);
            Array.Resize(ref isDoor, capacity);
            Array.Resize(ref maxHitPoints, capacity);
            Array.Resize(ref ratingQ, capacity);
            Array.Resize(ref windQScale, capacity);
            Array.Resize(ref pressureQScale, capacity);
            Array.Resize(ref hpFraction, capacity);
            Array.Resize(ref strength, capacity);
            Array.Resize(ref strengthNext, capacity);
            Array.Resize(ref demand, capacity);
            Array.Resize(ref lastLoad, capacity);
            Array.Resize(ref causeHpa, capacity);
            Array.Resize(ref lastCapacity, capacity);
            Array.Resize(ref lastRiskPerHour, capacity);
            Array.Resize(ref pendingDamage, capacity);
            Array.Resize(ref ownFan, capacity);
            Array.Resize(ref ownJet, capacity);
            Array.Resize(ref blockOf, capacity);
            Array.Resize(ref pressureLoad, capacity);
            Array.Resize(ref approach, capacity * 12);
        }
    }
}
