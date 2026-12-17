using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Pawns
{
        public static class CarriedWater
    {
        public const float TravelDays = 2f;
        public const float SiegeDays = 5f;

        public static Thing Stack(Pawn pawn)
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null || pawn.inventory == null) return null;
            ThingOwner<Thing> items = pawn.inventory.innerContainer;
            for (int i = 0; i < items.Count; i++)
                if (items[i].def == water && items[i].stackCount > 0) return items[i];
            return null;
        }

        public static bool IsCarried(Pawn pawn, Thing thing)
        {
            return thing != null && pawn.inventory != null && pawn.inventory.innerContainer.Contains(thing);
        }

                public static Job TryMakeJob(Pawn pawn, Need_Hydration need)
        {
            Thing stack = Stack(pawn);
            if (stack == null) return null;
            int units = HydrationUtility.UnitsWanted(need, stack.stackCount);
            if (units < 1) return null;
            Job job = JobMaker.MakeJob(HydrationDefOf.AO_DrinkWater, stack);
            job.count = units;
            return job;
        }

                public static void TopUp(Pawn pawn, float days)
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null || pawn.inventory == null || !HydrationUtility.Enabled) return;
            Need_Hydration need = HydrationUtility.NeedOf(pawn);
            if (need == null) return;
            int want = Mathf.Min(300, Mathf.CeilToInt(need.FallPerTick * GenDate.TicksPerDay * days / HydrationUtility.LevelPerWaterUnit));
            int missing = want - pawn.inventory.innerContainer.TotalStackCountOfDef(water);
            while (missing > 0)
            {
                Thing units = ThingMaker.MakeThing(water);
                units.stackCount = Mathf.Min(missing, water.stackLimit);
                missing -= units.stackCount;
                pawn.inventory.TryAddItemNotForSale(units);
            }
        }
    }

        [HarmonyPatch(typeof(Pawn), nameof(Pawn.SpawnSetup))]
    internal static class Pawn_SpawnSetup_CarriedWaterPatch
    {
        public static void Postfix(Pawn __instance, bool respawningAfterLoad)
        {
            if (respawningAfterLoad) return;
            Faction faction = __instance.Faction;
            if (faction == null || faction == Faction.OfPlayer || __instance.HostFaction != null) return;
            CarriedWater.TopUp(__instance, CarriedWater.TravelDays);
        }
    }

        [HarmonyPatch(typeof(RaidStrategyWorker_Siege), "MakeLordJob")]
    internal static class RaidStrategyWorker_Siege_CarriedWaterPatch
    {
        public static void Postfix(List<Pawn> pawns)
        {
            if (pawns == null) return;
            for (int i = 0; i < pawns.Count; i++)
                if (pawns[i] != null && pawns[i].Faction != Faction.OfPlayer) CarriedWater.TopUp(pawns[i], CarriedWater.SiegeDays);
        }
    }
}
