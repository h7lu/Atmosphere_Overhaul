using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Pawns;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Plants
{
        public static class WateringToggle
    {
        private sealed class Box { public bool allowed = true; }

        private static readonly ConditionalWeakTable<object, Box> table = new ConditionalWeakTable<object, Box>();

        public static bool Allowed(object owner) => owner != null && table.GetOrCreateValue(owner).allowed;

        public static void Set(object owner, bool value) => table.GetOrCreateValue(owner).allowed = value;

        public static void Expose(object owner)
        {
            Box box = table.GetOrCreateValue(owner);
            Scribe_Values.Look(ref box.allowed, "aoAllowWatering", true);
        }

        public static Command_Toggle Gizmo(object owner)
        {
            return new Command_Toggle
            {
                defaultLabel = "AO_CommandAllowWatering".Translate(),
                defaultDesc = "AO_CommandAllowWateringDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/Gizmos/WaterPlants", false) ?? ContentFinder<Texture2D>.Get("UI/Buttons/ShowSoilWaterHolding"),
                isActive = () => Allowed(owner),
                toggleAction = () => Set(owner, !Allowed(owner))
            };
        }
    }

        public class WorkGiver_WaterPlants : WorkGiver_Scanner
    {
        public const float MmPerUnit = 10f;
        private const int MaxBatchCells = 20;
        private const float BatchRadius = 12f;
        private static readonly List<IntVec3> batch = new List<IntVec3>();

        public override PathEndMode PathEndMode => PathEndMode.Touch;

        public static int UnitsFor(SoilWaterMapComponent soil, int index)
        {
            float room = soil.CapacityMm(index) - soil.HeldMm(index);
            return room <= 0.5f ? 0 : Mathf.Max(1, Mathf.FloorToInt(room / MmPerUnit));
        }

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            SoilWaterMapComponent soil = SoilWaterMapComponent.For(pawn.Map);
            return soil == null || !soil.Active || soil.DryPlantCells().Count == 0;
        }

        public override Job NonScanJob(Pawn pawn)
        {
            if (ShouldSkip(pawn)) return null;
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return null;
            Map map = pawn.Map;
            SoilWaterMapComponent soil = SoilWaterMapComponent.For(map);
            List<IntVec3> dry = soil.DryPlantCells();

            IntVec3 seed = IntVec3.Invalid;
            int best = int.MaxValue;
            for (int k = 0; k < dry.Count; k++)
            {
                IntVec3 c = dry[k];
                int d = (c - pawn.Position).LengthHorizontalSquared;
                if (d >= best || c.IsForbidden(pawn) || !pawn.CanReserve(c)) continue;
                if (!pawn.CanReach(c, PathEndMode.Touch, Danger.Some)) continue;
                best = d;
                seed = c;
            }
            if (!seed.IsValid) return null;

            batch.Clear();
            batch.Add(seed);
            int units = UnitsFor(soil, map.cellIndices.CellToIndex(seed));
            for (int k = 0; k < dry.Count && batch.Count < MaxBatchCells; k++)
            {
                IntVec3 c = dry[k];
                if (c == seed || !c.InHorDistOf(seed, BatchRadius) || c.IsForbidden(pawn) || !pawn.CanReserve(c)) continue;
                batch.Add(c);
                units += UnitsFor(soil, map.cellIndices.CellToIndex(c));
            }

            int carry = pawn.carryTracker.MaxStackSpaceEver(AO_WaterDefOf.AO_Water);
            int wanted = Mathf.Min(units, carry);
            Thing water = HydrationUtility.FindWaterItem(pawn, null, wanted) ?? HydrationUtility.FindWaterItem(pawn);
            if (water == null)
            {
                batch.Clear();
                JobFailReason.Is("AO_NoWater".Translate());
                return null;
            }
            int free = map.reservationManager.CanReserveStack(pawn, water, 10);
            int count = Mathf.Min(wanted, free, water.stackCount);
            if (count < 1) { batch.Clear(); return null; }

            Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("AO_WaterPlants"), water);
            job.count = count;
            job.targetQueueB = new List<LocalTargetInfo>(batch.Count);
            for (int k = 0; k < batch.Count; k++) job.targetQueueB.Add(batch[k]);
            batch.Clear();
            return job;
        }
    }

        public class WorkGiver_WaterPlantsMech : WorkGiver_WaterPlants
    {
        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            return !pawn.RaceProps.IsMechanoid || base.ShouldSkip(pawn, forced);
        }
    }

    public class JobDriver_WaterPlants : JobDriver
    {
        public const int PourTicks = 60;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(job.targetA, job, 10, job.count, null, errorOnFailed)) return false;
            pawn.ReserveAsManyAsPossible(job.GetTargetQueue(TargetIndex.B), job);
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch).FailOnDespawnedNullOrForbidden(TargetIndex.A);
            yield return Toils_Haul.StartCarryThing(TargetIndex.A);
            Toil next = Toils_JobTransforms.ExtractNextTargetFromQueue(TargetIndex.B);
            yield return next;
            yield return Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.Touch);
            yield return Toils_General.Wait(PourTicks, TargetIndex.B).WithProgressBarToilDelay(TargetIndex.B);
            Toil pour = ToilMaker.MakeToil("AO_PourWater");
            pour.defaultCompleteMode = ToilCompleteMode.Instant;
            pour.initAction = () =>
            {
                Thing carried = pawn.carryTracker.CarriedThing;
                SoilWaterMapComponent soil = SoilWaterMapComponent.For(pawn.Map);
                if (carried == null || soil == null) return;
                int i = pawn.Map.cellIndices.CellToIndex(job.targetB.Cell);
                int units = Mathf.Min(carried.stackCount, WorkGiver_WaterPlants.UnitsFor(soil, i));
                if (units < 1) return;
                soil.AddWater(i, units * WorkGiver_WaterPlants.MmPerUnit);
                if (units >= carried.stackCount) carried.Destroy();
                else carried.SplitOff(units).Destroy();
            };
            yield return pour;
            yield return Toils_Jump.JumpIf(next, () => pawn.carryTracker.CarriedThing != null && !job.GetTargetQueue(TargetIndex.B).NullOrEmpty());
            Toil store = ToilMaker.MakeToil("AO_WaterLeftovers");
            store.defaultCompleteMode = ToilCompleteMode.Instant;
            store.initAction = () =>
            {
                if (pawn.carryTracker.CarriedThing == null) return;
                if (!pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out Thing dropped) || dropped == null) return;
                Job haul = HaulAIUtility.HaulToStorageJob(pawn, dropped, false);
                if (haul != null) pawn.jobs.jobQueue.EnqueueFirst(haul, JobTag.Misc);
            };
            yield return store;
        }
    }
}

