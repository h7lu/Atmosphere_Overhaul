using System;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.DBH
{

    [StaticConstructorOnStartup]
    public static class DbhCompat
    {
        public static readonly Harmony Harmony = new Harmony("h7lu.AtmosphereOverhaul.DCH");

        static DbhCompat()
        {
            try
            {
                Harmony.PatchAll(typeof(DbhCompat).Assembly);
                DbhHeat.Patch(Harmony);
                Log.Message("[AtmosphereOverhaul] Dubs Central Heating compatibility active: radiators, air conditioning, freezers and ceiling fans run on the atmosphere.");
            }
            catch (Exception e)
            {
                Log.Error("[AtmosphereOverhaul] Dubs Central Heating compatibility failed to start: " + e);
            }
        }

                public static bool HasAtmosphere(Map map)
        {
            AtmosphereMapComponent c = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            return c != null && c.HasEngine;
        }
    }

        public sealed class DchMaintainComponent : MapComponent
    {
        public DchMaintainComponent(Map map) : base(map) { }

        public override void MapComponentTick()
        {
            if (Find.TickManager.TicksGame % 240 == 0 && DbhCompat.HasAtmosphere(map)) DbhHeat.Maintain(map);
        }
    }
}
