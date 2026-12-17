using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;
using AtmosphereOverhaul.Simulation.Patches;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed class WaterMistSectionRenderer
    {
        private const string GasTexturePath = "Things/Gas/GasCloudThickA";
        private const int RenderQueue = 3000;
        private const float QuadOpacityScale = 0.25f;

        private readonly Map map;
        private readonly List<Vector3> verts = new List<Vector3>();
        private readonly List<int> tris = new List<int>();
        private readonly List<Vector3> uvs = new List<Vector3>();
        private readonly List<Color> colors = new List<Color>();
        private readonly MaterialPropertyBlock propertyBlock = new MaterialPropertyBlock();
        private readonly string contributionKey;

        private Mesh mesh;
        private Material material;
        private CellRect lastViewRect;
        private bool dirty = true;
        private int lastBudgetVersion = -1;
        private TemporalPatchTopology excludedTopology;

        private struct MistCellRenderData
        {
            public IntVec3 Cell;
            public int Index;
            public int BaseQuadCount;
            public byte Density;
        }

        public WaterMistSectionRenderer(Map map)
        {
            this.map = map;
            contributionKey = "watermist";
        }

        public void SetDirty()
        {
            dirty = true;
        }

        public void Draw(
            float[] mistSnapshot,
            float[] obstacleMask,
            CellRect viewRect,
            float maxMistDensity,
            float renderZeroDensity,
            float renderFullDensity,
            TemporalPatchTopology excluded = null)
        {
            if (mistSnapshot == null || obstacleMask == null || maxMistDensity <= 0f)
            {
                return;
            }

            EnsureResources();
            if (dirty || !viewRect.Equals(lastViewRect) || !ReferenceEquals(excludedTopology, excluded)
                || lastBudgetVersion != GasRenderBudgetManager.GetRenderVersion(map))
            {
                RebuildMesh(mistSnapshot, obstacleMask, viewRect, maxMistDensity,
                    renderZeroDensity, renderFullDensity, excluded);
                lastViewRect = viewRect;
                excludedTopology = excluded;
                dirty = false;
            }

            if (mesh.vertexCount == 0)
            {
                return;
            }

            propertyBlock.SetFloat(ShaderPropertyIDs.AgeSecsPausable, RealTime.UnpausedRealTime);
            Graphics.DrawMesh(mesh, Vector3.zero, Quaternion.identity, material, 0, null, 0, propertyBlock);
        }

        private void EnsureResources()
        {
            if (material == null)
            {
                material = MaterialPool.MatFrom(GasTexturePath, ShaderDatabase.GasRotating, RenderQueue);
                Texture2D gasTexture = ContentFinder<Texture2D>.Get(GasTexturePath, true);
                material.SetTexture(ShaderPropertyIDs.ToxGasTex, gasTexture);
                material.SetTexture(ShaderPropertyIDs.RotGasTex, gasTexture);
                material.SetTexture(ShaderPropertyIDs.DeadlifeDustTex, gasTexture);
            }

            if (mesh == null)
            {
                mesh = new Mesh
                {
                    name = "AtmosphereOverhaulWaterMistLayer"
                };
                mesh.indexFormat = IndexFormat.UInt32;
                mesh.MarkDynamic();
            }
        }

        private void RebuildMesh(
            float[] mistSnapshot,
            float[] obstacleMask,
            CellRect viewRect,
            float maxMistDensity,
            float renderZeroDensity,
            float renderFullDensity,
            TemporalPatchTopology excluded)
        {
            mesh.Clear(false);
            verts.Clear();
            tris.Clear();
            uvs.Clear();
            colors.Clear();

            if (maxMistDensity <= 0f)
            {
                return;
            }

            float altitude = AltitudeLayer.Gas.AltitudeFor();
            int mapWidth = map.Size.x;
            int[] histogram = new int[7];
            List<MistCellRenderData> cellsToRender = new List<MistCellRenderData>();
            for (int z = viewRect.minZ; z <= viewRect.maxZ; z++)
            {
                for (int x = viewRect.minX; x <= viewRect.maxX; x++)
                {
                    int index = z * mapWidth + x;
                    if (excluded != null && excluded.CoreWeight[index] > 0f) continue;
                    if (map.fogGrid.IsFogged(index) || obstacleMask[index] <= 0.5f)
                    {
                        continue;
                    }

                    float mistDensity = mistSnapshot[index];
                    float zeroDensity = Mathf.Max(0f, renderZeroDensity);
                    float fullDensity = Mathf.Max(zeroDensity + 0.001f, renderFullDensity);
                    if (mistDensity <= zeroDensity)
                    {
                        continue;
                    }

                    float physicalRatio = Mathf.Clamp01(mistDensity / maxMistDensity);
                    float fade = Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(zeroDensity, fullDensity, mistDensity));
                    float mistRatio = physicalRatio * fade;
                    int baseQuadCount = GasRenderBudgetManager.BaseQuadCountForDensity(mistRatio);
                    if (baseQuadCount <= 0)
                    {
                        continue;
                    }

                    byte density = (byte)Mathf.Clamp(Mathf.RoundToInt(mistRatio * 255f * QuadOpacityScale), 0, 255);
                    if (density == 0)
                    {
                        continue;
                    }

                    histogram[baseQuadCount]++;
                    cellsToRender.Add(new MistCellRenderData
                    {
                        Cell = new IntVec3(x, 0, z),
                        Index = index,
                        BaseQuadCount = baseQuadCount,
                        Density = density
                    });
                }
            }

            bool renderLevelChanged;
            int renderLevel = GasRenderBudgetManager.UpdateContribution(map, contributionKey, histogram, out renderLevelChanged);
            lastBudgetVersion = GasRenderBudgetManager.GetRenderVersion(map);

            for (int i = 0; i < cellsToRender.Count; i++)
            {
                MistCellRenderData cellData = cellsToRender[i];
                int quadCount = GasRenderBudgetManager.ApplyRenderLevel(cellData.BaseQuadCount, renderLevel);
                for (int layerIndex = 0; layerIndex < quadCount; layerIndex++)
                {
                    AddCell(cellData.Cell, cellData.Index, altitude, layerIndex, cellData.Density);
                }
            }

            if (verts.Count == 0)
            {
                return;
            }

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        private void AddCell(IntVec3 cell, int index, float altitude, int layerIndex, byte density)
        {
            Rand.PushState(Gen.HashCombineInt(index, layerIndex + 1));
            int startVertIndex = verts.Count;
            float scaleOffset = Rand.Range(0.4f, 0.6f);
            float offsetX = Rand.Range(-0.2f, 0.2f);
            float offsetZ = Rand.Range(-0.2f, 0.2f);
            float minX = cell.x - scaleOffset + offsetX;
            float maxX = cell.x + 1f + scaleOffset + offsetX;
            float minZ = cell.z - scaleOffset + offsetZ;
            float maxZ = cell.z + 1f + scaleOffset + offsetZ;
            float y = altitude + Rand.Range(-0.01f, 0.01f) + layerIndex * 0.0005f;
            Color32 color = new Color32(density, 0, 0, 0);

            verts.Add(new Vector3(minX, y, minZ));
            verts.Add(new Vector3(minX, y, maxZ));
            verts.Add(new Vector3(maxX, y, maxZ));
            verts.Add(new Vector3(maxX, y, minZ));

            int uvIndex = index + layerIndex * 100000;
            uvs.Add(new Vector3(0f, 0f, uvIndex));
            uvs.Add(new Vector3(0f, 1f, uvIndex));
            uvs.Add(new Vector3(1f, 1f, uvIndex));
            uvs.Add(new Vector3(1f, 0f, uvIndex));

            colors.Add(color);
            colors.Add(color);
            colors.Add(color);
            colors.Add(color);

            tris.Add(startVertIndex);
            tris.Add(startVertIndex + 1);
            tris.Add(startVertIndex + 2);
            tris.Add(startVertIndex);
            tris.Add(startVertIndex + 2);
            tris.Add(startVertIndex + 3);
            Rand.PopState();
        }
    }
}
