using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{
        [HarmonyPatch(typeof(DamageWorker), "ExplosionStart")]
    public static class DamageWorkerExplosionStartPatch
    {
        public sealed class PatchState
        {
            public bool SuppressVanillaHeat;
            public bool Released;
        }

        [ThreadStatic]
        private static int suppressVanillaHeatDepth;

        private static readonly MethodInfo VanillaPushHeat = AccessTools.Method(
            typeof(GenTemperature),
            "PushHeat",
            new[] { typeof(IntVec3), typeof(Map), typeof(float) });

        private static readonly MethodInfo RoutedPushHeat = AccessTools.Method(
            typeof(DamageWorkerExplosionStartPatch),
            nameof(PushExplosionHeat));

        public static void Prefix(Explosion explosion, List<IntVec3> cellsToAffect, out PatchState __state)
        {
            __state = new PatchState();
            if (explosion == null || explosion.Map == null) return;
            Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_BlastWaves, explosion.Map);
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(explosion.Map);
            if (component == null || !component.TryQueueExplosionAtmosphere(explosion, cellsToAffect)) return;
            __state.SuppressVanillaHeat = true;
            suppressVanillaHeatDepth++;
        }

        public static void Postfix(PatchState __state)
        {
            Release(__state);
        }

        public static Exception Finalizer(Exception __exception, PatchState __state)
        {
            Release(__state);
            return __exception;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction instruction in instructions)
            {
                if (VanillaPushHeat != null && instruction.Calls(VanillaPushHeat))
                {
                    CodeInstruction replacement = new CodeInstruction(OpCodes.Call, RoutedPushHeat);
                    replacement.labels.AddRange(instruction.labels);
                    replacement.blocks.AddRange(instruction.blocks);
                    yield return replacement;
                }
                else
                {
                    yield return instruction;
                }
            }
        }

        public static bool PushExplosionHeat(IntVec3 cell, Map map, float energy)
        {
            if (suppressVanillaHeatDepth > 0) return true;
            return GenTemperature.PushHeat(cell, map, energy);
        }

        private static void Release(PatchState state)
        {
            if (state == null || state.Released) return;
            state.Released = true;
            if (state.SuppressVanillaHeat && suppressVanillaHeatDepth > 0)
                suppressVanillaHeatDepth--;
        }
    }
}
