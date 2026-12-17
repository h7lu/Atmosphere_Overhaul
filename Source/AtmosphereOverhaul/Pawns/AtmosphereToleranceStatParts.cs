using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
    public class StatPart_OxygenDelivery : StatPart
    {
        public float exponent = 0.5f;
        public float floor = 0.1f;

        private float Delivery(StatRequest req)
        {
            if (!(req.Thing is Pawn pawn) || pawn.health?.capacities == null) return 1f;
            float breathing = pawn.health.capacities.GetLevel(PawnCapacityDefOf.Breathing);
            float pumping = pawn.health.capacities.GetLevel(PawnCapacityDefOf.BloodPumping);
            return Mathf.Max(floor, breathing * pumping);
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            float delivery = Delivery(req);
            if (Mathf.Abs(delivery - 1f) > 0.001f) val /= Mathf.Pow(delivery, exponent);
        }

        public override string ExplanationPart(StatRequest req)
        {
            if (!(req.Thing is Pawn)) return null;
            float delivery = Delivery(req);
            if (Mathf.Abs(delivery - 1f) <= 0.001f) return null;
            return "AO_StatPart_OxygenDelivery".Translate(delivery.ToStringPercent("F0"),
                (1f / Mathf.Pow(delivery, exponent)).ToStringByStyle(ToStringStyle.FloatTwo, ToStringNumberSense.Factor));
        }
    }

    public class StatPart_AddStat : StatPart
    {
        public string stat;
        public float factor = 1f;
        public bool excludeApparel;

        private StatDef cached;
        private bool resolved;

        private StatDef Source
        {
            get
            {
                if (!resolved)
                {
                    cached = stat.NullOrEmpty() ? null : DefDatabase<StatDef>.GetNamedSilentFail(stat);
                    if (cached == parentStat) cached = null;
                    resolved = true;
                }
                return cached;
            }
        }

        private float Value(StatRequest req)
        {
            StatDef source = Source;
            if (source == null || !req.HasThing) return 0f;
            float value = req.Thing.GetStatValue(source, true, 60);
            if (excludeApparel && req.Thing is Pawn pawn && pawn.apparel != null)
            {
                List<Apparel> worn = pawn.apparel.WornApparel;
                for (int i = 0; i < worn.Count; i++)
                    value -= worn[i].def.equippedStatOffsets.GetStatOffsetFromList(source);
            }
            return value * factor;
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            val += Value(req);
        }

        public override string ExplanationPart(StatRequest req)
        {
            StatDef source = Source;
            if (source == null || !req.HasThing) return null;
            float value = Value(req);
            if (Mathf.Abs(value) < 0.0001f) return null;
            return "AO_StatPart_AddStat".Translate(source.LabelCap, value.ToStringByStyle(parentStat.toStringStyle, ToStringNumberSense.Offset));
        }
    }

    public enum VacuumScaleMode
    {
        Divide,
        Multiply,
        Power
    }

    public class StatPart_VacuumResistanceScale : StatPart
    {
        public VacuumScaleMode mode;

        private const float MaxScale = 1000f;
        public const float ImmuneResistance = 0.999f;
        private const float ImmuneUpper = 99999f;

        private static float Scale(StatRequest req, out float resistance)
        {
            resistance = 0f;
            if (!(req.Thing is Pawn pawn) || AtmospherePawnDefOf.AO_VacuumResistance == null) return 1f;
            resistance = Mathf.Clamp01(pawn.GetStatValue(AtmospherePawnDefOf.AO_VacuumResistance, true, 60));
            return Mathf.Min(MaxScale, 1f / Mathf.Max(1f / MaxScale, 1f - resistance));
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            float k = Scale(req, out float resistance);
            if (k <= 1.0001f) return;
            if (resistance >= ImmuneResistance)
            {
                val = mode == VacuumScaleMode.Divide ? 0f : ImmuneUpper;
                return;
            }
            switch (mode)
            {
                case VacuumScaleMode.Divide: val /= k; break;
                case VacuumScaleMode.Multiply: val *= k; break;
                case VacuumScaleMode.Power: val = Mathf.Pow(val, k); break;
            }
        }

        public override string ExplanationPart(StatRequest req)
        {
            float k = Scale(req, out float resistance);
            if (k <= 1.0001f) return null;
            if (resistance >= ImmuneResistance) return "AO_StatPart_VacuumImmune".Translate(resistance.ToStringPercent("F0")).Resolve();
            return "AO_StatPart_VacuumScale".Translate(resistance.ToStringPercent("F0"), k.ToString("F1")).Resolve();
        }
    }

    public class StatWorker_AtmosphereVacuumResistance : StatWorker
    {
        public override bool ShouldShowFor(StatRequest req)
        {
            if (!base.ShouldShowFor(req)) return false;
            return !(req.Thing is Pawn pawn) || pawn.RaceProps.IsFlesh;
        }

        public override float GetValueUnfinalized(StatRequest req, bool applyPostProcess = true)
        {
            if (req.Thing is Pawn pawn && pawn.IsMutant && pawn.mutant?.Def != null && !pawn.mutant.Def.breathesAir) return 1f;
            return base.GetValueUnfinalized(req, applyPostProcess);
        }
    }

    public class StatPart_BreathingSupplyFilter : StatPart
    {
        public override void TransformValue(StatRequest req, ref float val)
        {
            if (req.Thing is Pawn pawn && BreathingGear.SupplyingNow(pawn)) val = 1f;
        }

        public override string ExplanationPart(StatRequest req)
        {
            return req.Thing is Pawn pawn && BreathingGear.SupplyingNow(pawn)
                ? "AO_StatPart_BreathingSupplyFilter".Translate().Resolve() : null;
        }
    }

    public class StatPart_BodySizePower : StatPart
    {
        public float exponent = 0.25f;

        private static float Size(StatRequest req)
        {
            if (req.Thing is Pawn pawn) return Mathf.Max(0.01f, pawn.BodySize);
            if (req.Def is ThingDef def && def.race != null) return Mathf.Max(0.01f, def.race.baseBodySize);
            return 1f;
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            float size = Size(req);
            if (Mathf.Abs(size - 1f) > 0.001f) val *= Mathf.Pow(size, exponent);
        }

        public override string ExplanationPart(StatRequest req)
        {
            float size = Size(req);
            if (Mathf.Abs(size - 1f) <= 0.001f) return null;
            return "AO_StatPart_BodySize".Translate(size.ToString("F2"),
                Mathf.Pow(size, exponent).ToStringByStyle(ToStringStyle.FloatTwo, ToStringNumberSense.Factor));
        }
    }
}
