using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        public class HediffGiver_DampAir : HediffGiver
    {
        public HediffDef blister;
        public HediffDef rheumatism;
        public float dampStartRh = 0.75f;
        public float dampFullRh = 0.95f;

        public float blisterMtbDays = 5f;
        public float rheumatismMtbDays = 15f;
        public float rheumatismInitialSeverity = 0.2f;
        public float rheumatismWorsening = 0.15f;
        public float rheumatismDryRecoveryPerDay = 0.02f;
        public List<BodyPartDef> blisterParts;
        public List<BodyPartDef> rheumatismParts;

        private const int CheckTicks = 600;
        private const int MaxElapsedTicks = 2500;
        private const int PruneAbove = 1024;

        private static readonly Dictionary<int, int> lastCheck = new Dictionary<int, int>();
        private static readonly List<BodyPartRecord> tmpParts = new List<BodyPartRecord>();

        public override void OnIntervalPassed(Pawn pawn, Hediff cause)
        {
            if (!pawn.Spawned || !AtmosphereOverhaulSettings.DampAirAilmentsOn) return;
            int now = Find.TickManager.TicksGame;
            if (!lastCheck.TryGetValue(pawn.thingIDNumber, out int last)) { lastCheck[pawn.thingIDNumber] = now; return; }
            int elapsed = now - last;
            if (elapsed < CheckTicks) return;
            lastCheck[pawn.thingIDNumber] = now;
            if (lastCheck.Count > PruneAbove) Prune(now);
            if (elapsed > MaxElapsedTicks) elapsed = MaxElapsedTicks;
            Map map = pawn.Map;
            if (!AtmosphereInterface.TryGetRelativeHumidity(map, pawn.Position, out float rh)) return;
            float w = Mathf.Clamp01((rh - dampStartRh) / Mathf.Max(0.01f, dampFullRh - dampStartRh));
            if (w > 0f && BreathingGear.GearOf(pawn).Sealed) w = 0f;
            if (w <= 0f)
            {
                Recover(pawn, elapsed);
                return;
            }
            float k = Mathf.Clamp01((pawn.Position.GetTemperature(map) - 15f) / 15f);

            if (blister != null && blisterParts != null)
            {
                float rate = w * (0.5f + 0.5f * k) * AtmosphereOverhaulSettings.DampAirScale;
                if (rate > 0f && Rand.MTBEventOccurs(blisterMtbDays / rate, GenDate.TicksPerDay, elapsed))
                {
                    BodyPartRecord part = RandomPart(pawn, blisterParts, blister, true);
                    if (part != null) pawn.health.AddHediff(blister, part);
                }
            }

            if (rheumatism != null && rheumatismParts != null)
            {
                float age = 1f;
                float life = pawn.RaceProps.lifeExpectancy;
                if (life > 0f) age = 0.3f + 2f * pawn.ageTracker.AgeBiologicalYearsFloat / life;
                float rate = w * (1f - 0.7f * k) * age * AtmosphereOverhaulSettings.DampAirScale;
                if (rate > 0f && Rand.MTBEventOccurs(rheumatismMtbDays / rate, GenDate.TicksPerDay, elapsed))
                {
                    BodyPartRecord part = RandomPart(pawn, rheumatismParts, rheumatism, false);
                    if (part == null) return;
                    Hediff existing = FindOn(pawn, rheumatism, part);
                    if (existing != null) existing.Severity += rheumatismWorsening;
                    else
                    {
                        Hediff h = HediffMaker.MakeHediff(rheumatism, pawn, part);
                        h.Severity = rheumatismInitialSeverity;
                        pawn.health.AddHediff(h, part);
                    }
                }
            }
        }

        private static readonly List<int> staleIds = new List<int>();

        private static void Prune(int now)
        {
            staleIds.Clear();
            foreach (KeyValuePair<int, int> kv in lastCheck) if (now - kv.Value > GenDate.TicksPerDay) staleIds.Add(kv.Key);
            for (int i = 0; i < staleIds.Count; i++) lastCheck.Remove(staleIds[i]);
            staleIds.Clear();
        }

        private void Recover(Pawn pawn, int elapsed)
        {
            if (rheumatism == null) return;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            float step = rheumatismDryRecoveryPerDay * elapsed / GenDate.TicksPerDay;
            for (int i = hediffs.Count - 1; i >= 0; i--)
                if (hediffs[i].def == rheumatism) hediffs[i].Severity -= step;
        }

        private static Hediff FindOn(Pawn pawn, HediffDef def, BodyPartRecord part)
        {
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
                if (hediffs[i].def == def && hediffs[i].Part == part) return hediffs[i];
            return null;
        }

                private static BodyPartRecord RandomPart(Pawn pawn, List<BodyPartDef> kinds, HediffDef def, bool skipIfHas)
        {
            tmpParts.Clear();
            HediffSet set = pawn.health.hediffSet;
            foreach (BodyPartRecord part in set.GetNotMissingParts())
            {
                if (!kinds.Contains(part.def)) continue;
                if (set.PartOrAnyAncestorHasDirectlyAddedParts(part)) continue;
                if (skipIfHas && FindOn(pawn, def, part) != null) continue;
                tmpParts.Add(part);
            }
            BodyPartRecord result = tmpParts.Count > 0 ? tmpParts.RandomElement() : null;
            tmpParts.Clear();
            return result;
        }
    }
}
