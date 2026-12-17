using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AtmosphereOverhaul.Buildings
{
        [StaticConstructorOnStartup]
    public static class GoalStepGizmos
    {
        public const float MaxPressureKPa = 20f * GasTankMath.StandardKPa;

        private static readonly Texture2D PressureLower = Tex("PressureLower", "UI/Commands/TempLower");
        private static readonly Texture2D PressureRaise = Tex("PressureRaise", "UI/Commands/TempRaise");
        private static readonly Texture2D PressureReset = Tex("PressureReset", "UI/Commands/TempReset");
        private static readonly Texture2D HumidLower = Tex("HumidLower", "UI/Commands/TempLower");
        private static readonly Texture2D HumidRaise = Tex("HumidRaise", "UI/Commands/TempRaise");
        private static readonly Texture2D HumidReset = Tex("HumidReset", "UI/Commands/TempReset");
        private static readonly Texture2D O2Lower = Tex("O2Lower", "UI/Commands/TempLower");
        private static readonly Texture2D O2Raise = Tex("O2Raise", "UI/Commands/TempRaise");
        private static readonly Texture2D O2Reset = Tex("O2Reset", "UI/Commands/TempReset");

        private static Texture2D Tex(string name, string vanillaFallback)
        {
            return ContentFinder<Texture2D>.Get("UI/Gizmos/" + name, false) ?? ContentFinder<Texture2D>.Get(vanillaFallback);
        }

                public static IEnumerable<Gizmo> Pressure(Thing owner, Func<float> getKPa, Action<float> setKPa, string tipKey)
        {
            return Make(owner, () => getKPa() * 10f, v => setKPa(v / 10f), 10f, 100f, 1013.25f, 0f, MaxPressureKPa * 10f,
                " hPa", PressureLower, PressureRaise, PressureReset, tipKey);
        }

                public static IEnumerable<Gizmo> Humidity(Thing owner, Func<float> getPercent, Action<float> setPercent, string tipKey)
        {
            return Make(owner, getPercent, setPercent, 1f, 10f, 50f, 0f, 100f, "%", HumidLower, HumidRaise, HumidReset, tipKey);
        }

                public static IEnumerable<Gizmo> Oxygen(Thing owner, Func<float> getPercent, Action<float> setPercent, string tipKey)
        {
            return Make(owner, getPercent, setPercent, 1f, 10f, 21f, 0f, 100f, "% O2", O2Lower, O2Raise, O2Reset, tipKey);
        }

        private static IEnumerable<Gizmo> Make(Thing owner, Func<float> get, Action<float> set, float small, float big,
            float reset, float min, float max, string unit, Texture2D lower, Texture2D raise, Texture2D resetIcon, string tipKey)
        {
            string desc = "AO_GoalStepDesc".Translate(get().ToString("0") + unit, tipKey.Translate());
            yield return Step(owner, get, set, -big, min, max, unit, lower, KeyBindingDefOf.Misc5, desc);
            yield return Step(owner, get, set, -small, min, max, unit, lower, KeyBindingDefOf.Misc4, desc);
            yield return new Command_Action
            {
                defaultLabel = "AO_GoalReset".Translate(reset.ToString("0") + unit),
                defaultDesc = desc,
                hotKey = KeyBindingDefOf.Misc1,
                icon = resetIcon,
                action = () =>
                {
                    set(reset);
                    SoundDefOf.Tick_Tiny.PlayOneShotOnCamera();
                    Mote(owner, get(), unit);
                }
            };
            yield return Step(owner, get, set, small, min, max, unit, raise, KeyBindingDefOf.Misc2, desc);
            yield return Step(owner, get, set, big, min, max, unit, raise, KeyBindingDefOf.Misc3, desc);
        }

        private static Command_Action Step(Thing owner, Func<float> get, Action<float> set, float step, float min, float max,
            string unit, Texture2D icon, KeyBindingDef key, string desc)
        {
            return new Command_Action
            {
                defaultLabel = (step > 0f ? "+" : "") + step.ToString("0") + unit,
                defaultDesc = desc,
                hotKey = key,
                icon = icon,
                action = () =>
                {
                    SoundDefOf.DragSlider.PlayOneShotOnCamera();
                    set(Mathf.Clamp(Mathf.Round(get() + step), min, max));
                    Mote(owner, get(), unit);
                }
            };
        }

        private static void Mote(Thing owner, float value, string unit)
        {
            if (owner != null && owner.Spawned)
                MoteMaker.ThrowText(owner.TrueCenter() + new Vector3(0.5f, 0f, 0.5f), owner.Map,
                    "AO_GoalMote".Translate(value.ToString("0") + unit), Color.white);
        }
    }
}
