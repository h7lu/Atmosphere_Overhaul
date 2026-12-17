using UnityEngine;
using Verse;
using AtmosphereOverhaul.Simulation.Patches;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed class WindStreamlineRenderer
    {
        private const float MinimumVisibleUvSpan = 0.02f;
        private const string StreamlineTexturePath = "UI/Misc/flow_streamline";
        private const float AnimationStepSeconds = 2f / 60f;
        private const float MaximumAnimationCatchUpSeconds = 0.2f;
        private const int MinimumParticleCount = 300;
        private const int MaximumParticleCount = 1200;
        private const float BaseOpacity = 0.3f;
        private const float MinimumSpawnSpeed = 0.01f;
        private const float MinimumDrawSpeed = 0.005f;
        private const float ParticleSpeedScale = 2f;
        private const float VisibleAreaPerParticle = 4f;
        private const float ViewPadding = 1f;

        private const float SegmentWidthPixels = 4f;
        private const float MaximumSegmentLengthPixels = 64f;

        private const float ReferenceCellPixels = 22f;
        private const float ZoomFollow = 0.8f;
        private const float MinimumZoomScale = 0.3f, MaximumZoomScale = 1.5f;

        private const float SpawnStrengthReference = 2f;
        private const int SpawnBlockCells = 4;
        private const float SpawnBlockBase = 2f;
        private const int SpawnAttempts = 16;
        private const int IdleSpawnAttempts = 2;

        private readonly int width;
        private readonly int height;
        private readonly WindParticle[] particles;
        private Mesh lineMesh;
        private Material material;
        private Texture2D streamlineTexture;
        private Vector4 streamlineUvBounds = new Vector4(0f, 0f, 1f, 1f);

        private float streamlineWidthPerLength = 1f;
        private float lastRealtime = -1f;
        private float animationAccumulator;
        public TemporalPatchSnapshot PatchSnapshot { get; set; }
        private int[] blockCounts;
        private int blocksX, blocksZ;
                public float[] PressureSnapshot { get; set; }
        public float PressureToPascals { get; set; }

        public WindStreamlineRenderer(int width, int height)
        {
            this.width = width;
            this.height = height;
            particles = new WindParticle[MaximumParticleCount];
        }

        public void Draw(float[] velocityX, float[] velocityZ, float[] obstacleMask, CellRect viewRect)
        {
            EnsureResources();

            CellRect clampedViewRect = ClampViewRect(viewRect);
            if (clampedViewRect.Width <= 0 || clampedViewRect.Height <= 0)
            {
                return;
            }

            int activeParticleCount = TargetParticleCountFor(clampedViewRect);
            float stepDeltaTime = UpdateAnimationClock();

            if (stepDeltaTime > 0f)
            {
                StepParticles(velocityX, velocityZ, obstacleMask, clampedViewRect, activeParticleCount, stepDeltaTime);
            }

            DrawParticles(velocityX, velocityZ, obstacleMask, clampedViewRect, activeParticleCount);
        }

        private float UpdateAnimationClock()
        {
            float realtime = Time.realtimeSinceStartup;
            if (lastRealtime < 0f)
            {
                lastRealtime = realtime;
                animationAccumulator = AnimationStepSeconds;
                return AnimationStepSeconds;
            }

            float frameDeltaTime = Mathf.Clamp(realtime - lastRealtime, 0f, MaximumAnimationCatchUpSeconds);
            lastRealtime = realtime;
            animationAccumulator = Mathf.Min(animationAccumulator + frameDeltaTime, MaximumAnimationCatchUpSeconds);
            if (animationAccumulator < AnimationStepSeconds)
            {
                return 0f;
            }

            int steps = Mathf.FloorToInt(animationAccumulator / AnimationStepSeconds);
            animationAccumulator -= steps * AnimationStepSeconds;
            return steps * AnimationStepSeconds;
        }

        private void StepParticles(float[] velocityX, float[] velocityZ, float[] obstacleMask, CellRect viewRect, int activeParticleCount, float deltaTime)
        {
            CountParticlesPerBlock(activeParticleCount);
            for (int i = 0; i < activeParticleCount; i++)
            {
                if (!particles[i].Active)
                {
                    RespawnParticle(ref particles[i], velocityX, velocityZ, obstacleMask, viewRect, randomizeAge: true, attempts: IdleSpawnAttempts);
                }

                particles[i].Age += deltaTime;
                if (particles[i].Age >= particles[i].MaxAge)
                {
                    RespawnParticle(ref particles[i], velocityX, velocityZ, obstacleMask, viewRect, randomizeAge: false);
                }

                if (!particles[i].Active)
                {
                    continue;
                }

                float sampledVelocityX;
                float sampledVelocityZ;
                if (!TrySampleVelocity(particles[i].X, particles[i].Z, velocityX, velocityZ, obstacleMask, out sampledVelocityX, out sampledVelocityZ))
                {
                    RespawnParticle(ref particles[i], velocityX, velocityZ, obstacleMask, viewRect, randomizeAge: false);
                    continue;
                }

                float speed = Mathf.Sqrt(sampledVelocityX * sampledVelocityX + sampledVelocityZ * sampledVelocityZ);
                if (speed < MinimumDrawSpeed)
                {
                    RespawnParticle(ref particles[i], velocityX, velocityZ, obstacleMask, viewRect, randomizeAge: false);
                    continue;
                }

                particles[i].PreviousX = particles[i].X;
                particles[i].PreviousZ = particles[i].Z;
                particles[i].X += sampledVelocityX * deltaTime * ParticleSpeedScale;
                particles[i].Z += sampledVelocityZ * deltaTime * ParticleSpeedScale;

                if (!IsInsideView(particles[i].X, particles[i].Z, viewRect) ||
                    !InDrawableBounds(particles[i].X, particles[i].Z) ||
                    SampleMaskNearest(particles[i].X, particles[i].Z, obstacleMask) <= 0.5f)
                {
                    RespawnParticle(ref particles[i], velocityX, velocityZ, obstacleMask, viewRect, randomizeAge: false);
                }
            }
        }

        private void DrawParticles(float[] velocityX, float[] velocityZ, float[] obstacleMask, CellRect viewRect, int activeParticleCount)
        {
            for (int i = 0; i < activeParticleCount; i++)
            {
                if (!particles[i].Active ||
                    !IsInsideView(particles[i].X, particles[i].Z, viewRect) ||
                    SampleMaskNearest(particles[i].X, particles[i].Z, obstacleMask) <= 0.5f)
                {
                    continue;
                }

                float sampledVelocityX;
                float sampledVelocityZ;
                if (!TrySampleVelocity(particles[i].X, particles[i].Z, velocityX, velocityZ, obstacleMask, out sampledVelocityX, out sampledVelocityZ))
                {
                    continue;
                }

                float speed = Mathf.Sqrt(sampledVelocityX * sampledVelocityX + sampledVelocityZ * sampledVelocityZ);
                if (speed < MinimumDrawSpeed)
                {
                    continue;
                }

                DrawParticle(particles[i], sampledVelocityX, sampledVelocityZ, speed);
            }

            for (int i = activeParticleCount; i < particles.Length; i++)
            {
                particles[i].Active = false;
            }
        }

        private void DrawParticle(WindParticle particle, float velocityX, float velocityZ, float speed)
        {
            float deltaX = particle.X - particle.PreviousX;
            float deltaZ = particle.Z - particle.PreviousZ;
            if (Mathf.Abs(deltaX) < 0.0001f && Mathf.Abs(deltaZ) < 0.0001f)
            {
                deltaX = velocityX * 0.12f;
                deltaZ = velocityZ * 0.12f;
            }

            float cellPixels = Mathf.Max(Find.CameraDriver.CellSizePixels, 1f);
            float zoomScale = Mathf.Clamp(Mathf.Pow(cellPixels / ReferenceCellPixels, ZoomFollow), MinimumZoomScale, MaximumZoomScale);
            float worldUnitsPerPixel = zoomScale / cellPixels;
            float segmentWidth = SegmentWidthPixels * worldUnitsPerPixel;
            float maximumSegmentLength = MaximumSegmentLengthPixels * worldUnitsPerPixel;
            float segmentLength = Mathf.Clamp(Mathf.Sqrt(deltaX * deltaX + deltaZ * deltaZ) + speed * (1.5f * worldUnitsPerPixel),
                0.0001f, maximumSegmentLength);
            float centerX = (particle.X + particle.PreviousX) * 0.5f;
            float centerZ = (particle.Z + particle.PreviousZ) * 0.5f;
            Vector3 position = new Vector3(centerX, AltitudeLayer.MetaOverlays.AltitudeFor(), centerZ);
            Quaternion rotation = Quaternion.LookRotation(new Vector3(deltaX, 0f, deltaZ), Vector3.up);
            Vector3 scale = new Vector3(segmentWidth, 1f, segmentLength);
            Graphics.DrawMesh(lineMesh, Matrix4x4.TRS(position, rotation, scale), material, 0);
        }

        private void EnsureResources()
        {
            if (streamlineTexture == null)
            {
                streamlineTexture = ContentFinder<Texture2D>.Get(StreamlineTexturePath, true);
                if (streamlineTexture != null)
                {
                    streamlineTexture.wrapMode = TextureWrapMode.Clamp;
                    streamlineUvBounds = ComputeVisibleUvBounds(streamlineTexture);
                    float visibleU = (streamlineUvBounds.z - streamlineUvBounds.x) * streamlineTexture.width;
                    float visibleV = (streamlineUvBounds.w - streamlineUvBounds.y) * streamlineTexture.height;
                    if (visibleU > 0.5f && visibleV > 0.5f) streamlineWidthPerLength = Mathf.Clamp(visibleV / visibleU, 0.05f, 2f);
                }
            }

            if (lineMesh == null)
            {
                lineMesh = new Mesh
                {
                    name = "AtmosphereOverhaulWindParticle"
                };
                lineMesh.vertices = new[]
                {
                    new Vector3(-0.5f, 0f, -0.5f),
                    new Vector3(-0.5f, 0f, 0.5f),
                    new Vector3(0.5f, 0f, 0.5f),
                    new Vector3(0.5f, 0f, -0.5f)
                };
                lineMesh.uv = new[]
                {
                    new Vector2(streamlineUvBounds.x, streamlineUvBounds.w),
                    new Vector2(streamlineUvBounds.z, streamlineUvBounds.w),
                    new Vector2(streamlineUvBounds.z, streamlineUvBounds.y),
                    new Vector2(streamlineUvBounds.x, streamlineUvBounds.y)
                };
                lineMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                lineMesh.RecalculateBounds();
            }

            if (material == null)
            {
                Color materialColor = new Color(1f, 1f, 1f, BaseOpacity);
                material = new Material(ShaderDatabase.Transparent)
                {
                    color = materialColor,
                    mainTexture = streamlineTexture
                };
                material.renderQueue = 3620;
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

        private bool TrySampleVelocity(float x, float z, float[] velocityX, float[] velocityZ, float[] obstacleMask, out float sampledVelocityX, out float sampledVelocityZ)
        {
            sampledVelocityX = 0f;
            sampledVelocityZ = 0f;

            if (!InDrawableBounds(x, z) || SampleMaskNearest(x, z, obstacleMask) <= 0.5f)
            {
                return false;
            }

            int x0 = (int)x;
            int z0 = (int)z;
            int x1 = x0 + 1;
            int z1 = z0 + 1;
            float s1 = x - x0;
            float s0 = 1f - s1;
            float t1 = z - z0;
            float t0 = 1f - t1;

            sampledVelocityX =
                s0 * (t0 * VelocityAt(Index(x0, z0), velocityX, true) + t1 * VelocityAt(Index(x0, z1), velocityX, true)) +
                s1 * (t0 * VelocityAt(Index(x1, z0), velocityX, true) + t1 * VelocityAt(Index(x1, z1), velocityX, true));

            sampledVelocityZ =
                s0 * (t0 * VelocityAt(Index(x0, z0), velocityZ, false) + t1 * VelocityAt(Index(x0, z1), velocityZ, false)) +
                s1 * (t0 * VelocityAt(Index(x1, z0), velocityZ, false) + t1 * VelocityAt(Index(x1, z1), velocityZ, false));

            return true;
        }

        private float VelocityAt(int mapIndex, float[] coarse, bool east)
        {
            float value = coarse[mapIndex];
            TemporalPatchSnapshot patch = PatchSnapshot;
            if (patch == null || patch.Topology == null) return value;
            int slot;
            if (!patch.Topology.TryGetSlot(mapIndex, out slot)) return value;
            float weight = patch.Topology.CoreWeight[mapIndex];
            if (weight <= 0f) return value;
            float fine = east ? patch.VelocityX[slot] : patch.VelocityZ[slot];
            return Mathf.Lerp(value, fine, weight);
        }

        private void RespawnParticle(ref WindParticle particle, float[] velocityX, float[] velocityZ, float[] obstacleMask, CellRect viewRect, bool randomizeAge, int attempts = SpawnAttempts)
        {
            float minX = Mathf.Max(1f, viewRect.minX + ViewPadding);
            float maxX = Mathf.Min(width - 2f, viewRect.maxX - ViewPadding + 1f);
            float minZ = Mathf.Max(1f, viewRect.minZ + ViewPadding);
            float maxZ = Mathf.Min(height - 2f, viewRect.maxZ - ViewPadding + 1f);

            if (minX >= maxX || minZ >= maxZ)
            {
                particle.Active = false;
                particle.Age = 0f;
                particle.MaxAge = 0f;
                return;
            }

            if (particle.Active) Uncount(particle.X, particle.Z);
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                float x = UnityEngine.Random.Range(minX, maxX);
                float z = UnityEngine.Random.Range(minZ, maxZ);
                if (SampleMaskNearest(x, z, obstacleMask) <= 0.5f)
                {
                    continue;
                }

                float sampledVelocityX;
                float sampledVelocityZ;
                if (!TrySampleVelocity(x, z, velocityX, velocityZ, obstacleMask, out sampledVelocityX, out sampledVelocityZ))
                {
                    continue;
                }

                float speedSq = (sampledVelocityX * sampledVelocityX) + (sampledVelocityZ * sampledVelocityZ);
                if (speedSq < MinimumSpawnSpeed * MinimumSpawnSpeed)
                {
                    continue;
                }

                float strength = SpawnStrength(x, z, Mathf.Sqrt(speedSq));
                if (BlockFull(x, z, strength)) continue;
                if (UnityEngine.Random.value >= Mathf.Clamp01(strength / SpawnStrengthReference)) continue;
                Place(ref particle, x, z, sampledVelocityX, sampledVelocityZ, randomizeAge);
                Count(x, z);
                return;
            }

            particle.Active = false;
            particle.Age = 0f;
            particle.MaxAge = 0f;
        }

        private float SpawnStrength(float x, float z, float speed)
        {
            float ratio = 1f;
            float[] pressure = PressureSnapshot;
            if (pressure != null && PressureToPascals > 0f)
            {
                int cellX = Mathf.Clamp(Mathf.RoundToInt(x), 0, width - 1);
                int cellZ = Mathf.Clamp(Mathf.RoundToInt(z), 0, height - 1);
                int i = Index(cellX, cellZ);
                if ((uint)i < (uint)pressure.Length)
                    ratio = Mathf.Max(0f, AtmosphereColorUtility.StandardPressurePascals + pressure[i] * PressureToPascals)
                        / AtmosphereColorUtility.StandardPressurePascals;
            }
            return ratio * speed;
        }

        private void CountParticlesPerBlock(int activeParticleCount)
        {
            blocksX = (width + SpawnBlockCells - 1) / SpawnBlockCells;
            blocksZ = (height + SpawnBlockCells - 1) / SpawnBlockCells;
            if (blockCounts == null || blockCounts.Length != blocksX * blocksZ) blockCounts = new int[blocksX * blocksZ];
            else System.Array.Clear(blockCounts, 0, blockCounts.Length);
            for (int i = 0; i < activeParticleCount; i++)
                if (particles[i].Active) Count(particles[i].X, particles[i].Z);
        }

        private int BlockOf(float x, float z)
        {
            if (blockCounts == null) return -1;
            int bx = Mathf.Clamp((int)x / SpawnBlockCells, 0, blocksX - 1);
            int bz = Mathf.Clamp((int)z / SpawnBlockCells, 0, blocksZ - 1);
            return bz * blocksX + bx;
        }

        private bool BlockFull(float x, float z, float strength)
        {
            int b = BlockOf(x, z);
            if (b < 0) return false;
            float cap = Mathf.Max(1f, SpawnBlockBase * Mathf.Sqrt(Mathf.Max(0f, strength) / SpawnStrengthReference));
            return blockCounts[b] >= (int)cap;
        }

        private void Count(float x, float z) { int b = BlockOf(x, z); if (b >= 0) blockCounts[b]++; }

        private void Uncount(float x, float z) { int b = BlockOf(x, z); if (b >= 0 && blockCounts[b] > 0) blockCounts[b]--; }

        private static void Place(ref WindParticle particle, float x, float z, float sampledVelocityX, float sampledVelocityZ, bool randomizeAge)
        {
            particle.Active = true;
            particle.X = x;
            particle.Z = z;
            particle.PreviousX = x - sampledVelocityX * 0.15f;
            particle.PreviousZ = z - sampledVelocityZ * 0.15f;
            particle.Age = randomizeAge ? UnityEngine.Random.Range(0f, 2.8f) : 0f;
            particle.MaxAge = UnityEngine.Random.Range(1.8f, 3.2f);
            if (particle.Age > particle.MaxAge)
            {
                particle.Age = particle.MaxAge * 0.5f;
            }
        }

                public FogGrid Fog;

        private float SampleMaskNearest(float x, float z, float[] obstacleMask)
        {
            int cellX = Mathf.Clamp(Mathf.RoundToInt(x), 0, width - 1);
            int cellZ = Mathf.Clamp(Mathf.RoundToInt(z), 0, height - 1);
            int index = Index(cellX, cellZ);
            if (Fog != null && Fog.IsFogged(index)) return 0f;
            return obstacleMask[index];
        }

        private bool InDrawableBounds(float x, float z)
        {
            return x >= 1f && x <= width - 2f && z >= 1f && z <= height - 2f;
        }

        private static bool IsInsideView(float x, float z, CellRect viewRect)
        {
            return x >= viewRect.minX && x <= viewRect.maxX + 1f && z >= viewRect.minZ && z <= viewRect.maxZ + 1f;
        }

        private static int TargetParticleCountFor(CellRect viewRect)
        {
            float visibleArea = viewRect.Width * viewRect.Height;
            int targetCount = Mathf.RoundToInt(visibleArea / VisibleAreaPerParticle);
            return Mathf.Clamp(targetCount, MinimumParticleCount, MaximumParticleCount);
        }

        private CellRect ClampViewRect(CellRect viewRect)
        {
            int minX = Mathf.Clamp(viewRect.minX, 0, width - 1);
            int minZ = Mathf.Clamp(viewRect.minZ, 0, height - 1);
            int maxX = Mathf.Clamp(viewRect.maxX, 0, width - 1);
            int maxZ = Mathf.Clamp(viewRect.maxZ, 0, height - 1);
            return new CellRect(minX, minZ, maxX - minX + 1, maxZ - minZ + 1);
        }

        private int Index(int x, int z)
        {
            return z * width + x;
        }
    }
}
