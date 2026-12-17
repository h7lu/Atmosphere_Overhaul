using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        public class ApparelSealExtension : DefModExtension
    {
        public float breachHitPointsFraction = -1f;
    }

        public static class PawnProtection
    {

        private static StatDef odysseyStat;
        private static bool odysseyResolved;

        private static StatDef OdysseyStat
        {
            get
            {
                if (!odysseyResolved)
                {
                    odysseyStat = DefDatabase<StatDef>.GetNamedSilentFail("VacuumResistance");
                    odysseyResolved = true;
                }
                return odysseyStat;
            }
        }

                public static float ApparelAirTightness(ThingDef def)
        {
            List<StatModifier> offsets = def?.equippedStatOffsets;
            if (offsets == null) return 0f;
            float value = AtmospherePawnDefOf.AO_AirTightness != null ? offsets.GetStatOffsetFromList(AtmospherePawnDefOf.AO_AirTightness) : 0f;
            if (OdysseyStat != null) value += offsets.GetStatOffsetFromList(OdysseyStat);
            return value;
        }

        public static float BreachFraction(ThingDef def)
        {
            ApparelSealExtension ext = def.GetModExtension<ApparelSealExtension>();
            return ext != null && ext.breachHitPointsFraction >= 0f ? ext.breachHitPointsFraction : ThoughtWorker_ApparelDamaged.MinForFrayed;
        }

        public static bool IsBreached(Apparel apparel)
        {
            if (apparel == null || !apparel.def.useHitPoints || apparel.MaxHitPoints <= 0) return false;
            return (float)apparel.HitPoints / apparel.MaxHitPoints < BreachFraction(apparel.def);
        }

                public static void AppendApparelExplanation(Pawn pawn, StringBuilder sb)
        {
            List<Apparel> worn = pawn?.apparel?.WornApparel;
            if (worn == null) return;
            for (int i = 0; i < worn.Count; i++)
            {
                float vr = ApparelAirTightness(worn[i].def);
                if (vr <= 0f) continue;
                float hp = worn[i].MaxHitPoints > 0 ? (float)worn[i].HitPoints / worn[i].MaxHitPoints : 1f;
                sb.AppendLine("    " + (IsBreached(worn[i])
                    ? "AO_Protection_Breached".Translate(worn[i].LabelCap, hp.ToStringPercent("F0")).Resolve()
                    : "AO_Protection_Intact".Translate(worn[i].LabelCap, vr.ToStringPercent("F0")).Resolve()));
            }
        }
    }
}
