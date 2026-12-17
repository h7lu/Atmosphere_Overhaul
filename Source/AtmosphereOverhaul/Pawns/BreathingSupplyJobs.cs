using AtmosphereOverhaul.Buildings;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Pawns
{
        public class JobDriver_RefillBreathingSupply : JobDriver
    {
        private const TargetIndex GearInd = TargetIndex.A;
        private const TargetIndex TankInd = TargetIndex.B;
        private const int ConnectTicks = 60;

        private Apparel Gear => job.GetTarget(GearInd).Thing as Apparel;
        private Thing Tank => job.GetTarget(TankInd).Thing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.GetTarget(TankInd), job, 1, 1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() => Gear == null || Gear.Wearer != pawn);
            this.FailOn(() =>
            {
                CompBreathingSupply supply = Gear?.TryGetComp<CompBreathingSupply>();
                return supply == null || !supply.NeedsRefill || !BreathingGear.CanRefillFrom(supply, Tank);
            });
            this.FailOnDespawnedNullOrForbidden(TankInd);
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            yield return Toils_Goto.GotoThing(TankInd, PathEndMode.ClosestTouch).FailOnSomeonePhysicallyInteracting(TankInd);
            yield return Toils_General.Wait(ConnectTicks).WithProgressBarToilDelay(TankInd);
            Toil refill = ToilMaker.MakeToil("RefillBreathingSupply");
            refill.initAction = () =>
            {
                CompBreathingSupply supply = Gear?.TryGetComp<CompBreathingSupply>();
                BreathingGear.RefillFrom(supply, Tank);
            };
            refill.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return refill;
        }
    }

        public class JobGiver_RefillBreathingSupply : ThinkNode_JobGiver
    {
        public override float GetPriority(Pawn pawn)
        {
            return 5.9f;
        }

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return null;
            CompBreathingSupply supply = BreathingGear.WornSupply(pawn);
            if (supply == null || supply.Breached || !supply.NeedsRefill) return null;
            Thing tank = BreathingGear.FindTank(pawn, supply);
            return tank == null ? null : MakeJob(supply, tank);
        }

        public static Job MakeJob(CompBreathingSupply supply, Thing tank)
        {
            JobDef def = DefDatabase<JobDef>.GetNamed("AO_RefillBreathingSupply");
            return JobMaker.MakeJob(def, supply.parent, tank);
        }
    }

        public class FloatMenuOptionProvider_RefillBreathingSupply : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Thing clickedThing, FloatMenuContext context)
        {
            Pawn pawn = context.FirstSelectedPawn;
            if (pawn == null || clickedThing == null || clickedThing.TryGetComp<CompGasTank>() == null) yield break;
            CompBreathingSupply supply = BreathingGear.WornSupply(pawn);
            if (supply == null) yield break;
            string text = "AO_RefillBreathing".Translate(supply.parent.LabelShort, clickedThing.LabelShort) + " (" + supply.LabelRemaining + ")";
            if (supply.Breached)
            {
                yield return new FloatMenuOption(text + ": " + "AO_BreathingBreached".Translate(), null);
                yield break;
            }
            if (!BreathingGear.UsableTank(clickedThing))
            {
                yield return new FloatMenuOption(text + ": " + "AO_RefillTooLittleOxygen".Translate(), null);
                yield break;
            }
            if (!supply.NeedsRefill || !BreathingGear.CanRefillFrom(supply, clickedThing))
            {
                yield return new FloatMenuOption(text + ": " + "ReloadFull".Translate(), null);
                yield break;
            }
            if (!pawn.CanReach(clickedThing, PathEndMode.ClosestTouch, Danger.Deadly))
            {
                yield return new FloatMenuOption(text + ": " + "NoPath".Translate().CapitalizeFirst(), null);
                yield break;
            }
            if (!pawn.CanReserve(clickedThing, 1, 1))
            {
                yield return new FloatMenuOption(text + ": " + "Reserved".Translate(), null);
                yield break;
            }
            Thing tank = clickedThing;
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(text,
                () => pawn.jobs.TryTakeOrderedJob(JobGiver_RefillBreathingSupply.MakeJob(supply, tank), JobTag.Misc)), pawn, clickedThing);
        }
    }
}
