using System.Collections;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld.Planet;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public abstract class AtmosphereWorldOverlayLayer : WorldDrawLayer
    {
        private const int RenderChunkCount = 128;

        private const int AllCloudChunkCount = 256;
        private const int CloudShells = 3;
        private static readonly int[] CloudShellFirstLayer = { 0, 3, 5, 8 };
        private int ChunkCount { get { return UsesAllCloudGeometry() ? AllCloudChunkCount : RenderChunkCount; } }
        private static float ShellRadiusFactor(int shell) => Mathf.Lerp(1.04f, 1.005f, Mathf.Clamp(shell, 0, CloudShells - 1) / (float)(CloudShells - 1));
        private const float DryAirGasConstant = 287.05f;
        private const float StandardGravity = 9.80665f;
        private static readonly float[] PressureSurfacePascals = { 10000f, 20000f, 31500f, 45000f, 59000f, 73000f, 86000f, 96000f };
        private static readonly float[] HeightAnomalyRangesMeters = { 1200f, 900f, 700f, 500f, 400f, 300f, 250f, 0f };
        private static readonly float[] HeightContourIntervalsMeters = { 120f, 100f, 80f, 60f, 50f, 40f, 30f, 0f };
        private static readonly List<Vector3> TmpVerts = new List<Vector3>(6);
        private readonly List<int[]> chunkVertexTiles = new List<int[]>();
        private readonly List<Color32[]> chunkColors = new List<Color32[]>();
        private Color32[] tileColors;
        private Material vertexColorMaterial;
        private WorldWindStreamlineRenderer streamlineRenderer;
        private int targetPublicationVersion = -1;
        private int targetPresentationVersion = -1;
        private bool staticGeometryBuilt;

        protected abstract AtmosphereWorldOverlayMode Mode { get; }
        private static bool GpuView
        {
            get { return GlobalAtmosphereWorldComponent.Current?.Reader?.DisplayFrame?.EngineMode == GlobalClimateEngineMode.GpuAutodrive; }
        }

        public override bool Visible
        {
            get
            {
                return base.Visible && IsEnabled();
            }
        }

        public override IEnumerable Regenerate()
        {
            foreach (object item in base.Regenerate())
            {
                yield return item;
            }

            targetPublicationVersion = -1;
            targetPresentationVersion = -1;
            staticGeometryBuilt = false;
            chunkVertexTiles.Clear();
            chunkColors.Clear();
        }

        public override void Render()
        {
            if (!Visible) return;
            if (!IsParticleFlowMode())
            {
                if (ShouldRegenerate)
                {
                    RegenerateNow();
                }

                ProcessGpuOverlayUpload();
            }

            base.Render();
            if (!IsParticleFlowMode())
            {
                return;
            }

            if (streamlineRenderer == null)
            {
                streamlineRenderer = new WorldWindStreamlineRenderer();
            }

            streamlineRenderer.Draw(planetLayer, Mode, RadiusFactor());
        }

        private void ProcessGpuOverlayUpload()
        {
            EnsureStaticGeometry();
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;

            bool tileOnly = !global::AtmosphereOverhaul.Simulation.Global.WeatherEngineChoice.UsesSimulator;
            if (component == null || component.Reader == null || (component.Reader.DisplayFrame == null && !tileOnly))
            {
                return;
            }

            int publicationVersion = tileOnly ? 0 : component.Reader.DisplayVersion;
            int presentationVersion = AtmosphereOverlaySettings.SelectedLayer
                | (AtmosphereOverlaySettings.ShowGlobalCloudOverlay ? 1 << 4 : 0)
                | (AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay ? 1 << 5 : 0)
                | (Mode == AtmosphereWorldOverlayMode.SeaIce ? GlobalAtmosphereWorldComponent.SeaIceBiomeVersion << 6 : 0);
            if (publicationVersion != targetPublicationVersion || presentationVersion != targetPresentationVersion)
            {
                targetPublicationVersion = publicationVersion;
                targetPresentationVersion = presentationVersion;
                UploadPublishedColors();
            }
        }

        private void EnsureStaticGeometry()
        {
            if (staticGeometryBuilt) return;
            for (int chunk = 0; chunk < ChunkCount; chunk++) BuildStaticChunk(chunk);
            tileColors = new Color32[planetLayer.TilesCount * (UsesAllCloudGeometry() ? CloudShells : 1)];
            staticGeometryBuilt = true;
        }

        private void BuildStaticChunk(int chunkIndex)
        {
            while (subMeshes.Count <= chunkIndex)
            {
                Mesh mesh = new Mesh { name = "AtmosphereOverhaul_" + Mode + "_GpuChunk_" + subMeshes.Count };
                mesh.MarkDynamic();
                subMeshes.Add(new LayerSubMesh(mesh, VertexColorMaterial()));
            }
            LayerSubMesh subMesh = subMeshes[chunkIndex]; subMesh.Clear(MeshParts.All);

            subMesh.mesh.indexFormat = IndexFormat.UInt16;
            var vertexTiles = new List<int>();
            int chunkCount = ChunkCount;
            int startTile = planetLayer.TilesCount * chunkIndex / chunkCount;
            int endTile = planetLayer.TilesCount * (chunkIndex + 1) / chunkCount;
            for (int tileId = startTile; tileId < endTile; tileId++) AddStaticTile(subMesh, vertexTiles, tileId);
            if (subMesh.verts.Count != vertexTiles.Count)
                throw new System.InvalidOperationException("Atmosphere overlay vertex/color ownership diverged.");
            if (subMesh.verts.Count > 65000) subMesh.mesh.indexFormat = IndexFormat.UInt32;
            if (subMesh.verts.Count > 0) subMesh.FinalizeMesh(MeshParts.All); else subMesh.mesh.Clear();
            while (chunkVertexTiles.Count <= chunkIndex) chunkVertexTiles.Add(null);
            while (chunkColors.Count <= chunkIndex) chunkColors.Add(null);
            chunkVertexTiles[chunkIndex] = vertexTiles.ToArray();
            chunkColors[chunkIndex] = new Color32[vertexTiles.Count];
        }

        private void UploadPublishedColors()
        {
            for (int tile = 0; tile < tileColors.Length; tile++) tileColors[tile] = ColorForTile(tile);
            for (int chunk = 0; chunk < chunkVertexTiles.Count; chunk++)
            {
                int[] ids = chunkVertexTiles[chunk]; Color32[] colors = chunkColors[chunk];
                for (int v = 0; v < ids.Length; v++) colors[v] = tileColors[ids[v]];
                subMeshes[chunk].mesh.colors32 = colors;
            }
        }

        private void AddStaticTile(LayerSubMesh subMesh, List<int> vertexTiles, int tileId)
        {
            if (UsesAllCloudGeometry())
            {
                for (int shell = 0; shell < CloudShells; shell++) AddStaticTileAt(subMesh, vertexTiles, tileId, shell);
                return;
            }
            AddStaticTileAt(subMesh, vertexTiles, tileId, -1);
        }

        private void AddStaticTileAt(LayerSubMesh subMesh, List<int> vertexTiles, int tileId, int layer)
        {
            PlanetTile tile = planetLayer.PlanetTileForID(tileId); planetLayer.GetTileVertices(tile, TmpVerts);
            if (TmpVerts.Count < 3) return;
            int startIndex = subMesh.verts.Count; float radiusFactor = layer >= 0 ? ShellRadiusFactor(layer) : RadiusFactor();
            int colorIndex = layer >= 0 ? layer * planetLayer.TilesCount + tileId : tileId;
            for (int i = 0; i < TmpVerts.Count; i++)
            {
                subMesh.verts.Add(TmpVerts[i].normalized * (planetLayer.Radius * radiusFactor));
                subMesh.colors.Add((Color32)Color.clear); vertexTiles.Add(colorIndex);
            }
            for (int i = 1; i < TmpVerts.Count - 1; i++)
            { subMesh.tris.Add(startIndex + i + 1); subMesh.tris.Add(startIndex + i); subMesh.tris.Add(startIndex); }
        }

        private bool IsEnabled()
        {
            switch (Mode)
            {
                case AtmosphereWorldOverlayMode.LowerTemperature:
                    return AtmosphereOverlaySettings.ShowGlobalLowerTemperatureOverlay;
                case AtmosphereWorldOverlayMode.LowerHumidity:
                    return AtmosphereOverlaySettings.ShowGlobalLowerHumidityOverlay;
                case AtmosphereWorldOverlayMode.LowerAirPressure:
                    return AtmosphereOverlaySettings.ShowGlobalLowerAirPressureOverlay;
                case AtmosphereWorldOverlayMode.LowerWind:
                    return AtmosphereOverlaySettings.ShowGlobalLowerWindOverlay;
                case AtmosphereWorldOverlayMode.LowerStreamline:
                    return AtmosphereOverlaySettings.ShowGlobalLowerStreamlineOverlay;
                case AtmosphereWorldOverlayMode.UpperTemperature:
                    return false;
                case AtmosphereWorldOverlayMode.UpperHumidity:
                    return false;
                case AtmosphereWorldOverlayMode.UpperAirPressure:
                    return false;
                case AtmosphereWorldOverlayMode.UpperWind:
                    return false;
                case AtmosphereWorldOverlayMode.UpperStreamline:
                    return false;
                case AtmosphereWorldOverlayMode.Clouds:
                    return AtmosphereOverlaySettings.ShowGlobalCloudOverlay || AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay;
                case AtmosphereWorldOverlayMode.AllClouds:
                    return false;
                case AtmosphereWorldOverlayMode.UpperClouds:
                    return false;
                case AtmosphereWorldOverlayMode.CloudShade:
                    return AtmosphereOverlaySettings.ShowGlobalCloudOverlay || AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay;
                case AtmosphereWorldOverlayMode.Current:
                    return AtmosphereOverlaySettings.ShowGlobalCurrentOverlay;
                case AtmosphereWorldOverlayMode.Altitude:
                    return AtmosphereOverlaySettings.ShowGlobalAltitudeOverlay;
                case AtmosphereWorldOverlayMode.Precipitation:
                    return AtmosphereOverlaySettings.ShowGlobalPrecipitationOverlay;
                case AtmosphereWorldOverlayMode.SurfaceTemperature:
                    return AtmosphereOverlaySettings.ShowGlobalSurfaceTemperatureOverlay;
                case AtmosphereWorldOverlayMode.SeaIce:
                    return GpuView;
                default:
                    return false;
            }
        }

        private Color ColorForTile(int tileId)
        {
            if (IsParticleFlowMode())
            {
                return Color.clear;
            }
            if (Mode == AtmosphereWorldOverlayMode.SeaIce) return SeaIceColor(tileId);

            int requestedLayer = -1;
            if (UsesAllCloudGeometry())
            {

                int shell = tileId / planetLayer.TilesCount;
                int cloudTile = tileId % planetLayer.TilesCount;
                float clear = 1f;
                bool any = false;
                for (int cloudLayer = CloudShellFirstLayer[shell]; cloudLayer < CloudShellFirstLayer[shell + 1]; cloudLayer++)
                {
                    if (!TryGetOverlayValue(cloudTile, cloudLayer, out float cover, out _, out _)) continue;
                    clear *= 1f - Mathf.Clamp01(cover) * AllCloudLayerWeight(cloudLayer);
                    any = true;
                }
                return any ? new Color(1f, 1f, 1f, 1f - clear) : UniformColor();
            }
            float value;
            float minValue;
            float maxValue;
            if (TryGetOverlayValue(tileId, requestedLayer, out value, out minValue, out maxValue))
            {
                if (Mode == AtmosphereWorldOverlayMode.Clouds || Mode == AtmosphereWorldOverlayMode.CloudShade)
                {
                    return CloudColor(value);
                }

                if (Mode == AtmosphereWorldOverlayMode.UpperClouds)
                {
                    return CloudColor(GpuView ? 1f - Mathf.Exp(-value / 0.1f) : UpperCloudCoverageFromWater(value));
                }

                float t = Mathf.InverseLerp(minValue, maxValue, value);
                return BucketColor(value, t);
            }

            return UniformColor();
        }

        private Color SeaIceColor(int tileId)
        {
            Tile tile = planetLayer[tileId];
            if (tile == null || !tile.WaterCovered) return Color.clear;
            bool isIce = tile.PrimaryBiome == global::RimWorld.BiomeDefOf.SeaIce;
            if (isIce) return Color.clear;

            if (!isIce && SeaIceCoverAt(tileId) >= 0.15f && AtmosphereWorldIcebergLayer.IcebergMaterial == null) return new Color(0.82f, 0.89f, 0.96f, 0.45f);
            return Color.clear;
        }

        internal static float SeaIceCoverAt(int tileId)
        {
            GlobalAtmosphereFrame frame = GlobalAtmosphereWorldComponent.Current?.Reader?.PublishedFrame;
            if (frame == null || !frame.IsValidTile(tileId) || frame.EngineMode != GlobalClimateEngineMode.GpuAutodrive) return 0f;
            return frame.SeaIceCover[tileId] / 255f;
        }

        private Color CloudColor(float coverage)
        {
            float clampedCoverage = Mathf.Clamp01(coverage);
            if (clampedCoverage < 0.05f)
            {
                return Color.clear;
            }

            float alpha = Mathf.InverseLerp(0.05f, 1f, clampedCoverage);
            return Mode == AtmosphereWorldOverlayMode.CloudShade
                ? new Color(0f, 0f, 0f, Mathf.Lerp(0.05f, 0.60f, alpha)
                    * (AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay ? 0.5f : 1f))
                : new Color(1f, 1f, 1f, alpha * 0.9f);
        }

        private Material VertexColorMaterial()
        {
            if (vertexColorMaterial == null)
            {

                vertexColorMaterial = new Material(WorldMaterials.VertexColorTransparent)
                {
                    name = "AtmosphereOverhaul_" + Mode + "_VertexColor",
                    color = Color.white,
                    renderQueue = RenderQueueForMode()
                };
                bool cloud = Mode == AtmosphereWorldOverlayMode.Clouds || Mode == AtmosphereWorldOverlayMode.AllClouds
                    || Mode == AtmosphereWorldOverlayMode.UpperClouds;
                if (cloud && WorldShaders.CloudLit != null)
                {
                    vertexColorMaterial.shader = WorldShaders.CloudLit;
                    vertexColorMaterial.renderQueue = RenderQueueForMode();
                }
            }

            return vertexColorMaterial;
        }

        private int RenderQueueForMode()
        {
            switch (Mode)
            {
                case AtmosphereWorldOverlayMode.SeaIce:
                    return 3502;
                case AtmosphereWorldOverlayMode.CloudShade:
                    return 3505;
                case AtmosphereWorldOverlayMode.Current:
                    return 3514;
                case AtmosphereWorldOverlayMode.Altitude:
                    return 3516;
                case AtmosphereWorldOverlayMode.SurfaceTemperature:
                    return 3517;
                case AtmosphereWorldOverlayMode.Precipitation:
                    return 3518;
                case AtmosphereWorldOverlayMode.LowerTemperature:
                    return 3520;
                case AtmosphereWorldOverlayMode.LowerHumidity:
                    return 3521;
                case AtmosphereWorldOverlayMode.LowerAirPressure:
                    return 3522;
                case AtmosphereWorldOverlayMode.LowerWind:
                    return 3523;
                case AtmosphereWorldOverlayMode.Clouds:
                    return 3528;
                case AtmosphereWorldOverlayMode.AllClouds:
                    return 3529;
                case AtmosphereWorldOverlayMode.UpperClouds:
                    return 3530;
                case AtmosphereWorldOverlayMode.UpperTemperature:
                    return 3534;
                case AtmosphereWorldOverlayMode.UpperHumidity:
                    return 3535;
                case AtmosphereWorldOverlayMode.UpperAirPressure:
                    return 3536;
                case AtmosphereWorldOverlayMode.UpperWind:
                    return 3537;
                default:
                    return 3520;
            }
        }

        private bool TryGetOverlayValue(int tileId, int requestedLayer, out float value, out float minValue, out float maxValue)
        {
            value = 0f;
            minValue = 0f;
            maxValue = 1f;

            if (TryGetTileOnlyOverlayValue(tileId, out value, out minValue, out maxValue))
            {
                return true;
            }

            if (TryGetSelectedLayerValue(tileId, requestedLayer, out value, out minValue, out maxValue)) return true;

            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            int currentGameTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            GlobalAtmosphereSample sample;
            if (component != null
                && component.Reader != null
                && component.Reader.TrySampleDisplayTile(tileId, out sample))
            {
                if (TryGetSampleValue(sample, out value, out minValue, out maxValue))
                {
                    return true;
                }
            }

            if (TryGetVanillaFallbackValue(tileId, out value, out minValue, out maxValue))
            {
                return true;
            }

            value = 0f;
            minValue = 0f;
            maxValue = 1f;
            return false;
        }

        private bool TryGetSelectedLayerValue(int tileId, int requestedLayer, out float value, out float minValue, out float maxValue)
        {
            value = 0f; minValue = 0f; maxValue = 1f;
            GlobalAtmosphereFrame frame = GlobalAtmosphereWorldComponent.Current?.Reader?.DisplayFrame;
            if (frame == null || !frame.HasLayerData || !frame.IsValidTile(tileId)) return false;
            int layer = requestedLayer >= 0 ? requestedLayer : AtmosphereOverlaySettings.SelectedLayer;
            int index = layer * frame.TileCount + tileId;
            switch (Mode)
            {
                case AtmosphereWorldOverlayMode.LowerTemperature:
                    value = GlobalQuantization.DecodeLayerTemperature(frame.LayerTemperature[index]); minValue = -80f; maxValue = 50f; return true;
                case AtmosphereWorldOverlayMode.LowerHumidity:
                    value = GlobalQuantization.DecodeHumidity01(frame.LayerHumidity[index]); return true;
                case AtmosphereWorldOverlayMode.LowerAirPressure:
                    return TryGetSynopticPressureValue(frame, tileId, layer, out value, out minValue, out maxValue);
                case AtmosphereWorldOverlayMode.LowerWind:
                    float east = GlobalQuantization.DecodeWind(frame.LayerWindEast[index]);
                    float north = GlobalQuantization.DecodeWind(frame.LayerWindNorth[index]);
                    value = Mathf.Sqrt(east * east + north * north); minValue = 0f; maxValue = 42f; return true;
                case AtmosphereWorldOverlayMode.Clouds:
                case AtmosphereWorldOverlayMode.AllClouds:
                    float water = GlobalQuantization.DecodeCloudWaterMillimeters(frame.LayerCloudWater[index]);
                    value = 1f - Mathf.Exp(-water / 0.1f); return true;
                case AtmosphereWorldOverlayMode.CloudShade:
                    if (!AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay)
                    {
                        float selectedWater = GlobalQuantization.DecodeCloudWaterMillimeters(frame.LayerCloudWater[index]);
                        value = 1f - Mathf.Exp(-selectedWater / 0.1f);
                        return true;
                    }

                    float weighted = 0f;
                    for (int cloudLayer = 0; cloudLayer < 8; cloudLayer++)
                    {
                        int cloudIndex = cloudLayer * frame.TileCount + tileId;
                        float layerWater = GlobalQuantization.DecodeCloudWaterMillimeters(frame.LayerCloudWater[cloudIndex]);
                        weighted += AllCloudLayerWeight(cloudLayer) * (1f - Mathf.Exp(-layerWater / 0.1f));
                    }
                    value = Mathf.Clamp01(weighted);
                    return true;
                default:
                    return false;
            }
        }

        private bool TryGetSynopticPressureValue(
            GlobalAtmosphereFrame frame,
            int tileId,
            int layer,
            out float value,
            out float minValue,
            out float maxValue)
        {
            value = 0f;
            minValue = -1f;
            maxValue = 1f;
            if ((uint)layer >= 8u || !frame.IsValidTile(tileId)) return false;

            Tile tile = planetLayer[tileId];
            float terrainMeters = tile != null && !tile.WaterCovered ? Mathf.Max(0f, tile.elevation) : 0f;
            float surfacePressure = AtmosphereColorUtility.PressurePascalsFromSolver(
                GlobalQuantization.DecodeLowerPressure(frame.LowerPressure[tileId]));
            int bottomIndex = 7 * frame.TileCount + tileId;
            float bottomTemperatureK = GlobalQuantization.DecodeLayerTemperature(frame.LayerTemperature[bottomIndex]) + 273.15f;

            if (layer == 7)
            {

                float meanReductionTemperature = Mathf.Clamp(bottomTemperatureK + 0.00325f * terrainMeters, 220f, 330f);
                float seaLevelPressure = surfacePressure * Mathf.Exp(
                    StandardGravity * terrainMeters / (DryAirGasConstant * meanReductionTemperature));
                value = Mathf.Round(((seaLevelPressure - AtmosphereColorUtility.StandardPressurePascals) / 100f) / 4f) * 4f;
                minValue = -36f;
                maxValue = 36f;
                return true;
            }

            float targetPressure = PressureSurfacePascals[layer];
            float range = HeightAnomalyRangesMeters[layer];
            minValue = -range;
            maxValue = range;

            if (targetPressure >= surfacePressure)
            {
                value = 0f;
                return true;
            }

            float selectedTemperature = GlobalQuantization.DecodeLayerTemperature(frame.LayerTemperature[layer * frame.TileCount + tileId]) + 273.15f;
            float columnMeanTemperature = Mathf.Clamp(0.5f * (bottomTemperatureK + selectedTemperature), 180f, 330f);
            float pressureSurfaceHeight = terrainMeters + DryAirGasConstant * columnMeanTemperature / StandardGravity
                * Mathf.Log(surfacePressure / targetPressure);
            value = pressureSurfaceHeight - AtmosphereOverlaySettings.LayerAltitudeMeters[layer];
            float contourInterval = HeightContourIntervalsMeters[layer];
            value = Mathf.Round(value / contourInterval) * contourInterval;
            return true;
        }

        internal static float SeaIceFreeboardMeters(int tileId)
        {
            GlobalAtmosphereFrame frame = GlobalAtmosphereWorldComponent.Current?.Reader?.PublishedFrame;
            if (frame == null || !frame.IsValidTile(tileId) || frame.EngineMode != GlobalClimateEngineMode.GpuAutodrive) return -1f;
            return frame.SeaIceCover[tileId] >= 128 ? 0.1f * frame.SeaIceThicknessDm[tileId] / 10f : -1f;
        }

        private static float UpperCloudCoverageFromWater(float upperCloudWaterMillimeters)
        {
            return Mathf.Clamp01(1f - Mathf.Exp(-Mathf.Max(0f, upperCloudWaterMillimeters) / 4.5f));
        }

        private bool TryGetTileOnlyOverlayValue(int tileId, out float value, out float minValue, out float maxValue)
        {
            minValue = 0f;
            maxValue = 1f;

            if (Mode == AtmosphereWorldOverlayMode.Altitude)
            {
                Tile tile = planetLayer[tileId];

                value = tile == null ? -1f : !tile.WaterCovered ? tile.elevation : SeaIceFreeboardMeters(tileId);
                minValue = 0f;
                maxValue = 5000f;
                return true;
            }

            value = 0f;
            return false;
        }

        private bool TryGetSampleValue(GlobalAtmosphereSample sample, out float value, out float minValue, out float maxValue)
        {
            switch (Mode)
            {
                case AtmosphereWorldOverlayMode.SurfaceTemperature:
                    value = sample.GroundTemperatureCelsius;
                    minValue = -30f;
                    maxValue = 60f;
                    return true;
                case AtmosphereWorldOverlayMode.LowerTemperature:
                    value = AtmosphereOverlaySettings.SelectedLayer <= 3 ? sample.UpperTemperatureCelsius : sample.LowerTemperatureCelsius;
                    minValue = -30f;
                    maxValue = 60f;
                    return true;
                case AtmosphereWorldOverlayMode.UpperTemperature:
                    value = sample.UpperTemperatureCelsius;
                    minValue = -30f;
                    maxValue = 60f;
                    return true;
                case AtmosphereWorldOverlayMode.LowerHumidity:
                    value = AtmosphereOverlaySettings.SelectedLayer <= 3 ? sample.UpperHumidity01 : sample.LowerHumidity01;
                    minValue = 0f;
                    maxValue = 1f;
                    return true;
                case AtmosphereWorldOverlayMode.UpperHumidity:
                    value = sample.UpperHumidity01;
                    minValue = 0f;
                    maxValue = 1f;
                    return true;
                case AtmosphereWorldOverlayMode.LowerAirPressure:
                    value = AtmosphereOverlaySettings.SelectedLayer <= 3 ? sample.UpperPressureSolver : sample.LowerPressureSolver;
                    minValue = -30f;
                    maxValue = 30f;
                    return true;
                case AtmosphereWorldOverlayMode.UpperAirPressure:
                    value = sample.IsGpuAutodrive ? sample.Height500Meters : sample.UpperPressureSolver;
                    minValue = sample.IsGpuAutodrive ? 4500f : -30f;
                    maxValue = sample.IsGpuAutodrive ? 6500f : 30f;
                    return true;
                case AtmosphereWorldOverlayMode.LowerWind:
                    float selectedEast = AtmosphereOverlaySettings.SelectedLayer <= 3 ? sample.UpperWindEast : sample.LowerWindEast;
                    float selectedNorth = AtmosphereOverlaySettings.SelectedLayer <= 3 ? sample.UpperWindNorth : sample.LowerWindNorth;
                    value = Mathf.Sqrt(selectedEast * selectedEast + selectedNorth * selectedNorth);
                    minValue = 0f;
                    maxValue = 30f;
                    return true;
                case AtmosphereWorldOverlayMode.UpperWind:
                    value = Mathf.Sqrt(sample.UpperWindEast * sample.UpperWindEast + sample.UpperWindNorth * sample.UpperWindNorth);
                    minValue = 0f;
                    maxValue = 45f;
                    return true;
                case AtmosphereWorldOverlayMode.Clouds:
                    value = sample.IsGpuAutodrive ? 1f - Mathf.Exp(-sample.LowerCloudWaterMillimeters / 0.1f) : sample.CloudCoverage01;
                    minValue = 0f;
                    maxValue = 1f;
                    return true;
                case AtmosphereWorldOverlayMode.CloudShade:
                    value = sample.CloudCoverage01;
                    minValue = 0f;
                    maxValue = 1f;
                    return true;
                case AtmosphereWorldOverlayMode.UpperClouds:
                    value = sample.UpperCloudWaterMillimeters;
                    minValue = 0f;
                    maxValue = 18f;
                    return true;
                case AtmosphereWorldOverlayMode.Precipitation:
                    value = GlobalPrecipitationUtility.MillimetersPerHour(sample.PrecipitationChance01);
                    minValue = 0f;
                    maxValue = GlobalPrecipitationUtility.MaxDisplayedMillimetersPerHour;
                    return true;
                default:
                    value = 0f;
                    minValue = 0f;
                    maxValue = 1f;
                    return false;
            }
        }

        private bool TryGetVanillaFallbackValue(int tileId, out float value, out float minValue, out float maxValue)
        {
            switch (Mode)
            {
                case AtmosphereWorldOverlayMode.SurfaceTemperature:
                case AtmosphereWorldOverlayMode.LowerTemperature:
                    value = planetLayer[tileId].temperature;
                    minValue = -30f;
                    maxValue = 60f;
                    return true;
                case AtmosphereWorldOverlayMode.UpperTemperature:
                    value = planetLayer[tileId].temperature - 35f;
                    minValue = -30f;
                    maxValue = 60f;
                    return true;
                case AtmosphereWorldOverlayMode.LowerHumidity:
                    value = Mathf.Clamp01(planetLayer[tileId].rainfall / 2200f);
                    minValue = 0f;
                    maxValue = 1f;
                    return true;
                case AtmosphereWorldOverlayMode.Current:
                    GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
                    if (component != null
                        && component.TryGetOceanCurrentDisplay(tileId, out float currentEast, out float currentNorth, out _))
                    {
                        value = Mathf.Sqrt(currentEast * currentEast + currentNorth * currentNorth);
                        minValue = 0f;
                        maxValue = 0.3f;
                        return true;
                    }

                    Vector2 longLat = planetLayer.LongLatOf(planetLayer.PlanetTileForID(tileId));
                    Tile tile = planetLayer[tileId];
                    bool seaIce = IsSeaIce(tile);
                    GlobalOceanCurrentSample current = GlobalStaticOceanCurrent.Sample(
                        tile != null && tile.WaterCovered && !seaIce,
                        longLat.y * Mathf.Deg2Rad,
                        longLat.x * Mathf.Deg2Rad);
                    value = Mathf.Sqrt(current.EastMetersPerSecond * current.EastMetersPerSecond + current.NorthMetersPerSecond * current.NorthMetersPerSecond);
                    minValue = 0f;
                    maxValue = 2f;
                    return true;
                case AtmosphereWorldOverlayMode.Precipitation:
                    value = 0f;
                    minValue = 0f;
                    maxValue = 100f;
                    return true;
                default:
                    value = 0f;
                    minValue = 0f;
                    maxValue = 1f;
                    return false;
            }
        }

        private float RadiusFactor()
        {
            if (Mode == AtmosphereWorldOverlayMode.LowerTemperature || Mode == AtmosphereWorldOverlayMode.LowerHumidity
                || Mode == AtmosphereWorldOverlayMode.LowerAirPressure || Mode == AtmosphereWorldOverlayMode.LowerWind
                || Mode == AtmosphereWorldOverlayMode.LowerStreamline || Mode == AtmosphereWorldOverlayMode.Clouds)
            {
                float layerRadius = LayerRadiusFactor(AtmosphereOverlaySettings.SelectedLayer);
                return Mode == AtmosphereWorldOverlayMode.LowerStreamline ? layerRadius + 0.001f : layerRadius;
            }
            switch (Mode)
            {
                case AtmosphereWorldOverlayMode.UpperTemperature:
                case AtmosphereWorldOverlayMode.UpperHumidity:
                case AtmosphereWorldOverlayMode.UpperAirPressure:
                case AtmosphereWorldOverlayMode.UpperWind:
                    return 1.03f;
                case AtmosphereWorldOverlayMode.UpperStreamline:
                    return 1.035f;
                case AtmosphereWorldOverlayMode.Clouds:
                    return 1.02f;
                case AtmosphereWorldOverlayMode.UpperClouds:
                    return 1.028f;
                case AtmosphereWorldOverlayMode.CloudShade:
                    return 1.001f;
                case AtmosphereWorldOverlayMode.SeaIce:
                    return 1.0005f;
                case AtmosphereWorldOverlayMode.Current:
                case AtmosphereWorldOverlayMode.Altitude:
                case AtmosphereWorldOverlayMode.Precipitation:
                case AtmosphereWorldOverlayMode.SurfaceTemperature:
                    return 1.005f;
                default:
                    return 1.01f;
            }
        }

        private static float LayerRadiusFactor(int layer)
            => Mathf.Lerp(1.04f, 1.005f, Mathf.Clamp(layer, 0, 7) / 7f);

        private bool UsesAllCloudGeometry()
            => (Mode == AtmosphereWorldOverlayMode.Clouds && AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay)
                || Mode == AtmosphereWorldOverlayMode.AllClouds;

        private bool IsParticleFlowMode()
        {
            return Mode == AtmosphereWorldOverlayMode.LowerStreamline
                || Mode == AtmosphereWorldOverlayMode.UpperStreamline
                || Mode == AtmosphereWorldOverlayMode.Current;
        }

        private Color UniformColor()
        {
            switch (Mode)
            {
                case AtmosphereWorldOverlayMode.Altitude:
                case AtmosphereWorldOverlayMode.Precipitation:
                    return Color.clear;
                case AtmosphereWorldOverlayMode.LowerHumidity:
                case AtmosphereWorldOverlayMode.UpperHumidity:
                    return new Color(0.1f, 0.7f, 1f, 0.22f);
                case AtmosphereWorldOverlayMode.LowerAirPressure:
                case AtmosphereWorldOverlayMode.UpperAirPressure:
                    return new Color(0.75f, 0.95f, 1f, 0.20f);
                case AtmosphereWorldOverlayMode.LowerWind:
                case AtmosphereWorldOverlayMode.UpperWind:
                    return new Color(0.45f, 1f, 0.55f, 0.18f);
                case AtmosphereWorldOverlayMode.Clouds:
                case AtmosphereWorldOverlayMode.AllClouds:
                case AtmosphereWorldOverlayMode.UpperClouds:
                    return new Color(1f, 1f, 1f, 0f);
                case AtmosphereWorldOverlayMode.CloudShade:
                    return new Color(0f, 0f, 0f, 0f);
                case AtmosphereWorldOverlayMode.LowerStreamline:
                case AtmosphereWorldOverlayMode.UpperStreamline:
                case AtmosphereWorldOverlayMode.Current:
                    return new Color(1f, 1f, 1f, 0f);
                default:
                    return new Color(1f, 1f, 1f, 0.18f);
            }
        }

        private Color BucketColor(float value, float t)
        {
            Color color;
            switch (Mode)
            {
                case AtmosphereWorldOverlayMode.SurfaceTemperature:
                    color = TemperatureColor(value);
                    color.a = 0.38f;
                    return color;
                case AtmosphereWorldOverlayMode.LowerTemperature:
                case AtmosphereWorldOverlayMode.UpperTemperature:
                    color = LayerTemperatureColor(value, AtmosphereOverlaySettings.SelectedLayer);
                    color.a = 0.38f;
                    return color;
                case AtmosphereWorldOverlayMode.Altitude:
                    return AltitudeColor(value);
                case AtmosphereWorldOverlayMode.Precipitation:
                    return PrecipitationColor(value);
                case AtmosphereWorldOverlayMode.LowerHumidity:
                case AtmosphereWorldOverlayMode.UpperHumidity:
                    color = AtmosphereColorUtility.HumidityColor(Mathf.Clamp01(value));
                    color.a = Mathf.Lerp(0.12f, 0.34f, Mathf.Clamp01(value));
                    return color;
                case AtmosphereWorldOverlayMode.LowerAirPressure:
                    color = SynopticPressureColor(t);
                    color.a = 0.30f;
                    return color;
                case AtmosphereWorldOverlayMode.UpperAirPressure:
                    color = GpuView ? Color.HSVToRGB(Mathf.Lerp(2f / 3f, 0f, t), 0.85f, 1f)
                        : AtmosphereColorUtility.UpperAirPressureColor(AtmosphereColorUtility.UpperAirPressurePascalsFromSolver(value));
                    color.a = 0.30f;
                    return color;
                case AtmosphereWorldOverlayMode.LowerWind:
                case AtmosphereWorldOverlayMode.UpperWind:
                case AtmosphereWorldOverlayMode.LowerStreamline:
                case AtmosphereWorldOverlayMode.UpperStreamline:
                    color = AtmosphereColorUtility.WindSpeedColor(value);
                    color.a = Mathf.Lerp(0.10f, 0.36f, t);
                    return color;
                case AtmosphereWorldOverlayMode.Clouds:
                    return new Color(1f, 1f, 1f, t*0.8f);
                case AtmosphereWorldOverlayMode.CloudShade:
                    return new Color(0f, 0f, 0f, Mathf.Lerp(0.025f, 0.50f, t));
                case AtmosphereWorldOverlayMode.Current:

                    color = AtmosphereColorUtility.WindSpeedColor(value * 40f);
                    color.a = Mathf.Lerp(0.04f, 0.28f, t);
                    return color;
                default:
                    return new Color(1f, 1f, 1f, 0.18f);
            }
        }

        private static Color SynopticPressureColor(float t)
        {
            t = Mathf.Clamp01(t);
            Color purple = new Color(0.48f, 0.05f, 0.72f);
            Color deepBlue = new Color(0.02f, 0.08f, 0.48f);
            Color blue = new Color(0.03f, 0.28f, 0.92f);
            Color cyan = new Color(0f, 0.82f, 0.92f);
            Color green = new Color(0.08f, 0.72f, 0.20f);
            Color yellow = new Color(1f, 0.88f, 0.04f);
            Color red = new Color(0.94f, 0.08f, 0.04f);
            Color magenta = new Color(0.88f, 0.02f, 0.72f);

            if (t < 0.125f) return Color.Lerp(purple, deepBlue, t * 8f);
            if (t < 0.25f) return Color.Lerp(deepBlue, blue, (t - 0.125f) * 8f);
            if (t < 0.375f) return Color.Lerp(blue, cyan, (t - 0.25f) * 8f);
            if (t < 0.5f) return Color.Lerp(cyan, green, (t - 0.375f) * 8f);
            if (t < 2f / 3f) return Color.Lerp(green, yellow, (t - 0.5f) * 6f);
            if (t < 5f / 6f) return Color.Lerp(yellow, red, (t - 2f / 3f) * 6f);
            return Color.Lerp(red, magenta, (t - 5f / 6f) * 6f);
        }

        private static readonly float[] TemperatureStopsCelsius =
        {
            -50f, -40f, -30f, -20f, -10f, 0f, 10f, 20f, 25f, 30f, 35f, 40f, 50f, 60f
        };

        private static readonly Color[] TemperatureColorStops =
        {
            new Color(0.10f, 0.02f, 0.18f),
            new Color(0.22f, 0.05f, 0.36f),
            new Color(0.40f, 0.10f, 0.62f),
            new Color(0.29f, 0.16f, 0.72f),
            new Color(0.10f, 0.38f, 0.82f),
            new Color(0.05f, 0.67f, 0.73f),
            new Color(0.15f, 0.72f, 0.31f),
            new Color(0.49f, 0.78f, 0.18f),
            new Color(0.82f, 0.82f, 0.12f),
            new Color(0.94f, 0.66f, 0.12f),
            new Color(0.92f, 0.33f, 0.25f),
            new Color(0.70f, 0.14f, 0.60f),
            new Color(0.88f, 0.62f, 0.93f),
            new Color(1.00f, 0.96f, 1.00f)
        };

        private static Color LayerTemperatureColor(float celsius, int layer)
        {
            int clampedLayer = Mathf.Clamp(layer, 0, AtmosphereOverlaySettings.LayerAltitudeMeters.Length - 1);
            float altitude = AtmosphereOverlaySettings.LayerAltitudeMeters[clampedLayer];
            float lapseAdjustment = 0.0065f * Mathf.Min(Mathf.Max(0f, altitude - 10f), 11000f);
            return TemperatureColor(celsius + lapseAdjustment);
        }

        private static Color TemperatureColor(float celsius)
        {
            if (celsius <= TemperatureStopsCelsius[0]) return TemperatureColorStops[0];
            for (int i = 0; i < TemperatureStopsCelsius.Length - 1; i++)
            {
                if (celsius <= TemperatureStopsCelsius[i + 1])
                {
                    float t = Mathf.InverseLerp(TemperatureStopsCelsius[i], TemperatureStopsCelsius[i + 1], celsius);
                    return Color.Lerp(TemperatureColorStops[i], TemperatureColorStops[i + 1], t);
                }
            }
            return TemperatureColorStops[TemperatureColorStops.Length - 1];
        }

        private static Color LerpHueSaturationValue(Color from, Color to, float t)
        {
            Color.RGBToHSV(from, out float fromHue, out float fromSaturation, out float fromValue);
            Color.RGBToHSV(to, out float toHue, out float toSaturation, out float toValue);

            if (fromSaturation < 0.001f)
            {
                fromHue = toHue;
            }
            else if (toSaturation < 0.001f)
            {
                toHue = fromHue;
            }

            float hueDelta = toHue - fromHue;
            if (hueDelta > 0.5f)
            {
                hueDelta -= 1f;
            }
            else if (hueDelta < -0.5f)
            {
                hueDelta += 1f;
            }

            float hue = Mathf.Repeat(fromHue + hueDelta * Mathf.Clamp01(t), 1f);
            float saturation = Mathf.Lerp(fromSaturation, toSaturation, Mathf.Clamp01(t));
            float value = Mathf.Lerp(fromValue, toValue, Mathf.Clamp01(t));
            return Color.HSVToRGB(hue, saturation, value);
        }

        private static Color AltitudeColor(float meters)
        {
            if (meters < 0f)
            {
                return Color.clear;
            }

            Color color;
            if (meters <= 200f)
            {
                color = LerpHueSaturationValue(new Color(0f, 0.24f, 0.04f), new Color(0.55f, 0.95f, 0.35f), Mathf.InverseLerp(0f, 200f, meters));
            }
            else if (meters <= 500f)
            {
                color = LerpHueSaturationValue(new Color(0.55f, 0.95f, 0.35f), Color.yellow, Mathf.InverseLerp(200f, 500f, meters));
            }
            else if (meters <= 1000f)
            {
                color = LerpHueSaturationValue(Color.yellow, new Color(1f, 0.48f, 0f), Mathf.InverseLerp(500f, 1000f, meters));
            }
            else if (meters <= 2000f)
            {
                color = LerpHueSaturationValue(new Color(1f, 0.48f, 0f), Color.red, Mathf.InverseLerp(1000f, 2000f, meters));
            }
            else if (meters <= 3000f)
            {
                color = LerpHueSaturationValue(Color.red, new Color(0.35f, 0f, 0f), Mathf.InverseLerp(2000f, 3000f, meters));
            }
            else
            {
                color = Color.Lerp(new Color(0.35f, 0f, 0f), Color.black, Mathf.InverseLerp(3000f, 5000f, meters));
            }

            color.a = 0.48f;
            return color;
        }

        private static float AllCloudLayerWeight(int frameLayer) => 0.2f;

        private static readonly float[] PrecipitationStops = { 0f, 0.1f, 0.2f, 0.5f, 1f, 2f, 4f, 6f, 8f, 10f, 15f, 20f, 30f, 40f, 50f };
        private static readonly Color[] PrecipitationStopColors =
        {
            new Color32(115, 115, 115, 255), new Color32(102, 98, 125, 255), new Color32(100, 96, 146, 255), new Color32(79, 108, 176, 255),
            new Color32(71, 154, 172, 255), new Color32(83, 184, 100, 255), new Color32(145, 206, 76, 255), new Color32(207, 219, 63, 255),
            new Color32(220, 182, 64, 255), new Color32(219, 158, 69, 255), new Color32(218, 122, 78, 255), new Color32(211, 97, 96, 255),
            new Color32(180, 57, 104, 255), new Color32(147, 23, 78, 255), new Color32(84, 16, 41, 255),
        };

        private static Color PrecipitationStopColor(float millimetersPerHour)
        {
            if (millimetersPerHour >= PrecipitationStops[PrecipitationStops.Length - 1]) return PrecipitationStopColors[PrecipitationStopColors.Length - 1];
            for (int k = 1; k < PrecipitationStops.Length; k++)
                if (millimetersPerHour <= PrecipitationStops[k])
                    return Color.Lerp(PrecipitationStopColors[k - 1], PrecipitationStopColors[k],
                        Mathf.InverseLerp(PrecipitationStops[k - 1], PrecipitationStops[k], millimetersPerHour));
            return PrecipitationStopColors[0];
        }

        private static Color PrecipitationColor(float millimetersPerHour)
        {
            if (millimetersPerHour <= 0.001f) return Color.clear;

            Color legend = PrecipitationStopColor(millimetersPerHour);
            Color ramp = LegacyPrecipitationColor(millimetersPerHour);
            legend.a = ramp.a;
            return legend;
        }

        private static Color LegacyPrecipitationColor(float millimetersPerHour)
        {
            if (millimetersPerHour <= 0.001f)
            {
                return Color.clear;
            }

            Color color;
            float alpha;
            if (millimetersPerHour <= 1f)
            {
                color = new Color(0.05f, 0.22f, 1f);
                alpha = Mathf.InverseLerp(0f, 1f, millimetersPerHour) * 0.24f;
            }
            else if (millimetersPerHour <= 5f)
            {
                color = LerpHueSaturationValue(new Color(0.05f, 0.22f, 1f), Color.green, Mathf.InverseLerp(1f, 5f, millimetersPerHour));
                alpha = Mathf.Lerp(0.24f, 0.36f, Mathf.InverseLerp(1f, 5f, millimetersPerHour));
            }
            else if (millimetersPerHour <= 10f)
            {
                color = LerpHueSaturationValue(Color.green, Color.yellow, Mathf.InverseLerp(5f, 10f, millimetersPerHour));
                alpha = Mathf.Lerp(0.36f, 0.44f, Mathf.InverseLerp(5f, 10f, millimetersPerHour));
            }
            else if (millimetersPerHour <= 20f)
            {
                color = LerpHueSaturationValue(Color.yellow, new Color(1f, 0.48f, 0f), Mathf.InverseLerp(10f, 20f, millimetersPerHour));
                alpha = Mathf.Lerp(0.44f, 0.54f, Mathf.InverseLerp(10f, 20f, millimetersPerHour));
            }
            else if (millimetersPerHour <= 50f)
            {
                color = LerpHueSaturationValue(new Color(1f, 0.48f, 0f), Color.red, Mathf.InverseLerp(20f, 50f, millimetersPerHour));
                alpha = Mathf.Lerp(0.54f, 0.68f, Mathf.InverseLerp(20f, 50f, millimetersPerHour));
            }
            else
            {
                color = LerpHueSaturationValue(Color.red, Color.magenta, Mathf.InverseLerp(50f, 100f, millimetersPerHour));
                alpha = Mathf.Lerp(0.68f, 0.82f, Mathf.InverseLerp(50f, 100f, millimetersPerHour));
            }

            color.a = alpha;
            return color;
        }

        private static bool IsSeaIce(Tile tile)
        {
            return tile != null
                && tile.PrimaryBiome != null
                && tile.PrimaryBiome.defName == "SeaIce";
        }
    }
}
