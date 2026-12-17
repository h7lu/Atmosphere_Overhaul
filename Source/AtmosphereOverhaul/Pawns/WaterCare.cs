using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Pawns
{

    public static class WaterCareUtility
    {
        public const int DeliverUnits = 8;
        public const int MinUnitsPerPrisoner = 2;

        private static readonly List<Thing> tmpThirsty = new List<Thing>();

                public static bool IsThirsty(Pawn p)
        {
            Need_Hydration need = HydrationUtility.NeedOf(p);
            return need != null && need.CurLevelPercentage < need.PercentageThreshThirsty + 0.02f;
        }

        public static IEnumerable<Thing> SpawnedThirstyPawns(Map map)
        {
            tmpThirsty.Clear();
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
                if (IsThirsty(all[i])) tmpThirsty.Add(all[i]);
            return tmpThirsty;
        }

                public static void GiveCarried(Pawn giver, Pawn patient)
        {
            Thing carried = giver.carryTracker.CarriedThing;
            Need_Hydration need = HydrationUtility.NeedOf(patient);
            if (carried == null || need == null) return;
            int units = Mathf.Min(carried.stackCount, HydrationUtility.UnitsWanted(need, carried.stackCount));
            if (units >= 1)
            {
                need.AddWater(units * HydrationUtility.LevelPerWaterUnit);
                Thing given = units >= carried.stackCount ? carried : carried.SplitOff(units);
                HydrationHooks.DrankUnits?.Invoke(patient, given);
                given.Destroy();
            }
            if (giver.carryTracker.CarriedThing != null)
                giver.carryTracker.TryDropCarriedThing(giver.Position, ThingPlaceMode.Near, out _);
        }

                public static bool TryFindSource(Pawn carer, Pawn patient, out IntVec3 stand, out IntVec3 waterCell, out Thing building)
        {
            bool haveSpot = DrinkSpots.TryFindFrom(carer, patient.Position, 9999f, out stand, out waterCell);
            building = HydrationHooks.FindFetchSource?.Invoke(carer, patient.Position, 9999f);
            if (building != null && haveSpot
                && (stand - patient.Position).LengthHorizontalSquared < (building.Position - patient.Position).LengthHorizontalSquared)
                building = null;
            return haveSpot || building != null;
        }

        public static int WaterUnitsInRoom(Room room)
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (room == null || water == null) return 0;
            int n = 0;
            List<Region> regions = room.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                List<Thing> things = regions[i].ListerThings.ThingsOfDef(water);
                for (int k = 0; k < things.Count; k++) n += things[k].stackCount;
            }
            return n;
        }

        public static int PrisonersInRoom(Room room)
        {
            int n = 0;
            List<Region> regions = room.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                List<Thing> pawns = regions[i].ListerThings.ThingsInGroup(ThingRequestGroup.Pawn);
                for (int k = 0; k < pawns.Count; k++)
                    if (pawns[k] is Pawn p && p.IsPrisonerOfColony && HydrationUtility.NeedOf(p) != null) n++;
            }
            return n;
        }
    }

        public class WorkGiver_GiveWaterToPatient : WorkGiver_Scanner
    {
        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.Pawn);
        public override PathEndMode PathEndMode => PathEndMode.ClosestTouch;
        public override Danger MaxPathDanger(Pawn pawn) => Danger.Deadly;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            return WaterCareUtility.SpawnedThirstyPawns(pawn.Map);
        }

        protected virtual bool IsCandidate(Pawn patient)
        {
            return FeedPatientUtility.ShouldBeFed(patient) && !WardenFeedUtility.ShouldBeFed(patient);
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (!(t is Pawn patient) || patient == pawn) return false;
            if (patient.DevelopmentalStage.Baby()) return false;
            if (!WaterCareUtility.IsThirsty(patient) || !IsCandidate(patient)) return false;
            if (HydrationUtility.UnitsWanted(HydrationUtility.NeedOf(patient), int.MaxValue) < 1) return false;
            if (!pawn.CanReserve(t, 1, -1, null, forced)) return false;
            if (HydrationUtility.FindWaterItem(pawn) == null && !WaterCareUtility.TryFindSource(pawn, patient, out _, out _, out _))
            {
                JobFailReason.Is("AO_NoWater".Translate());
                return false;
            }
            return true;
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Pawn patient = (Pawn)t;
            Thing water = HydrationUtility.FindWaterItem(pawn);
            Need_Hydration need = HydrationUtility.NeedOf(patient);
            if (need == null) return null;
            if (water == null)
            {

                if (!WaterCareUtility.TryFindSource(pawn, patient, out IntVec3 stand, out IntVec3 waterCell, out Thing building)) return null;
                int wanted = HydrationUtility.UnitsWanted(need, int.MaxValue);
                if (wanted < 1) return null;
                JobDef fromSource = DefDatabase<JobDef>.GetNamed("AO_GiveWaterFromSource");
                Job fill = building != null ? JobMaker.MakeJob(fromSource, building.Position, building, patient)
                    : JobMaker.MakeJob(fromSource, stand, waterCell, patient);
                fill.count = wanted;
                return fill;
            }
            int units = HydrationUtility.UnitsWanted(need, water.stackCount);
            if (units < 1) return null;
            Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("AO_GiveWater"), water, patient);
            job.count = units;
            return job;
        }
    }

        public class WorkGiver_Warden_GiveWater : WorkGiver_GiveWaterToPatient
    {
        protected override bool IsCandidate(Pawn patient)
        {
            return patient.IsPrisonerOfColony && WardenFeedUtility.ShouldBeFed(patient);
        }
    }

        public class WorkGiver_Warden_DeliverWater : WorkGiver_Warden
    {
        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (!ShouldTakeCareOfPrisoner(pawn, t, forced)) return null;
            Pawn prisoner = (Pawn)t;
            Need_Hydration need = HydrationUtility.NeedOf(prisoner);
            if (need == null || !prisoner.guest.CanBeBroughtFood) return null;
            if (!prisoner.Position.IsInPrisonCell(prisoner.Map)) return null;
            if (WardenFeedUtility.ShouldBeFed(prisoner)) return null;
            Room room = prisoner.GetRoom();
            if (room == null) return null;
            if (WaterCareUtility.WaterUnitsInRoom(room) >= WaterCareUtility.MinUnitsPerPrisoner * WaterCareUtility.PrisonersInRoom(room))
                return null;
            if (DrinkSpots.TryFind(prisoner, out IntVec3 spot, out _) && spot.GetRoom(prisoner.Map) == room) return null;
            Thing water = HydrationUtility.FindWaterItem(pawn);
            if (water == null || water.GetRoom() == room) return null;
            Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("AO_DeliverWater"), water, prisoner);
            job.count = Mathf.Min(WaterCareUtility.DeliverUnits, water.stackCount);
            return job;
        }
    }

        public class JobDriver_GiveWater : JobDriver
    {
        private Pawn Patient => (Pawn)job.targetB.Thing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 10, job.count, null, errorOnFailed)
                && pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.B);
            this.FailOn(() => HydrationUtility.NeedOf(Patient) == null);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch).FailOnDespawnedNullOrForbidden(TargetIndex.A);
            yield return Toils_Haul.StartCarryThing(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
            yield return Toils_General.Wait(90, TargetIndex.B).WithProgressBarToilDelay(TargetIndex.B);
            Toil give = ToilMaker.MakeToil("AO_GiveWater");
            give.defaultCompleteMode = ToilCompleteMode.Instant;
            give.initAction = () => WaterCareUtility.GiveCarried(pawn, Patient);
            yield return give;
        }
    }

        public class JobDriver_GiveWaterFromSource : JobDriver
    {
        private Pawn Patient => (Pawn)job.targetC.Thing;
        private bool FromBuilding => job.targetB.HasThing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(job.targetC, job, 1, -1, null, errorOnFailed)) return false;
            return FromBuilding || pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            this.FailOnDespawnedNullOrForbidden(TargetIndex.C);
            this.FailOn(() => HydrationUtility.NeedOf(Patient) == null);
            if (FromBuilding)
            {
                this.FailOn(() => pawn.carryTracker.CarriedThing == null && (job.targetB.Thing == null || !job.targetB.Thing.Spawned));
                yield return Toils_Goto.GotoThing(TargetIndex.B,
                    job.targetB.Thing.def.hasInteractionCell ? PathEndMode.InteractionCell : PathEndMode.Touch);
            }
            else
            {
                this.FailOn(() => pawn.carryTracker.CarriedThing == null && !DrinkSpots.DrinkableAt(job.targetB.Cell, pawn.Map));
                yield return Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.OnCell);
            }
            Toil fill = Toils_General.Wait(JobDriver_FetchWater.FillTicks, TargetIndex.B);
            fill.WithProgressBarToilDelay(TargetIndex.A);
            yield return fill;

            Toil make = ToilMaker.MakeToil("AO_GiveWaterFromSourceMake");
            make.defaultCompleteMode = ToilCompleteMode.Instant;
            make.initAction = () =>
            {
                ThingDef water = AO_WaterDefOf.AO_Water;
                Need_Hydration need = HydrationUtility.NeedOf(Patient);
                if (water == null || need == null) { EndJobWith(JobCondition.Incompletable); return; }
                int count = Mathf.Max(1, Mathf.Min(job.count, pawn.carryTracker.MaxStackSpaceEver(water)));
                Thing building = FromBuilding ? job.targetB.Thing : null;
                if (building != null)
                {
                    count = HydrationHooks.DrawFromSource != null ? HydrationHooks.DrawFromSource(pawn, building, count) : 0;
                    if (count < 1) { EndJobWith(JobCondition.Incompletable); return; }
                }
                Thing units = ThingMaker.MakeThing(water);
                units.stackCount = count;
                HydrationHooks.WaterMade?.Invoke(units, pawn.Map, building != null ? building.Position : job.targetB.Cell, building);
                if (!pawn.carryTracker.TryStartCarry(units))
                {
                    units.Destroy();
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            yield return make;
            yield return Toils_Goto.GotoThing(TargetIndex.C, PathEndMode.Touch);
            yield return Toils_General.Wait(90, TargetIndex.C).WithProgressBarToilDelay(TargetIndex.C);
            Toil give = ToilMaker.MakeToil("AO_GiveWaterFromSourceGive");
            give.defaultCompleteMode = ToilCompleteMode.Instant;
            give.initAction = () => WaterCareUtility.GiveCarried(pawn, Patient);
            yield return give;
        }
    }

        public class JobDriver_DeliverWater : JobDriver
    {
        private Pawn Prisoner => (Pawn)job.targetB.Thing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 10, job.count, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.B);
            this.FailOn(() => !Prisoner.IsPrisonerOfColony);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch).FailOnDespawnedNullOrForbidden(TargetIndex.A);
            yield return Toils_Haul.StartCarryThing(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
            Toil drop = ToilMaker.MakeToil("AO_DeliverWaterDrop");
            drop.defaultCompleteMode = ToilCompleteMode.Instant;
            drop.initAction = () =>
            {
                if (pawn.carryTracker.CarriedThing == null) return;
                if (pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out Thing dropped) && dropped != null)
                    dropped.SetForbidden(false, false);
            };
            yield return drop;
        }
    }

        public class FloatMenuOptionProvider_DrinkWater : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Thing clickedThing, FloatMenuContext context)
        {
            Pawn pawn = context.FirstSelectedPawn;
            if (pawn == null || clickedThing == null || clickedThing.def != AO_WaterDefOf.AO_Water) yield break;
            Need_Hydration need = HydrationUtility.NeedOf(pawn);
            if (need == null) yield break;
            int units = Mathf.Max(1, HydrationUtility.UnitsWanted(need, clickedThing.stackCount));
            string text = "AO_DrinkOrder".Translate(clickedThing.LabelNoCount, units);
            if (!pawn.CanReach(clickedThing, PathEndMode.ClosestTouch, Danger.Deadly))
            {
                yield return new FloatMenuOption(text + ": " + "NoPath".Translate().CapitalizeFirst(), null);
                yield break;
            }
            if (!pawn.CanReserve(clickedThing, 10, units))
            {
                yield return new FloatMenuOption(text + ": " + "Reserved".Translate(), null);
                yield break;
            }
            Thing stack = clickedThing;
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(text, () =>
            {
                Job job = JobMaker.MakeJob(HydrationDefOf.AO_DrinkWater, stack);
                job.count = units;
                job.playerForced = true;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.SatisfyingNeeds);
            }), pawn, clickedThing);
        }
    }

        public class FloatMenuOptionProvider_RiverWater : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;
        protected override bool RequiresManipulation => false;

        public override IEnumerable<FloatMenuOption> GetOptions(FloatMenuContext context)
        {
            Pawn pawn = context.FirstSelectedPawn;
            Map map = context.map;
            IntVec3 cell = context.ClickedCell;
            if (pawn == null || map == null || !cell.InBounds(map)) yield break;
            if (!DrinkSpots.DrinkableAt(cell, map))
            {
                string reason = DrinkSpots.WhyNotDrinkable(cell, map);
                if (reason != null)
                    yield return new FloatMenuOption("AO_FetchWaterOrder".Translate(0) + ": " + reason, null);
                yield break;
            }
            if (!TryStandCell(pawn, cell, out IntVec3 stand))
            {
                yield return new FloatMenuOption("AO_FetchWaterOrder".Translate(0) + ": " + "NoPath".Translate().CapitalizeFirst(), null);
                yield break;
            }

            if (HydrationUtility.NeedOf(pawn) != null)
            {
                yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption("AO_DrinkRiverOrder".Translate(), () =>
                {
                    Job job = JobMaker.MakeJob(HydrationDefOf.AO_DrinkWater, stand, cell);
                    job.playerForced = true;
                    pawn.jobs.TryTakeOrderedJob(job, JobTag.SatisfyingNeeds);
                }), pawn, stand);
            }

            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null) yield break;
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                yield return new FloatMenuOption("AO_FetchWaterOrder".Translate(0) + ": " + "IncapableOfCapacity".Translate(PawnCapacityDefOf.Manipulation.label, pawn.Named("PAWN")), null);
                yield break;
            }
            int units = pawn.carryTracker.MaxStackSpaceEver(water);
            if (units < 1)
            {
                yield return new FloatMenuOption("AO_FetchWaterOrder".Translate(0) + ": " + "AO_FetchCannotCarry".Translate(), null);
                yield break;
            }
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption("AO_FetchWaterOrder".Translate(units), () =>
            {
                Job job = JobMaker.MakeJob(Buildings.WaterFetchDefOf.AO_FetchWater, stand, cell);
                job.count = units;
                job.playerForced = true;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            }), pawn, stand);
        }

                private static bool TryStandCell(Pawn pawn, IntVec3 water, out IntVec3 stand)
        {
            Map map = pawn.Map;
            if (water.Standable(map) && pawn.CanReach(water, PathEndMode.OnCell, Danger.Deadly))
            {
                stand = water;
                return true;
            }
            stand = IntVec3.Invalid;
            int best = int.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                IntVec3 c = water + GenAdj.AdjacentCells[i];
                if (!c.InBounds(map) || !c.Standable(map)) continue;
                int d = (c - pawn.Position).LengthHorizontalSquared;
                if (d >= best || !pawn.CanReach(c, PathEndMode.OnCell, Danger.Deadly)) continue;
                best = d;
                stand = c;
            }
            return stand.IsValid;
        }
    }
}
