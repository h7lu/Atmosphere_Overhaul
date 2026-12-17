using System;
using AtmosphereOverhaul.Patches;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        internal static class DuctGridOverlay
    {
        private static Material commonAtlas, hiddenAtlas;

        internal static void DrawThisFrame()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null) return;
            if (commonAtlas == null)
            {
                commonAtlas = MaterialPool.MatFrom("Things/Buildings/DuctAbstract_Atlas", ShaderDatabase.MetaOverlay);
                hiddenAtlas = MaterialPool.MatFrom("Things/Buildings/HiddenDuctAbstract_Atlas", ShaderDatabase.MetaOverlay);
            }
            component.DrawDuctGrids(commonAtlas, hiddenAtlas);
            DrawCowlCaps(map, component);
        }

        private static Material cowlCap;

                private static void DrawCowlCaps(Map map, AtmosphereMapComponent component)
        {
            var cowls = component.DuctCowls;
            if (cowls.Count == 0) return;
            if (cowlCap == null)
                cowlCap = MaterialPool.MatFrom("Things/Buildings/RoofVentCowl_MenuIcon", ShaderDatabase.Transparent, new Color(1f, 1f, 1f, 0.5f));
            CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(1);
            for (int i = 0; i < cowls.Count; i++)
            {
                Thing t = cowls[i].parent;
                if (!t.Spawned || t.Map != map || !view.Contains(t.Position)) continue;
                var cp = (CompProperties_RoofCowl)cowls[i].props;
                Vector2 size = cp.capDrawSize;
                if (size.x <= 0f || size.y <= 0f) size = t.def.graphicData != null ? t.def.graphicData.drawSize : Vector2.one;
                Vector3 centre = t.Position.ToVector3ShiftedWithAltitude(AltitudeLayer.MetaOverlays);
                centre.z += cp.capYOffset;
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(centre, Quaternion.identity, new Vector3(size.x, 1f, size.y)), cowlCap, 0);
            }
        }
    }

    [HarmonyPatch(typeof(MainTabWindow_Architect), nameof(MainTabWindow_Architect.WindowUpdate))]
    internal static class DuctGridArchitectTabPatch
    {
        private static Func<MainTabWindow_Architect, ArchitectCategoryTab> openTab;

        private static void Postfix(MainTabWindow_Architect __instance)
        {
            if (openTab == null)
                openTab = AccessTools.MethodDelegate<Func<MainTabWindow_Architect, ArchitectCategoryTab>>(AccessTools.Method(typeof(MainTabWindow_Architect), "OpenTab"));
            ArchitectCategoryTab tab = openTab(__instance);
            if (tab != null && tab.def != null && tab.def.defName == "AO_Atmosphere") DuctGridOverlay.DrawThisFrame();
        }
    }

    [HarmonyPatch(typeof(BuildDesignatorUtility), nameof(BuildDesignatorUtility.TryDrawPowerGridAndAnticipatedConnection))]
    internal static class DuctGridPlacingPatch
    {
        private static void Postfix(BuildableDef def)
        {
            ThingDef thingDef = def as ThingDef;
            if (thingDef == null) return;
            if (thingDef.GetCompProperties<CompProperties_DuctNode>() != null || thingDef.GetCompProperties<CompProperties_VentGrille>() != null
                || thingDef.GetCompProperties<CompProperties_RoofCowl>() != null)
                DuctGridOverlay.DrawThisFrame();
        }
    }
}
