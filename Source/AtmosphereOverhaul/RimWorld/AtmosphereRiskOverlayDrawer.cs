using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed class AtmosphereRiskOverlayDrawer : ICellBoolGiver
    {
        private const float Opacity = 0.3f;
        private const int RenderQueue = 3610;

        private readonly Map map;
        private readonly AtmosphereMapComponent component;
        private readonly bool roofs;
        private CellBoolDrawer drawer;

        public AtmosphereRiskOverlayDrawer(Map map, AtmosphereMapComponent component, bool roofs)
        {
            this.map = map;
            this.component = component;
            this.roofs = roofs;
        }

        public Color Color { get { return Color.white; } }

        private CellBoolDrawer Drawer
        {
            get { return drawer ?? (drawer = new CellBoolDrawer(this, map.Size.x, map.Size.z, RenderQueue, Opacity)); }
        }

        public void MarkForDraw() { Drawer.MarkForDraw(); }
        public void Update() { Drawer.CellBoolDrawerUpdate(); }
        public void SetDirty() { if (drawer != null) drawer.SetDirty(); }

        private float Risk(int index)
        {
            return roofs ? component.RoofRiskAt(index) : component.BuildingRiskAt(index);
        }

        public bool GetCellBool(int index)
        {
            if (map.fogGrid.IsFogged(index)) return false;
            return Risk(index) >= 0f;
        }

                private static readonly Color SafeColor = Color.HSVToRGB(0.47f, 1f, 0.85f);

        public Color GetCellExtraColor(int index)
        {
            float risk = Mathf.Clamp01(Risk(index));
            if (risk <= 0f) return SafeColor;
            return Color.HSVToRGB(Mathf.Lerp(1f / 3f, 0f, risk), 1f, 1f);
        }
    }
}
