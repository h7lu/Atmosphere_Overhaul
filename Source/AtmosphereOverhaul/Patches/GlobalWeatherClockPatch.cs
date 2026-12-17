using AtmosphereOverhaul.RimWorld.Global;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(TickManager), "DoSingleTick")]
    public static class GlobalWeatherClockPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix()
        {
            var component = GlobalAtmosphereWorldComponent.Current;
            return component == null || component.AllowNextGameTick();
        }
    }

    [HarmonyPatch(typeof(TickManager), "CurTimeSpeed", MethodType.Setter)]
    public static class GlobalWeatherSpeedPatch
    {
        public static void Postfix(TickManager __instance)
        {
            GlobalAtmosphereWorldComponent.Current?.NotifyTimeSpeedChanged(__instance.CurTimeSpeed);
        }
    }

    [HarmonyPatch(typeof(TickManager), "TogglePaused")]
    public static class GlobalWeatherTogglePausePatch
    {
        public static void Postfix(TickManager __instance)
        {
            GlobalAtmosphereWorldComponent.Current?.NotifyTimeSpeedChanged(__instance.CurTimeSpeed);
        }
    }

    [HarmonyPatch(typeof(TickManager), "Pause")]
    public static class GlobalWeatherPausePatch
    {
        public static void Postfix(TickManager __instance)
        {
            GlobalAtmosphereWorldComponent.Current?.NotifyTimeSpeedChanged(__instance.CurTimeSpeed);
        }
    }
}
