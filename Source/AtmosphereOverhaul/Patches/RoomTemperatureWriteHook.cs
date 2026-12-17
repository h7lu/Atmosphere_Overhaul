using System;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        internal static class RoomTemperatureWriteHook
    {
        public const int MaxRoomCells = 3000;
        public const float MaxDeltaKelvin = 200f;

        [ThreadStatic] private static int suppressDepth;

        private static readonly AccessTools.FieldRef<RoomTempTracker, Room> TrackerRoom = AccessTools.FieldRefAccess<RoomTempTracker, Room>("room");

        public static void Enter() { suppressDepth++; }
        public static void Exit() { if (suppressDepth > 0) suppressDepth--; }

                public static void OnSet(RoomTempTracker tracker, float value)
        {
            if (suppressDepth > 0 || Current.ProgramState != ProgramState.Playing || GravshipPlacementUtility.placingGravship) return;
            Room room = TrackerRoom(tracker);
            Map map = room != null ? room.Map : null;
            if (map == null || room.UsesOutdoorTemperature || room.CellCount > MaxRoomCells) return;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null || component.Engine == null) return;
            component.ApplyRoomTemperatureWrite(room, value, MaxDeltaKelvin);
        }

                public static bool OurMap(Map map)
        {
            AtmosphereMapComponent component = map != null ? AtmosphereComponentCache.Get(map) : null;
            return component != null && component.Engine != null;
        }
    }

        [HarmonyPatch(typeof(RoomTempTracker), nameof(RoomTempTracker.EqualizeTemperature))]
    internal static class RoomTempTracker_EqualizeTemperature_Patch
    {
        private static readonly AccessTools.FieldRef<RoomTempTracker, Room> TrackerRoom = AccessTools.FieldRefAccess<RoomTempTracker, Room>("room");

        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(RoomTempTracker __instance)
        {
            Room room = TrackerRoom(__instance);
            return room == null || !RoomTemperatureWriteHook.OurMap(room.Map);
        }
    }

        [HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.EqualizeTemperaturesThroughBuilding))]
    internal static class GenTemperature_EqualizeThroughBuilding_Patch
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Building b)
        {
            return b == null || !RoomTemperatureWriteHook.OurMap(b.Map);
        }
    }

        [HarmonyPatch(typeof(RegionAndRoomUpdater), nameof(RegionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms))]
    internal static class RegionAndRoomUpdater_Rebuild_GuardPatch
    {
        private static void Prefix(out bool __state) { __state = true; RoomTemperatureWriteHook.Enter(); }
        private static void Finalizer(bool __state) { if (__state) RoomTemperatureWriteHook.Exit(); }
    }

    [HarmonyPatch(typeof(GravshipPlacementUtility), nameof(GravshipPlacementUtility.PlaceGravshipInMap))]
    internal static class GravshipPlacement_TemperatureGuardPatch
    {
        private static void Prefix(out bool __state) { __state = true; RoomTemperatureWriteHook.Enter(); }
        private static void Finalizer(bool __state) { if (__state) RoomTemperatureWriteHook.Exit(); }
    }
}
