using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(Building), "SpawnSetup")]
    public static class BuildingSpawnSetupInvalidationPatch
    {
        public static void Postfix(Map map)
        {
            map?.GetComponent<AtmosphereMapComponent>()?.MarkCachedMapDataDirty();
        }
    }

    [HarmonyPatch(typeof(Thing), "DeSpawn")]
    public static class ThingDeSpawnInvalidationPatch
    {
        public static void Prefix(Thing __instance)
        {
            Building building = __instance as Building;
            if (building == null || building.Map == null)
            {
                return;
            }

            building.Map.GetComponent<AtmosphereMapComponent>()?.MarkCachedMapDataDirty();
        }
    }

    [HarmonyPatch(typeof(TerrainGrid), "SetTerrain")]
    public static class TerrainGridSetTerrainInvalidationPatch
    {
        public static void Postfix(Map ___map)
        {
            ___map?.GetComponent<AtmosphereMapComponent>()?.MarkCachedMapDataDirty();
        }
    }

    [HarmonyPatch(typeof(RoofGrid), "SetRoof")]
    public static class RoofGridSetRoofInvalidationPatch
    {
        public static void Postfix(Map ___map)
        {
            ___map?.GetComponent<AtmosphereMapComponent>()?.MarkCachedMapDataDirty();
        }
    }

        [HarmonyPatch(typeof(Building_VacBarrier), "ReceiveCompSignal")]
    public static class BuildingVacBarrierSignalInvalidationPatch
    {
        public static void Postfix(Building_VacBarrier __instance, string signal)
        {
            if (signal == "PowerTurnedOn" || signal == "PowerTurnedOff")
                __instance?.Map?.GetComponent<AtmosphereMapComponent>()?.MarkCachedMapDataDirty();
        }
    }

    [HarmonyPatch(typeof(Building_Door), "DoorOpen")]
    public static class BuildingDoorOpenInvalidationPatch
    {
#if RW17
        public static void Prefix(Building_Door __instance, out bool __state) => __state = __instance.Open;
        public static void Postfix(Building_Door __instance, bool __state)
        {
            var owner = __instance?.Map?.GetComponent<AtmosphereMapComponent>();
            if (owner?.RecordRecoveryDoor(__instance, __state) == true) return;
#else
        public static void Postfix(Building_Door __instance)
        {
#endif
            __instance?.Map?.GetComponent<AtmosphereMapComponent>()?.MarkCachedMapDataDirty();
        }
    }

    [HarmonyPatch(typeof(Building_Door), "DoorTryClose")]
    public static class BuildingDoorTryCloseInvalidationPatch
    {
#if RW17
        public static void Prefix(Building_Door __instance, out bool __state) => __state = __instance.Open;
        public static void Postfix(Building_Door __instance, bool __result, bool __state)
        {
            var owner = __instance?.Map?.GetComponent<AtmosphereMapComponent>();
            if (owner?.RecordRecoveryDoor(__instance, __state) == true) return;
#else
        public static void Postfix(Building_Door __instance, bool __result)
        {
#endif
            if (!__result)
            {
                return;
            }

            __instance?.Map?.GetComponent<AtmosphereMapComponent>()?.MarkCachedMapDataDirty();
        }
    }
}
