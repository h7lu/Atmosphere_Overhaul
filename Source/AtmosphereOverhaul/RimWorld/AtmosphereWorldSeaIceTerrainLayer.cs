using System.Collections;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld.Global;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{

    public sealed class AtmosphereWorldSeaIceTerrainLayer : WorldDrawLayer
    {
        private const float RadiusFactor = 1.0003f;
        private static readonly List<Vector3> TileVerts = new List<Vector3>();
        private int builtVersion = -1;

        public override bool Visible => base.Visible && global::RimWorld.BiomeDefOf.SeaIce?.DrawMaterial != null;

        public override void Render()
        {
            if (!Visible) return;
            int version = GlobalAtmosphereWorldComponent.SeaIceBiomeVersion;
            if (version != builtVersion) { builtVersion = version; SetDirty(); }
            if (ShouldRegenerate) RegenerateNow();
            base.Render();
        }

        public override IEnumerable Regenerate()
        {
            foreach (object item in base.Regenerate()) yield return item;
            Material material = global::RimWorld.BiomeDefOf.SeaIce?.DrawMaterial;
            if (material == null) yield break;
            LayerSubMesh subMesh = GetSubMesh(material);
            float radius = planetLayer.Radius * RadiusFactor;
            for (int tileId = 0; tileId < planetLayer.TilesCount; tileId++)
            {
                Tile tile = planetLayer[tileId];
                if (tile == null || !tile.WaterCovered || tile.PrimaryBiome != global::RimWorld.BiomeDefOf.SeaIce) continue;
                planetLayer.GetTileVertices(planetLayer.PlanetTileForID(tileId), TileVerts);
                if (TileVerts.Count < 3) continue;
                if (subMesh.verts.Count > 60000) { subMesh.FinalizeMesh(MeshParts.All); subMesh = GetSubMesh(material); }
                int start = subMesh.verts.Count;
                for (int i = 0; i < TileVerts.Count; i++)
                {
                    subMesh.verts.Add(TileVerts[i].normalized * radius);
                    subMesh.uvs.Add(Vector3.zero);
                }
                for (int i = 1; i < TileVerts.Count - 1; i++)
                { subMesh.tris.Add(start + i + 1); subMesh.tris.Add(start + i); subMesh.tris.Add(start); }
            }
            FinalizeMesh(MeshParts.All);
        }
    }
}
