using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(FactionGenerator), nameof(FactionGenerator.GenerateFactionsIntoWorldLayer))]
    public static class FactionGenerator_GenerateFactionsIntoWorldLayer_RestoreSettlementDensity
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo tilesCountGetter = AccessTools.PropertyGetter(typeof(PlanetLayer), nameof(PlanetLayer.TilesCount));
            MethodInfo viewAngleGetter = AccessTools.PropertyGetter(typeof(PlanetLayer), nameof(PlanetLayer.ViewAngle));
            MethodInfo effectiveTiles = AccessTools.Method(typeof(FactionGenerator_GenerateFactionsIntoWorldLayer_RestoreSettlementDensity), nameof(EffectiveSettlementTileCount));
            MethodInfo effectiveViewAngle = AccessTools.Method(typeof(FactionGenerator_GenerateFactionsIntoWorldLayer_RestoreSettlementDensity), nameof(EffectiveSettlementViewAngle));

            foreach (CodeInstruction instruction in instructions)
            {
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) && instruction.operand as MethodInfo == tilesCountGetter)
                {
                    yield return new CodeInstruction(OpCodes.Call, effectiveTiles)
                    {
                        labels = instruction.labels,
                        blocks = instruction.blocks
                    };
                }
                else if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) && instruction.operand as MethodInfo == viewAngleGetter)
                {
                    yield return new CodeInstruction(OpCodes.Call, effectiveViewAngle)
                    {
                        labels = instruction.labels,
                        blocks = instruction.blocks
                    };
                }
                else
                {
                    yield return instruction;
                }
            }
        }

        public static int EffectiveSettlementTileCount(PlanetLayer layer)
        {
            if (!ShouldUseCoverageAdjustedSettlementCount(layer))
            {
                return layer.TilesCount;
            }

            float viewAngle = EffectiveSettlementViewAngle(layer);
            float capFraction = (1f - Mathf.Cos(viewAngle * Mathf.Deg2Rad)) * 0.5f;
            return Mathf.Max(1, Mathf.RoundToInt(layer.TilesCount * capFraction));
        }

        public static float EffectiveSettlementViewAngle(PlanetLayer layer)
        {
            if (!ShouldUseCoverageAdjustedSettlementCount(layer))
            {
                return layer.ViewAngle;
            }

            World world = Find.World;
            if (world == null)
            {
                return layer.ViewAngle;
            }

            return Mathf.Clamp01(world.PlanetCoverage) * 180f;
        }

        private static bool ShouldUseCoverageAdjustedSettlementCount(PlanetLayer layer)
        {
            return layer != null && layer.IsRootSurface && layer.ViewAngle >= 179.9f && Find.World != null && Find.World.PlanetCoverage < 0.999f;
        }
    }
}
