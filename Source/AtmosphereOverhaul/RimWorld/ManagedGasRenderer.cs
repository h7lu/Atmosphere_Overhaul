using System.Collections.Generic;
using AtmosphereOverhaul.Gases;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed class ManagedGasRenderer
    {
        private const float RebuildSeconds = 0.2f;
        private const int RenderQueue = 3000;
        private const float FullAlphaTotal = 1020f;

        private sealed class Layer
        {
            public Mesh Mesh;
            public Material Material;
            public int Revision = -1;
            public CellRect View;
            public float BuiltAt = -1f;
        }

        private readonly Map map;
        private readonly Dictionary<AtmosphereGasDef, Layer> layers = new Dictionary<AtmosphereGasDef, Layer>();
        private readonly List<Vector3> verts = new List<Vector3>();
        private readonly List<Vector3> uvs = new List<Vector3>();
        private readonly List<Color> colors = new List<Color>();
        private readonly List<int> tris = new List<int>();
        private readonly MaterialPropertyBlock propertyBlock = new MaterialPropertyBlock();
        private static List<AtmosphereGasDef> drawnDefs;

        public ManagedGasRenderer(Map map)
        {
            this.map = map;
        }

        private static List<AtmosphereGasDef> DrawnDefs
        {
            get
            {
                if (drawnDefs == null)
                {
                    drawnDefs = new List<AtmosphereGasDef>();
                    foreach (AtmosphereGasDef def in DefDatabase<AtmosphereGasDef>.AllDefsListForReading)
                    {
                        if (def.storageMode == AtmosphereGasStorageMode.ManagedScalar && def.renderSetting != null
                            && def.renderSetting.renderMode == "TintedQuads" && !def.renderSetting.renderTexturePath.NullOrEmpty())
                            drawnDefs.Add(def);
                    }
                }
                return drawnDefs;
            }
        }

        public void Draw(AtmosphereGasManager manager, CellRect view)
        {
            List<AtmosphereGasDef> defs = DrawnDefs;
            if (manager == null || defs.Count == 0) return;
            for (int d = 0; d < defs.Count; d++)
            {
                AtmosphereGasDef def = defs[d];
                float[] density = manager.ManagedDensity(def);
                if (density == null) continue;
                Layer layer;
                if (!layers.TryGetValue(def, out layer)) { layer = new Layer(); layers[def] = layer; }
                float now = Time.realtimeSinceStartup;
                bool changed = layer.Revision != manager.ManagedRevision || !layer.View.Equals(view);
                if (changed && now - layer.BuiltAt >= RebuildSeconds)
                {
                    Rebuild(def, layer, density, view);
                    layer.Revision = manager.ManagedRevision;
                    layer.View = view;
                    layer.BuiltAt = now;
                }
                if (layer.Mesh != null && layer.Mesh.vertexCount > 0 && layer.Material != null)
                {
                    propertyBlock.SetFloat(ShaderPropertyIDs.AgeSecsPausable, RealTime.UnpausedRealTime);
                    Graphics.DrawMesh(layer.Mesh, Vector3.zero, Quaternion.identity, layer.Material, 0, null, 0, propertyBlock);
                }
            }
        }

        private static Material MakeMaterial(AtmosphereGasRenderSetting render)
        {
            Material material = MaterialPool.MatFrom(render.renderTexturePath, ShaderDatabase.GasRotating, render.color, RenderQueue);
            Texture2D texture = ContentFinder<Texture2D>.Get(render.renderTexturePath, true);
            material.SetTexture(ShaderPropertyIDs.ToxGasTex, texture);
            material.SetTexture(ShaderPropertyIDs.RotGasTex, texture);
            material.SetTexture(ShaderPropertyIDs.DeadlifeDustTex, texture);
            return material;
        }

        private void Rebuild(AtmosphereGasDef def, Layer layer, float[] density, CellRect view)
        {
            AtmosphereGasRenderSetting render = def.renderSetting;
            verts.Clear(); uvs.Clear(); colors.Clear(); tris.Clear();
            float full = Mathf.Max(1f, render.maxRenderDensity);
            float floor = Mathf.Clamp01(render.opacityFloor);
            float threshold = Mathf.Max(0f, def.activeThreshold);
            float baseY = AltitudeLayer.Gas.AltitudeFor();
            int width = map.Size.x;
            for (int z = view.minZ; z <= view.maxZ; z++)
            {
                for (int x = view.minX; x <= view.maxX; x++)
                {
                    int index = z * width + x;
                    float value = density[index];
                    if (value <= threshold || map.fogGrid.IsFogged(index)) continue;
                    float opacity = floor + (1f - floor) * Mathf.Clamp01(value / full);
                    AddQuad(x, z, index, render.drawSize, baseY, opacity * FullAlphaTotal);
                }
            }
            if (verts.Count == 0)
            {
                if (layer.Mesh != null) layer.Mesh.Clear(false);
                return;
            }
            if (layer.Mesh == null)
            {
                layer.Mesh = new Mesh { name = "AtmosphereOverhaulGas_" + def.defName, indexFormat = IndexFormat.UInt32 };
                layer.Mesh.MarkDynamic();
            }
            if (layer.Material == null) layer.Material = MakeMaterial(render);
            Mesh mesh = layer.Mesh;
            mesh.Clear(false);
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        private void AddQuad(int x, int z, int index, float drawSize, float baseY, float channelValue)
        {
            Rand.PushState(index * 7919 + 17);
            float half = 0.5f * drawSize * Rand.Range(0.8f, 1.2f);
            float cx = x + 0.5f + Rand.Range(-0.45f, 0.45f);
            float cz = z + 0.5f + Rand.Range(-0.45f, 0.45f);
            float y = baseY + Rand.Range(-0.01f, 0.01f);
            Rand.PopState();
            int start = verts.Count;
            verts.Add(new Vector3(cx - half, y, cz - half));
            verts.Add(new Vector3(cx - half, y, cz + half));
            verts.Add(new Vector3(cx + half, y, cz + half));
            verts.Add(new Vector3(cx + half, y, cz - half));
            uvs.Add(new Vector3(0f, 0f, index)); uvs.Add(new Vector3(0f, 1f, index));
            uvs.Add(new Vector3(1f, 1f, index)); uvs.Add(new Vector3(1f, 0f, index));
            Color color = new Color(channelValue, 0f, 0f, 0f);
            colors.Add(color); colors.Add(color); colors.Add(color); colors.Add(color);
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2); tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
        }
    }
}
