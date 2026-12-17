using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(PlaySettings), "DoPlaySettingsGlobalControls")]
    public static class PlaySettingsPatch
    {
        public static void Postfix(WidgetRow row, bool worldView)
        {
            if (Current.ProgramState != ProgramState.Playing)
            {
                return;
            }

            if (worldView)
            {
                AtmosphereOverlayButtons.DoWorldOverlayButtons(row);
                return;
            }

            if (Find.CurrentMap != null)
            {
                AtmosphereOverlayButtons.DoMapOverlayButtons(row);
            }
        }
    }
}
