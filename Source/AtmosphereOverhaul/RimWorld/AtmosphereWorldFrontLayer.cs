using System.Collections;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{

    [StaticConstructorOnStartup]
    public sealed class AtmosphereWorldFrontLayer : WorldDrawLayer
    {

        private const float RadiusFactor = 1.03f;
        private const float SegmentTiles = 6f, CycloneTiles = 24f, ThunderstormTiles = 7f, TornadoTiles = 7f;
        private const int RenderQueue = 3541;
        private const int TrackLineQueue = 3539, TrackDotQueue = 3540;
        private const float TrackDotTiles = 1.4f, TrackLineTiles = 0.3f;
        private static readonly Material ColdMaterial = Make("UI/Misc/cold_front_segment");
        private static readonly Material WarmMaterial = Make("UI/Misc/warm_front_segment");
        private static readonly Material ThunderstormMaterial = Make("UI/Misc/ThunderStorm");
        private static readonly Material TornadoMaterial = Make("UI/Misc/Tornado");
        private static readonly Material[] CycloneNorth = new Material[5], CycloneSouth = new Material[5];
        private GlobalWeatherSystems built;

        private static readonly Color[] TrackColors =
        {
            new Color(0f, 192f / 255f, 1f), new Color(86f / 255f, 224f / 255f, 63f / 255f), new Color(1f, 214f / 255f, 0f),
            new Color(1f, 147f / 255f, 0f), new Color(1f, 0f, 48f / 255f)
        };
        private static readonly Material[] TrackDotMaterials = new Material[5];
        private static Material trackLineMaterial;
        private static readonly System.Collections.Generic.Dictionary<GlobalGasDef, Material> GasMaterials
            = new System.Collections.Generic.Dictionary<GlobalGasDef, Material>();
        private static readonly System.Collections.Generic.List<Vector3> GasTileVerts = new System.Collections.Generic.List<Vector3>();

        static AtmosphereWorldFrontLayer()
        {
            Texture2D dot = MakeDotTexture(32);
            for (int k = 0; k < 5; k++)
                TrackDotMaterials[k] = MaterialPool.MatFrom(new MaterialRequest(dot, ShaderDatabase.WorldOverlayTransparent, TrackColors[k]) { renderQueue = TrackDotQueue });
            trackLineMaterial = MaterialPool.MatFrom(new MaterialRequest(BaseContent.WhiteTex, ShaderDatabase.WorldOverlayTransparent, new Color(1f, 1f, 1f, 0.3f)) { renderQueue = TrackLineQueue });
            for (int k = 0; k < 5; k++)
            {
                CycloneNorth[k] = Make("UI/Misc/Cyclone_" + (k + 1) + "_north");
                CycloneSouth[k] = Make("UI/Misc/Cyclone_" + (k + 1) + "_south") ?? Make("UI/Misc/Cyclone_" + (k + 1) + "_souh");
            }
        }

        private static Texture2D MakeDotTexture(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "AtmosphereOverhaul_TrackDot", wrapMode = TextureWrapMode.Clamp };
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - r, dy = y + 0.5f - r;
                    float alpha = Mathf.Clamp01(r - 1f - Mathf.Sqrt(dx * dx + dy * dy) + 1f);
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            texture.Apply();
            return texture;
        }

        private static Material Make(string path)
        {
            Texture2D texture = ContentFinder<Texture2D>.Get(path, false);
            return texture == null ? null
                : MaterialPool.MatFrom(new MaterialRequest(texture, ShaderDatabase.WorldOverlayTransparent) { renderQueue = RenderQueue });
        }

        private static GlobalWeatherSystems CurrentFronts
            => GlobalAtmosphereWorldComponent.Current?.Reader?.DisplayFrame?.Weather;

        public override bool Visible => base.Visible && AtmosphereOverlaySettings.ShowGlobalWeatherSystemOverlay
            && ColdMaterial != null && WarmMaterial != null && CurrentFronts != null;

        public override void Render()
        {
            if (!Visible) return;
            if (!ReferenceEquals(CurrentFronts, built)) SetDirty();
            if (ShouldRegenerate) RegenerateNow();
            base.Render();
        }

        public override IEnumerable Regenerate()
        {
            foreach (object item in base.Regenerate()) yield return item;
            GlobalWeatherSystems fronts = CurrentFronts;
            built = fronts;
            if (fronts == null || ColdMaterial == null || WarmMaterial == null) yield break;
            DrawGases(fronts);
            DrawTracks(fronts);
            DrawMarkers(fronts);
            LayerSubMesh cold = GetSubMesh(ColdMaterial), warm = GetSubMesh(WarmMaterial);
            float radius = planetLayer.Radius * RadiusFactor;
            float length = planetLayer.AverageTileSize * SegmentTiles / planetLayer.Radius;
            for (int line = 0; line < fronts.LineCount; line++)
            {
                int start = fronts.LineStart[line], end = fronts.LineStart[line + 1];
                if (end - start < 2) continue;
                float total = 0f;
                for (int i = start + 1; i < end; i++) total += Vector3.Distance(Point(fronts, i - 1), Point(fronts, i));
                int count = Mathf.Max(1, Mathf.RoundToInt(total / length));
                float step = total / count;
                int cursor = start; float cursorStart = 0f;
                for (int k = 0; k < count; k++)
                {
                    Vector3 p0 = Along(fronts, start, end, k * step, ref cursor, ref cursorStart, out _);
                    int mid = cursor; float midStart = cursorStart;
                    Along(fronts, start, end, (k + 0.5f) * step, ref mid, ref midStart, out int midIndex);
                    Vector3 p1 = Along(fronts, start, end, (k + 1) * step, ref cursor, ref cursorStart, out _);
                    if ((p1 - p0).sqrMagnitude < 1e-10f) continue;
                    int kind = fronts.Kind[midIndex];
                    bool coldSprite = kind > 0 || (kind == 0 && (k & 1) == 0);
                    Vector3 pump = Warm(fronts, midIndex) * (coldSprite ? 1f : -1f);
                    LayerSubMesh mesh = coldSprite ? cold : warm;
                    if (mesh.verts.Count > 60000)
                    {
                        mesh.FinalizeMesh(MeshParts.All);
                        mesh = GetSubMesh(coldSprite ? ColdMaterial : WarmMaterial);
                        if (coldSprite) cold = mesh; else warm = mesh;
                    }
                    float half = (p1 - p0).magnitude * 0.5f;
                    Vector3 up0 = Side(p0, p1 - p0, pump) * half, up1 = Side(p1, p1 - p0, pump) * half;
                    int v = mesh.verts.Count;
                    mesh.verts.Add((p0 - up0) * radius); mesh.uvs.Add(new Vector3(0f, 0f, 0f));
                    mesh.verts.Add((p0 + up0) * radius); mesh.uvs.Add(new Vector3(0f, 1f, 0f));
                    mesh.verts.Add((p1 + up1) * radius); mesh.uvs.Add(new Vector3(1f, 1f, 0f));
                    mesh.verts.Add((p1 - up1) * radius); mesh.uvs.Add(new Vector3(1f, 0f, 0f));
                    mesh.tris.Add(v); mesh.tris.Add(v + 1); mesh.tris.Add(v + 2);
                    mesh.tris.Add(v); mesh.tris.Add(v + 2); mesh.tris.Add(v + 3);

                    mesh.tris.Add(v); mesh.tris.Add(v + 2); mesh.tris.Add(v + 1);
                    mesh.tris.Add(v); mesh.tris.Add(v + 3); mesh.tris.Add(v + 2);
                }
            }
            FinalizeMesh(MeshParts.All);
        }

        private static Material GasMaterial(GlobalGasDef def)
        {
            if (GasMaterials.TryGetValue(def, out Material material)) return material;
            material = new Material(WorldMaterials.VertexColorTransparent) { name = "AtmosphereOverhaul_Gas_" + def.defName, color = Color.white };
            if (WorldShaders.CloudLit != null) material.shader = WorldShaders.CloudLit;
            material.renderQueue = def.renderQueue;
            GasMaterials[def] = material;
            return material;
        }

        private void DrawGases(GlobalWeatherSystems systems)
        {
            var defs = GlobalGasDef.All;
            for (int d = 0; d < defs.Count; d++)
            {
                GlobalGasDef def = defs[d];
                int k = def.tracerIndex;
                if (k < 0 || k >= GlobalWeatherSystems.GasCount) continue;
                int[] tiles = systems.GasTiles[k]; byte[] values = systems.GasValues[k];
                if (tiles == null || tiles.Length == 0) continue;
                Material material = GasMaterial(def);
                LayerSubMesh mesh = GetSubMesh(material);
                float radius = planetLayer.Radius * def.renderRadius;
                for (int i = 0; i < tiles.Length; i++)
                {
                    int tileId = tiles[i];
                    if ((uint)tileId >= (uint)planetLayer.TilesCount) continue;
                    float q = GlobalWeatherSystems.DecodeGas(values[i]);
                    if (q < def.displayFloor) continue;

                    float alpha = Mathf.Lerp(0.05f, 0.80f, Mathf.Clamp01(q / 2.5f));
                    Color32 color = new Color(def.color.r, def.color.g, def.color.b, alpha);
                    planetLayer.GetTileVertices(planetLayer.PlanetTileForID(tileId), GasTileVerts);
                    if (GasTileVerts.Count < 3) continue;
                    if (mesh.verts.Count + GasTileVerts.Count > 60000) { mesh.FinalizeMesh(MeshParts.All); mesh = GetSubMesh(material); }
                    int start = mesh.verts.Count;
                    for (int v = 0; v < GasTileVerts.Count; v++)
                    {
                        mesh.verts.Add(GasTileVerts[v].normalized * radius);
                        mesh.colors.Add(color);
                    }
                    for (int v = 1; v < GasTileVerts.Count - 1; v++)
                    { mesh.tris.Add(start + v + 1); mesh.tris.Add(start + v); mesh.tris.Add(start); }
                }
            }
        }

        private void DrawTracks(GlobalWeatherSystems systems)
        {
            if (systems.TrackCount == 0 || trackLineMaterial == null) return;
            float radius = planetLayer.Radius * RadiusFactor;
            float tile = planetLayer.AverageTileSize / planetLayer.Radius;
            LayerSubMesh lines = GetSubMesh(trackLineMaterial);
            float halfLine = tile * TrackLineTiles * 0.5f, halfDot = tile * TrackDotTiles * 0.5f;
            for (int t = 0; t < systems.TrackCount; t++)
            {
                int start = systems.TrackStart[t], end = systems.TrackStart[t + 1];
                for (int i = start; i < end; i++)
                {
                    Vector3 p = TrackPoint(systems, i);
                    if (i + 1 < end)
                    {
                        Vector3 q = TrackPoint(systems, i + 1);
                        Vector3 along = q - p;
                        if (along.sqrMagnitude > 1e-10f)
                        {
                            Vector3 side = Vector3.Cross(p, along).normalized * halfLine;
                            AddQuad(lines, (p - side) * radius, (p + side) * radius, (q + side) * radius, (q - side) * radius);
                        }
                    }
                    int category = Mathf.Clamp(systems.TrackCategory[i], 1, 5) - 1;
                    LayerSubMesh dots = GetSubMesh(TrackDotMaterials[category]);
                    float lat = systems.TrackLatitudeRadians[i], lon = systems.TrackLongitudeRadians[i];
                    Vector3 east = new Vector3(Mathf.Cos(lon), 0f, Mathf.Sin(lon)) * halfDot;
                    Vector3 north = new Vector3(-Mathf.Sin(lat) * Mathf.Sin(lon), Mathf.Cos(lat), Mathf.Sin(lat) * Mathf.Cos(lon)) * halfDot;
                    AddQuad(dots, (p - east - north) * radius, (p - east + north) * radius, (p + east + north) * radius, (p + east - north) * radius);
                }
            }
        }

        private static Vector3 TrackPoint(GlobalWeatherSystems s, int i)
        {
            float lat = s.TrackLatitudeRadians[i], lon = s.TrackLongitudeRadians[i], c = Mathf.Cos(lat);
            return new Vector3(c * Mathf.Sin(lon), Mathf.Sin(lat), -c * Mathf.Cos(lon));
        }

        private static void AddQuad(LayerSubMesh mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int v = mesh.verts.Count;
            mesh.verts.Add(a); mesh.uvs.Add(new Vector3(0f, 0f, 0f));
            mesh.verts.Add(b); mesh.uvs.Add(new Vector3(0f, 1f, 0f));
            mesh.verts.Add(c); mesh.uvs.Add(new Vector3(1f, 1f, 0f));
            mesh.verts.Add(d); mesh.uvs.Add(new Vector3(1f, 0f, 0f));
            mesh.tris.Add(v); mesh.tris.Add(v + 1); mesh.tris.Add(v + 2);
            mesh.tris.Add(v); mesh.tris.Add(v + 2); mesh.tris.Add(v + 3);
            mesh.tris.Add(v); mesh.tris.Add(v + 2); mesh.tris.Add(v + 1);
            mesh.tris.Add(v); mesh.tris.Add(v + 3); mesh.tris.Add(v + 2);
        }

        private void DrawMarkers(GlobalWeatherSystems systems)
        {
            float radius = planetLayer.Radius * RadiusFactor;
            for (int i = 0; i < systems.MarkerCount; i++)
            {
                byte kind = systems.MarkerKind[i];
                float lat = systems.MarkerLatitudeRadians[i], lon = systems.MarkerLongitudeRadians[i];
                Material material; float tiles;

                if (kind == GlobalWeatherSystems.MarkerThunderstorm || kind == GlobalWeatherSystems.MarkerTornado) continue;
                if (kind >= 1 && kind <= 5)
                {

                    material = (lat >= 0f ? CycloneNorth : CycloneSouth)[kind - 1];
                    tiles = CycloneTiles * (1.2f + (kind - 1) * (1.6f - 1.2f) / 4f);
                }
                else continue;
                if (material == null) continue;
                LayerSubMesh mesh = GetSubMesh(material);
                float c = Mathf.Cos(lat);
                Vector3 center = new Vector3(c * Mathf.Sin(lon), Mathf.Sin(lat), -c * Mathf.Cos(lon));
                Vector3 east = new Vector3(Mathf.Cos(lon), 0f, Mathf.Sin(lon));
                Vector3 north = new Vector3(-Mathf.Sin(lat) * Mathf.Sin(lon), c, Mathf.Sin(lat) * Mathf.Cos(lon));
                float half = planetLayer.AverageTileSize * tiles * 0.5f / planetLayer.Radius;
                Vector3 a = east * half, b = north * half;
                int v = mesh.verts.Count;

                mesh.verts.Add((center - a - b) * radius); mesh.uvs.Add(new Vector3(0f, 0f, 0f));
                mesh.verts.Add((center - a + b) * radius); mesh.uvs.Add(new Vector3(0f, 1f, 0f));
                mesh.verts.Add((center + a + b) * radius); mesh.uvs.Add(new Vector3(1f, 1f, 0f));
                mesh.verts.Add((center + a - b) * radius); mesh.uvs.Add(new Vector3(1f, 0f, 0f));
                mesh.tris.Add(v); mesh.tris.Add(v + 1); mesh.tris.Add(v + 2);
                mesh.tris.Add(v); mesh.tris.Add(v + 2); mesh.tris.Add(v + 3);
                mesh.tris.Add(v); mesh.tris.Add(v + 2); mesh.tris.Add(v + 1);
                mesh.tris.Add(v); mesh.tris.Add(v + 3); mesh.tris.Add(v + 2);
            }
        }

        private static Vector3 Point(GlobalWeatherSystems f, int i)
        {
            float lat = f.LatitudeRadians[i], lon = f.LongitudeRadians[i], c = Mathf.Cos(lat);
            return new Vector3(c * Mathf.Sin(lon), Mathf.Sin(lat), -c * Mathf.Cos(lon));
        }

        private static Vector3 Warm(GlobalWeatherSystems f, int i)
        {
            float lat = f.LatitudeRadians[i], lon = f.LongitudeRadians[i];
            Vector3 east = new Vector3(Mathf.Cos(lon), 0f, Mathf.Sin(lon));
            Vector3 north = new Vector3(-Mathf.Sin(lat) * Mathf.Sin(lon), Mathf.Cos(lat), Mathf.Sin(lat) * Mathf.Cos(lon));
            return east * f.WarmEast[i] + north * f.WarmNorth[i];
        }

        private static Vector3 Side(Vector3 p, Vector3 along, Vector3 pump)
        {
            Vector3 side = Vector3.Cross(p, along).normalized;
            return Vector3.Dot(side, pump) >= 0f ? side : -side;
        }

        private static Vector3 Along(GlobalWeatherSystems f, int start, int end, float s, ref int cursor, ref float cursorStart, out int index)
        {
            while (cursor + 1 < end - 1)
            {
                float segment = Vector3.Distance(Point(f, cursor), Point(f, cursor + 1));
                if (cursorStart + segment >= s) break;
                cursorStart += segment; cursor++;
            }
            Vector3 a = Point(f, cursor), b = Point(f, Mathf.Min(cursor + 1, end - 1));
            float length = Vector3.Distance(a, b);
            float t = length > 1e-9f ? Mathf.Clamp01((s - cursorStart) / length) : 0f;
            index = t < 0.5f ? cursor : Mathf.Min(cursor + 1, end - 1);
            return Vector3.Lerp(a, b, t).normalized;
        }
    }
}
