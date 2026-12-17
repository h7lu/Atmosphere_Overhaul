using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.GetInspectString))]
    internal static class Building_GetInspectString_LoadPatch
    {
        public static void Postfix(ThingWithComps __instance, ref string __result)
        {
            if (!(__instance is Building) || !__instance.Spawned || __instance.Map == null) return;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(__instance.Map);
            if (component == null) return;
            float load = component.StructureLoadAt(__instance.Position);
            if (load < 0f) return;
            string line = "AO_StructureLoad_Inspect".Translate(load.ToStringPercent("F0"));
            __result = __result.NullOrEmpty() ? line : __result + "\n" + line;
        }
    }

        [HarmonyPatch(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI))]
    internal static class UIRoot_Play_WeatherBannerPatch
    {
        public static void Postfix()
        {
            if (Event.current.type != EventType.Repaint) return;
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            if (component == null || !component.WaitingForForecast) return;
            string text = "AO_WeatherBanner".Translate(component.CachedFutureFrames, GlobalWeatherClockGate.ResumeFutureFrames);
            Text.Font = GameFont.Small;
            float width = Mathf.Min(UI.screenWidth - 40f, Text.CalcSize(text).x + 30f);
            Rect rect = new Rect((UI.screenWidth - width) / 2f, 70f, width, 30f);
            Widgets.DrawBoxSolid(rect, new Color(0f, 0f, 0f, 0.7f));
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(rect, text);
            Text.Anchor = TextAnchor.UpperLeft;
        }
    }
}
