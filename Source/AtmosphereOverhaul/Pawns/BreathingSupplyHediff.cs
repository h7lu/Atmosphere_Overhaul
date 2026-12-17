using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        public class HediffGiver_BreathingSupply : HediffGiver
    {
        public override void OnIntervalPassed(Pawn pawn, Hediff cause)
        {
            CompBreathingSupply supply = BreathingGear.WornSupply(pawn);
            Hediff_BreathingGear shown = pawn.health.hediffSet.GetFirstHediffOfDef(hediff) as Hediff_BreathingGear;
            if (supply == null)
            {
                if (shown != null) pawn.health.RemoveHediff(shown);
                return;
            }
            if (shown == null)
            {
                shown = HediffMaker.MakeHediff(hediff, pawn) as Hediff_BreathingGear;
                if (shown == null) return;
                pawn.health.AddHediff(shown);
            }

            bool sampled = PawnAtmosphere.TrySample(pawn, out float air, out float airOxygen);
            float body = air, breath = airOxygen;
            bool supplying = false;
            BreathingGear.Gear decideGear = BreathingGear.GearOf(pawn);
            supply.supplyingNow = sampled && BreathingGear.Decide(pawn, supply, decideGear, air, airOxygen);
            if (sampled) BreathingGear.Effective(pawn, air, airOxygen, out body, out breath, out supplying);
            if (supplying)
            {
                float hours = 60f / GenDate.TicksPerHour;
                supply.oxygenM3 = Mathf.Max(0f, supply.oxygenM3 - BreathingGear.OxygenUseM3PerHour(pawn, supply.parent.def) * hours);
            }
            BreathingGear.Gear gear = BreathingGear.GearOf(pawn);
            shown.Set(supply, sampled, supplying, gear.Sealed, gear.SuitPressureHpa, air, airOxygen, body, breath);
        }
    }

        public class Hediff_BreathingGear : HediffWithComps
    {
        private string gearLabel;
        private BreathingSupplyMode mode;
        private float fraction, hoursLeft, suitPressure, air, airOxygen, body, breath;
        private bool sampled, supplying, sealedSuit, breached, empty;

        public override bool ShouldRemove => false;
        public override bool Visible => true;

        public void Set(CompBreathingSupply supply, bool sampled, bool supplying, bool sealedSuit, float suitPressure,
            float air, float airOxygen, float body, float breath)
        {
            gearLabel = supply.parent.LabelCap;
            mode = supply.mode;
            fraction = supply.Fraction;
            hoursLeft = supply.HoursLeft(pawn);
            breached = supply.Breached;
            empty = supply.Empty;
            this.sampled = sampled;
            this.supplying = supplying;
            this.sealedSuit = sealedSuit;
            this.suitPressure = suitPressure;
            this.air = air;
            this.airOxygen = airOxygen;
            this.body = body;
            this.breath = breath;
        }

        private string State
        {
            get
            {
                if (breached) return "AO_SuitState_Breached".Translate();
                if (empty) return "AO_SuitState_Empty".Translate();
                return supplying ? "AO_SuitState_On".Translate() : "AO_SuitState_Standby".Translate();
            }
        }

        public override string LabelInBrackets => State + ", " + fraction.ToStringPercent("F0");

        public override string TipStringExtra
        {
            get
            {
                var sb = new StringBuilder();
                string baseText = base.TipStringExtra;
                if (!baseText.NullOrEmpty()) sb.AppendLine(baseText);
                sb.AppendLine("AO_SuitTip_Gear".Translate(gearLabel ?? "-", ("AO_BreathingMode_" + mode).Translate(), State));
                sb.AppendLine("AO_SuitTip_Supply".Translate(fraction.ToStringPercent("F0"),
                    float.IsInfinity(hoursLeft) ? "-" : hoursLeft.ToString("0.#")));
                sb.AppendLine(sealedSuit ? "AO_SuitTip_Sealed".Translate(suitPressure.ToString("F0")).Resolve()
                                         : "AO_SuitTip_Unsealed".Translate().Resolve());
                if (sampled)
                    sb.AppendLine("AO_SuitTip_Air".Translate(air.ToString("F0"), airOxygen.ToString("F0"), body.ToString("F0"), breath.ToString("F0")));
                PawnProtection.AppendApparelExplanation(pawn, sb);
                return sb.ToString().TrimEndNewlines();
            }
        }
    }
}
