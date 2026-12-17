using AtmosphereOverhaul.Pawns;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Patches
{

        [HarmonyPatch(typeof(Pawn_NeedsTracker), "ShouldHaveNeed")]
    internal static class Pawn_NeedsTracker_ShouldHaveNeed_HydrationPatch
    {
        public static void Postfix(NeedDef nd, Pawn ___pawn, ref bool __result)
        {
            if (__result && nd == HydrationDefOf.AO_Hydration) __result = HydrationUtility.ShouldHave(___pawn);
        }
    }

    internal static class FoodGiverLimits
    {
        public static readonly AccessTools.FieldRef<JobGiver_GetFood, HungerCategory> MinCategory =
            AccessTools.FieldRefAccess<JobGiver_GetFood, HungerCategory>("minCategory");
        public static readonly AccessTools.FieldRef<JobGiver_GetFood, float> MaxLevelPercentage =
            AccessTools.FieldRefAccess<JobGiver_GetFood, float>("maxLevelPercentage");

                public static bool Thirsty(JobGiver_GetFood giver, Pawn pawn, out Need_Hydration need)
        {
            need = HydrationUtility.NeedOf(pawn);
            if (need == null) return false;
            if ((int)need.CurCategory < (int)HungerCategory.Starving && FoodUtility.ShouldBeFedBySomeone(pawn)) return false;
            return HydrationUtility.Wants(need, MinCategory(giver), MaxLevelPercentage(giver));
        }
    }

        [HarmonyPatch(typeof(JobGiver_GetFood), nameof(JobGiver_GetFood.GetPriority))]
    internal static class JobGiver_GetFood_GetPriority_HydrationPatch
    {
        public static void Postfix(JobGiver_GetFood __instance, Pawn pawn, ref float __result)
        {
            if (__result >= 9.5f) return;
            if (FoodGiverLimits.Thirsty(__instance, pawn, out _)) __result = 9.5f;
        }
    }

        [HarmonyPatch(typeof(JobGiver_GetFood), "TryGiveJob")]
    internal static class JobGiver_GetFood_TryGiveJob_HydrationPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(JobGiver_GetFood __instance, Pawn pawn, ref Job __result, out bool __state)
        {
            __state = false;
            if (!FoodGiverLimits.Thirsty(__instance, pawn, out Need_Hydration need)) return true;
            Need_Food food = pawn.needs.food;
            bool hungry = food != null && food.CurLevelPercentage < pawn.RaceProps.FoodLevelPercentageWantEat
                && (int)food.CurCategory >= (int)FoodGiverLimits.MinCategory(__instance)
                && food.CurLevelPercentage <= FoodGiverLimits.MaxLevelPercentage(__instance);
            if (!hungry || (int)need.CurCategory >= (int)food.CurCategory)
            {
                Job drink = HydrationUtility.TryMakeDrinkJob(pawn);
                if (drink != null)
                {
                    __result = drink;
                    return false;
                }
                if (!hungry)
                {
                    __result = null;
                    return false;
                }
                return true;
            }
            __state = true;
            return true;
        }

        public static void Postfix(Pawn pawn, ref Job __result, bool __state)
        {
            if (__state && __result == null) __result = HydrationUtility.TryMakeDrinkJob(pawn);
        }
    }

        [HarmonyPatch(typeof(ThinkNode_ConditionalStarving), "Satisfied")]
    internal static class ThinkNode_ConditionalStarving_HydrationPatch
    {
        public static void Postfix(Pawn pawn, ref bool __result)
        {
            if (!__result && HydrationUtility.NeedOf(pawn)?.Dehydrated == true) __result = true;
        }
    }

        [HarmonyPatch(typeof(ThinkNode_ConditionalMustKeepLyingDown), "Satisfied")]
    internal static class ThinkNode_ConditionalMustKeepLyingDown_HydrationPatch
    {
        public static void Postfix(Pawn pawn, ref bool __result)
        {
            if (!__result || pawn == null || pawn.Downed) return;
            Need_Hydration need = HydrationUtility.NeedOf(pawn);
            if (need == null || (int)need.CurCategory < (int)HungerCategory.UrgentlyHungry) return;
            Job job = pawn.CurJob;
            if (job != null && job.restUntilHealed && HealthAIUtility.ShouldSeekMedicalRest(pawn)) return;
            if (!need.Dehydrated && !(pawn.needs != null && pawn.needs.rest != null && pawn.needs.rest.CurLevel > 0.14f)) return;
            if (HydrationUtility.TryMakeDrinkJob(pawn) != null) __result = false;
        }
    }

        [HarmonyPatch(typeof(Thing), nameof(Thing.Ingested))]
    internal static class Thing_Ingested_HydrationPatch
    {
        public static void Postfix(Thing __instance, Pawn ingester, float __result)
        {
            Need_Hydration need = HydrationUtility.NeedOf(ingester);
            if (need == null || __instance?.def == null) return;
            need.AddWater(HydrationUtility.HydrationFromIngesting(__instance.def, __result));
        }
    }
}
