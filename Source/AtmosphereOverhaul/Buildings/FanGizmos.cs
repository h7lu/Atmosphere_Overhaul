using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
    public sealed class GizmoFanStoredEnergy : Gizmo
    {
        private readonly CompSingleFieldFan fan;
        private readonly CompMainspring spring;
        public GizmoFanStoredEnergy(CompSingleFieldFan fan)
        {
            this.fan = fan;
            spring = fan.parent.GetComp<CompMainspring>();
            Order = -91f;
        }
        public override float GetWidth(float maxWidth) { return 190f; }
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), Height);
            Widgets.DrawWindowBackground(rect);
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            Color oldColor = GUI.color;
            try
            {
                GUI.color = Color.white;
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(rect.x + 8f, rect.y + 4f, rect.width - 42f, 24f),
                    (spring != null ? "AO_Mainspring" : "AO_FanStoredEnergy").Translate());
                if (spring != null)
                {
                    Rect toggle = new Rect(rect.xMax - 28f, rect.y + 5f, 20f, 20f);
                    bool enabled = spring.AutoRewind;
                    Widgets.Checkbox(toggle.position, ref enabled, 20f);
                    if (enabled != spring.AutoRewind) spring.SetAutoRewind(enabled);
                    TooltipHandler.TipRegion(toggle, "AO_FanAutoRewindTip".Translate());
                }
                Rect bar = new Rect(rect.x + 8f, rect.y + 33f, rect.width - 16f, 30f);
                float capacity = fan.Props.storedEnergyCapacityJoules;
                float energy = fan.StoredEnergyJoules;
                float fraction = capacity > 0f ? Mathf.Clamp01(energy / capacity) : 0f;
                Widgets.DrawBoxSolid(bar, new Color(0.12f, 0.12f, 0.12f));
                Widgets.DrawBoxSolid(new Rect(bar.x, bar.y, bar.width * fraction, bar.height),
                    new Color(0.25f, 0.48f, 0.38f));
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(bar, energy.ToString("0") + " / " + capacity.ToString("0") + " J");
                TooltipHandler.TipRegion(bar, "AO_FanEnergyReadout".Translate(
                    energy.ToString("0.0"), capacity.ToString("0.0")));
            }
            finally { Text.Font = oldFont; Text.Anchor = oldAnchor; GUI.color = oldColor; }
            return new GizmoResult(Mouse.IsOver(rect) ? GizmoState.Mouseover : GizmoState.Clear);
        }
    }

    public sealed class GizmoFanOutput : Gizmo
    {
        private readonly CompSingleFieldFan fan;
        public GizmoFanOutput(CompSingleFieldFan fan) { this.fan = fan; Order = -90f; }
        public override float GetWidth(float maxWidth) { return 190f; }
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), Height);
            Widgets.DrawWindowBackground(rect);
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            try
            {
                Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.UpperCenter;
                Widgets.Label(new Rect(rect.x + 6f, rect.y + 5f, rect.width - 12f, 20f), "AO_FanAdjustPower".Translate());
                Text.Anchor = TextAnchor.UpperLeft;
                float selected = Widgets.HorizontalSlider(new Rect(rect.x + 12f, rect.y + 32f, rect.width - 24f, 24f),
                    fan.OutputPowerWatts, 0f, fan.Props.maxPowerWatts, true,
                    fan.OutputPowerWatts.ToString("0") + " W", "0", fan.Props.maxPowerWatts.ToString("0"), 1f);
                if (!Mathf.Approximately(selected, fan.OutputPowerWatts)) fan.SetOutputPower(selected);
                TooltipHandler.TipRegion(rect, (fan.Props.powerSource == FanPowerSource.Unlimited
                    ? "AO_FanUnlimitedPowerTip" : "AO_FanPowerTip").Translate());
            }
            finally { Text.Font = oldFont; Text.Anchor = oldAnchor; }
            return new GizmoResult(Mouse.IsOver(rect) ? GizmoState.Mouseover : GizmoState.Clear);
        }
    }

    public sealed class GizmoFanRotation : Gizmo
    {
        private readonly System.Action<bool> rotate;
        private static readonly Texture2D Clockwise = ContentFinder<Texture2D>.Get("UI/Gizmos/Fan/rotateClockwise");
        private static readonly Texture2D Counterclockwise = ContentFinder<Texture2D>.Get("UI/Gizmos/Fan/rotateCounterClockwise");
        public GizmoFanRotation(CompSingleFieldFan fan) : this(cw => fan.TryRotate(cw)) { }
                public GizmoFanRotation(System.Action<bool> rotate) { this.rotate = rotate; Order = -89f; }
        public override float GetWidth(float maxWidth) { return 140f; }
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), Height);
            Widgets.DrawWindowBackground(rect);
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            try
            {
                Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.UpperCenter;
                Widgets.Label(new Rect(rect.x + 4f, rect.y + 5f, rect.width - 8f, 20f), "AO_FanRotate".Translate());
                Rect ccw = new Rect(rect.x + 18f, rect.y + 27f, 38f, 38f);
                Rect cw = new Rect(rect.x + 84f, rect.y + 27f, 38f, 38f);
                if (Widgets.ButtonImage(ccw, Counterclockwise)) rotate(false);
                if (Widgets.ButtonImage(cw, Clockwise)) rotate(true);
                TooltipHandler.TipRegion(ccw, "AO_FanRotateCCW".Translate());
                TooltipHandler.TipRegion(cw, "AO_FanRotateCW".Translate());
            }
            finally { Text.Font = oldFont; Text.Anchor = oldAnchor; }
            return new GizmoResult(Mouse.IsOver(rect) ? GizmoState.Mouseover : GizmoState.Clear);
        }
    }
}
