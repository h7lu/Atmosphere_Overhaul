using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{

        internal static class PlantSwayPrintState
    {
        [ThreadStatic] public static bool Active;
        [ThreadStatic] public static float LeanX;
        [ThreadStatic] public static float LeanZ;
    }

        [HarmonyPatch(typeof(WindManager), nameof(WindManager.WindManagerTick))]
    public static class WindManagerSwayPhasePatch
    {
        private static readonly MethodInfo WindSpeedGetter = AccessTools.PropertyGetter(typeof(WindManager), nameof(WindManager.WindSpeed));
        private static readonly MethodInfo SwaySpeed = AccessTools.Method(typeof(WindManagerSwayPhasePatch), nameof(SwayWindSpeed));
        private static readonly AccessTools.FieldRef<WindManager, Map> MapField = AccessTools.FieldRefAccess<WindManager, Map>("map");
        private static readonly AccessTools.FieldRef<WindManager, float> SwayHeadField = AccessTools.FieldRefAccess<WindManager, float>("plantSwayHead");
        private static readonly MethodInfo MaterialSetFloat = AccessTools.Method(typeof(Material), nameof(Material.SetFloat), new[] { typeof(int), typeof(float) });
        private static readonly MethodInfo SetSwayHead = AccessTools.Method(typeof(PlantShaderManager), nameof(PlantShaderManager.SetSwayHead));

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int replaced = 0, setFloats = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(WindSpeedGetter))
                {
                    replaced++;
                    yield return new CodeInstruction(OpCodes.Call, SwaySpeed) { labels = instruction.labels, blocks = instruction.blocks };
                    continue;
                }

                if (instruction.Calls(MaterialSetFloat))
                {
                    setFloats++;
                    yield return new CodeInstruction(OpCodes.Call, SetSwayHead) { labels = instruction.labels, blocks = instruction.blocks };
                    continue;
                }
                yield return instruction;
            }
            if (replaced != 1)
                Log.Warning("[AtmosphereOverhaul] Plant sway phase patch replaced " + replaced + " WindSpeed reads in WindManagerTick (expected 1).");
            if (setFloats != 1)
                Log.Warning("[AtmosphereOverhaul] Plant sway phase patch replaced " + setFloats + " Material.SetFloat calls in WindManagerTick (expected 1).");
        }

        public static void Postfix(WindManager __instance)
        {
            if (!PlantShaderManager.Active || Find.CurrentMap != MapField(__instance)) return;
            Shader.SetGlobalFloat(PlantShaderManager.SwayHeadId, SwayHeadField(__instance));
        }

        private static float SwayWindSpeed(WindManager manager)
        {
            Map map = MapField(manager);
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            PlantWindSway sway = component != null ? component.PlantSway : null;
            if (sway == null || !sway.Enabled || !sway.HasMean) return manager.WindSpeed;
            return sway.PhaseWindSpeed();
        }
    }

        [HarmonyPatch]
    public static class PlantSwayExposurePatch
    {
        private static readonly MethodInfo VanillaExposure = AccessTools.Method(typeof(PlantUtility), nameof(PlantUtility.SetWindExposureColors));
        private static readonly MethodInfo LocalExposure = AccessTools.Method(typeof(PlantSwayExposurePatch), nameof(ApplyExposure));

        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Plant), nameof(Plant.Print));
            yield return AccessTools.DeclaredMethod(typeof(Blight), nameof(Blight.Print));
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(VanillaExposure))
                {
                    replaced++;
                    yield return new CodeInstruction(OpCodes.Call, LocalExposure) { labels = instruction.labels, blocks = instruction.blocks };
                    continue;
                }
                yield return instruction;
            }
            if (replaced == 0)
                Log.Warning("[AtmosphereOverhaul] Plant sway: no SetWindExposureColors call found in " + original.DeclaringType.Name + ".Print.");
        }

        public static void Postfix()
        {
            PlantSwayPrintState.Active = false;
        }

        public static Exception Finalizer(Exception __exception)
        {
            PlantSwayPrintState.Active = false;
            return __exception;
        }

        public static void ApplyExposure(Color32[] colors, Plant plant)
        {
            PlantUtility.SetWindExposureColors(colors, plant);
            PlantSwayPrintState.Active = false;
            if (PlantShaderManager.Active) return;
            if (plant == null || !plant.Spawned || colors == null || colors.Length < 4) return;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(plant.Map);
            PlantWindSway sway = component != null ? component.PlantSway : null;
            if (sway == null || !sway.TryGetPrintParams(plant.Position, out float amplitude, out float leanX, out float leanZ)) return;

            byte weight = (byte)Mathf.Clamp(Mathf.RoundToInt(colors[1].a * amplitude), 0, 255);
            colors[1].a = weight;
            colors[2].a = weight;
            if (leanX == 0f && leanZ == 0f) return;

            float stiffness = Mathf.Clamp(plant.def.plant.topWindExposure / 0.3f, 0.4f, 1.4f);
            PlantSwayPrintState.LeanX = leanX * stiffness;
            PlantSwayPrintState.LeanZ = leanZ * stiffness;
            PlantSwayPrintState.Active = true;
        }
    }

        [HarmonyPatch(typeof(WindManager), nameof(WindManager.Notify_PlantMaterialCreated))]
    public static class PlantShaderMaterialCreatedPatch
    {
        public static void Postfix(Material newMat)
        {
            PlantShaderManager.OnPlantMaterialCreated(newMat);
        }
    }

        [HarmonyPatch(typeof(Printer_Plane), nameof(Printer_Plane.PrintPlane),
        new[] { typeof(MapDrawLayer), typeof(Vector3), typeof(Vector2), typeof(Material), typeof(float), typeof(bool),
                typeof(Vector2[]), typeof(Color32[]), typeof(float), typeof(float) })]
    public static class PlantSwayLeanPatch
    {
        public static void Postfix(MapDrawLayer layer, Vector2 size, Material mat)
        {
            if (!PlantSwayPrintState.Active || layer == null) return;
            LayerSubMesh subMesh = layer.GetSubMesh(mat);
            int n = subMesh.verts.Count;
            if (n < 4) return;
            Vector3 shift = new Vector3(PlantSwayPrintState.LeanX * size.y, 0f, PlantSwayPrintState.LeanZ * size.y);
            subMesh.verts[n - 3] = subMesh.verts[n - 3] + shift;
            subMesh.verts[n - 2] = subMesh.verts[n - 2] + shift;
        }
    }
}
