using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{

    [HarmonyPatch(typeof(GenScene), nameof(GenScene.GoToMainMenu))]
    internal static class GenScene_GoToMainMenu_OverlayResetPatch
    {
        private static void Prefix() => AtmosphereOverlaySettings.SwitchAllOff();
    }

    [HarmonyPatch(typeof(Game), nameof(Game.LoadGame))]
    internal static class Game_LoadGame_OverlayResetPatch
    {
        private static void Prefix() => AtmosphereOverlaySettings.SwitchAllOff();
    }

    [HarmonyPatch(typeof(Game), nameof(Game.InitNewGame))]
    internal static class Game_InitNewGame_OverlayResetPatch
    {
        private static void Prefix() => AtmosphereOverlaySettings.SwitchAllOff();
    }
}
