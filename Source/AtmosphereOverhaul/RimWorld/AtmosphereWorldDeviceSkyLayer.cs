using System.Collections;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{

    internal static class ClimateDeviceAreaGeometry
    {
        private const float MinimumRangeTiles = 1.5f;
        private static readonly Dictionary<string, List<int>> Areas = new Dictionary<string, List<int>>();
        private static readonly List<PlanetTile> Neighbours = new List<PlanetTile>();
        private static readonly List<Vector3> Verts = new List<Vector3>();

        public static float RangeTiles(ClimateDeviceRecord device) => Mathf.Max(MinimumRangeTiles, device.RadiusTiles);

        public static List<int> Tiles(PlanetLayer layer, ClimateDeviceRecord device, float extraTiles = 0f)
        {
            string key = device.Handle + "|" + device.TileId + "|" + device.RadiusTiles + "|" + extraTiles;
            if (Areas.TryGetValue(key, out List<int> cached)) return cached;
            var result = new List<int>();
            if ((uint)device.TileId < (uint)layer.TilesCount)
            {
                PlanetTile centre = layer.PlanetTileForID(device.TileId);
                float range = RangeTiles(device) + extraTiles;
                var seen = new HashSet<int> { device.TileId };
                var queue = new Queue<PlanetTile>(); queue.Enqueue(centre);
                while (queue.Count > 0)
                {
                    PlanetTile tile = queue.Dequeue();
                    result.Add(tile.tileId);
                    layer.GetTileNeighbors(tile, Neighbours);
                    foreach (PlanetTile next in Neighbours)
                        if (seen.Add(next.tileId) && Find.WorldGrid.ApproxDistanceInTiles(centre, next) < range) queue.Enqueue(next);
                }
            }
            Areas[key] = result;
            return result;
        }

        public static Vector3 Centre(PlanetLayer layer, ClimateDeviceRecord device)
            => (uint)device.TileId < (uint)layer.TilesCount ? layer.GetTileCenter(layer.PlanetTileForID(device.TileId)).normalized : Vector3.up;

        public static void Add(PlanetLayer layer, List<int> tiles, LayerSubMesh fill, LayerSubMesh border, float radius, float widthTiles)
        {
            var inside = new HashSet<int>(tiles);
            float width = layer.AverageTileSize * widthTiles / layer.Radius;
            foreach (int id in tiles)
            {
                PlanetTile tile = layer.PlanetTileForID(id);
                layer.GetTileVertices(tile, Verts);
                int n = Verts.Count;
                if (n < 3) continue;
                Vector3 centre = layer.GetTileCenter(tile).normalized;
                if (fill != null)
                {
                    int start = fill.verts.Count;
                    for (int i = 0; i < n; i++) fill.verts.Add(Verts[i].normalized * radius);
                    for (int i = 1; i < n - 1; i++) { fill.tris.Add(start + i + 1); fill.tris.Add(start + i); fill.tris.Add(start); }
                }
                if (border == null) continue;
                layer.GetTileNeighbors(tile, Neighbours);
                for (int i = 0; i < n; i++)
                {
                    Vector3 a = Verts[i].normalized, b = Verts[(i + 1) % n].normalized;
                    Vector3 mid = (a + b).normalized;
                    int across = -1; float best = float.MinValue;
                    foreach (PlanetTile next in Neighbours)
                    {
                        float dot = Vector3.Dot(layer.GetTileCenter(next).normalized, mid);
                        if (dot > best) { best = dot; across = next.tileId; }
                    }
                    if (across >= 0 && inside.Contains(across)) continue;
                    Vector3 ia = (a + (centre - a).normalized * width).normalized, ib = (b + (centre - b).normalized * width).normalized;
                    int v = border.verts.Count;
                    border.verts.Add(a * radius); border.verts.Add(b * radius); border.verts.Add(ib * radius); border.verts.Add(ia * radius);
                    border.tris.Add(v); border.tris.Add(v + 1); border.tris.Add(v + 2);
                    border.tris.Add(v); border.tris.Add(v + 2); border.tris.Add(v + 3);
                    border.tris.Add(v); border.tris.Add(v + 2); border.tris.Add(v + 1);
                    border.tris.Add(v); border.tris.Add(v + 3); border.tris.Add(v + 2);
                }
            }
        }

        public static void AddSoft(PlanetLayer layer, ClimateDeviceRecord device, LayerSubMesh mesh, float radius, float peak, float sigmaTiles)
        {
            Vector3 centre = Centre(layer, device);
            float range = RangeTiles(device), tilePerRadian = layer.Radius / layer.AverageTileSize;
            foreach (int id in Tiles(layer, device, 2.5f * sigmaTiles))
            {
                layer.GetTileVertices(layer.PlanetTileForID(id), Verts);
                int n = Verts.Count;
                if (n < 3) continue;
                int start = mesh.verts.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector3 v = Verts[i].normalized;
                    float distance = Mathf.Acos(Mathf.Clamp(Vector3.Dot(v, centre), -1f, 1f)) * tilePerRadian;
                    float alpha = peak * 0.5f * (1f + Erf((range - distance) / (1.41421356f * sigmaTiles)));
                    mesh.verts.Add(v * radius);
                    mesh.colors.Add(new Color(0f, 0f, 0f, alpha));
                }
                for (int i = 1; i < n - 1; i++) { mesh.tris.Add(start + i + 1); mesh.tris.Add(start + i); mesh.tris.Add(start); }
            }
        }

        private static float Erf(float x)
        {
            float sign = x < 0f ? -1f : 1f; x = Mathf.Abs(x);
            float t = 1f / (1f + 0.3275911f * x);
            float y = 1f - (((((1.061405429f * t - 1.453152027f) * t) + 1.421413741f) * t - 0.284496736f) * t + 0.254829592f) * t * Mathf.Exp(-x * x);
            return sign * y;
        }

        public static int Signature(IEnumerable<ClimateDeviceRecord> devices)
        {
            int hash = 17;
            foreach (ClimateDeviceRecord d in devices)
                hash = hash * 31 + (d.Handle.GetHashCode() ^ d.TileId * 397 ^ d.RadiusTiles.GetHashCode() ^ d.Strength.GetHashCode());
            return hash;
        }
    }

    [StaticConstructorOnStartup]
    public sealed class AtmosphereWorldDeviceSkyLayer : WorldDrawLayer
    {
        private const float SheetRadius = 1.042f, BorderRadius = 1.0422f, ShadeRadius = 1.001f;
        private const float BorderTiles = 0.25f, FullShadeAlpha = 0.4f;
        private static readonly Material SheetMaterial = MaterialPool.MatFrom(new MaterialRequest(BaseContent.WhiteTex,
            ShaderDatabase.WorldOverlayTransparent, new Color(0f, 0f, 0f, 0.65f)) { renderQueue = 3542 });
        private static Material shadeMaterial;
        private static readonly Material BorderMaterial = MaterialPool.MatFrom(new MaterialRequest(BaseContent.WhiteTex,
            ShaderDatabase.WorldOverlayTransparent, new Color(0.62f, 0.2f, 0.92f, 1f)) { renderQueue = 3543 });
        private static readonly List<ClimateDeviceRecord> Drawn = new List<ClimateDeviceRecord>();
        private int builtSignature = int.MinValue;

        public override bool Visible => base.Visible && AtmosphereOverlaySettings.ShowGlobalWeatherSystemOverlay
            && GlobalAtmosphereWorldComponent.Current != null;

        public override void Render()
        {
            if (!Visible) return;
            Collect();
            int signature = ClimateDeviceAreaGeometry.Signature(Drawn);
            if (signature != builtSignature) { builtSignature = signature; SetDirty(); }
            if (Drawn.Count == 0 && !ShouldRegenerate) return;
            if (ShouldRegenerate) RegenerateNow();
            base.Render();
        }

        private static void Collect()
        {
            Drawn.Clear();
            var component = GlobalAtmosphereWorldComponent.Current;
            GlobalAtmosphereFrame frame = component?.Reader?.DisplayFrame;
            if (component == null || frame == null) return;
            Drawn.AddRange(component.VisibleDeviceSkies(frame.FrameTick));
        }

        private static Material ShadeMaterial()
        {
            if (shadeMaterial == null)
                shadeMaterial = new Material(WorldMaterials.VertexColorTransparent) { name = "AtmosphereOverhaul_DeviceShade", color = Color.white, renderQueue = 3506 };
            return shadeMaterial;
        }

        public override IEnumerable Regenerate()
        {
            foreach (object item in base.Regenerate()) yield return item;
            foreach (ClimateDeviceRecord device in Drawn)
            {
                List<int> tiles = ClimateDeviceAreaGeometry.Tiles(planetLayer, device);
                float sigma = Mathf.Clamp(0.15f * ClimateDeviceAreaGeometry.RangeTiles(device), 0.5f, 2f);
                ClimateDeviceAreaGeometry.AddSoft(planetLayer, device, GetSubMesh(ShadeMaterial()), planetLayer.Radius * ShadeRadius,
                    FullShadeAlpha * Mathf.Clamp01(1f - device.Strength), sigma);
                ClimateDeviceAreaGeometry.Add(planetLayer, tiles, GetSubMesh(SheetMaterial), null, planetLayer.Radius * SheetRadius, 0f);
                ClimateDeviceAreaGeometry.Add(planetLayer, tiles, null, GetSubMesh(BorderMaterial), planetLayer.Radius * BorderRadius, BorderTiles);
            }
            FinalizeMesh(MeshParts.All);
        }
    }
}
