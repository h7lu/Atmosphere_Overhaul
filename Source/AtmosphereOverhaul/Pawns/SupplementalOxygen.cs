using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Pawns
{
    public class Hediff_SupplementalOxygen : HediffWithComps
    {
        private const int IntervalTicks = 60;
        private const float ExtraRecoveryMin = 0.03f;
        private const float ExtraRecoveryFraction = 0.15f;

        public override void Tick()
        {
            base.Tick();
            if (pawn == null || !pawn.IsHashIntervalTick(IntervalTicks)) return;
            HediffDef def = SupplementalOxygen.HypoxiaDef;
            Hediff hypoxia = def != null ? pawn.health.hediffSet.GetFirstHediffOfDef(def) : null;
            if (hypoxia == null) return;
            hypoxia.Severity -= Mathf.Max(ExtraRecoveryMin, hypoxia.Severity * ExtraRecoveryFraction);
        }
    }

    public static class SupplementalOxygen
    {
        public const float BreathOxygenHpa = 300f;
        public const float HypoxiaStartSeverity = 0.04f;

        private static ThingDef canDef;
        private static HediffDef effectDef;
        private static HediffDef hypoxiaDef;

        public static ThingDef CanDef => canDef ?? (canDef = DefDatabase<ThingDef>.GetNamedSilentFail("AO_SupplementalOxygenCan"));
        public static HediffDef EffectDef => effectDef ?? (effectDef = DefDatabase<HediffDef>.GetNamedSilentFail("AO_SupplementalOxygen"));
        internal static HediffDef HypoxiaDef => hypoxiaDef ?? (hypoxiaDef = DefDatabase<HediffDef>.GetNamedSilentFail("AO_Hypoxia"));

        public static bool Active(Pawn pawn)
        {
            HediffDef def = EffectDef;
            return def != null && pawn?.health?.hediffSet != null && pawn.health.hediffSet.HasHediff(def);
        }

        public static bool Needs(Pawn pawn)
        {
            if (pawn?.health?.hediffSet == null || !pawn.RaceProps.Humanlike || HypoxiaDef == null) return false;
            Hediff hypoxia = pawn.health.hediffSet.GetFirstHediffOfDef(HypoxiaDef);
            return hypoxia != null && hypoxia.Severity >= HypoxiaStartSeverity && !Active(pawn);
        }

        public static Thing FindCan(Pawn pawn)
        {
            ThingDef def = CanDef;
            if (def == null) return null;
            Thing carried = pawn.inventory?.innerContainer.FirstOrDefault(t => t.def == def);
            if (carried != null) return carried;
            if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned) return null;
            return GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForDef(def), PathEndMode.ClosestTouch,
                TraverseParms.For(pawn), 40f, t => !t.IsForbidden(pawn) && pawn.CanReserve(t));
        }
    }

    public class JobGiver_UseSupplementalOxygen : ThinkNode_JobGiver
    {
        public override float GetPriority(Pawn pawn)
        {
            return 6.2f;
        }

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (!SupplementalOxygen.Needs(pawn)) return null;
            Thing can = SupplementalOxygen.FindCan(pawn);
            if (can == null) return null;
            Job job = JobMaker.MakeJob(JobDefOf.Ingest, can);
            job.count = 1;
            return job;
        }
    }
}
