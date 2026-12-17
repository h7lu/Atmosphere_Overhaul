using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{

    internal static class AtmosphereComponentCache
    {
        private static readonly Dictionary<Map, AtmosphereMapComponent> ByMap = new Dictionary<Map, AtmosphereMapComponent>();

        public static AtmosphereMapComponent Get(Map map)
        {
            if (map == null)
            {
                return null;
            }

            if (ByMap.TryGetValue(map, out AtmosphereMapComponent cached) && cached != null)
            {
                return cached;
            }

            AtmosphereMapComponent component = map.GetComponent<AtmosphereMapComponent>();
            if (component != null)
            {
                ByMap[map] = component;
            }
            return component;
        }

        public static void Invalidate(Map map)
        {
            if (map != null)
            {
                ByMap.Remove(map);
            }
        }

        public static void Clear() { ByMap.Clear(); }
    }

    [HarmonyPatch(typeof(GenTemperature), "GetTemperatureForCell")]
    public static class GenTemperatureGetTemperatureForCellPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(IntVec3 c, Map map, ref float __result)
        {
            if (PatchPolicy.CountCalls) PatchPolicy.CallsGet++;
            if (!PatchPolicy.TemperatureGettersAsPostfix) return;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component != null && component.TryGetAuthoritativeTemperature(c, out float temperature)) __result = temperature;
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(IntVec3 c, Map map, ref float __result)
        {
            if (PatchPolicy.TemperatureGettersAsPostfix) return true;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null)
            {
                return true;
            }

            if (!component.TryGetAuthoritativeTemperature(c, out float temperature))
            {
                return true;
            }

            __result = temperature;
            return false;
        }
    }

    [HarmonyPatch(typeof(GenTemperature), "TryGetTemperatureForCell")]
    public static class GenTemperatureTryGetTemperatureForCellPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(IntVec3 c, Map map, ref bool __result, ref float tempResult)
        {
            if (PatchPolicy.CountCalls) PatchPolicy.CallsTry++;
            if (!PatchPolicy.TemperatureGettersAsPostfix) return;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null) return;
            __result = component.TryGetAuthoritativeTemperature(c, out tempResult);
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(IntVec3 c, Map map, ref bool __result, ref float tempResult)
        {
            if (PatchPolicy.TemperatureGettersAsPostfix) return true;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null)
            {
                return true;
            }

            if (!component.TryGetAuthoritativeTemperature(c, out tempResult))
            {
                __result = false;
                return false;
            }

            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(GenTemperature), "TryGetDirectAirTemperatureForCell")]
    public static class GenTemperatureTryGetDirectAirTemperatureForCellPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(IntVec3 c, Map map, ref bool __result, ref float temperature)
        {
            if (PatchPolicy.CountCalls) PatchPolicy.CallsDirect++;
            if (!PatchPolicy.TemperatureGettersAsPostfix) return;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null) return;
            __result = component.TryGetAuthoritativeTemperature(c, out temperature);
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(IntVec3 c, Map map, ref bool __result, ref float temperature)
        {
            if (PatchPolicy.TemperatureGettersAsPostfix) return true;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null)
            {
                return true;
            }

            if (!component.TryGetAuthoritativeTemperature(c, out temperature))
            {
                __result = false;
                return false;
            }

            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(RoomTempTracker), "get_Temperature")]
    public static class RoomTempTrackerGetTemperaturePatch
    {
        private static readonly AccessTools.FieldRef<RoomTempTracker, Room> RoomField = AccessTools.FieldRefAccess<RoomTempTracker, Room>("room");

        [HarmonyPriority(Priority.First)]
        public static void Postfix(RoomTempTracker __instance, ref float __result)
        {
            if (PatchPolicy.CountCalls) PatchPolicy.CallsRoom++;
            if (!PatchPolicy.RoomGetterAsPostfix) return;
            Room room = RoomField(__instance);
            if (room == null || room.Map == null) return;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(room.Map);
            if (component != null) __result = component.GetAverageAuthoritativeTemperature(room);
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(RoomTempTracker __instance, ref float __result)
        {
            if (PatchPolicy.RoomGetterAsPostfix) return true;
            Room room = RoomField(__instance);
            if (room == null || room.Map == null)
            {
                return true;
            }

            AtmosphereMapComponent component = AtmosphereComponentCache.Get(room.Map);
            if (component == null)
            {
                return true;
            }

            __result = component.GetAverageAuthoritativeTemperature(room);
            return false;
        }
    }

    [HarmonyPatch(typeof(RoomTempTracker), "set_Temperature")]
    public static class RoomTempTrackerSetTemperaturePatch
    {
        public static bool Prefix(RoomTempTracker __instance, float value)
        {

            RoomTemperatureWriteHook.OnSet(__instance, value);
            return true;
        }
    }

    [HarmonyPatch(typeof(GenTemperature), "PushHeat", new[] { typeof(IntVec3), typeof(Map), typeof(float) })]
    public static class GenTemperaturePushHeatPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(IntVec3 c, Map map, float energy, ref bool __result)
        {
            if (map == null)
            {
                return true;
            }

            AtmosphereMapComponent component = map.GetComponent<AtmosphereMapComponent>();
            if (component == null)
            {
                return true;
            }

            __result = component.PushHeat(c, energy);
            return false;
        }
    }

}
