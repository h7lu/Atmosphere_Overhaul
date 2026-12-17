using UnityEngine;
using Verse;
using RimWorld;

namespace AtmosphereOverhaul.Pawns
{
    public enum AtmosphereExposureAxis
    {
        OxygenLow,
        OxygenHigh,
        PressureLow,
        PressureHigh,
        Decompression,
        Compression
    }

    public class HediffGiver_AtmosphereTolerance : HediffGiver
    {
        public AtmosphereExposureAxis axis;
        public StatDef stat;
        public float severityPerExcess = 0.01f;
        public float excessExponent = 1f;
        public float minSeverityGain = 0.0005f;
        public float recoveryFraction = 0.027f;
        public float recoveryMin = 0.0015f;
        public float recoveryMax = 0.015f;

        public const float RatioFloorHpa = 10f;

        public override void OnIntervalPassed(Pawn pawn, Hediff cause)
        {
            float excess = 0f;
            if (stat != null && PawnAtmosphere.TryGetBodyAir(pawn, out float pressure, out float oxygen))
                excess = Excess(pawn, pressure, oxygen);

            float gain = 0f;
            if (excess > 0f)
                gain = Mathf.Max(minSeverityGain, severityPerExcess * Mathf.Pow(excess, excessExponent));
            if (gain > 0f)
            {
                Hediff before = pawn.health.hediffSet.GetFirstHediffOfDef(hediff);
                float previous = before != null ? before.Severity : 0f;
                HealthUtility.AdjustSeverity(pawn, hediff, gain);
                if (!pawn.Dead) HearingAftermath.OnSeverityRaised(pawn, hediff, previous, previous + gain);
                return;
            }

            Hediff existing = pawn.health.hediffSet.GetFirstHediffOfDef(hediff);
            if (existing == null) return;
            existing.Severity -= Mathf.Clamp(existing.Severity * recoveryFraction, recoveryMin, recoveryMax);
        }

        private float Excess(Pawn pawn, float pressure, float oxygen)
        {
            float limit = pawn.GetStatValue(stat, true, 60);
            switch (axis)
            {
                case AtmosphereExposureAxis.OxygenLow: return Below(oxygen, limit);
                case AtmosphereExposureAxis.OxygenHigh: return Above(oxygen, limit);
                case AtmosphereExposureAxis.PressureLow: return Below(pressure, limit);
                case AtmosphereExposureAxis.PressureHigh: return Above(pressure, limit);
                case AtmosphereExposureAxis.Decompression:
                case AtmosphereExposureAxis.Compression:
                {
                    float adapted = PawnAtmosphere.AdaptedPressureHpa(pawn);
                    if (adapted < 0f || limit <= 1.0001f) return 0f;
                    float a = Mathf.Max(RatioFloorHpa, adapted), p = Mathf.Max(RatioFloorHpa, pressure);
                    float ratio = axis == AtmosphereExposureAxis.Decompression ? a / p : p / a;
                    float logTolerance = Mathf.Log(limit);
                    return ratio > limit ? (Mathf.Log(ratio) - logTolerance) / logTolerance : 0f;
                }
            }
            return 0f;
        }

        private static float Below(float value, float limit)
        {
            return limit > 0f && value < limit ? (limit - value) / limit : 0f;
        }

        private static float Above(float value, float limit)
        {
            return limit > 0f && value > limit ? (value - limit) / limit : 0f;
        }
    }

    public class HediffGiver_OxygenSubpressure : HediffGiver
    {
        public HediffDef surplusHediff;
        public float lowOnsetFraction = 0.9f;
        public float highOnsetFraction = 1.1f;

        private const float MinimumToAdd = 0.05f;
        private const float SeverityPerInterval = 0.12f;

        public override void OnIntervalPassed(Pawn pawn, Hediff cause)
        {
            float deficit = 0f, surplus = 0f, breathed = -1f;
            if (AtmospherePawnDefOf.AO_OxygenPressureMin != null && PawnAtmosphere.TryGetBodyAir(pawn, out _, out float oxygen))
            {
                breathed = oxygen;
                float limit = pawn.GetStatValue(AtmospherePawnDefOf.AO_OxygenPressureMin, true, 60);
                float high = AtmospherePawnDefOf.AO_OxygenPressureMax != null ? pawn.GetStatValue(AtmospherePawnDefOf.AO_OxygenPressureMax, true, 60) : float.MaxValue;
                float normal = PawnAtmosphere.StandardOxygenHpa;
                float lowOnset = normal * lowOnsetFraction;
                float highOnset = normal * highOnsetFraction;
                if (limit > 0.0001f && oxygen >= limit && oxygen <= high)
                {
                    float lowSpan = lowOnset - limit;
                    float highSpan = SupplementalOxygen.BreathOxygenHpa - highOnset;
                    if (oxygen < lowOnset && lowSpan > 1f) deficit = Mathf.Clamp01((lowOnset - oxygen) / lowSpan);
                    else if (oxygen > highOnset && highSpan > 1f) surplus = Mathf.Clamp01((oxygen - highOnset) / highSpan);
                }
            }
            Drive(pawn, hediff, deficit, breathed);
            if (surplusHediff != null) Drive(pawn, surplusHediff, surplus, breathed);
        }

