using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

[assembly: InternalsVisibleTo("AtmosphereOverhaul.VGE")]

namespace AtmosphereOverhaul.Patches
{

        internal static class VacuumCompatView
    {
        public const float FullAirHpa = 250f;
        public const float NoAirHpa = 10f;
        private const int MaxSamples = 400;
        private const int StampTicks = 30;

                [ThreadStatic] public static bool UseVanilla;

        private static readonly Dictionary<Room, KeyValuePair<int, float>> cache = new Dictionary<Room, KeyValuePair<int, float>>();
        private static int lastClearTick;

        public static float FromPressureHpa(float hpa)
        {
            return Mathf.Clamp01((FullAirHpa - hpa) / (FullAirHpa - NoAirHpa));
        }

        public static bool TryView(Room room, out float vacuum)
        {
            vacuum = 0f;
            if (room == null || Current.ProgramState != ProgramState.Playing && Current.ProgramState != ProgramState.MapInitializing) return false;
            Map map = room.Map;
            if (!VacuumEnvironment.IsVacuumMap(map) || room.ExposedToSpace) return false;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null || component.Engine == null) return false;
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (tick - lastClearTick > 600 || cache.Count > 512) { cache.Clear(); lastClearTick = tick; }
            int stamp = tick / StampTicks;
            if (cache.TryGetValue(room, out KeyValuePair<int, float> hit) && hit.Key == stamp) { vacuum = hit.Value; return true; }

            int count = room.CellCount;
            if (count <= 0) return false;
            int step = Mathf.Max(1, count / MaxSamples);
            double sum = 0; int n = 0, k = 0;
            foreach (IntVec3 c in room.Cells)
            {
                if (k++ % step != 0) continue;
                if (component.TryGetStaticPressurePascals(c, out float pa)) { sum += pa; n++; }
            }
            if (n == 0) return false;
            vacuum = FromPressureHpa((float)(sum / n) / 100f);
            cache[room] = new KeyValuePair<int, float>(stamp, vacuum);
            return true;
        }
    }

    [HarmonyPatch(typeof(Room), nameof(Room.Vacuum), MethodType.Getter)]
    internal static class Room_Vacuum_ViewPatch
    {
        private static void Postfix(Room __instance, ref float __result)
        {
            if (VacuumCompatView.UseVanilla) return;
            if (VacuumCompatView.TryView(__instance, out float view)) __result = view;
        }
    }

        [HarmonyPatch(typeof(Room), "PushHeat")]
    [HarmonyPriority(Priority.Last)]
    internal static class Room_PushHeat_EnginePatch
    {
        private static bool Prefix(Room __instance, float energy, ref bool __result)
        {
            Map map = __instance.Map;
            if (map == null) return true;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            if (component == null || component.Engine == null) return true;
            IntVec3 cell = IntVec3.Invalid;
            foreach (IntVec3 c in __instance.Cells) { cell = c; break; }
            if (!cell.IsValid) return true;
            __result = component.PushHeat(cell, energy);
            return !__result;
        }
    }
}
