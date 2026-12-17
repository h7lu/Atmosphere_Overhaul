using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld.Planet;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed class WorldWindStreamlineRenderer
    {
        private const float MinimumVisibleUvSpan = 0.02f;
        private const string StreamlineTexturePath = "UI/Misc/flow_streamline";
        private const int MinimumSegmentCount = 1200;
        private const int MaximumSegmentCount = 1500;
        private const float BaseOpacity = 0.58f;
        private const float MinimumDrawSpeed = 0.01f;
        private const float AnimationSpeedScale = 2f;
        private const float CameraRefreshIntervalSeconds = 0.75f;
        private const int InstanceBatchSize = 1023;
        private const float ViewportMargin = 0.08f;
        private const float LengthScale = 1f;
        private const int MaxRaycastAttemptsPerRefresh = 2700;
        private const float BaseViewportLength = 0.045f;
        private const float BaseViewportWidth = 0.003f;

        private const float SizeBoost = 0.75f, ZoomInExtra = 1.5f;
        private const int BaselinePathSegmentCount = 8;
        private const int PathPointCount = BaselinePathSegmentCount * 6 + 1;

        private Mesh lineMesh;
        private Material material;
        private Texture2D streamlineTexture;
        private Vector4 streamlineUvBounds = new Vector4(0f, 0f, 1f, 1f);
        private readonly CachedStreamline[] cachedSegments = new CachedStreamline[MaximumSegmentCount];
        private readonly Vector3[] cachedPathPoints = new Vector3[MaximumSegmentCount * PathPointCount];
        private readonly float[] cachedPathSpeeds = new float[MaximumSegmentCount * PathPointCount];
        private readonly float[] particlePhases = new float[MaximumSegmentCount];
        private readonly bool[] particlePhaseInitialized = new bool[MaximumSegmentCount];
        private readonly Matrix4x4[] instanceMatrices = new Matrix4x4[InstanceBatchSize];
        private int cachedSegmentCount;
        private PlanetLayer cachedLayer;
        private AtmosphereWorldOverlayMode cachedMode;
        private float cachedRadiusFactor;
        private float lastAnimationRealtime = -1f;
        private float nextCameraRefreshRealtime;
        private GlobalAtmosphereFrame cachedWeatherFrame;
        private int cachedWeatherFrameTick = int.MinValue;
        private int cachedSelectedLayer = -1;
        private Vector3 cachedCameraPosition;
        private Quaternion cachedCameraRotation;

        private struct CachedStreamline
        {
            public int ParticleIndex;
            public int PointOffset;
            public int PointCount;
        }

        public void Draw(PlanetLayer layer, AtmosphereWorldOverlayMode mode, float radiusFactor)
        {
            if (layer == null || layer.TilesCount <= 0 || Find.WorldCameraDriver == null || Find.WorldCamera == null)
            {
                return;
            }

            EnsureResources();
            if (material == null)
            {
                return;
            }

            float realtime = Time.realtimeSinceStartup;
            material.color = ColorForMode(mode);
            material.mainTextureOffset = Vector2.zero;

            if (NeedsCacheRefresh(layer, mode, radiusFactor, realtime))
            {
                RefreshCache(layer, mode, radiusFactor, realtime);
            }

            float animationDelta = lastAnimationRealtime < 0f ? 0f : Mathf.Clamp(realtime - lastAnimationRealtime, 0f, 0.2f);
            lastAnimationRealtime = realtime;
            DrawCachedSegments(mode, animationDelta, Find.WorldCamera);
        }

        private bool NeedsCacheRefresh(PlanetLayer layer, AtmosphereWorldOverlayMode mode, float radiusFactor, float realtime)
        {
            GlobalAtmosphereFrame weatherFrame = GlobalAtmosphereWorldComponent.Current?.Reader?.DisplayFrame;
            bool stateChanged = cachedSegmentCount == 0
                || cachedLayer != layer
                || cachedMode != mode
                || Mathf.Abs(cachedRadiusFactor - radiusFactor) > 0.0001f
                || cachedWeatherFrame != weatherFrame
                || cachedWeatherFrameTick != (weatherFrame?.FrameTick ?? int.MinValue)
                || cachedSelectedLayer != AtmosphereOverlaySettings.SelectedLayer;
            if (stateChanged) return true;
            if (realtime < nextCameraRefreshRealtime) return false;
            Camera camera = Find.WorldCamera;
            return (cachedCameraPosition - Find.WorldCameraDriver.CameraPosition).sqrMagnitude > 0.01f
                || Quaternion.Angle(cachedCameraRotation, camera.transform.rotation) > 0.5f;
        }

        private void RefreshCache(PlanetLayer layer, AtmosphereWorldOverlayMode mode, float radiusFactor, float realtime)
        {
            cachedLayer = layer;
            cachedMode = mode;
            cachedRadiusFactor = radiusFactor;
            cachedWeatherFrame = GlobalAtmosphereWorldComponent.Current?.Reader?.DisplayFrame;
            cachedWeatherFrameTick = cachedWeatherFrame?.FrameTick ?? int.MinValue;
            cachedSelectedLayer = AtmosphereOverlaySettings.SelectedLayer;
            cachedCameraPosition = Find.WorldCameraDriver.CameraPosition;
            cachedCameraRotation = Find.WorldCamera.transform.rotation;
            nextCameraRefreshRealtime = realtime + CameraRefreshIntervalSeconds;
            cachedSegmentCount = 0;

            int targetRenderedSegmentCount = TargetSegmentCount();
            int animatedSalt = 0;
            float radius = layer.Radius * radiusFactor;
            Vector3 cameraPosition = Find.WorldCameraDriver.CameraPosition;
            Camera worldCamera = Find.WorldCamera;
            WorldTerrainColliderManager.EnsureRaycastCollidersUpdated();

            int maxAttempts = Mathf.Min(MaxRaycastAttemptsPerRefresh, Mathf.Min(layer.TilesCount, targetRenderedSegmentCount * 3));
            for (int i = 0; i < maxAttempts && cachedSegmentCount < targetRenderedSegmentCount; i++)
            {
                if (TryBuildViewportSegment(layer, mode, i, animatedSalt, radius, cameraPosition, worldCamera, out cachedSegments[cachedSegmentCount]))
                {
                    cachedSegmentCount++;
                }
            }
        }

        private bool TryBuildViewportSegment(
            PlanetLayer layer,
            AtmosphereWorldOverlayMode mode,
            int index,
            int salt,
            float radius,
            Vector3 cameraPosition,
            Camera worldCamera,
            out CachedStreamline segment)
        {
            segment = default(CachedStreamline);
            Vector2 viewportPoint = DistributedViewportPoint(index, salt);
            Ray ray = worldCamera.ViewportPointToRay(new Vector3(viewportPoint.x, viewportPoint.y, 0f));
            RaycastHit hitInfo;
            if (!Physics.Raycast(ray, out hitInfo, 1500f, WorldCameraManager.WorldLayerMask))
            {
                return false;
            }

            PlanetTile tile = Find.World.renderer.GetTileFromRayHit(hitInfo);
            if (!tile.Valid || tile.Layer != layer || (uint)tile.tileId >= (uint)layer.TilesCount)
            {
                return false;
            }

            Vector3 normal = (hitInfo.point - layer.Origin).normalized;
            Vector3 center = layer.Origin + normal * radius;
            Vector3 flow;
            float speed;
            if (!TrySampleFlow(layer, mode, tile.tileId, out flow, out speed) || speed < MinimumDrawSpeedForMode(mode))
            {
                return false;
            }

            if (Vector3.Dot(normal, cameraPosition - center) <= 0f)
            {
                return false;
            }

            segment.ParticleIndex = cachedSegmentCount;
            segment.PointOffset = cachedSegmentCount * PathPointCount;
            segment.PointCount = BuildPath(layer, mode, tile.tileId, radius, segment.PointOffset);
            return segment.PointCount >= 2;
        }

        private int BuildPath(PlanetLayer layer, AtmosphereWorldOverlayMode mode, int startTileId, float radius, int offset)
        {
            int tileId = startTileId;
            Vector3 normal = layer.GetTileCenter(tileId).normalized;
            float angularStep = Mathf.Clamp(layer.AverageTileSize / Mathf.Max(layer.Radius, 0.01f), 0.001f, 0.25f);
            int count = 0;
            for (; count < PathPointCount; count++)
            {
                Vector3 flow;
                float speed;
                if (!TrySampleFlow(layer, mode, tileId, out flow, out speed) || speed < MinimumDrawSpeedForMode(mode))
                {
                    break;
                }

                cachedPathPoints[offset + count] = layer.Origin + normal * radius;
                cachedPathSpeeds[offset + count] = speed;

                Vector3 direction = flow - Vector3.Dot(flow, normal) * normal;
                if (direction.sqrMagnitude < 1e-8f) break;
                direction.Normalize();

                normal = (normal * Mathf.Cos(angularStep) + direction * Mathf.Sin(angularStep)).normalized;
                tileId = FindNearestTile(layer, tileId, normal);
            }
            return count;
        }

        private static int FindNearestTile(PlanetLayer layer, int startTileId, Vector3 normal)
        {
            int tileId = startTileId;
            for (int pass = 0; pass < 4; pass++)
            {
                int bestTileId = tileId;
                float bestDot = Vector3.Dot(layer.GetTileCenter(tileId).normalized, normal);
                int neighborCount = layer.GetTileNeighborCount(tileId);
                for (int i = 0; i < neighborCount; i++)
                {
                    PlanetTile neighbor = layer.GetTileNeighbor(tileId, i);
                    if (!neighbor.Valid || (uint)neighbor.tileId >= (uint)layer.TilesCount) continue;
                    float candidateDot = Vector3.Dot(layer.GetTileCenter(neighbor).normalized, normal);
                    if (candidateDot > bestDot)
                    {
                        bestDot = candidateDot;
                        bestTileId = neighbor.tileId;
                    }
                }
                if (bestTileId == tileId) break;
                tileId = bestTileId;
            }
            return tileId;
        }

        private void DrawCachedSegments(AtmosphereWorldOverlayMode mode, float deltaTime, Camera worldCamera)
        {
            int batchCount = 0;
            for (int i = 0; i < cachedSegmentCount; i++)
            {
                Matrix4x4 matrix;
                if (!TryBuildDrawMatrix(cachedSegments[i], mode, deltaTime, worldCamera, out matrix)) continue;
                instanceMatrices[batchCount++] = matrix;
                if (batchCount == InstanceBatchSize)
                {
                    DrawInstanceBatch(batchCount, worldCamera);
                    batchCount = 0;
                }
            }
            if (batchCount > 0) DrawInstanceBatch(batchCount, worldCamera);
        }

        private void DrawInstanceBatch(int count, Camera worldCamera)
        {
            Graphics.DrawMeshInstanced(lineMesh, 0, material, instanceMatrices, count, null,
                ShadowCastingMode.Off, false, WorldCameraManager.WorldLayer, worldCamera);
        }

        private bool TryBuildDrawMatrix(CachedStreamline segment, AtmosphereWorldOverlayMode mode, float deltaTime,
            Camera worldCamera, out Matrix4x4 matrix)
        {
            matrix = Matrix4x4.identity;
            int particleIndex = segment.ParticleIndex;
            if (!particlePhaseInitialized[particleIndex])
            {
                particlePhases[particleIndex] = Hash01(particleIndex ^ 0x5f3759df);
                particlePhaseInitialized[particleIndex] = true;
            }
            float phase = particlePhases[particleIndex];
            float localSpeed = SamplePathSpeed(segment, phase);
            phase += deltaTime * FlowTravelSpeedForMode(mode) * TravelScaleForSpeed(mode, localSpeed)
                * BaselinePathSegmentCount / (segment.PointCount - 1f);
            phase -= Mathf.Floor(phase);
            particlePhases[particleIndex] = phase;
            float pathPosition = phase * (segment.PointCount - 1);
            int pathIndex = Mathf.Min(segment.PointCount - 2, Mathf.FloorToInt(pathPosition));
            float pathT = pathPosition - pathIndex;
            int point = segment.PointOffset + pathIndex;
            Vector3 a = cachedPathPoints[point];
            Vector3 b = cachedPathPoints[point + 1];
            Vector3 relative = Vector3.Lerp(a - cachedLayer.Origin, b - cachedLayer.Origin, pathT);
            Vector3 normal = relative.normalized;
            Vector3 center = cachedLayer.Origin + normal * cachedLayer.Radius * cachedRadiusFactor;
            Vector3 direction = b - a;
            direction -= Vector3.Dot(direction, normal) * normal;
            if (direction.sqrMagnitude < 1e-8f) return false;
            direction.Normalize();
            Vector3 right = Vector3.Cross(normal, direction).normalized;
            if (right.sqrMagnitude < 1e-8f) return false;
            float speed = Mathf.Lerp(cachedPathSpeeds[point], cachedPathSpeeds[point + 1], pathT);

            float zoomScale = SizeBoost * Mathf.Lerp(ZoomInExtra, 1f, Find.WorldCameraDriver.AltitudePercent);
            float viewportWorldHeight = WorldUnitsPerViewportHeight(worldCamera, center) * zoomScale;
            float speedScale = LengthScaleForSpeed(mode, speed);
            float length = viewportWorldHeight * BaseViewportLength * LengthScale * speedScale;

            float width = viewportWorldHeight * BaseViewportWidth * 0.62f;
            Vector3 pos = center + normal * (width * 0.35f);
            if (!IsInViewport(worldCamera, pos))
            {
                return false;
            }

            matrix.SetColumn(0, new Vector4(right.x * width, right.y * width, right.z * width, 0f));
            matrix.SetColumn(1, new Vector4(direction.x * length, direction.y * length, direction.z * length, 0f));
            matrix.SetColumn(2, new Vector4(normal.x, normal.y, normal.z, 0f));
            matrix.SetColumn(3, new Vector4(pos.x, pos.y, pos.z, 1f));
            return true;
        }

        private float SamplePathSpeed(CachedStreamline segment, float phase)
        {
            float pathPosition = phase * (segment.PointCount - 1);
            int pathIndex = Mathf.Min(segment.PointCount - 2, Mathf.FloorToInt(pathPosition));
            float pathT = pathPosition - pathIndex;
            int point = segment.PointOffset + pathIndex;
            return Mathf.Lerp(cachedPathSpeeds[point], cachedPathSpeeds[point + 1], pathT);
        }

        private bool TrySampleFlow(PlanetLayer layer, AtmosphereWorldOverlayMode mode, int tileId, out Vector3 flow, out float speed)
        {
            flow = Vector3.zero;
            speed = 0f;
            if ((uint)tileId >= (uint)layer.TilesCount)
            {
                return false;
            }

            float east;
            float north;
            if (mode == AtmosphereWorldOverlayMode.Current)
            {
                GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
                if (component != null
                    && component.TryGetOceanCurrentDisplay(tileId, out east, out north, out _))
                {
                }
                else
                {
                    Tile tile = layer[tileId];
                    if (tile == null || !tile.WaterCovered || IsSeaIce(tile))
                    {
                        return false;
                    }

                    Vector2 longLat = layer.LongLatOf(layer.PlanetTileForID(tileId));
                    GlobalOceanCurrentSample current = GlobalStaticOceanCurrent.Sample(true, longLat.y * Mathf.Deg2Rad, longLat.x * Mathf.Deg2Rad);
                    east = current.EastMetersPerSecond;
                    north = current.NorthMetersPerSecond;
                }

                east *= 6f;
                north *= 6f;
            }
            else
            {
                GlobalAtmosphereFrame frame = GlobalAtmosphereWorldComponent.Current?.Reader?.DisplayFrame;
                if (frame != null && frame.HasLayerData && frame.IsValidTile(tileId))
                {
                    int i = AtmosphereOverlaySettings.SelectedLayer * frame.TileCount + tileId;
                    east = GlobalQuantization.DecodeWind(frame.LayerWindEast[i]);
                    north = GlobalQuantization.DecodeWind(frame.LayerWindNorth[i]);
                }
                else
                {
                    GlobalAtmosphereSample sample;
                    if (!TryGetGlobalSample(layer, tileId, out sample)) return false;
                    bool upper = AtmosphereOverlaySettings.SelectedLayer <= 3;
                    east = upper ? sample.UpperWindEast : sample.LowerWindEast;
                    north = upper ? sample.UpperWindNorth : sample.LowerWindNorth;
                }
            }

            speed = Mathf.Sqrt(east * east + north * north);
            if (speed <= 0f)
            {
                return false;
            }

            Vector3 normal = layer.GetTileCenter(tileId).normalized;
            Vector3 eastBasis;
            Vector3 northBasis;
            TangentBasis(normal, out eastBasis, out northBasis);
            flow = eastBasis * east + northBasis * north;
            return flow.sqrMagnitude > 1e-8f;
        }

        private static bool TryGetGlobalSample(PlanetLayer layer, int tileId, out GlobalAtmosphereSample sample)
        {
            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            if (component != null
                && component.Reader != null
                && component.Reader.TrySampleDisplayTile(tileId, out sample))
            {
                return true;
            }

            sample = default(GlobalAtmosphereSample);
            return false;
        }

        private static void TangentBasis(Vector3 normal, out Vector3 east, out Vector3 north)
        {
            float horiz = Mathf.Sqrt(normal.x * normal.x + normal.z * normal.z);
            if (horiz < 1e-6f)
            {
                east = Vector3.right;
                north = normal.y > 0f ? new Vector3(0f, 0f, -1f) : new Vector3(0f, 0f, 1f);
                return;
            }

            east = new Vector3(-normal.z, 0f, normal.x) / horiz;
            north = Vector3.Cross(east, normal).normalized;
        }

        private void EnsureResources()
        {
            if (streamlineTexture == null)
            {
                streamlineTexture = ContentFinder<Texture2D>.Get(StreamlineTexturePath, true);
                if (streamlineTexture != null)
                {
                    streamlineTexture.wrapMode = TextureWrapMode.Repeat;
                    streamlineUvBounds = ComputeVisibleUvBounds(streamlineTexture);
                }
            }

            if (lineMesh == null)
            {
                lineMesh = new Mesh
                {
                    name = "AtmosphereOverhaulWorldWindStreamlineQuad"
                };
                lineMesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(0.5f, 0.5f, 0f),
                    new Vector3(-0.5f, 0.5f, 0f)
                };
                lineMesh.uv = new[]
                {
                    new Vector2(streamlineUvBounds.x, streamlineUvBounds.w),
                    new Vector2(streamlineUvBounds.z, streamlineUvBounds.w),
                    new Vector2(streamlineUvBounds.z, streamlineUvBounds.y),
                    new Vector2(streamlineUvBounds.x, streamlineUvBounds.y)
                };
                lineMesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 2, 1, 0, 3, 2, 0 };
                lineMesh.RecalculateBounds();
            }

            if (material == null)
            {
                material = new Material(ShaderDatabase.Transparent)
                {
                    color = new Color(1f, 1f, 1f, BaseOpacity),
                    mainTexture = streamlineTexture
                };
                material.enableInstancing = true;
                material.renderQueue = 3900;
            }
        }

        private static Vector4 ComputeVisibleUvBounds(Texture2D texture)
        {
            if (texture == null)
            {
                return new Vector4(0f, 0f, 1f, 1f);
            }

            try
            {
                Color32[] pixels = texture.GetPixels32();
                int width = texture.width;
                int height = texture.height;
                int minX = width;
                int minY = height;
                int maxX = -1;
                int maxY = -1;

                for (int y = 0; y < height; y++)
                {
                    int rowOffset = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        if (pixels[rowOffset + x].a <= 8)
                        {
                            continue;
                        }

                        if (x < minX)
                        {
                            minX = x;
                        }

                        if (x > maxX)
                        {
                            maxX = x;
                        }

                        if (y < minY)
                        {
                            minY = y;
                        }

                        if (y > maxY)
                        {
                            maxY = y;
                        }
                    }
                }

                if (maxX < minX || maxY < minY)
                {
                    return new Vector4(0f, 0f, 1f, 1f);
                }

                float uMin = minX / (float)width;
                float uMax = (maxX + 1) / (float)width;
                float vMin = minY / (float)height;
                float vMax = (maxY + 1) / (float)height;

                if ((uMax - uMin) < MinimumVisibleUvSpan)
                {
                    float centerU = (uMin + uMax) * 0.5f;
                    uMin = Mathf.Clamp01(centerU - MinimumVisibleUvSpan * 0.5f);
                    uMax = Mathf.Clamp01(centerU + MinimumVisibleUvSpan * 0.5f);
                }

                if ((vMax - vMin) < MinimumVisibleUvSpan)
                {
                    float centerV = (vMin + vMax) * 0.5f;
                    vMin = Mathf.Clamp01(centerV - MinimumVisibleUvSpan * 0.5f);
                    vMax = Mathf.Clamp01(centerV + MinimumVisibleUvSpan * 0.5f);
                }

                return new Vector4(uMin, vMin, uMax, vMax);
            }
            catch
            {
                return new Vector4(0f, 0f, 1f, 1f);
            }
        }

        private static int TargetSegmentCount()
        {
            return MinimumSegmentCount;
        }

        private static bool IsInViewport(Camera camera, Vector3 worldPosition)
        {
            if (camera == null)
            {
                return false;
            }

            Vector3 viewport = camera.WorldToViewportPoint(worldPosition);
            return viewport.z > 0f
                && viewport.x >= -ViewportMargin
                && viewport.x <= 1f + ViewportMargin
                && viewport.y >= -ViewportMargin
                && viewport.y <= 1f + ViewportMargin;
        }

        private static Vector2 DistributedViewportPoint(int index, int salt)
        {
            float x = Hash01(index * 73856093 ^ salt * 19349663);
            float y = Hash01(index * 83492791 ^ salt * 297121507);
            return new Vector2(x, y);
        }

        private static float Hash01(int value)
        {
            unchecked
            {
                uint h = (uint)value * 747796405u + 2891336453u;
                h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u;
                h = (h >> 22) ^ h;
                return (h & 0x00FFFFFF) / 16777216f;
            }
        }

        private static float WorldUnitsPerViewportHeight(Camera camera, Vector3 worldPosition)
        {
            if (camera == null)
            {
                return 1f;
            }

            float distance = Vector3.Distance(camera.transform.position, worldPosition);
            if (camera.orthographic)
            {
                return camera.orthographicSize * 2f;
            }

            return 2f * distance * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        }

        private static Color ColorForMode(AtmosphereWorldOverlayMode mode)
        {
            if (mode == AtmosphereWorldOverlayMode.Current)
            {
                return new Color(0.25f, 0.95f, 1f, BaseOpacity);
            }

            if (mode == AtmosphereWorldOverlayMode.UpperStreamline)
            {
                return new Color(1f, 0.95f, 0.34f, BaseOpacity * 0.92f);
            }

            return new Color(1f, 1f, 1f, BaseOpacity);
        }

        private const float CurrentLengthFloor = 0.35f, CurrentTravelFloor = 0.3f, CurrentLengthFactor = 0.6f;

        private static float LengthScaleForSpeed(AtmosphereWorldOverlayMode mode, float speed)
        {
            float t = Mathf.Clamp01(speed / ReferenceSpeedForMode(mode));
            return mode == AtmosphereWorldOverlayMode.Current ? CurrentLengthFactor * Mathf.Max(CurrentLengthFloor, t) : t;
        }

        private static float TravelScaleForSpeed(AtmosphereWorldOverlayMode mode, float speed)
        {
            float t = Mathf.Clamp01(speed / ReferenceSpeedForMode(mode));
            return mode == AtmosphereWorldOverlayMode.Current ? Mathf.Max(CurrentTravelFloor, t) : speed / ReferenceSpeedForMode(mode);
        }

        private static float MinimumDrawSpeedForMode(AtmosphereWorldOverlayMode mode)
            => mode == AtmosphereWorldOverlayMode.Current ? 0.002f : MinimumDrawSpeed;

        private static float ReferenceSpeedForMode(AtmosphereWorldOverlayMode mode)
        {
            if (mode == AtmosphereWorldOverlayMode.Current) return 0.15f;
            return mode == AtmosphereWorldOverlayMode.UpperStreamline ? 45f : 30f;
        }

        private static float FlowTravelSpeedForMode(AtmosphereWorldOverlayMode mode)
        {
            return (mode == AtmosphereWorldOverlayMode.Current ? 0.35f : 0.62f) * AnimationSpeedScale;
        }

        private static bool IsSeaIce(Tile tile)
        {
            return tile != null
                && tile.PrimaryBiome != null
                && tile.PrimaryBiome.defName == "SeaIce";
        }
    }
}