namespace AtmosphereOverhaul.Plants
{
        [StaticConstructorOnStartup]
    public static class GrowerWaterTank
    {
        public const float UnitsPerCell = SoilWaterMapComponent.RootZoneMm / WorkGiver_WaterPlants.MmPerUnit;

        private sealed class Flag { public bool filled; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Building_PlantGrower, Flag> flags =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Building_PlantGrower, Flag>();

        static GrowerWaterTank()
        {
            ThingDef water = DefDatabase<ThingDef>.GetNamedSilentFail("AO_Water");
            if (water == null) return;
            List<ThingDef> defs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < defs.Count; i++)
            {
                ThingDef def = defs[i];
                if (def.thingClass == null || !typeof(Building_PlantGrower).IsAssignableFrom(def.thingClass)) continue;
                if (def.HasComp(typeof(CompRefuelable))) continue;
                var props = new CompProperties_Refuelable
                {
                    fuelCapacity = UnitsPerCell * Mathf.Max(1, def.size.Area),
                    initialFuelPercent = 1f,
                    autoRefuelPercent = 0.5f,
                    fuelConsumptionRate = 0f,
                    consumeFuelOnlyWhenUsed = true,
                    showAllowAutoRefuelToggle = true,
                    fuelLabel = "AO_GrowerTankFuelLabel".Translate(),
                    fuelGizmoLabel = "AO_GrowerTankGizmoLabel".Translate(),
                    outOfFuelMessage = "AO_GrowerTankEmpty".Translate(),
                    fuelFilter = new ThingFilter()
                };
                props.fuelFilter.SetAllow(water, true);
                if (def.comps == null) def.comps = new List<CompProperties>();
                def.comps.Add(props);
                props.ResolveReferences(def);
            }
        }

        public static CompRefuelable TankOf(Building building)
        {
            return building is Building_PlantGrower ? building.GetComp<CompRefuelable>() : null;
        }

                public static void Expose(Building_PlantGrower grower)
        {
            Flag flag = flags.GetOrCreateValue(grower);
            if (Scribe.mode == LoadSaveMode.Saving) flag.filled = true;
            Scribe_Values.Look(ref flag.filled, "aoWaterTankFilled", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && !flag.filled)
            {
                CompRefuelable tank = grower.GetComp<CompRefuelable>();
                if (tank != null && tank.Props.fuelFilter != null && tank.Props.fuelFilter.Allows(ThingDef.Named("AO_Water")))
                    tank.Refuel(tank.Props.fuelCapacity - tank.Fuel);
                flag.filled = true;
            }
        }
    }
}

namespace AtmosphereOverhaul.Patches
{
    using System.Collections.Generic;
    using AtmosphereOverhaul.Plants;

    [HarmonyPatch(typeof(Zone_Growing), nameof(Zone_Growing.GetGizmos))]
    internal static class Zone_Growing_GetGizmos_WateringPatch
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Zone_Growing __instance)
        {
            foreach (Gizmo g in __result) yield return g;
            yield return WateringToggle.Gizmo(__instance);
        }
    }

    [HarmonyPatch(typeof(Zone_Growing), nameof(Zone_Growing.ExposeData))]
    internal static class Zone_Growing_ExposeData_WateringPatch
    {
        public static void Postfix(Zone_Growing __instance) => WateringToggle.Expose(__instance);
    }

        [HarmonyPatch(typeof(Building_PlantGrower), nameof(Building_PlantGrower.ExposeData))]
    internal static class Building_PlantGrower_ExposeData_TankPatch
    {
        public static void Postfix(Building_PlantGrower __instance) => GrowerWaterTank.Expose(__instance);
    }
}
