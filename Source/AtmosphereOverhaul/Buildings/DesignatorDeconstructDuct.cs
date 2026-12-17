using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        public abstract class Designator_DeconstructDuctBase : Designator_Deconstruct
    {
        private readonly bool hidden;

        protected Designator_DeconstructDuctBase(bool hidden, string labelKey, string descKey, string iconPath)
        {
            this.hidden = hidden;
            defaultLabel = labelKey.Translate();
            defaultDesc = descKey.Translate();
            icon = ContentFinder<Texture2D>.Get(iconPath);
            soundDragSustain = SoundDefOf.Designate_DragStandard;
            soundDragChanged = SoundDefOf.Designate_DragStandard_Changed;
            useMouseIcon = true;
            soundSucceeded = SoundDefOf.Designate_Deconstruct;
            hotKey = KeyBindingDefOf.Designator_Deconstruct;
        }

        public override AcceptanceReport CanDesignateThing(Thing t)
        {
            if (!IsPlainDuct(t.def, hidden)) return false;
            return base.CanDesignateThing(t);
        }

        public override void SelectedUpdate()
        {
            base.SelectedUpdate();
            DuctGridOverlay.DrawThisFrame();
        }

        internal static bool IsPlainDuct(ThingDef def, bool hidden)
        {
            return def != null && def.altitudeLayer == AltitudeLayer.Conduits && def.GetCompProperties<CompProperties_DuctNode>() != null
                && (def.defName == CompDuctNode.HiddenDefName) == hidden;
        }
    }

    public class Designator_DeconstructDuct : Designator_DeconstructDuctBase
    {
        public Designator_DeconstructDuct() : base(false, "AO_DesignatorDeconstructDuct", "AO_DesignatorDeconstructDuctDesc", "Things/Buildings/DeconstructDuct") { }
    }

    public class Designator_DeconstructHiddenDuct : Designator_DeconstructDuctBase
    {
        public Designator_DeconstructHiddenDuct() : base(true, "AO_DesignatorDeconstructHiddenDuct", "AO_DesignatorDeconstructHiddenDuctDesc", "Things/Buildings/DeconstructHiddenDuct") { }
    }
}