        private static void Drive(Pawn pawn, HediffDef def, float target, float breathed)
        {
            Hediff existing = pawn.health.hediffSet.GetFirstHediffOfDef(def);
            if (existing != null)
            {
                existing.Severity = Mathf.MoveTowards(existing.Severity, target, SeverityPerInterval);
                if (existing is Hediff_OxygenLevel shown) shown.breathedHpa = breathed;
                return;
            }
            if (target < MinimumToAdd) return;
            Hediff added = HediffMaker.MakeHediff(def, pawn);
            added.Severity = Mathf.Min(target, SeverityPerInterval);
            if (added is Hediff_OxygenLevel level) level.breathedHpa = breathed;
            pawn.health.AddHediff(added);
        }
    }

    public class Hediff_OxygenLevel : HediffWithComps
    {
        public float breathedHpa = -1f;

        public override string TipStringExtra
        {
            get
            {
                string text = base.TipStringExtra;
                if (breathedHpa < 0f) return text;
                string line = "AO_OxygenLevelTip".Translate(breathedHpa.ToString("F0"), PawnAtmosphere.StandardOxygenHpa.ToString("F0")).Resolve();
                return text.NullOrEmpty() ? line : text + "\n" + line;
            }
        }
    }

    public class HediffGiver_PressureAdaptation : HediffGiver
    {
        public StatDef halfLifeStat;
        public float staleResetHours = 24f;

        public override void OnIntervalPassed(Pawn pawn, Hediff cause)
        {
            if (!PawnAtmosphere.TryGetBodyAir(pawn, out float pressure, out _)) return;
            int now = Find.TickManager.TicksGame;
            Hediff_PressureAdaptation adaptation = pawn.health.hediffSet.GetFirstHediffOfDef(hediff) as Hediff_PressureAdaptation;
            if (adaptation == null)
            {
                adaptation = HediffMaker.MakeHediff(hediff, pawn) as Hediff_PressureAdaptation;
                if (adaptation == null) return;
                adaptation.adaptedHpa = pressure;
                adaptation.lastTick = now;
                pawn.health.AddHediff(adaptation);
                return;
            }

            int elapsed = now - adaptation.lastTick;
            if (adaptation.adaptedHpa < 0f || elapsed < 0 || elapsed > staleResetHours * GenDate.TicksPerHour)
            {
                adaptation.adaptedHpa = pressure;
            }
            else if (elapsed > 0)
            {
                float halfLifeHours = halfLifeStat != null ? pawn.GetStatValue(halfLifeStat, true, 250) : 0.5f;
                float halfLifeTicks = Mathf.Max(1f, halfLifeHours * GenDate.TicksPerHour);
                float k = 1f - Mathf.Pow(0.5f, elapsed / halfLifeTicks);
                adaptation.adaptedHpa += (pressure - adaptation.adaptedHpa) * k;
            }
            adaptation.lastTick = now;
        }
    }

    public class Hediff_PressureAdaptation : HediffWithComps
    {
        public float adaptedHpa = -1f;
        public int lastTick = -1;

        public override bool ShouldRemove => false;
        public override bool Visible => adaptedHpa >= 0f;

        public override string LabelInBrackets
        {
            get { return adaptedHpa >= 0f ? adaptedHpa.ToString("F0") + " hPa" : base.LabelInBrackets; }
        }

        public override string TipStringExtra
        {
            get
            {
                string text = base.TipStringExtra;
                if (adaptedHpa < 0f || pawn == null) return text;
                float tolerance = AtmospherePawnDefOf.AO_PressureChangeTolerance != null
                    ? pawn.GetStatValue(AtmospherePawnDefOf.AO_PressureChangeTolerance, true, 60) : 1.6f;
                float halfLife = AtmospherePawnDefOf.AO_PressureAdaptationHalfLife != null
                    ? pawn.GetStatValue(AtmospherePawnDefOf.AO_PressureAdaptationHalfLife, true, 250) : 0.5f;
                string current = PawnAtmosphere.TryGetBodyAir(pawn, out float pressure, out _) ? pressure.ToString("F0") + " hPa" : "-";
                string line = "AO_PressureAdaptation_Tip".Translate(adaptedHpa.ToString("F0"), current,
                    (adaptedHpa / tolerance).ToString("F0"), (adaptedHpa * tolerance).ToString("F0"), halfLife.ToString("F2"));
                return text.NullOrEmpty() ? line : text + "\n" + line;
            }
        }

        public override string DebugString()
        {
            return base.DebugString() + "\nadapted pressure: " + adaptedHpa.ToString("F0") + " hPa";
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref adaptedHpa, "adaptedHpa", -1f);
            Scribe_Values.Look(ref lastTick, "lastTick", -1);
        }
    }
}
