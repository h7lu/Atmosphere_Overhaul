using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        public class BlastOverpressureExtension : DefModExtension
    {
        public float earThresholdKPa = 35f;
        public float earCertainKPa = 165f;
        public float lungThresholdKPa = 100f;
        public float lungDestroyedKPa = 400f;
                public float injuryScale = 0.5f;
                public float minimumPartHealth = 0.1f;
    }

        public class AtmospherePawnExtension : DefModExtension
    {
        public float blastToleranceFactor = 1f;
    }

        public static class BlastInjury
    {
        private static DamageDef damageDef;
        private static bool resolved;
        private static readonly BlastOverpressureExtension Defaults = new BlastOverpressureExtension();
        private static readonly List<BodyPartRecord> Parts = new List<BodyPartRecord>();

        public static DamageDef Damage
        {
            get
            {
                if (!resolved)
                {
                    damageDef = DefDatabase<DamageDef>.GetNamedSilentFail("AO_BlastOverpressure");
                    resolved = true;
                }
                return damageDef;
            }
        }

        private static BlastOverpressureExtension Settings
        {
            get { return Damage?.GetModExtension<BlastOverpressureExtension>() ?? Defaults; }
        }

        public static bool CanBeInjured(Pawn pawn)
        {
            return pawn != null && !pawn.Dead && pawn.RaceProps != null && pawn.RaceProps.IsFlesh && Damage != null;
        }

                public static float MinimumKPa(Pawn pawn)
        {
            BlastOverpressureExtension s = Settings;
            return Mathf.Min(s.earThresholdKPa, s.lungThresholdKPa) * Factor(pawn);
        }

        private static float Factor(Pawn pawn)
        {
            AtmospherePawnExtension ext = pawn.def.GetModExtension<AtmospherePawnExtension>();
            return ext != null ? Mathf.Max(0.01f, ext.blastToleranceFactor) : 1f;
        }

        public static void Apply(Pawn pawn, float peakKPa, int seed)
        {
            if (!CanBeInjured(pawn) || !pawn.Spawned) return;
            BlastOverpressureExtension s = Settings;
            float f = Factor(pawn);
            DamageDef def = Damage;

            float earT = s.earThresholdKPa * f, earC = Mathf.Max(earT + 1f, s.earCertainKPa * f);
            if (peakKPa > earT)
            {
                CollectParts(pawn, BodyPartTagDefOf.HearingSource);
                for (int i = 0; i < Parts.Count && !pawn.Dead; i++)
                {
                    BodyPartRecord part = Parts[i];

                    float earPeak = peakKPa * (1f - EarProtection(pawn, part));
                    if (earPeak <= earT) continue;
                    float chance = Mathf.Clamp01((earPeak - earT) / (earC - earT));
                    if (Rand.ValueSeeded(seed + i * 7919) >= chance) continue;
                    float fraction = Mathf.Lerp(0.4f, 1f, chance);
                    Hit(pawn, def, part, fraction);
                    if (!pawn.Dead) HearingAftermath.AddTinnitus(pawn, part);
                }
            }

            float lungT = s.lungThresholdKPa * f, lungD = Mathf.Max(lungT + 1f, s.lungDestroyedKPa * f);
            if (peakKPa > lungT && !pawn.Dead)
            {
                float fraction = Mathf.Clamp01((peakKPa - lungT) / (lungD - lungT));
                CollectParts(pawn, BodyPartTagDefOf.BreathingSource);
                for (int i = 0; i < Parts.Count && !pawn.Dead; i++)
                {
                    float jitter = Mathf.Lerp(0.75f, 1.25f, Rand.ValueSeeded(seed + 104729 + i * 15485863));
                    Hit(pawn, def, Parts[i], Mathf.Clamp01(fraction * jitter));
                }
            }
            Parts.Clear();
        }

                public static float EarProtection(Pawn pawn, BodyPartRecord part)
        {
            List<Apparel> worn = pawn.apparel?.WornApparel;
            if (worn == null || part == null) return 0f;
            float passed = 1f;
            for (int i = 0; i < worn.Count; i++)
            {
                Apparel item = worn[i];
                if (item.def.apparel == null || !item.def.apparel.CoversBodyPart(part)) continue;
                passed *= 1f - Mathf.Clamp01(item.GetStatValue(StatDefOf.ArmorRating_Blunt));
            }
            return 1f - passed;
        }

        private static void CollectParts(Pawn pawn, BodyPartTagDef tag)
        {
            Parts.Clear();
            foreach (BodyPartRecord part in pawn.health.hediffSet.GetNotMissingParts())
                if (part.def.tags != null && part.def.tags.Contains(tag)) Parts.Add(part);
        }

        private static void Hit(Pawn pawn, DamageDef def, BodyPartRecord part, float fractionOfPartHp)
        {
            BlastOverpressureExtension s = Settings;
            float amount = Mathf.Max(0.1f, fractionOfPartHp * part.def.GetMaxHealth(pawn) * s.injuryScale);

            float room = pawn.health.hediffSet.GetPartHealth(part) - s.minimumPartHealth;
            if (room <= 0f) return;
            pawn.TakeDamage(new DamageInfo(def, Mathf.Min(amount, room), 999f, -1f, null, part));
        }
    }
}
