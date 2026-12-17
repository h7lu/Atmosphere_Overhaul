using System.Collections.Generic;
using AtmosphereOverhaul.Simulation.Patches;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed class TemporalPatchMistRenderer
    {
        private const string GasTexturePath = "Things/Gas/GasCloudThickA";
        private readonly Map map;
        private Mesh mesh; private Material material; private TemporalPatchTopology topology;
        private int publishedTick = int.MinValue;
        private readonly List<Color> colors = new List<Color>();

        public TemporalPatchMistRenderer(Map map) { this.map = map; }

        public void Draw(TemporalPatchSnapshot snapshot, float zeroDensity, float fullDensity)
        {
            if (snapshot == null || snapshot.Topology == null) return;
            EnsureResources();
            if (!ReferenceEquals(topology, snapshot.Topology)) BuildGeometry(snapshot.Topology);
            if (publishedTick != snapshot.SimulationTick) UpdateColors(snapshot, zeroDensity, fullDensity);
            if (mesh.vertexCount == 0) return;
            MaterialPropertyBlock properties = new MaterialPropertyBlock();
            properties.SetFloat(ShaderPropertyIDs.AgeSecsPausable, RealTime.UnpausedRealTime);
            Graphics.DrawMesh(mesh, Vector3.zero, Quaternion.identity, material, 0, null, 0, properties);
        }

        private void BuildGeometry(TemporalPatchTopology next)
        {
            topology = next; publishedTick = int.MinValue; mesh.Clear(false);
            List<Vector3> vertices = new List<Vector3>(); List<Vector3> uvs = new List<Vector3>();
            List<int> triangles = new List<int>(); float y = AltitudeLayer.Gas.AltitudeFor() + 0.003f;
            int[] cells = next.ActiveCells;
            for (int slot = 0; slot < cells.Length; slot++)
            {
                int i = cells[slot]; if (next.CoreWeight[i] <= 0f) continue;
                int x = i % next.Width, z = i / next.Width, v = vertices.Count;
                vertices.Add(new Vector3(x - 0.15f, y, z - 0.15f)); vertices.Add(new Vector3(x - 0.15f, y, z + 1.15f));
                vertices.Add(new Vector3(x + 1.15f, y, z + 1.15f)); vertices.Add(new Vector3(x + 1.15f, y, z - 0.15f));
                uvs.Add(new Vector3(0f, 0f, i)); uvs.Add(new Vector3(0f, 1f, i));
                uvs.Add(new Vector3(1f, 1f, i)); uvs.Add(new Vector3(1f, 0f, i));
                triangles.Add(v); triangles.Add(v + 1); triangles.Add(v + 2);
                triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 3);
            }
            mesh.SetVertices(vertices); mesh.SetUVs(0, uvs); mesh.SetTriangles(triangles, 0);
            colors.Clear(); for (int i = 0; i < vertices.Count; i++) colors.Add(Color.clear);
            mesh.SetColors(colors); mesh.RecalculateBounds();
        }

        private void UpdateColors(TemporalPatchSnapshot snapshot, float zeroDensity, float fullDensity)
        {
            colors.Clear(); int[] cells = snapshot.Topology.ActiveCells;
            for (int slot = 0; slot < cells.Length; slot++)
            {
                int i = cells[slot]; float weight = snapshot.Topology.CoreWeight[i]; if (weight <= 0f) continue;
                float density = snapshot.Mist[slot];
                float fade = map.fogGrid.IsFogged(i) ? 0f : Mathf.SmoothStep(0f, 1f,
                    Mathf.InverseLerp(zeroDensity, Mathf.Max(zeroDensity + 0.001f, fullDensity), density)) * weight;
                Color32 color = new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(fade * 64f), 0, 64), 0, 0, 0);
                colors.Add(color); colors.Add(color); colors.Add(color); colors.Add(color);
            }
            mesh.SetColors(colors); publishedTick = snapshot.SimulationTick;
        }

        private void EnsureResources()
        {
            if (mesh == null) { mesh = new Mesh { name = "AtmosphereTemporalPatchMist", indexFormat = IndexFormat.UInt32 }; mesh.MarkDynamic(); }
            if (material == null)
            {
                material = MaterialPool.MatFrom(GasTexturePath, ShaderDatabase.GasRotating, 3001);
                Texture2D texture = ContentFinder<Texture2D>.Get(GasTexturePath, true);
                material.SetTexture(ShaderPropertyIDs.ToxGasTex, texture);
                material.SetTexture(ShaderPropertyIDs.RotGasTex, texture);
                material.SetTexture(ShaderPropertyIDs.DeadlifeDustTex, texture);
            }
        }
    }
}
