using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Pawns;
using DubsBadHygiene;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.DBH
{
    [DefOf]
    public static class DbhDefOf
    {
        public static JobDef AO_DrinkAtFixture;
        static DbhDefOf() { DefOfHelper.EnsureInitializedInCtor(typeof(DbhDefOf)); }
    }

        public static class DbhDrinking
    {
        private static readonly FixtureType[] HumanTypes = { FixtureType.Basin, FixtureType.Bath };
        private static readonly FixtureType[] AnimalTypes = { FixtureType.Basin, FixtureType.Toilet };
        private static readonly List<Thing> candidates = new List<Thing>();

        public const float BottleLitres = 0.5f;

        private static bool colonyFallback;

        public static Job ColonyDrinkJob(Pawn pawn, Need_Hydration need)
        {
            colonyFallback = true;
            try { return DrinkJob(pawn, need); }
            finally { colonyFallback = false; }
        }

        public static Job DrinkJob(Pawn pawn, Need_Hydration need)
        {
            Map map = pawn.Map;
            float level = need.CurLevelPercentage;
            bool urgent = need.Dehydrated;
            float range = level <= 0.1f ? 9999f : level <= 0.2f ? 40f : level <= 0.3f ? 30f : 20f;
            if (urgent || colonyFallback) range = 9999f;
            LocomotionUrgency speed = urgent ? LocomotionUrgency.Sprint : LocomotionUrgency.Jog;

            candidates.Clear();
            bool animal = pawn.RaceProps.Animal;
            if ((HydrationUtility.MayUseColonyWater(pawn) || colonyFallback) && AO_WaterDefOf.AO_Water != null)
            {
                List<Thing> water = map.listerThings.ThingsOfDef(AO_WaterDefOf.AO_Water);
                for (int i = 0; i < water.Count; i++)
                    if (HydrationUtility.UnitsWanted(need, water[i].stackCount) >= 1 && ItemUsable(water[i], pawn)) candidates.Add(water[i]);
                if (!animal)
                {
                    foreach (ThingDef drink in WaterExt.Drinks)
                    {
                        WaterExt ext = drink.GetModExtension<WaterExt>();
                        if (ext == null || !ext.SeekForThirst) continue;
                        List<Thing> things = map.listerThings.ThingsOfDef(drink);
                        for (int i = 0; i < things.Count; i++) if (ItemUsable(things[i], pawn)) candidates.Add(things[i]);
                    }
                }
            }
            foreach (Thing f in SanitationUtil.AllFixtures(map))
                if (FixtureUsable(f, pawn, urgent, animal ? AnimalTypes : HumanTypes)) candidates.Add(f);

            if (!animal || pawn.Faction == Faction.OfPlayer || colonyFallback)
            {
                List<Building> buildings = map.listerBuildings.allBuildingsColonist;
                for (int i = 0; i < buildings.Count; i++)
                    if (WellUsable(buildings[i], pawn, urgent)) candidates.Add(buildings[i]);
            }

            Thing best = null;
            if (candidates.Count > 0)
                best = GenClosest.ClosestThing_Global_Reachable(pawn.Position, map, candidates, PathEndMode.Touch,
                    TraverseParms.For(pawn), range, t => UsableNow(t, pawn, urgent, range), Priority);
            candidates.Clear();

            Job job = null;
            if (best != null)
            {
                if (best.def == AO_WaterDefOf.AO_Water)
                {
                    job = JobMaker.MakeJob(HydrationDefOf.AO_DrinkWater, best);
                    job.count = HydrationUtility.UnitsWanted(need, best.stackCount);
                }
                else if (best.def.HasModExtension<WaterExt>())
                {
                    job = JobMaker.MakeJob(JobDefOf.Ingest, best);
                    job.count = 1;
                }
                else job = JobMaker.MakeJob(DbhDefOf.AO_DrinkAtFixture, best);
            }
            else if (DrinkSpots.TryFindFrom(pawn, pawn.Position, range, out IntVec3 stand, out IntVec3 cell))
                job = JobMaker.MakeJob(HydrationDefOf.AO_DrinkWater, stand, cell);
            if (job != null) job.locomotionUrgency = speed;
            return job;
        }

        private static bool ItemUsable(Thing t, Pawn pawn)
        {
            return t.Spawned && !t.IsForbidden(pawn) && !t.IsBurning();
        }

                private static bool WellUsable(Thing x, Pawn pawn, bool urgent)
        {
            if (x == null || !x.Spawned || x.TryGetComp<CompBaseWell>() == null || x.IsForbidden(pawn) || x.IsBurning()) return false;
            if (!urgent && DbhFetching.AvailableLitres(x, out ContaminationLevel q) > 0f && q == ContaminationLevel.Contaminated) return false;
            return pawn.CanReach(x, PathEndMode.Touch, Danger.Deadly);
        }

                private static bool FixtureUsable(Thing x, Pawn pawn, bool urgent, FixtureType[] types)
        {
            if (!(x is Building_AssignableFixture f) || !x.Spawned) return false;
            if (!urgent && !pawn.IsPrisonerOfColony && !x.IsSociallyProper(pawn, false)) return false;
            bool typeOk = false;
            for (int i = 0; i < types.Length; i++) if (f.fixture == types[i]) typeOk = true;
            if (!typeOk && !(x is Building_washbucket)) return false;
            if (!f.Working().Accepted) return false;

            if (!(pawn.RaceProps.Animal && (pawn.Faction == Faction.OfPlayer || colonyFallback)) && !f.PawnAllowed(pawn).Accepted) return false;
            if (!urgent && f.pipe != null && f.pipe.pipeNet != null && f.pipe.pipeNet.IsNetContaminated()) return false;
            if (x.IsForbidden(pawn)) return false;
            return pawn.CanReach(x, PathEndMode.Touch, Danger.Deadly);
        }

                private static bool UsableNow(Thing x, Pawn pawn, bool urgent, float range)
        {
            if (x.IsBurning()) return false;
            if (x is Building_AssignableFixture f)
            {
                if (!pawn.CanReserve(x)) return false;
                if (!urgent && Occupied(f, pawn)) return false;
            }
            else if (!pawn.CanReserve(x, 10, 1)) return false;
            return urgent || x.Position.DistanceTo(pawn.Position) <= range;
        }

        private static bool Occupied(Building_AssignableFixture fixture, Pawn checker)
        {
            if (!fixture.OccupancyCheck) return false;
            Room room = fixture.GetRoom();
            if (room == null) return false;
            Map map = fixture.Map;
            foreach (Thing t in room.ContainedAndAdjacentThings)
            {
                if (t is Pawn p && p != checker) return true;
                if (map.reservationManager.IsReservedByAnyoneOf(t, checker.Faction)) return true;
            }
            return false;
        }

        private static float Priority(Thing x)
        {
            if (x.def == AO_WaterDefOf.AO_Water || x.def.HasModExtension<WaterExt>()) return 9f;
            if (x is Building_washbucket) return 9f;
            if (x.TryGetComp<CompBaseWell>() != null) return 4f;
            if (x is Building_AssignableFixture f)
            {
                if (f.fixture == FixtureType.Bath) return 5f;
                if (f.fixture == FixtureType.Basin) return f.Quality == FixtureQuality.shabby ? 6f : 9f;
            }
            return 1f;
        }

                public static void DrankFromCell(Pawn pawn, IntVec3 cell)
        {
            if (pawn?.Map == null || !cell.InBounds(pawn.Map)) return;
            SanitationUtil.ContaminationCheckDrinking(pawn, SanitationUtil.CheckContaminationCell(cell, pawn.Map));
        }

                public static void DrankUnits(Pawn pawn, Thing units)
        {
            if (pawn == null || units == null) return;
            SanitationUtil.ContaminationCheckDrinking(pawn, DbhWaterQuality.Of(units));
        }
    }

        public class JobDriver_DrinkAtFixture : JobDriver
    {
        private ContaminationLevel quality = ContaminationLevel.Treated;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref quality, "aoWaterQuality", ContaminationLevel.Treated);
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, job.targetA.Thing is Building_AssignableFixture || job.targetA.Thing is Building_washbucket ? 1 : 4, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedNullOrForbidden(TargetIndex.A);
            this.FailOn(() => HydrationUtility.NeedOf(pawn) == null);
            this.FailOn(() => job.targetA.Thing is Building_AssignableFixture f && !f.Working().Accepted);
            yield return Toils_Goto.GotoThing(TargetIndex.A,
                job.targetA.Thing.def.hasInteractionCell ? PathEndMode.InteractionCell : PathEndMode.Touch);

            Need_Hydration need = HydrationUtility.NeedOf(pawn);
            float wanted = need != null ? need.WaterWanted : 0f;
            Toil drink = ToilMaker.MakeToil("AO_DrinkAtFixture");
            drink.initAction = () =>
            {
                if (!Draw(wanted * HydrationUtility.LitresPerLevel)) EndJobWith(JobCondition.Incompletable);
            };
            drink.defaultCompleteMode = ToilCompleteMode.Delay;
            drink.defaultDuration = Mathf.Max(120, Mathf.RoundToInt(wanted * HydrationUtility.DrinkTicksPerLevel));
            drink.handlingFacing = true;
            drink.tickAction = () => pawn.rotationTracker.FaceTarget(job.targetA);
            drink.WithProgressBarToilDelay(TargetIndex.A);
            yield return drink;

            Toil finish = ToilMaker.MakeToil("AO_DrinkAtFixtureFinish");
            finish.defaultCompleteMode = ToilCompleteMode.Instant;
            finish.initAction = () =>
            {
                Need_Hydration n = HydrationUtility.NeedOf(pawn);
                if (n == null) return;
                n.CurLevel = n.MaxLevel;
                SanitationUtil.ContaminationCheckDrinking(pawn, quality);
            };
            yield return finish;
        }

        private bool Draw(float litres)
        {
            Thing t = job.targetA.Thing;
            if (t is Building_washbucket bucket)
            {
                bucket.UseBucket();
                quality = bucket.ContamLevel();
                return true;
            }
            CompBaseWell well = t.TryGetComp<CompBaseWell>();
            if (well != null)
            {

                quality = well.PollutionPct > 1f ? ContaminationLevel.Contaminated : ContaminationLevel.Untreated;
                return true;
            }
            CompPipe pipe = t.TryGetComp<CompPipe>();
            if (pipe == null || pipe.pipeNet == null) { quality = ContaminationLevel.Untreated; return true; }
            return pipe.pipeNet.PullWater(Mathf.Max(0.01f, litres), out quality);
        }
    }

        [HarmonyPatch(typeof(Pawn_NeedsTracker), "ShouldHaveNeed")]
    internal static class Pawn_NeedsTracker_ShouldHaveNeed_DbhThirstPatch
    {
        public static void Postfix(NeedDef nd, ref bool __result)
        {
            if (__result && nd != null && typeof(Need_Thirst).IsAssignableFrom(nd.needClass) && HydrationUtility.Enabled)
                __result = false;
        }
    }

        [HarmonyPatch(typeof(Thing), nameof(Thing.Ingested))]
    internal static class Thing_Ingested_DbhDrinkPatch
    {
        public static void Postfix(Thing __instance, Pawn ingester)
        {
            WaterExt ext = __instance?.def?.GetModExtension<WaterExt>();
            if (ext == null || ingester == null) return;
            Need_Hydration need = HydrationUtility.NeedOf(ingester);
            if (need != null) need.AddWater(ext.water * DbhDrinking.BottleLitres / HydrationUtility.LitresPerLevel);
            if (!Settings.ThirstNeed)
            {
                CompContamination c = __instance.TryGetComp<CompContamination>();
                if (c != null) SanitationUtil.ContaminationCheckDrinking(ingester, c.level);
            }
        }
    }
}
