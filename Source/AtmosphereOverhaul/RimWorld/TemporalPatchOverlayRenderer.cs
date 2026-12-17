using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation.Patches;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed class TemporalPatchOverlayRenderer
    {
        private readonly Map map;
        private readonly LayerState[] layers = new LayerState[4];
        private Material material;

        private sealed class LayerState
        {
            public Mesh Mesh;
            public TemporalPatchTopology Topology;
            public int Tick = int.MinValue;
            public readonly List<Color> Colors = new List<Color>();
        }

        public TemporalPatchOverlayRenderer(Map map) { this.map = map; }

        public void Draw(AtmosphereOverlayLayer layer, TemporalPatchSnapshot current,
            TemporalPatchSnapshot previous, int nominalTicks)
        {
            if (current == null || current.Topology == null) return;
            EnsureMaterial();
            LayerState state = layers[(int)layer] ?? (layers[(int)layer] = new LayerState());
            if (!ReferenceEquals(state.Topology, current.Topology)) BuildGeometry(state, current.Topology);
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : current.SimulationTick;
            float alpha = Mathf.Clamp01((now - current.SimulationTick) / (float)Math.Max(1, nominalTicks));
            if (state.Tick != current.SimulationTick || alpha < 1f)
                UpdateColors(state, layer, current, previous, alpha);
            if (state.Mesh != null && state.Mesh.vertexCount > 0)
                Graphics.DrawMesh(state.Mesh, Vector3.zero, Quaternion.identity, material, 0);
        }

        private void BuildGeometry(LayerState state, TemporalPatchTopology topology)
        {
            if (state.Mesh == null)
            {
                state.Mesh = new Mesh { name = "AtmosphereTemporalPatchOverlay", indexFormat = IndexFormat.UInt32 };
                state.Mesh.MarkDynamic();
            }
            state.Mesh.Clear(false); state.Topology = topology; state.Tick = int.MinValue;
            List<Vector3> vertices = new List<Vector3>(); List<int> triangles = new List<int>();
            float y = AltitudeLayer.MetaOverlays.AltitudeFor() + 0.002f;
            int[] cells = topology.ActiveCells;
            for (int slot = 0; slot < cells.Length; slot++)
            {
                int i = cells[slot]; if (topology.CoreWeight[i] <= 0f) continue;
                int x = i % topology.Width, z = i / topology.Width, v = vertices.Count;
                vertices.Add(new Vector3(x, y, z)); vertices.Add(new Vector3(x, y, z + 1));
                vertices.Add(new Vector3(x + 1, y, z + 1)); vertices.Add(new Vector3(x + 1, y, z));
                triangles.Add(v); triangles.Add(v + 1); triangles.Add(v + 2);
                triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 3);
            }
            state.Mesh.SetVertices(vertices); state.Mesh.SetTriangles(triangles, 0);
            state.Colors.Clear(); for (int i = 0; i < vertices.Count; i++) state.Colors.Add(Color.clear);
            state.Mesh.SetColors(state.Colors); state.Mesh.RecalculateBounds();
        }

        private void UpdateColors(LayerState state, AtmosphereOverlayLayer layer,
            TemporalPatchSnapshot current, TemporalPatchSnapshot previous, float alpha)
        {
            state.Colors.Clear(); int[] cells = current.Topology.ActiveCells;
            bool canInterpolate = previous != null && ReferenceEquals(previous.Topology, current.Topology);
            for (int slot = 0; slot < cells.Length; slot++)
            {
                int i = cells[slot]; float weight = current.Topology.CoreWeight[i]; if (weight <= 0f) continue;
                Color color = map.fogGrid.IsFogged(i) ? Color.clear
                    : ColorFor(layer, current, canInterpolate ? previous : null, slot, alpha);
                color.a = Math.Min(color.a, 0.72f * weight);
                state.Colors.Add(color); state.Colors.Add(color); state.Colors.Add(color); state.Colors.Add(color);
            }
            state.Mesh.SetColors(state.Colors); state.Tick = current.SimulationTick;
        }

        private static Color ColorFor(AtmosphereOverlayLayer layer, TemporalPatchSnapshot current,
            TemporalPatchSnapshot previous, int slot, float alpha)
        {
            float vx = Interpolate(previous, current, slot, alpha, s => s.VelocityX);
            float vz = Interpolate(previous, current, slot, alpha, s => s.VelocityZ);
            switch (layer)
            {
                case AtmosphereOverlayLayer.Humidity:
                    return AtmosphereColorUtility.HumidityColor(Interpolate(previous, current, slot, alpha, s => s.RelativeHumidity));
                case AtmosphereOverlayLayer.AirPressure:
                    return AtmosphereColorUtility.PressureColor(AtmosphereColorUtility.PressurePascalsFromSolver(
                        Interpolate(previous, current, slot, alpha, s => s.Pressure)));
                case AtmosphereOverlayLayer.Wind:
                    return AtmosphereColorUtility.WindSpeedColor(Mathf.Sqrt(vx * vx + vz * vz));
                case AtmosphereOverlayLayer.Oxygen:
                    return AtmosphereColorUtility.OxygenColor(Interpolate(previous, current, slot, alpha, s => s.Oxygen));
                default: return Color.white;
            }
        }

        private static float Interpolate(TemporalPatchSnapshot previous, TemporalPatchSnapshot current,
            int slot, float alpha, Func<TemporalPatchSnapshot, float[]> selector)
        {
            float value = selector(current)[slot];
            return previous == null ? value : Mathf.Lerp(selector(previous)[slot], value, alpha);
        }

        private void EnsureMaterial()
        {
            if (material != null) return;
            material = new Material(ShaderDatabase.Transparent) { color = Color.white, renderQueue = 3611 };
        }
    }
}
