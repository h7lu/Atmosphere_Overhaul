using System.Collections.Generic;
using System.Text;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Pawns
{

    [DefOf]
    public static class HydrationDefOf
    {
        public static NeedDef AO_Hydration;
        public static HediffDef AO_Dehydration;
        public static JobDef AO_DrinkWater;
        public static StatDef AO_HydrationRateFactor;

        static HydrationDefOf() { DefOfHelper.EnsureInitializedInCtor(typeof(HydrationDefOf)); }
    }

        public sealed class HydrationExtension : DefModExtension
    {
                public float waterKgPerUnit = -1f;
    }

        public sealed class StatPart_GenderFactor : StatPart
    {
        public float maleFactor = 1.1f;
        public float femaleFactor = 0.9f;

        private float Factor(StatRequest req)
        {
            if (!(req.Thing is Pawn pawn)) return 1f;
            if (pawn.gender == Gender.Male) return maleFactor;
            if (pawn.gender == Gender.Female) return femaleFactor;
            return 1f;
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            val *= Factor(req);
        }

        public override string ExplanationPart(StatRequest req)
        {
            float f = Factor(req);
            if (Mathf.Approximately(f, 1f)) return null;
            return ((Pawn)req.Thing).gender.GetLabel().CapitalizeFirst() + ": x" + f.ToStringPercent();
        }
    }

    public sealed class Need_Hydration : Need
    {
        private float fallPerTick = -1f;
        private float heatFactor = 1f;
        private float dryFactor = 1f;
        private float forageFactor = 1f;

        public Need_Hydration(Pawn pawn) : base(pawn) { }

        public float PercentageWantDrink => pawn.RaceProps.FoodLevelPercentageWantEat;
        public float PercentageThreshThirsty => pawn.RaceProps.FoodLevelPercentageWantEat * 0.8f;
        public float PercentageThreshUrgentlyThirsty => pawn.RaceProps.FoodLevelPercentageWantEat * 0.4f;
        public float WaterWanted => Mathf.Max(0f, MaxLevel - CurLevel);

                public void AddWater(float levels)
        {
            if (levels > 0f) CurLevel += levels;
        }
        public bool Dehydrated => CurCategory == HungerCategory.Starving;

                public HungerCategory CurCategory
        {
            get
            {
                float p = CurLevelPercentage;
                if (p <= 0f) return HungerCategory.Starving;
                if (p < PercentageThreshUrgentlyThirsty) return HungerCategory.UrgentlyHungry;
                if (p < PercentageThreshThirsty) return HungerCategory.Hungry;
                return HungerCategory.Fed;
            }
        }

                public override float MaxLevel
        {
            get
            {
                if (Current.ProgramState != ProgramState.Playing)
                    return HydrationUtility.CapacityPerNutrition * pawn.BodySize * pawn.ageTracker.CurLifeStage.foodMaxFactor;
                return HydrationUtility.CapacityPerNutrition * pawn.GetStatValue(StatDefOf.MaxNutrition, true, 15);
            }
        }

                protected override bool IsFrozen =>
            base.IsFrozen || pawn.Deathresting || !pawn.SpawnedOrAnyParentSpawned && !pawn.IsCaravanMember();

        public override int GUIChangeArrow
        {
            get
            {
                if (pawn.CurJobDef == HydrationDefOf.AO_DrinkWater) return 1;
                return FallPerTick > 0f ? -1 : 0;
            }
        }

        public float FallPerTick
        {
            get
            {
                if (fallPerTick < 0f) UpdateRates();
                return fallPerTick;
            }
        }

        private void UpdateRates()
        {
            HydrationUtility.ClimateFactors(pawn, out heatFactor, out dryFactor);
            forageFactor = 1f;
            Caravan caravan = pawn.GetCaravan();
            if (caravan != null) forageFactor = 1f - CaravanWater.ForageCoverage(caravan.Tile);
            fallPerTick = Mathf.Max(0f, HydrationUtility.BaseFallPerTick(pawn) * heatFactor * dryFactor * forageFactor);
        }

        public override void NeedInterval()
        {
            if (!IsFrozen)
            {
                UpdateRates();
                CurLevel -= fallPerTick * 150f;
                Caravan caravan = pawn.GetCaravan();
                if (caravan != null) CaravanWater.TryDrink(caravan, pawn, this);
            }
            HediffDef dehydration = HydrationDefOf.AO_Dehydration;
            if (dehydration == null || IsFrozen) return;
            float perInterval = HydrationUtility.DehydrationSeverityPerInterval
                * Mathf.Lerp(0.8f, 1.2f, Rand.ValueSeeded(pawn.thingIDNumber ^ 0x5A71E3));
            if (Dehydrated)
                HealthUtility.AdjustSeverity(pawn, dehydration, perInterval * heatFactor);
            else
                HealthUtility.AdjustSeverity(pawn, dehydration, -perInterval * HydrationUtility.DehydrationRecoveryFactor);
        }

        public override void SetInitialLevel()
        {
            CurLevelPercentage = pawn.RaceProps.Humanlike ? 0.8f : Rand.Range(0.5f, 0.9f);
        }

        public override void OnNeedRemoved()
        {
            HediffDef dehydration = HydrationDefOf.AO_Dehydration;
            if (dehydration != null && pawn.health.hediffSet.TryGetHediff(dehydration, out Hediff h))
                pawn.health.RemoveHediff(h);
        }

        public override string GetTipString()
        {
            var sb = new StringBuilder();
            sb.Append((LabelCap + ": " + CurLevelPercentage.ToStringPercent()).Colorize(ColoredText.TipSectionTitleColor));
            sb.Append(" (").Append((CurLevel * HydrationUtility.LitresPerLevel).ToString("0.##")).Append(" / ")
              .Append((MaxLevel * HydrationUtility.LitresPerLevel).ToString("0.##")).AppendLine(" L)");
            sb.AppendLine(def.description);
            sb.AppendLine();
            sb.Append("AO_HydrationTipRate".Translate((FallPerTick * GenDate.TicksPerDay * HydrationUtility.LitresPerLevel).ToString("0.#")));
            if (heatFactor > 1.01f) sb.AppendLine().Append("AO_HydrationTipHeat".Translate(heatFactor.ToStringPercent("F0")));
            if (Mathf.Abs(dryFactor - 1f) > 0.01f) sb.AppendLine().Append("AO_HydrationTipDry".Translate(dryFactor.ToStringPercent("F0")));
            if (forageFactor < 0.99f) sb.AppendLine().Append("AO_HydrationTipForage".Translate((1f - forageFactor).ToStringPercent("F0")));
            return sb.ToString();
        }

        public override void DrawOnGUI(Rect rect, int maxThresholdMarkers = int.MaxValue, float customMargin = -1f,
            bool drawArrows = true, bool doTooltip = true, Rect? rectForTooltip = null, bool drawLabel = true)
        {
            if (threshPercents == null) threshPercents = new List<float>();
            threshPercents.Clear();
            threshPercents.Add(PercentageThreshThirsty);
            threshPercents.Add(PercentageThreshUrgentlyThirsty);
            base.DrawOnGUI(rect, maxThresholdMarkers, customMargin, drawArrows, doTooltip, rectForTooltip, drawLabel);
        }
    }

    public static class HydrationUtility
    {
                public const float LitresPerLevel = 1.09375f;
                public const float CapacityLitres = 1f;
        public const float CapacityPerNutrition = CapacityLitres / LitresPerLevel;
                public const float LevelPerWaterUnit = WaterMath.KgPerUnit / LitresPerLevel;
                public const float DehydrationSeverityPerInterval = 3.4f * 0.0011325f;
                public const float DehydrationRecoveryFactor = 5f;
                public const float DrinkTicksPerLevel = 300f;

        public static Need_Hydration NeedOf(Pawn pawn)
        {
            if (pawn?.needs == null || HydrationDefOf.AO_Hydration == null) return null;
            return pawn.needs.TryGetNeed(HydrationDefOf.AO_Hydration) as Need_Hydration;
        }

        public static bool Enabled => AtmosphereOverhaulSettings.ThirstScale > 0f;

                public static bool ShouldHave(Pawn pawn)
        {
            if (!Enabled) return false;
            RaceProperties race = pawn.RaceProps;
            return race != null && race.EatsFood && race.IsFlesh;
        }

                public static float BaseFallPerTick(Pawn pawn)
        {
            float metabolism = pawn.needs?.food != null
                ? pawn.needs.food.FoodFallPerTickAssumingCategory(HungerCategory.Fed, true)
                : Need_Food.BaseHungerRate(pawn.ageTracker.CurLifeStage, pawn.def);
            float stat = HydrationDefOf.AO_HydrationRateFactor != null
                ? pawn.GetStatValue(HydrationDefOf.AO_HydrationRateFactor, true, 250) : 1f;
            return metabolism * stat * AtmosphereOverhaulSettings.ThirstScale;
        }

                public static void ClimateFactors(Pawn pawn, out float heat, out float dry)
        {
            heat = 1f;
            dry = HumidityFactor(0.5f, 20f);
            if (pawn == null) return;
            float comfyMax = pawn.GetStatValue(StatDefOf.ComfyTemperatureMax, true, 250);
            if (pawn.Spawned)
            {
                heat = 1f + Mathf.Clamp(pawn.AmbientTemperature - comfyMax, 0f, 30f) * 0.1f;
                if (AtmosphereInterface.TryGetRelativeHumidity(pawn.Map, pawn.Position, out float rh01))
                    dry = HumidityFactor(rh01, pawn.Position.GetTemperature(pawn.Map));
                return;
            }
            Caravan caravan = pawn.GetCaravan();
            if (caravan == null) return;
            heat = 1f + Mathf.Clamp(pawn.AmbientTemperature - comfyMax, 0f, 30f) * 0.1f;
            if (GlobalAtmosphereInterface.TryGetSample(caravan.Tile, out var sample))
                dry = HumidityFactor(Mathf.Clamp01(sample.LowerHumidity01), sample.LowerTemperatureCelsius);
        }

        public const float EvaporativeShare = 0.25f;
        public const float SkinCelsius = 34f;

                public static float HumidityFactor(float rh01, float airCelsius)
        {
            float eAir = Mathf.Clamp01(rh01) * SaturationHpa(airCelsius);
            float eSkin = SaturationHpa(SkinCelsius);
            return 1f - EvaporativeShare * Mathf.Clamp01(eAir / eSkin);
        }

        private static float SaturationHpa(float c)
        {
            return 6.112f * Mathf.Exp(17.62f * c / (243.12f + c));
        }

                public static float HydrationFromIngesting(ThingDef def, float nutrition)
        {
            return WaterKgPerNutrition(def) * nutrition / LitresPerLevel;
        }

        private static readonly Dictionary<ThingDef, float> waterKgPerNutrition = new Dictionary<ThingDef, float>();

                public static float WaterKgPerNutrition(ThingDef def)
        {
            if (waterKgPerNutrition.TryGetValue(def, out float w)) return w;
            w = 0f;
            IngestibleProperties ing = def.ingestible;
            if (ing != null)
            {
                float unitNutrition = ing.CachedNutrition;
                HydrationExtension ext = def.GetModExtension<HydrationExtension>();
                if (ext != null && ext.waterKgPerUnit >= 0f)
                {
                    w = unitNutrition > 0.0001f ? ext.waterKgPerUnit / unitNutrition : 0f;
                }
                else if (def.category == ThingCategory.Plant || def.IsCorpse)
                {
                    w = MeatKgPerNutrition * WaterFraction(def.IsCorpse ? 2.5f : 1.5f);
                }
                else if (unitNutrition > 0.0001f)
                {
                    float kgPerNutrition = def.GetStatValueAbstract(StatDefOf.Mass) / unitNutrition;
                    float fraction;
                    if ((ing.foodType & FoodTypeFlags.Fluid) != 0) fraction = FluidWaterFraction;
                    else
                    {
                        CompProperties_Rottable rot = def.GetCompProperties<CompProperties_Rottable>();
                        fraction = rot != null ? WaterFraction(rot.daysToRotStart) : 0f;
                    }
                    w = kgPerNutrition * fraction;
                }
            }
            waterKgPerNutrition[def] = w;
            return w;
        }

        public const float MeatKgPerNutrition = 0.6f;
        public const float FluidWaterFraction = 0.9f;

                public static float WaterFraction(float daysToRot)
        {
            return daysToRot > 0f ? 0.8f * 4f / (4f + daysToRot) : 0f;
        }

        public static bool MayUseColonyWater(Pawn pawn)
        {
            if (pawn.Faction == Faction.OfPlayer) return true;
            if (pawn.HostFaction == Faction.OfPlayer) return true;
            return false;
        }

                public static bool Wants(Need_Hydration need, HungerCategory minCategory, float maxLevelPercentage)
        {
            if (need == null) return false;
            if ((int)need.CurCategory < (int)minCategory) return false;
            if (need.CurLevelPercentage > maxLevelPercentage) return false;
            return need.CurLevelPercentage < need.PercentageWantDrink;
        }

                public static Thing FindWaterItem(Pawn getter, Pawn forPawn = null, int minFree = 1)
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null || getter.Map == null) return null;
            return GenClosest.ClosestThingReachable(getter.Position, getter.Map, ThingRequest.ForDef(water),
                PathEndMode.ClosestTouch, TraverseParms.For(getter), 9999f,
                t => !t.IsForbidden(getter) && !t.IsBurning() && getter.CanReserve(t, 10, 1)
                    && (minFree <= 1 || getter.Map.reservationManager.CanReserveStack(getter, t, 10) >= minFree));
        }

                public static Job TryMakeDrinkJob(Pawn pawn)
        {
            Need_Hydration need = NeedOf(pawn);
            if (need == null || pawn.Map == null) return null;
            Job carried = CarriedWater.TryMakeJob(pawn, need);
            if (carried != null) return carried;
            Job job = HydrationHooks.DrinkJob != null ? HydrationHooks.DrinkJob(pawn, need) : FindDrinkJob(pawn, need);
            if (job == null && IsWildAnimal(pawn))
            {
                job = HydrationHooks.ColonyDrinkJob != null ? HydrationHooks.ColonyDrinkJob(pawn, need) : FindDrinkJob(pawn, need, true);
                if (job == null && !DrinkSpots.TryFind(pawn, out _, out _)) job = LeaveForWater(pawn);
            }
            return job;
        }

        public static bool IsWildAnimal(Pawn pawn)
        {
            return pawn.Faction == null && pawn.RaceProps.Animal && !pawn.IsPrisoner && pawn.MentalStateDef == null;
        }

                private static Job LeaveForWater(Pawn pawn)
        {
            if (!RCellFinder.TryFindBestExitSpot(pawn, out IntVec3 exit, TraverseMode.ByPawn)) return null;
            Job job = JobMaker.MakeJob(JobDefOf.Goto, exit);
            job.exitMapOnArrival = true;
            job.locomotionUrgency = LocomotionUrgency.Walk;
            return job;
        }

        private static Job FindDrinkJob(Pawn pawn, Need_Hydration need, bool colonyFallback = false)
        {
            IntVec3 pos = pawn.Position;
            Thing item = MayUseColonyWater(pawn) || colonyFallback ? FindWaterItem(pawn) : null;
            bool haveSpot = DrinkSpots.TryFind(pawn, out IntVec3 stand, out IntVec3 waterCell);
            if (item == null && !haveSpot) return null;
            if (item != null && UnitsWanted(need, item.stackCount) < 1) item = null;
            if (item == null && !haveSpot) return null;
            if (item != null && (!haveSpot || item.Position.DistanceToSquared(pos) <= stand.DistanceToSquared(pos)))
            {
                Job job = JobMaker.MakeJob(HydrationDefOf.AO_DrinkWater, item);
                job.count = UnitsWanted(need, item.stackCount);
                return job;
            }
            return JobMaker.MakeJob(HydrationDefOf.AO_DrinkWater, stand, waterCell);
        }

                public static int UnitsWanted(Need_Hydration need, int available)
        {
            int fit = Mathf.FloorToInt(need.WaterWanted / LevelPerWaterUnit + 0.0001f);
            if (fit < 1 && need.MaxLevel < LevelPerWaterUnit) fit = 1;
            return Mathf.Min(fit, Mathf.Max(0, available));
        }
    }

        public static class DrinkSpots
    {
        private const int RebuildTicks = GenDate.TicksPerHour;
        private const int RegionsNear = 300;
        private const int RegionsAll = 9999;

        private sealed class Cache
        {
            public Map map;
            public int builtTick = -999999;
            public int count;
                        public int[] waterOf;
        }

        private static readonly Dictionary<int, Cache> caches = new Dictionary<int, Cache>();
        private static readonly Dictionary<TerrainDef, bool> drinkable = new Dictionary<TerrainDef, bool>();

        private static Cache searchCache;
        private static Pawn searchPawn;
        private static IntVec3 searchOrigin;
        private static float searchRangeSq;
        private static readonly System.Predicate<Region> RegionHasSpot = RegionValidator;

                public static void Forget(Map map) { if (map != null) caches.Remove(map.uniqueID); }
        public static void ClearAll() { caches.Clear(); }

        public static bool Drinkable(TerrainDef terrain)
        {
            if (terrain == null) return false;
            if (drinkable.TryGetValue(terrain, out bool ok)) return ok;
            AtmosphereTerrainExtension ext = terrain.GetModExtension<AtmosphereTerrainExtension>();
            if (ext != null && ext.drinkable >= 0) ok = ext.drinkable > 0;
            else ok = terrain.IsWater && terrain.waterBodyType == WaterBodyType.Freshwater;
            drinkable[terrain] = ok;
            return ok;
        }

        public static bool DrinkableAt(IntVec3 c, Map map)
        {
            if (map.terrainGrid.FoundationAt(c) != null) return false;
            if (!Drinkable(map.terrainGrid.TerrainAt(c))) return false;
            return !c.IsPolluted(map);
        }

        private static Cache Get(Map map)
        {
            if (!caches.TryGetValue(map.uniqueID, out Cache cache) || cache.map != map)
            {
                cache = new Cache { map = map };
                caches[map.uniqueID] = cache;
            }
            int now = Find.TickManager.TicksGame;
            if (now - cache.builtTick >= RebuildTicks) Rebuild(cache, now);
            return cache;
        }

        private static void Rebuild(Cache cache, int now)
        {
            Map map = cache.map;
            cache.builtTick = now;
            CellIndices indices = map.cellIndices;
            int n = indices.NumGridCells;
            if (cache.waterOf == null || cache.waterOf.Length != n) cache.waterOf = new int[n];
            int[] waterOf = cache.waterOf;
            for (int i = 0; i < n; i++) waterOf[i] = -1;
            int count = 0;
            for (int i = 0; i < n; i++)
            {
                IntVec3 c = indices.IndexToCell(i);
                if (!DrinkableAt(c, map)) continue;
                if (c.Standable(map))
                {
                    if (waterOf[i] < 0) count++;
                    waterOf[i] = i;
                    continue;
                }
                for (int d = 0; d < 4; d++)
                {
                    IntVec3 s = c + GenAdj.CardinalDirections[d];
                    if (!s.InBounds(map) || DrinkableAt(s, map) || !s.Standable(map)) continue;
                    int si = indices.CellToIndex(s);
                    if (waterOf[si] >= 0) continue;
                    waterOf[si] = i;
                    count++;
                }
            }
            cache.count = count;
        }

                public static string WhyNotDrinkable(IntVec3 c, Map map)
        {
            TerrainDef t = map.terrainGrid.TerrainAt(c);
            if (t == null || !t.IsWater) return null;
            if (map.terrainGrid.FoundationAt(c) != null) return "AO_WaterNot_Bridge".Translate();
            if (!Drinkable(t)) return "AO_WaterNot_Salt".Translate();
            if (c.IsPolluted(map)) return "AO_WaterNot_Polluted".Translate();
            return null;
        }

                public static bool TryFind(Pawn pawn, out IntVec3 stand, out IntVec3 water)
        {
            return TryFindFrom(pawn, pawn.Position, 9999f, out stand, out water);
        }

                public static bool TryFindFrom(Pawn pawn, IntVec3 origin, float maxRadius, out IntVec3 stand, out IntVec3 water)
        {
            stand = IntVec3.Invalid;
            water = IntVec3.Invalid;
            Map map = pawn.Map;
            if (map == null) return false;
            Cache cache = Get(map);
            if (cache.count == 0) return false;
            Region root = origin.InBounds(map) ? origin.GetRegion(map) : null;
            if (root == null) root = pawn.GetRegion();
            if (root == null) return false;

            searchCache = cache;
            searchPawn = pawn;
            searchOrigin = origin;
            searchRangeSq = maxRadius >= 999f ? float.MaxValue : maxRadius * maxRadius;
            try
            {
                int maxRegions = maxRadius >= 999f ? RegionsAll : RegionsNear;
                if (!CellFinder.TryFindClosestRegionWith(root, TraverseParms.For(pawn, Danger.Some), RegionHasSpot, maxRegions,
                        out Region found))
                    return false;
                float best = float.MaxValue;
                foreach (IntVec3 c in found.Cells)
                {
                    if (!SpotValid(c)) continue;
                    float d = (c - origin).LengthHorizontalSquared;
                    if (d >= best) continue;
                    best = d;
                    stand = c;
                }
                if (!stand.IsValid) return false;

                if (root != pawn.GetRegion() && !pawn.CanReach(stand, PathEndMode.OnCell, Danger.Some))
                {
                    stand = IntVec3.Invalid;
                    return false;
                }
                water = map.cellIndices.IndexToCell(cache.waterOf[map.cellIndices.CellToIndex(stand)]);
                return true;
            }
            finally
            {
                searchCache = null;
                searchPawn = null;
            }
        }

        private static bool RegionValidator(Region r)
        {
            if (r.IsForbiddenEntirely(searchPawn)) return false;
            if (searchRangeSq < float.MaxValue && r.extentsClose.ClosestDistSquaredTo(searchOrigin) > searchRangeSq) return false;
            foreach (IntVec3 c in r.Cells)
                if (SpotValid(c)) return true;
            return false;
        }

        private static bool SpotValid(IntVec3 c)
        {
            Cache cache = searchCache;
            Map map = cache.map;
            if (cache.waterOf[map.cellIndices.CellToIndex(c)] < 0) return false;
            if (searchRangeSq < float.MaxValue && (c - searchOrigin).LengthHorizontalSquared > searchRangeSq) return false;
            if (c.IsForbidden(searchPawn)) return false;
            return searchPawn.CanReserve(c);
        }
    }
        public class JobDriver_DrinkWater : JobDriver
    {
        private const TargetIndex SourceInd = TargetIndex.A;
        private const TargetIndex WaterCellInd = TargetIndex.B;

        private bool FromItem => job.GetTarget(SourceInd).HasThing;
        private bool Carried => FromItem && CarriedWater.IsCarried(pawn, job.GetTarget(SourceInd).Thing);

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (Carried) return true;
            if (FromItem) return pawn.Reserve(job.GetTarget(SourceInd), job, 10, job.count, null, errorOnFailed);
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            Need_Hydration need = HydrationUtility.NeedOf(pawn);
            this.FailOn(() => HydrationUtility.NeedOf(pawn) == null);
            if (Carried)
            {

            }
            else if (FromItem)
            {
                this.FailOnDespawnedNullOrForbidden(SourceInd);
                yield return Toils_Goto.GotoThing(SourceInd, PathEndMode.ClosestTouch);
            }
            else
            {
                yield return Toils_Goto.GotoCell(SourceInd, PathEndMode.OnCell);
            }

            float wanted = need != null ? need.WaterWanted : 0f;
            if (FromItem) wanted = job.count * HydrationUtility.LevelPerWaterUnit;
            Toil drink = ToilMaker.MakeToil("AO_DrinkWater");
            drink.defaultCompleteMode = ToilCompleteMode.Delay;
            drink.defaultDuration = Mathf.Max(120, Mathf.RoundToInt(wanted * HydrationUtility.DrinkTicksPerLevel));
            drink.handlingFacing = true;
            drink.tickAction = () =>
            {
                if (Carried) return;
                LocalTargetInfo look = FromItem ? job.GetTarget(SourceInd) : job.GetTarget(WaterCellInd);
                if (look.IsValid) pawn.rotationTracker.FaceTarget(look);
            };
            if (!Carried) drink.WithProgressBarToilDelay(SourceInd);
            yield return drink;

            Toil finish = ToilMaker.MakeToil("AO_DrinkWaterFinish");
            finish.defaultCompleteMode = ToilCompleteMode.Instant;
            finish.initAction = () => Finish();
            yield return finish;
        }

        private void Finish()
        {
            Need_Hydration need = HydrationUtility.NeedOf(pawn);
            if (need == null) return;
            if (FromItem)
            {
                Thing stack = job.GetTarget(SourceInd).Thing;
                if (stack == null || stack.Destroyed) return;
                int units = job.playerForced
                    ? Mathf.Min(job.count, stack.stackCount)
                    : Mathf.Min(job.count, HydrationUtility.UnitsWanted(need, stack.stackCount));
                if (units < 1) return;
                Thing taken = stack.SplitOff(units);
                HydrationHooks.DrankUnits?.Invoke(pawn, taken);
                if (!taken.Destroyed) taken.Destroy();
                need.AddWater(units * HydrationUtility.LevelPerWaterUnit);
                return;
            }
            need.CurLevel = need.MaxLevel;
            HydrationHooks.DrankFromCell?.Invoke(pawn, job.GetTarget(WaterCellInd).Cell);
        }
    }

        public class ThoughtWorker_NeedWater : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            Need_Hydration need = HydrationUtility.NeedOf(p);
            if (need == null) return ThoughtState.Inactive;
            switch (need.CurCategory)
            {
                case HungerCategory.Hungry: return ThoughtState.ActiveAtStage(0);
                case HungerCategory.UrgentlyHungry: return ThoughtState.ActiveAtStage(1);
                case HungerCategory.Starving:
                    int stage = HydrationDefOf.AO_Dehydration != null
                        ? p.health.hediffSet.GetFirstHediffOfDef(HydrationDefOf.AO_Dehydration)?.CurStageIndex ?? 0 : 0;
                    return ThoughtState.ActiveAtStage(Mathf.Min(2 + stage, def.stages.Count - 1));
                default: return ThoughtState.Inactive;
            }
        }
    }
}
