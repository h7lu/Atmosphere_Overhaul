using AtmosphereOverhaul.RimWorld.Global;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;

namespace AtmosphereOverhaul.Patches
{

    [HarmonyPatch(typeof(QuestUtility), nameof(QuestUtility.SendLetterQuestAvailable))]
    internal static class QuestUtility_SendLetterQuestAvailable_ClimateDevicePatch
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Quest quest, string discoveryMethod)
            => !GlobalAtmosphereWorldComponent.TryDeferQuestLetter(quest, discoveryMethod);
    }

    [HarmonyPatch(typeof(CompCauseGameCondition), nameof(CompCauseGameCondition.CompTick))]
    internal static class CompCauseGameCondition_CompTick_ClimateDevicePatch
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(CompCauseGameCondition __instance)
            => !GlobalAtmosphereWorldComponent.IsHiddenDeviceThing(__instance.parent);
    }

    [HarmonyPatch(typeof(WorldObjectSelectionUtility), nameof(WorldObjectSelectionUtility.HiddenBehindTerrainNow))]
    internal static class WorldObjectSelectionUtility_HiddenBehindTerrainNow_ClimateDevicePatch
    {
        private static void Postfix(WorldObject o, ref bool __result)
        {
            if (!__result && GlobalAtmosphereWorldComponent.IsHiddenSite(o)) __result = true;
        }
    }

    [HarmonyPatch(typeof(WorldObject), nameof(WorldObject.Draw))]
    internal static class WorldObject_Draw_ClimateDevicePatch
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(WorldObject __instance) => !GlobalAtmosphereWorldComponent.IsHiddenSite(__instance);
    }
}
