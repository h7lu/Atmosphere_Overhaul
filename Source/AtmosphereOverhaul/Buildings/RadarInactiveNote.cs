using System.Collections.Generic;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        public sealed class CompProperties_RadarInactiveNote : CompProperties
    {
        public CompProperties_RadarInactiveNote() { compClass = typeof(CompRadarInactiveNote); }
    }

    public sealed class CompRadarInactiveNote : ThingComp
    {
        public override string CompInspectStringExtra() { return "AO_RadarInactive".Translate(); }
    }

        [StaticConstructorOnStartup]
    public static class WeatherRadarInactiveSetup
    {
        static WeatherRadarInactiveSetup()
        {
            if (WeatherEngineChoice.UsesSimulator) return;
            ThingDef radar = DefDatabase<ThingDef>.GetNamedSilentFail("AO_DopplerWeatherRadar");
            if (radar == null || radar.comps == null) return;
            for (int i = 0; i < radar.comps.Count; i++)
                if (radar.comps[i] is CompProperties_Power power) HarmonyLib.AccessTools.Field(typeof(CompProperties_Power), "basePowerConsumption").SetValue(power, 0f);
            var note = new CompProperties_RadarInactiveNote();
            radar.comps.Add(note);
            note.ResolveReferences(radar);
        }
    }
}
