using System.Collections.Generic;
using System.Text;
using AtmosphereOverhaul.Pawns;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        [StaticConstructorOnStartup]
    public sealed class Gizmo_SuitStatus : Gizmo
    {
        private static readonly Texture2D FullBar = SolidColorMaterials.NewSolidColorTexture(new Color(0.25f, 0.6f, 0.85f));
        private static readonly Texture2D LowBar = SolidColorMaterials.NewSolidColorTexture(new Color(0.85f, 0.35f, 0.2f));
        private static readonly Texture2D EmptyBar = SolidColorMaterials.NewSolidColorTexture(Color.clear);
        private static readonly Color Good = new Color(0.55f, 0.9f, 0.55f);
        private static readonly Color Bad = new Color(1f, 0.45f, 0.4f);

        private readonly Pawn pawn;

        public Gizmo_SuitStatus(Pawn pawn)
        {
            this.pawn = pawn;
            Order = -99f;
        }

        public override float GetWidth(float maxWidth)
        {
            return 160f;
        }

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), 75f);
            Rect inner = rect.ContractedBy(6f);
            Widgets.DrawWindowBackground(rect);

            CompBreathingSupply supply = BreathingGear.WornSupply(pawn);
            BreathingGear.Gear gear = BreathingGear.GearOf(pawn);
            bool sampled = PawnAtmosphere.TrySample(pawn, out float air, out float airOxygen);
            float body = air, breath = airOxygen;
            bool supplying = false;
            if (sampled) BreathingGear.Effective(pawn, air, airOxygen, out body, out breath, out supplying);

            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(inner.x, inner.y, inner.width, 16f), "AO_SuitStatusTitle".Translate());

            Rect bar = new Rect(inner.x, inner.y + 17f, inner.width, 18f);
            if (supply != null)
            {
                float fraction = supply.Fraction;
                Widgets.FillableBar(bar, fraction, fraction < 0.25f ? LowBar : FullBar, EmptyBar, false);
                float hours = supply.HoursLeft(pawn);
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(bar, "AO_SuitStatusGas".Translate(fraction.ToStringPercent("F0"),
                    float.IsInfinity(hours) ? "-" : hours.ToString("0.#")));
                Text.Anchor = TextAnchor.UpperLeft;
            }
            else
            {
                Widgets.DrawBoxSolid(bar, new Color(0f, 0f, 0f, 0.25f));
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(bar, "AO_SuitStatusNoSupply".Translate());
                Text.Anchor = TextAnchor.UpperLeft;
            }

            Rect line1 = new Rect(inner.x, inner.y + 37f, inner.width, 14f);
            if (sampled)
            {
                bool bodyOk = WithinLimits(body, breath);
                GUI.color = bodyOk ? Good : Bad;
                Widgets.Label(line1, "AO_SuitStatusBody".Translate(body.ToString("0"), breath.ToString("0")));
                GUI.color = Color.white;
            }
            else
            {
                Widgets.Label(line1, "AO_SuitStatusNoAir".Translate());
            }

            Rect line2 = new Rect(inner.x, inner.y + 50f, inner.width, 14f);
            string seal = gear.Sealed ? "AO_SuitStatusSealed".Translate(gear.SuitPressureHpa.ToString("0")).Resolve()
                                      : "AO_SuitStatusUnsealed".Translate().Resolve();
            string state = supply == null ? "" : " · " + StateLabel(supply, supplying);
            Widgets.Label(line2, seal + state);
            Text.Font = GameFont.Small;

            TooltipHandler.TipRegion(rect, () => Tip(sampled, air, airOxygen, body, breath), 0x5A17A1);
            return new GizmoResult(GizmoState.Clear);
        }

        private bool WithinLimits(float body, float breath)
        {
            float o2Min = pawn.GetStatValue(AtmospherePawnDefOf.AO_OxygenPressureMin, true, 60);
            float o2Max = pawn.GetStatValue(AtmospherePawnDefOf.AO_OxygenPressureMax, true, 60);
            float pMin = pawn.GetStatValue(AtmospherePawnDefOf.AO_AirPressureMin, true, 60);
            float pMax = pawn.GetStatValue(AtmospherePawnDefOf.AO_AirPressureMax, true, 60);
            return breath >= o2Min && breath <= o2Max && body >= pMin && body <= pMax;
        }

        private static string StateLabel(CompBreathingSupply supply, bool supplying)
        {
            if (supply.Breached) return "AO_SuitState_Breached".Translate();
            if (supply.Empty) return "AO_SuitState_Empty".Translate();
            return supplying ? "AO_SuitState_On".Translate() : "AO_SuitState_Standby".Translate();
        }

        private string Tip(bool sampled, float air, float airOxygen, float body, float breath)
        {
            var sb = new StringBuilder();
            if (sampled)
                sb.AppendLine("AO_SuitTip_Air".Translate(air.ToString("0"), airOxygen.ToString("0"), body.ToString("0"), breath.ToString("0")));
            sb.AppendLine("AO_SuitStatusLimits".Translate(
                pawn.GetStatValue(AtmospherePawnDefOf.AO_OxygenPressureMin, true, 60).ToString("0"),
                pawn.GetStatValue(AtmospherePawnDefOf.AO_OxygenPressureMax, true, 60).ToString("0"),
                pawn.GetStatValue(AtmospherePawnDefOf.AO_AirPressureMin, true, 60).ToString("0"),
                pawn.GetStatValue(AtmospherePawnDefOf.AO_AirPressureMax, true, 60).ToString("0")));
            CompBreathingSupply supply = BreathingGear.WornSupply(pawn);
            if (supply != null) sb.AppendLine("AO_BreathingInspect".Translate(supply.LabelRemaining, ("AO_BreathingMode_" + supply.mode).Translate()));
            PawnProtection.AppendApparelExplanation(pawn, sb);
            return sb.ToString().TrimEndNewlines();
        }

                public static bool WearsVacuumGear(Pawn pawn)
        {
            List<Apparel> worn = pawn?.apparel?.WornApparel;
            if (worn == null) return false;
            for (int i = 0; i < worn.Count; i++)
                if (PawnProtection.ApparelAirTightness(worn[i].def) > 0f || worn[i].TryGetComp<CompBreathingSupply>() != null)
                    return true;
            return false;
        }
    }
}

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    internal static class Pawn_GetGizmos_SuitStatusPatch
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Pawn __instance)
        {
            foreach (Gizmo g in __result) yield return g;
            if (__instance.IsColonistPlayerControlled && Gizmo_SuitStatus.WearsVacuumGear(__instance))
                yield return new Gizmo_SuitStatus(__instance);
        }
    }
}
