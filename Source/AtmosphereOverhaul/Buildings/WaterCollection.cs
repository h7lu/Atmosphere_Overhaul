using System.Collections.Generic;
using AtmosphereOverhaul.Pawns;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Buildings
{

        [DefOf]
    public static class WaterFetchDefOf
    {
        public static ThingDef AO_WaterFetchSpot;
        public static RecipeDef AO_FetchWaterBill;
        public static JobDef AO_FetchWater;

        static WaterFetchDefOf() { DefOfHelper.EnsureInitializedInCtor(typeof(WaterFetchDefOf)); }
    }

        public class PlaceWorker_OnDrinkableWater : PlaceWorker
    {
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map,
            Thing thingToIgnore = null, Thing thing = null)
        {
            if (!loc.InBounds(map)) return false;
            if (DrinkSpots.DrinkableAt(loc, map) || HydrationHooks.FetchSpotAnywhere) return true;
            string why = DrinkSpots.WhyNotDrinkable(loc, map);
            return why != null ? new AcceptanceReport(why.CapitalizeFirst()) : new AcceptanceReport("AO_MustPlaceOnFreshWater".Translate());
        }
    }

        public class WorkGiver_FetchWaterBillMech : WorkGiver_FetchWaterBill
    {
        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            return !pawn.RaceProps.IsMechanoid || base.ShouldSkip(pawn, forced);
        }
    }

    public class WorkGiver_FetchWaterBill : WorkGiver_Scanner
    {
                public static int UnitsForTrip(Bill bill, int carry)
        {
            if (bill is Bill_Production prod)
            {
                if (prod.repeatMode == BillRepeatModeDefOf.RepeatCount) return Mathf.Min(carry, prod.repeatCount);
                if (prod.repeatMode == BillRepeatModeDefOf.TargetCount)
                    return Mathf.Min(carry, prod.targetCount - prod.recipe.WorkerCounter.CountProducts(prod));
            }
            return carry;
        }

        public override ThingRequest PotentialWorkThingRequest =>
            WaterFetchDefOf.AO_WaterFetchSpot != null ? ThingRequest.ForDef(WaterFetchDefOf.AO_WaterFetchSpot) : ThingRequest.ForGroup(ThingRequestGroup.Nothing);

        public override PathEndMode PathEndMode => PathEndMode.OnCell;

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            ThingDef spot = WaterFetchDefOf.AO_WaterFetchSpot;
            return spot == null || pawn.Map == null || pawn.Map.listerThings.ThingsOfDef(spot).Count == 0;
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            return MakeJob(pawn, t, forced) != null;
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            return MakeJob(pawn, t, forced);
        }

        private static Job MakeJob(Pawn pawn, Thing t, bool forced)
        {
            if (!(t is IBillGiver giver) || t.IsForbidden(pawn) || !t.Spawned) return null;
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return null;
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null) return null;
            Bill bill = null;
            List<Bill> bills = giver.BillStack.Bills;
            for (int i = 0; i < bills.Count; i++)
            {
                Bill b = bills[i];
                if (b.recipe != WaterFetchDefOf.AO_FetchWaterBill || b.suspended) continue;
                if (!b.ShouldDoNow() || !b.PawnAllowedToStartAnew(pawn)) continue;
                bill = b;
                break;
            }
            if (bill == null) return null;
            bool haveSpot = DrinkSpots.TryFindFrom(pawn, t.Position, bill.ingredientSearchRadius, out IntVec3 stand, out IntVec3 waterCell);
            Thing source = HydrationHooks.FindFetchSource?.Invoke(pawn, t.Position, bill.ingredientSearchRadius);
            if (source != null && haveSpot
                && (stand - t.Position).LengthHorizontalSquared < (source.Position - t.Position).LengthHorizontalSquared)
                source = null;
            if (!haveSpot && source == null)
            {
                JobFailReason.Is("AO_FetchNoWaterInRange".Translate());
                return null;
            }
            if (source == null && !pawn.CanReserve(stand, 1, -1, null, forced)) return null;
            int units = UnitsForTrip(bill, pawn.carryTracker.MaxStackSpaceEver(water));
            if (units < 1) return null;
            Job job = source != null
                ? JobMaker.MakeJob(WaterFetchDefOf.AO_FetchWater, source.Position, source, t)
                : JobMaker.MakeJob(WaterFetchDefOf.AO_FetchWater, stand, waterCell, t);
            job.bill = bill;
            job.count = units;
            return job;
        }
    }

        public class JobDriver_FetchWater : JobDriver
    {
        public const int FillTicks = 60;
        private const TargetIndex StandInd = TargetIndex.A;
        private const TargetIndex WaterInd = TargetIndex.B;
        private const TargetIndex DestInd = TargetIndex.C;
        private static readonly List<Thing> NoIngredients = new List<Thing>();

        private bool FromBuilding => job.targetB.HasThing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (FromBuilding) return true;
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            if (FromBuilding)
            {
                this.FailOn(() => pawn.carryTracker.CarriedThing == null && (job.targetB.Thing == null || !job.targetB.Thing.Spawned));
                yield return Toils_Goto.GotoThing(WaterInd,
                    job.targetB.Thing.def.hasInteractionCell ? PathEndMode.InteractionCell : PathEndMode.Touch);
            }
            else
            {
                this.FailOn(() => pawn.carryTracker.CarriedThing == null && !DrinkSpots.DrinkableAt(job.targetB.Cell, pawn.Map));
                yield return Toils_Goto.GotoCell(StandInd, PathEndMode.OnCell);
            }
            if (job.bill != null) this.FailOn(() => job.bill.DeletedOrDereferenced);
            Toil fill = Toils_General.Wait(FillTicks, WaterInd);
            fill.WithProgressBarToilDelay(StandInd);
            yield return fill;

            Toil make = ToilMaker.MakeToil("AO_FetchWaterMake");
            make.defaultCompleteMode = ToilCompleteMode.Instant;
            make.initAction = () =>
            {
                ThingDef water = AO_WaterDefOf.AO_Water;
                if (water == null) { EndJobWith(JobCondition.Incompletable); return; }
                int count = Mathf.Max(1, job.count);
                Thing building = FromBuilding ? job.targetB.Thing : null;
                if (building != null)
                {
                    count = HydrationHooks.DrawFromSource != null ? HydrationHooks.DrawFromSource(pawn, building, count) : 0;
                    if (count < 1)
                    {
                        if (job.playerForced) Messages.Message("AO_FetchSourceEmpty".Translate(building.LabelShort), building, MessageTypeDefOf.RejectInput, false);
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                }
                Thing units = ThingMaker.MakeThing(water);
                units.stackCount = count;
                HydrationHooks.WaterMade?.Invoke(units, pawn.Map, building != null ? building.Position : job.targetB.Cell, building);
                if (!pawn.carryTracker.TryStartCarry(units))
                {
                    GenPlace.TryPlaceThing(units, pawn.Position, pawn.Map, ThingPlaceMode.Near);
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
                CountOnBill(units.stackCount);
                if (!TryFindDestination(units, out IntVec3 dest))
                {
                    pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
                    EndJobWith(JobCondition.Succeeded);
                    return;
                }
                job.SetTarget(DestInd, dest);
                pawn.Reserve(dest, job);
            };
            yield return make;
            yield return Toils_Haul.CarryHauledThingToCell(DestInd);
            yield return Toils_Haul.PlaceHauledThingInCell(DestInd, null, false);
        }

                private void CountOnBill(int units)
        {
            Bill bill = job.bill;
            if (bill == null) return;
            if (bill is Bill_Production prod && prod.repeatMode == BillRepeatModeDefOf.RepeatCount && units > 1)
                prod.repeatCount = Mathf.Max(1, prod.repeatCount - (units - 1));
            bill.Notify_IterationCompleted(pawn, NoIngredients);
        }

        private bool TryFindDestination(Thing carried, out IntVec3 dest)
        {
            dest = IntVec3.Invalid;
            Map map = pawn.Map;
            BillStoreModeDef mode = job.bill?.GetStoreMode() ?? BillStoreModeDefOf.BestStockpile;
            if (mode == BillStoreModeDefOf.DropOnFloor)
            {
                Thing spot = job.GetTarget(DestInd).Thing;
                if (spot == null || !spot.Spawned) return false;
                dest = spot.Position;
                return true;
            }
            if (mode == BillStoreModeDefOf.SpecificStockpile && job.bill.GetSlotGroup() != null)
                return StoreUtility.TryFindBestBetterStoreCellForIn(carried, pawn, map, StoragePriority.Unstored, pawn.Faction,
                    job.bill.GetSlotGroup(), out dest);
            return StoreUtility.TryFindBestBetterStoreCellFor(carried, pawn, map, StoragePriority.Unstored, pawn.Faction, out dest);
        }
    }

        public sealed class CompProperties_RainCollector : CompProperties
    {
        public float catchmentM2 = 1f;
        public float capacityUnits = 150f;

        public CompProperties_RainCollector() { compClass = typeof(CompRainCollector); }
    }

    public sealed class CompRainCollector : ThingComp
    {
        private float storedKg;

        public CompProperties_RainCollector Props => (CompProperties_RainCollector)props;
        public float CapacityKg => Props.capacityUnits * WaterMath.KgPerUnit;
        public float StoredUnits => StoredKg / WaterMath.KgPerUnit;
        public bool Full => StoredKg >= CapacityKg - 1e-4f;

                private float StoredKg
        {
            get
            {
                float tank = HydrationHooks.TankKg != null ? HydrationHooks.TankKg(parent) : -1f;
                if (tank < 0f) return storedKg;
                if (storedKg > 0f)
                {
                    tank = Mathf.Min(CapacityKg, tank + storedKg);
                    HydrationHooks.SetTankKg(parent, tank);
                    storedKg = 0f;
                }
                return tank;
            }
            set
            {
                float tank = HydrationHooks.TankKg != null ? HydrationHooks.TankKg(parent) : -1f;
                if (tank < 0f) storedKg = value;
                else HydrationHooks.SetTankKg(parent, value);
            }
        }

                public float LitresPerHour
        {
            get
            {
                Map map = parent.Map;
                if (map == null || parent.Position.Roofed(map)) return 0f;
                float mm = Patches.GlobalMapWeather.RainMmPerHour(map);
                if (mm <= 0.01f) return 0f;
                return mm * Props.catchmentM2 * parent.def.size.Area;
            }
        }

        public override void CompTickRare()
        {
            if (!parent.Spawned || Full) return;
            float rate = LitresPerHour;
            if (rate <= 0f) return;
            StoredKg = Mathf.Min(CapacityKg, StoredKg + rate * GenTicks.TickRareInterval / GenDate.TicksPerHour);
        }

                public void Empty()
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            int units = Mathf.FloorToInt(StoredUnits + 1e-4f);
            if (water == null || units < 1 || !parent.Spawned) return;
            Thing stack = ThingMaker.MakeThing(water);
            stack.stackCount = Mathf.Min(units, water.stackLimit);
            HydrationHooks.WaterMade?.Invoke(stack, parent.Map, parent.Position, parent);
            if (!GenPlace.TryPlaceThing(stack, parent.Position, parent.Map, ThingPlaceMode.Near))
            {
                if (!stack.Destroyed) stack.Destroy();
                Messages.Message("AO_RainCollectorNoRoom".Translate(), parent, MessageTypeDefOf.RejectInput, false);
                return;
            }
            StoredKg = Mathf.Max(0f, StoredKg - stack.stackCount * WaterMath.KgPerUnit);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            yield return new GizmoWaterStore(this);
            if (parent.Faction != Faction.OfPlayer) yield break;
            yield return new Command_Action
            {
                defaultLabel = "AO_RainCollectorEmpty".Translate(),
                defaultDesc = "AO_RainCollectorEmptyDesc".Translate(),
                icon = AO_WaterDefOf.AO_Water != null ? AO_WaterDefOf.AO_Water.uiIcon : BaseContent.BadTex,
                Disabled = StoredUnits < 1f,
                disabledReason = "AO_RainCollectorEmptyNone".Translate(),
                action = Empty
            };
        }

        public override string CompInspectStringExtra()
        {
            string store = "AO_RainCollectorStore".Translate(StoredUnits.ToString("0.#"), Props.capacityUnits.ToString("0")).Resolve();
            if (parent.Spawned && parent.Position.Roofed(parent.Map)) return store + "\n" + "AO_RainCollectorRoofed".Translate();
            if (Full) return store + "\n" + "AO_RainCollectorFull".Translate();
            float l = LitresPerHour;
            return store + "\n" + (l > 0f
                ? "AO_RainCollectorCatching".Translate((l / WaterMath.KgPerUnit).ToString("0.#"), l.ToString("0.#")).Resolve()
                : "AO_RainCollectorIdle".Translate().Resolve());
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref storedKg, "poolKg", 0f);
        }
    }

        [StaticConstructorOnStartup]
    public sealed class GizmoWaterStore : Gizmo
    {
        private static readonly Texture2D FillTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.25f, 0.45f, 0.75f));
        private static readonly Texture2D EmptyTex = SolidColorMaterials.NewSolidColorTexture(Color.clear);
        private readonly CompRainCollector collector;

        public GizmoWaterStore(CompRainCollector collector) { this.collector = collector; Order = -100f; }

        public override float GetWidth(float maxWidth) { return 140f; }

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), Height);
            Widgets.DrawWindowBackground(rect);
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            try
            {
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(rect.x + 8f, rect.y + 4f, rect.width - 16f, 24f), "AO_RainCollectorBar".Translate());
                Rect bar = new Rect(rect.x + 8f, rect.y + 33f, rect.width - 16f, 30f);
                float capacity = collector.Props.capacityUnits;
                float fraction = capacity > 0f ? Mathf.Clamp01(collector.StoredUnits / capacity) : 0f;
                Widgets.FillableBar(bar, fraction, FillTex, EmptyTex, false);
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(bar, collector.StoredUnits.ToString("0") + " / " + capacity.ToString("0"));
            }
            finally { Text.Font = oldFont; Text.Anchor = oldAnchor; }
            return new GizmoResult(Mouse.IsOver(rect) ? GizmoState.Mouseover : GizmoState.Clear);
        }
    }
}
