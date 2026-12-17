using System.Collections;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{

    public sealed class AtmosphereWorldIcebergLayer : WorldDrawLayer
    {
        internal const string TexturePath = "World/Landmarks/Iceberg";
        private const float RadiusFactor = 1.0006f;
        private static Material material;
        private static bool materialResolved;
        private int builtBiomeVersion = -1, builtFrameTick = int.MinValue;

        internal static Material IcebergMaterial
        {
            get
            {
                if (!materialResolved)
                {
                    materialResolved = true;
                    Texture2D texture = ContentFinder<Texture2D>.Get(TexturePath, false);
                    if (texture != null)
                        material = MaterialPool.MatFrom(new MaterialRequest(texture, ShaderDatabase.WorldOverlayTransparentLit) { renderQueue = 3503 });
                }
                return material;
            }
        }

        public override bool Visible => base.Visible && IcebergMaterial != null
            && GlobalAtmosphereWorldComponent.Current?.Reader?.PublishedFrame?.EngineMode == GlobalClimateEngineMode.GpuAutodrive;

        public override void Render()
        {
            if (!Visible) return;
            GlobalAtmosphereFrame frame = GlobalAtmosphereWorldComponent.Current.Reader.PublishedFrame;
            int biomeVersion = GlobalAtmosphereWorldComponent.SeaIceBiomeVersion;
            if (biomeVersion != builtBiomeVersion || frame.FrameTick - builtFrameTick >= 6 * GlobalClimateConstants.TicksPerHour
                || frame.FrameTick < builtFrameTick)
            {
                builtBiomeVersion = biomeVersion; builtFrameTick = frame.FrameTick;
                SetDirty();
            }
            if (ShouldRegenerate) RegenerateNow();
            base.Render();
        }

        public override IEnumerable Regenerate()
        {
            foreach (object item in base.Regenerate()) yield return item;
            Material mat = IcebergMaterial;
            GlobalAtmosphereFrame frame = GlobalAtmosphereWorldComponent.Current?.Reader?.PublishedFrame;
            if (mat == null || frame == null) yield break;
            LayerSubMesh subMesh = GetSubMesh(mat);
            float tileSize = planetLayer.AverageTileSize;
            for (int tileId = 0; tileId < planetLayer.TilesCount; tileId++)
            {
                if (!IsMarginalIce(planetLayer, frame, tileId, out float cover)) continue;
                uint hash = Hash((uint)tileId);
                if ((hash & 0xFFFF) / 65535f > Mathf.Clamp(cover / 0.9f, 0.2f, 1f)) continue;
                if (subMesh.verts.Count > 60000) { subMesh.FinalizeMesh(MeshParts.All); subMesh = GetSubMesh(mat); }
                Vector3 normal = planetLayer.GetTileCenter(tileId).normalized;
                Vector3 center = normal * (planetLayer.Radius * RadiusFactor);
                Vector3 east = Vector3.Cross(Vector3.up, normal); if (east.sqrMagnitude < 1e-6f) east = Vector3.right; east.Normalize();
                Vector3 north = Vector3.Cross(normal, east);
                float angle = ((hash >> 16) & 0xFF) / 255f * Mathf.PI * 2f;
                float size = tileSize * (0.55f + 0.45f * cover) * (0.85f + 0.3f * (((hash >> 24) & 0x3F) / 63f)) * 0.5f;
                Vector3 a = (east * Mathf.Cos(angle) + north * Mathf.Sin(angle)) * size;
                Vector3 b = (-east * Mathf.Sin(angle) + north * Mathf.Cos(angle)) * size;
                int cell = (int)((hash >> 8) & 3); float u0 = (cell & 1) * 0.5f, v0 = (cell >> 1) * 0.5f;
                int start = subMesh.verts.Count;
                subMesh.verts.Add(center - a - b); subMesh.uvs.Add(new Vector3(u0, v0, 0));
                subMesh.verts.Add(center - a + b); subMesh.uvs.Add(new Vector3(u0, v0 + 0.5f, 0));
                subMesh.verts.Add(center + a + b); subMesh.uvs.Add(new Vector3(u0 + 0.5f, v0 + 0.5f, 0));
                subMesh.verts.Add(center + a - b); subMesh.uvs.Add(new Vector3(u0 + 0.5f, v0, 0));
                subMesh.tris.Add(start); subMesh.tris.Add(start + 1); subMesh.tris.Add(start + 2);
                subMesh.tris.Add(start); subMesh.tris.Add(start + 2); subMesh.tris.Add(start + 3);
            }
            FinalizeMesh(MeshParts.All);
        }

        internal static bool IsMarginalIce(PlanetLayer layer, GlobalAtmosphereFrame frame, int tileId, out float cover)
        {
            cover = 0f;
            Tile tile = layer[tileId];
            if (tile == null || !tile.WaterCovered || tile.PrimaryBiome == global::RimWorld.BiomeDefOf.SeaIce) return false;
            if (!frame.IsValidTile(tileId)) return false;
            cover = frame.SeaIceCover[tileId] / 255f;
            return cover >= 0.15f && cover < 0.9f;
        }

        private static uint Hash(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16;
            return x;
        }
    }
}
