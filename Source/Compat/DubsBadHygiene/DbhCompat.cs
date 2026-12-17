using System;
using AtmosphereOverhaul.Pawns;
using AtmosphereOverhaul.RimWorld;
using DubsBadHygiene;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.DBH
{
    [StaticConstructorOnStartup]
    public static class DbhCompat
    {
        public static readonly Harmony Harmony = new Harmony("acutus.AtmosphereOverhaul.DBH");

        static DbhCompat()
        {
            try
            {
                Harmony.PatchAll(typeof(DbhCompat).Assembly);
                DbhHydroponics.Patch(Harmony);
                DbhHeat.Patch(Harmony);
                HydrationHooks.DrinkJob = DbhDrinking.DrinkJob;
                HydrationHooks.ColonyDrinkJob = DbhDrinking.ColonyDrinkJob;
                HydrationHooks.DrankFromCell = DbhDrinking.DrankFromCell;
                HydrationHooks.DrankUnits = DbhDrinking.DrankUnits;
                HydrationHooks.WaterMade = DbhWaterQuality.WaterMade;
                HydrationHooks.CondensateMade = water => DbhWaterQuality.Set(water, ContaminationLevel.Treated);
                HydrationHooks.DrawFromSource = DbhFetching.DrawFromSource;
                HydrationHooks.FindFetchSource = DbhFetching.FindFetchSource;
                HydrationHooks.PipeWaterOut = DbhPipes.PipeWaterOut;
                HydrationHooks.TankKg = DbhPipes.TankKg;
                HydrationHooks.PipeWaterKg = DbhPipes.PipeWaterKg;
                HydrationHooks.DrawPipeWater = DbhPipes.DrawPipeWater;
                HydrationHooks.SetTankKg = DbhPipes.SetTankKg;
                HydrationHooks.FetchSpotAnywhere = true;
                Log.Message("[AtmosphereOverhaul] Dubs Bad Hygiene compatibility active: thirst = "
                    + (HydrationUtility.Enabled ? "Atmosphere Overhaul (DBH thirst suppressed)" : "DBH")
                    + ", lite mode " + (Settings.LiteMode ? "on" : "off") + ".");
            }
            catch (Exception e)
            {
                Log.Error("[AtmosphereOverhaul] Dubs Bad Hygiene compatibility failed to start: " + e);
            }
        }

        public static float ContaminationChance => ModOption.ContaminationChance != null ? ModOption.ContaminationChance.Val : 1f;

        public static bool HasAtmosphere(Map map)
        {
            AtmosphereMapComponent c = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            return c != null && c.HasEngine;
        }

        public static ContaminationLevel Worse(ContaminationLevel a, ContaminationLevel b) => a > b ? a : b;
    }
}
