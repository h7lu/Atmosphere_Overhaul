using System.Reflection;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(GameEnder), nameof(GameEnder.CheckOrUpdateGameOver))]
    internal static class WindTransportGameOverPatch
    {
        private static void Postfix(GameEnder __instance)
        {
            if (__instance.gameEnding && WindLostThings.AnyColonistPending()) __instance.gameEnding = false;
        }
    }

        [HarmonyPatch]
    internal static class WindWalkCostPatch
    {
        private const float MaxCost = 900f;
        private static Map cachedMap;
        private static AtmosphereMapComponent cachedComponent;

        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(Pawn_PathFollower), "CostToMoveIntoCell", new[] { typeof(Pawn), typeof(IntVec3) });
        }

        internal static void ClearCache() { cachedMap = null; cachedComponent = null; }

        private static void Postfix(Pawn pawn, IntVec3 c, ref float __result)
        {
            if (pawn == null || !pawn.Spawned) return;
            Map map = pawn.Map;
            if (map != cachedMap)
            {
                cachedMap = map;
                cachedComponent = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            }
            if (cachedComponent == null) return;
            float factor = cachedComponent.WalkFactor(pawn, pawn.Position, c);
            if (factor != 1f && factor > 0f) __result = Mathf.Clamp(__result / factor, 1f, MaxCost);
        }
    }

        [HarmonyPatch]
    internal static class WindRouteRequestPatch
    {
        private static Map cachedMap;
        private static WindPathCosts cachedCosts;

        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(PathFinder), nameof(PathFinder.CreateRequest), new[]
            {
                typeof(IntVec3), typeof(LocalTargetInfo), typeof(IntVec3?), typeof(TraverseParms), typeof(PathFinderCostTuning?),
                typeof(PathEndMode), typeof(Pawn), typeof(PathRequest.IPathGridCustomizer)
            });
        }

        internal static void ClearCache() { cachedMap = null; cachedCosts = null; }

        private static void Postfix(PathRequest __result, IntVec3 start, LocalTargetInfo target, Pawn pawn)
        {
            if (__result == null || __result.customizer != null || pawn == null || pawn.Flying || !target.IsValid) return;
            Map map = __result.map;
            if (map != cachedMap)
            {
                cachedMap = map;
                cachedCosts = map != null ? map.GetComponent<WindPathCosts>() : null;
            }
            if (cachedCosts == null) return;
            PathRequest.IPathGridCustomizer customizer = cachedCosts.CustomizerFor(start, target.Cell);
            if (customizer != null) __result.customizer = customizer;
        }
    }
}
