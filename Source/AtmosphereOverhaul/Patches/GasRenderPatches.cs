using HarmonyLib;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch(typeof(SectionLayer_Gas), nameof(SectionLayer_Gas.Regenerate))]
    public static class SectionLayerGasRegeneratePatch
    {
        private const float QuadOpacityScale = 0.3f;
        private static readonly System.Reflection.FieldInfo SectionField = AccessTools.Field(typeof(SectionLayer), "section");

        private struct GasCellRenderData
        {
            public IntVec3 Cell;
            public int Index;
            public int BaseQuadCount;
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(SectionLayer_Gas __instance)
        {
            Section section = (Section)SectionField.GetValue(__instance);
            if (section == null)
            {
                return true;
            }

            __instance.subMeshes.Clear();
            LayerSubMesh subMesh = __instance.GetSubMesh(__instance.Mat);
            float altitude = AltitudeLayer.Gas.AltitudeFor();
            int[] histogram = new int[7];
            List<GasCellRenderData> cellsToRender = new List<GasCellRenderData>();
            int index = section.botLeft.x;
            foreach (IntVec3 cell in section.CellRect)
            {
                if (section.map.gasGrid.AnyGasAt(cell))
                {
                    int baseQuadCount = GasRenderBudgetManager.BaseQuadCountForDensity(GetDominantDensity01(section.map, cell));
                    if (baseQuadCount > 0)
                    {
                        histogram[baseQuadCount]++;
                        cellsToRender.Add(new GasCellRenderData
                        {
                            Cell = cell,
                            Index = index,
                            BaseQuadCount = baseQuadCount
                        });
                    }
                }

                index++;
            }

            bool renderLevelChanged;
            string contributionKey = "vanilla:" + section.botLeft.x + ":" + section.botLeft.z;
            int renderLevel = GasRenderBudgetManager.UpdateContribution(section.map, contributionKey, histogram, out renderLevelChanged);

            for (int i = 0; i < cellsToRender.Count; i++)
            {
                GasCellRenderData cellData = cellsToRender[i];
                int quadCount = GasRenderBudgetManager.ApplyRenderLevel(cellData.BaseQuadCount, renderLevel);
                for (int layerIndex = 0; layerIndex < quadCount; layerIndex++)
                {
                    AddCellQuad(__instance, subMesh, cellData.Cell, cellData.Index, altitude, layerIndex);
                }
            }

            if (subMesh.verts.Count > 0)
            {
                subMesh.FinalizeMesh(MeshParts.All);
            }

            return false;
        }

        private static void AddCellQuad(SectionLayer_Gas layer, LayerSubMesh subMesh, IntVec3 cell, int index, float altitude, int layerIndex)
        {
            Rand.PushState(Gen.HashCombineInt(index, layerIndex + 1));
            Color32 color = ScaleColor(layer.ColorAt(cell), QuadOpacityScale);
            float scaleOffset = Rand.Range(0.4f, 0.6f);
            float offsetX = Rand.Range(-0.2f, 0.2f);
            float offsetZ = Rand.Range(-0.2f, 0.2f);
            float xMin = cell.x - scaleOffset + offsetX;
            float xMax = cell.x + 1f + scaleOffset + offsetX;
            float zMin = cell.z - scaleOffset + offsetZ;
            float zMax = cell.z + 1f + scaleOffset + offsetZ;
            float y = altitude + Rand.Range(-0.01f, 0.01f) + layerIndex * 0.0005f;
            int startVertIndex = subMesh.verts.Count;

            subMesh.verts.Add(new Vector3(xMin, y, zMin));
            subMesh.verts.Add(new Vector3(xMin, y, zMax));
            subMesh.verts.Add(new Vector3(xMax, y, zMax));
            subMesh.verts.Add(new Vector3(xMax, y, zMin));

            int uvIndex = index + layerIndex * 100000;
            subMesh.uvs.Add(new Vector3(0f, 0f, uvIndex));
            subMesh.uvs.Add(new Vector3(0f, 1f, uvIndex));
            subMesh.uvs.Add(new Vector3(1f, 1f, uvIndex));
            subMesh.uvs.Add(new Vector3(1f, 0f, uvIndex));

            subMesh.colors.Add(color);
            subMesh.colors.Add(color);
            subMesh.colors.Add(color);
            subMesh.colors.Add(color);

            subMesh.tris.Add(startVertIndex);
            subMesh.tris.Add(startVertIndex + 1);
            subMesh.tris.Add(startVertIndex + 2);
            subMesh.tris.Add(startVertIndex);
            subMesh.tris.Add(startVertIndex + 2);
            subMesh.tris.Add(startVertIndex + 3);
            Rand.PopState();
        }

        private static Color32 ScaleColor(Color32 color, float scale)
        {
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.r * scale), 0, byte.MaxValue),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * scale), 0, byte.MaxValue),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * scale), 0, byte.MaxValue),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.a * scale), 0, byte.MaxValue));
        }

        private static float GetDominantDensity01(Map map, IntVec3 cell)
        {
            float blindSmoke = map.gasGrid.DensityPercentAt(cell, GasType.BlindSmoke);
            float toxGas = map.gasGrid.DensityPercentAt(cell, GasType.ToxGas);
            float rotStink = map.gasGrid.DensityPercentAt(cell, GasType.RotStink);
            float deadlifeDust = map.gasGrid.DensityPercentAt(cell, GasType.DeadlifeDust);
            return Mathf.Max(Mathf.Max(blindSmoke, toxGas), Mathf.Max(rotStink, deadlifeDust));
        }
    }
}
