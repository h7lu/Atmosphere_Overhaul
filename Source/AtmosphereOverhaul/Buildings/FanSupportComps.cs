using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        public sealed class CompJetGlower : CompGlower
    {
        private bool forceOff;
        private float lastRadius = -1f;
        private ColorInt lastColor;
        private bool lastLit;
        private CompPairedJet Jet { get { return parent.GetComp<CompPairedJet>(); } }
        protected override bool ShouldBeLitNow
        {

            get { return parent.Spawned && !forceOff && Jet != null && Jet.Power > 0.01f && !Jet.FlamedOut
                && parent.GetComp<CompRefuelable>()?.HasFuel == true
                && parent.GetComp<CompFlickable>()?.SwitchIsOn != false
                && parent.GetComp<CompBreakdownable>()?.BrokenDown != true
                && GlowRadius > 0f; }
        }
        public override float GlowRadius
        {
            get { return Jet == null ? 0f : PairedJetMath.LightCurve(Jet.Power, Jet.Props.lightRadius, Jet.Props.fullLightRadius); }
            set { base.GlowRadius = value; }
        }
        public override ColorInt GlowColor
        {
            get { return Jet == null ? new ColorInt(0, 0, 0, 0) : CompFanIndicator.IndicatorColor(Jet.Props.lightColor,
                PairedJetMath.LightCurve(Jet.Power, Jet.Props.lightIntensity, Jet.Props.fullLightIntensity)); }
            set { base.GlowColor = value; }
        }
        public override void CompTick() { base.CompTick(); RefreshLight(); }
        public override void CompTickInterval(int delta) { base.CompTickInterval(delta); RefreshLight(); }
        public void RefreshLight()
        {
            if (!parent.Spawned) return;
            float radius = GlowRadius;
            ColorInt color = GlowColor;
            bool lit = ShouldBeLitNow;
            if (radius == lastRadius && color.Equals(lastColor) && lit == lastLit) return;

            forceOff = true;
            try { UpdateLit(parent.Map); }
            finally { forceOff = false; }
            UpdateLit(parent.Map);
            lastRadius = radius; lastColor = color; lastLit = lit;
        }
    }

        public sealed class CompFanIndicator : CompGlower
    {
        private CompSingleFieldFan Fan { get { return parent.GetComp<CompSingleFieldFan>(); } }
        protected override bool ShouldBeLitNow { get { return parent.Spawned && Fan != null && Fan.ShouldBeLitNow(); } }
        public override float GlowRadius
        {
            get { return Fan != null ? Fan.Props.lightRadius : 0f; }
            set { base.GlowRadius = value; }
        }
        public override ColorInt GlowColor
        {
            get
            {
                CompSingleFieldFan fan = Fan;
                if (fan == null) return new ColorInt(0, 0, 0, 0);
                return IndicatorColor(fan.Props.lightColor, fan.Props.lightIntensity);
            }
            set { base.GlowColor = value; }
        }

                public static ColorInt IndicatorColor(ColorInt tint, float intensity)
        {
            float peak = Mathf.Max(1f, Mathf.Max(tint.r, Mathf.Max(tint.g, tint.b)));
            float scale = 255f * Mathf.Clamp01(intensity) / peak;
            return new ColorInt(Mathf.RoundToInt(Mathf.Max(0, tint.r) * scale),
                Mathf.RoundToInt(Mathf.Max(0, tint.g) * scale),
                Mathf.RoundToInt(Mathf.Max(0, tint.b) * scale), 0);
        }
    }
}
