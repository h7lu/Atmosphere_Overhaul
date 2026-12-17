using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimWorld;

namespace AtmosphereOverhaul.Pawns
{
        public class HearingAftermathExtension : DefModExtension
    {
        public float severity = 0.8f;
        public float chancePerEar = 0.1f;
    }

        public static class HearingAftermath
    {
        private static HediffDef hearingLoss;
        private static bool resolved;
        private static readonly List<BodyPartRecord> Ears = new List<BodyPartRecord>();

        private static HediffDef HearingLoss
        {
            get
            {
                if (!resolved)
                {
                    hearingLoss = DefDatabase<HediffDef>.GetNamedSilentFail("HearingLoss");
                    resolved = true;
                }
                return hearingLoss;
            }
        }

        public static void OnSeverityRaised(Pawn pawn, HediffDef def, float before, float after)
        {
            HearingAftermathExtension ext = def.GetModExtension<HearingAftermathExtension>();
            if (ext == null || before >= ext.severity || after < ext.severity) return;
            Ears.Clear();
            foreach (BodyPartRecord part in pawn.health.hediffSet.GetNotMissingParts())
                if (part.def.tags != null && part.def.tags.Contains(BodyPartTagDefOf.HearingSource)) Ears.Add(part);
            for (int i = 0; i < Ears.Count; i++)
                if (Rand.Chance(ext.chancePerEar)) TryAddHearingLoss(pawn, Ears[i]);
            Ears.Clear();
        }

        private static HediffDef tinnitus;
        private static bool tinnitusResolved;

        private static HediffDef Tinnitus
        {
            get
            {
                if (!tinnitusResolved)
                {
                    tinnitus = DefDatabase<HediffDef>.GetNamedSilentFail("AO_Tinnitus");
                    tinnitusResolved = true;
                }
                return tinnitus;
            }
        }

                public static bool AddTinnitus(Pawn pawn, BodyPartRecord ear)
        {
            HediffDef def = Tinnitus;
            if (def == null || pawn == null || ear == null || pawn.Dead) return false;
            if (pawn.health.hediffSet.PartIsMissing(ear)) return false;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
                if (hediffs[i].def == def && hediffs[i].Part == ear)
                {
                    HediffComp_Disappears timer = hediffs[i].TryGetComp<HediffComp_Disappears>();
                    DisappearsRestart(timer);
                    return false;
                }
            pawn.health.AddHediff(def, ear);
            return true;
        }

        private static void DisappearsRestart(HediffComp_Disappears timer)
        {
            if (timer == null) return;
            IntRange range = ((HediffCompProperties_Disappears)timer.props).disappearsAfterTicks;
            timer.ticksToDisappear = Mathf.Max(timer.ticksToDisappear, range.RandomInRange);
        }

                public static bool TryAddHearingLoss(Pawn pawn, BodyPartRecord ear)
        {
            HediffDef def = HearingLoss;
            if (def == null || pawn == null || ear == null || pawn.Dead) return false;
            if (pawn.health.hediffSet.PartIsMissing(ear)) return false;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
                if (hediffs[i].def == def && hediffs[i].Part == ear) return false;
            pawn.health.AddHediff(def, ear);
            return true;
        }
    }
}
