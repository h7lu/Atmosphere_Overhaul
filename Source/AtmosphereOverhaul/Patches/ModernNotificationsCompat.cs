using System.Reflection;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    internal static class ModernNotificationsCompat
    {
        private static bool resolved;
        private static bool modActive;
        private static object settings;
        private static FieldInfo panelField;

        private static UnityEngine.Rect slot;
        private static int slotFrame = -10;

        public static int SlotLines => AtmosphereOverhaulSettings.CompactReadout ? 2 : 6;

        public static float TextHeight(string text)
        {
            GameFont font = Text.Font;
            Text.Font = GameFont.Small;
            float h = Text.CalcHeight(text, 2000f);
            Text.Font = font;
            return h;
        }

        public static float SlotHeight => TextHeight(string.Join("\n", System.Linq.Enumerable.Repeat("A", SlotLines))) + 12f;

        public static void InfoPanelPrefix(ref float curY, float left, float right)
        {
            float h = SlotHeight;
            slot = new UnityEngine.Rect(left, curY - h + 2f, right - left, h - 4f);
            slotFrame = UnityEngine.Time.frameCount;
            curY -= h;
        }

        public static bool TryGetSlot(out UnityEngine.Rect rect)
        {
            rect = slot;
            return UnityEngine.Time.frameCount - slotFrame <= 1;
        }

        public static bool PanelActive
        {
            get
            {
                if (!resolved)
                {
                    resolved = true;
                    modActive = ModsConfig.IsActive("astryl.ModernNotifications");
                    if (modActive)
                    {
                        try
                        {
                            System.Type mod = AccessTools.TypeByName("ModernNotifications.StyledWarningsMod");
                            MemberInfo member = (MemberInfo)AccessTools.Property(mod, "Settings") ?? AccessTools.Field(mod, "Settings");
                            settings = member is PropertyInfo p ? p.GetValue(null) : (member as FieldInfo)?.GetValue(null);
                            panelField = settings != null ? AccessTools.Field(settings.GetType(), "enablePanel") : null;
                            System.Type renderer = AccessTools.TypeByName("ModernNotifications.GlobalControlsRenderer");
                            MethodInfo infoPanel = renderer != null ? AccessTools.Method(renderer, "DrawInfoPanel") : null;
                            if (infoPanel != null)
                            {
                                new Harmony("h7lu.AtmosphereOverhaul.ModernNotifications").Patch(infoPanel,
                                    prefix: new HarmonyMethod(typeof(ModernNotificationsCompat), nameof(InfoPanelPrefix)));
                            }
                        }
                        catch (System.Exception ex)
                        {
                            Log.Warning("[AtmosphereOverhaul] Could not read the Modern Notifications panel setting, assuming it is on: " + ex.Message);
                        }
                    }
                }
                if (!modActive) return false;
                if (settings == null || panelField == null) return true;
                return (bool)panelField.GetValue(settings);
            }
        }
    }
}
