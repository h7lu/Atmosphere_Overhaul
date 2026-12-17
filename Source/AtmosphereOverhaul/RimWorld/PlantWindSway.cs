using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        internal sealed class PlantWindSway
    {
        public const int BlockShift = 3;
        private const int SectionSize = 17;
        private const float PhaseSmoothingTicks = 300f;
        private const float BlockSpeedSmoothingTicks = 120f;
        private const float VanillaPhasePerTick = 0.15f;
        private const float TwoPi = 6.2831853f;

        private static readonly float[] DirX = { 1f, 0.7071f, 0f, -0.7071f, -1f, -0.7071f, 0f, 0.7071f };
        private static readonly float[] DirZ = { 0f, 0.7071f, 1f, 0.7071f, 0f, -0.7071f, -1f, -0.7071f };

        public readonly float[] Amplitude = new float[4];
        public readonly float[] Lean = new float[4];
        public float LeanZShare;
        public float ReferenceSpeed = 8f;
        public float PhaseFloor = 0.25f;
        public float Level3Speed = 10f;

        public bool Enabled;
        public bool HasMean;
        public float MeanOutdoorSpeed;

        private int width, height, blocksX, blocksZ, sectionsX, sectionsZ;
        private byte[] target = new byte[0];
        private byte[] committed = new byte[0];
        private int[] lastChangeTick = new int[0];
        private float[] sumX = new float[0], sumZ = new float[0], sumSq = new float[0];
        private int[] cellCount = new int[0];
        private bool[] sectionQueued = new bool[0];
        private int[] queue = new int[0];
        private int queueHead, queueCount;
        private int lastUpdateTick = -1;
        private float lastStepRealtime;
        private bool wasEnabled;

        private int fineShift = 1, layoutFineShift = -1, fineX, fineZ;
        private float[] fineSumX = new float[0], fineSumZ = new float[0], fineSumSq = new float[0];
        private int[] fineCount = new int[0];

        private Texture2D windTexture, windTexturePrevious;
        private float[] smoothX = new float[0], smoothZ = new float[0], smoothRms = new float[0];
        private float extremeSpeed = 40f, leanExtreme = 0.36f, gustExtreme = 1f, responseTicks = 120f;
        private int updateInterval = 60;
        private Color32[] windPixels = new Color32[0];
        private float shaderLeanMax;
        private float shaderGustCells;
        private float shaderGustFrequency;
        private float amplitudeMax = 2f;

        private float[] blockSpeed = new float[0];
        private float[] swayPhase = new float[0], gustPhase = new float[0];
        private float[] swayRate = new float[0], gustRate = new float[0];
        private Texture2D phaseTexture;
        private Color32[] phasePixels = new Color32[0];
        private int phaseUploadFrame = -1;
        private float phaseStorm = 1.5f, shaderAlign, gustSpeed = 1f;

        public int SectionsDirtiedTotal { get; private set; }

        public void Tick(Map map, LocalAtmosphereEngine engine, LocalAtmosphereSettings s, int tick)
        {
            Enabled = s.PlantSwayEnabled > 0f && AtmosphereOverhaulSettings.PlantSwayOn && engine != null;
            PlantShaderManager.SetWanted(Enabled && s.PlantSwayShaderEnabled > 0f);
            if (!Enabled)
            {
                if (wasEnabled && map.mapDrawer != null) map.mapDrawer.WholeMapChanged(MapMeshFlagDefOf.Things);
                wasEnabled = false;
                HasMean = false;
                return;
            }
            wasEnabled = true;
            CacheSettings(s);

            int interval = Mathf.Max(1, s.PlantSwayUpdateIntervalTicks);
            updateInterval = interval;
            bool publishNow = PlantShaderManager.Active && map == Find.CurrentMap && PlantShaderManager.PublishedOwner != this;
            if (lastUpdateTick < 0 || tick - lastUpdateTick >= interval || publishNow)
            {
                int elapsed = lastUpdateTick < 0 ? interval : Mathf.Max(1, tick - lastUpdateTick);
                lastUpdateTick = tick;
                Recompute(engine, s, tick, elapsed);
                if (PlantShaderManager.Active && map == Find.CurrentMap) PublishWindTexture(publishNow);
            }
            if (PlantShaderManager.Active && map == Find.CurrentMap)
            {
                AdvancePhases();
                Shader.SetGlobalFloat(PlantShaderManager.WindLerpId, Mathf.Clamp01((tick - lastUpdateTick) / (float)updateInterval));
            }

            float now = Time.realtimeSinceStartup;
            if (queueCount > 0 && now - lastStepRealtime >= Mathf.Max(0.01f, s.PlantSwayDirtyStepSeconds))
            {
                lastStepRealtime = now;
                DirtyStep(map, Mathf.Max(1, s.PlantSwaySectionsPerStep));
            }
        }

        private void CacheSettings(LocalAtmosphereSettings s)
        {
            Amplitude[0] = Mathf.Max(0f, s.PlantSwayAmplitudeCalm);
            Amplitude[1] = Mathf.Max(0f, s.PlantSwayAmplitudeBreeze);
            Amplitude[2] = Mathf.Max(0f, s.PlantSwayAmplitudeStrong);
            Amplitude[3] = Mathf.Max(0f, s.PlantSwayAmplitudeStorm);
            Lean[0] = 0f;
            Lean[1] = s.PlantSwayLeanBreeze;
            Lean[2] = s.PlantSwayLeanStrong;
            Lean[3] = s.PlantSwayLeanStorm;
            LeanZShare = s.PlantSwayLeanZShare;
            leanExtreme = Mathf.Max(s.PlantSwayLeanStorm, s.PlantSwayLeanExtreme);
            shaderLeanMax = Mathf.Max(0f, leanExtreme) * Mathf.Max(0f, s.PlantSwayShaderLeanScale);
            extremeSpeed = Mathf.Max(s.PlantSwayLevel3Speed + 0.1f, s.PlantSwayExtremeSpeed);
            gustExtreme = Mathf.Max(0f, s.PlantSwayShaderGustExtreme);
            responseTicks = Mathf.Max(0f, s.PlantSwayResponseTicks);
            shaderGustCells = Mathf.Max(0f, s.PlantSwayShaderGustCells);
            shaderGustFrequency = Mathf.Max(0f, s.PlantSwayShaderGustFrequency);
            amplitudeMax = Mathf.Max(1f, Mathf.Max(Mathf.Max(Amplitude[0], Amplitude[1]), Mathf.Max(Amplitude[2], Amplitude[3])));
            ReferenceSpeed = Mathf.Max(0.1f, s.PlantSwayReferenceSpeed);
            PhaseFloor = Mathf.Clamp(s.PlantSwayPhaseFloor, 0.04f, 1f);
            phaseStorm = Mathf.Clamp(s.PlantSwayPhaseStorm, PhaseFloor, 4f);
            shaderAlign = Mathf.Clamp01(s.PlantSwayShaderAlign);
            gustSpeed = Mathf.Max(0f, s.PlantSwayShaderGustSpeed);
            float cells = s.PlantSwayShaderWindCells;
            fineShift = cells <= 1.5f ? 0 : cells <= 3f ? 1 : cells <= 6f ? 2 : BlockShift;
        }

        private void EnsureLayout(LocalAtmosphereEngine engine)
        {
            if (engine.Width == width && engine.Height == height && target.Length > 0 && layoutFineShift == fineShift) return;
            layoutFineShift = fineShift;
            width = engine.Width;
            height = engine.Height;
            blocksX = (width + (1 << BlockShift) - 1) >> BlockShift;
            blocksZ = (height + (1 << BlockShift) - 1) >> BlockShift;
            int blocks = blocksX * blocksZ;
            target = new byte[blocks];
            committed = new byte[blocks];
            lastChangeTick = new int[blocks];
            for (int i = 0; i < blocks; i++) lastChangeTick[i] = int.MinValue / 2;
            sumX = new float[blocks];
            sumZ = new float[blocks];
            sumSq = new float[blocks];
            cellCount = new int[blocks];
            sectionsX = (width + SectionSize - 1) / SectionSize;
            sectionsZ = (height + SectionSize - 1) / SectionSize;
            sectionQueued = new bool[sectionsX * sectionsZ];
            queue = new int[sectionsX * sectionsZ];
            queueHead = 0;
            queueCount = 0;
            fineX = (width + (1 << fineShift) - 1) >> fineShift;
            fineZ = (height + (1 << fineShift) - 1) >> fineShift;
            int fine = fineX * fineZ;
            fineSumX = new float[fine];
            fineSumZ = new float[fine];
            fineSumSq = new float[fine];
            fineCount = new int[fine];
            windPixels = new Color32[fine];
            smoothX = new float[fine];
            smoothZ = new float[fine];
            smoothRms = new float[fine];
            for (int i = 0; i < fine; i++) smoothRms[i] = -1f;
            if (windTexture != null) Object.Destroy(windTexture);
            if (windTexturePrevious != null) Object.Destroy(windTexturePrevious);
            windTexture = null;
            windTexturePrevious = null;
            blockSpeed = new float[blocks];
            for (int i = 0; i < blocks; i++) blockSpeed[i] = -1f;
            swayPhase = new float[blocks];
            gustPhase = new float[blocks];
            swayRate = new float[blocks];
            gustRate = new float[blocks];
            phasePixels = new Color32[blocks];
            if (phaseTexture != null) Object.Destroy(phaseTexture);
            phaseTexture = null;
        }

        private void Recompute(LocalAtmosphereEngine engine, LocalAtmosphereSettings s, int tick, int elapsed)
        {
            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            float[] obstacle = engine.ObstacleMask;
            float[] roof = engine.RoofMask;
            if (vx == null || vz == null || obstacle == null || roof == null) return;
            EnsureLayout(engine);

            int blocks = blocksX * blocksZ;
            int fine = fineX * fineZ;
            System.Array.Clear(sumX, 0, blocks);
            System.Array.Clear(sumZ, 0, blocks);
            System.Array.Clear(sumSq, 0, blocks);
            System.Array.Clear(cellCount, 0, blocks);
            System.Array.Clear(fineSumX, 0, fine);
            System.Array.Clear(fineSumZ, 0, fine);
            System.Array.Clear(fineSumSq, 0, fine);
            System.Array.Clear(fineCount, 0, fine);
            double outdoorSq = 0d;
            int outdoorCells = 0;

            for (int z = 0; z < height; z++)
            {
                int row = z * width;
                int blockRow = (z >> fineShift) * fineX;
                for (int x = 0; x < width; x++)
                {
                    int i = row + x;
                    if (obstacle[i] <= 0f) continue;
                    float strength = Mathf.Clamp((engine.AmbientSurfacePressurePa + engine.StoredPressureAt(i)) / AtmosphereColorUtility.StandardPressurePascals, 0f, 2f);
                    float ux = vx[i] * strength, uz = vz[i] * strength;
                    float sq = ux * ux + uz * uz;
                    int b = blockRow + (x >> fineShift);
                    fineSumX[b] += ux;
                    fineSumZ[b] += uz;
                    fineSumSq[b] += sq;
                    fineCount[b]++;
                    if (roof[i] <= 0.5f)
                    {
                        outdoorSq += sq;
                        outdoorCells++;
                    }
                }
            }

            int ratio = BlockShift - fineShift;
            for (int fz = 0; fz < fineZ; fz++)
            {
                int coarseRow = (fz >> ratio) * blocksX;
                for (int fx = 0; fx < fineX; fx++)
                {
                    int f = fz * fineX + fx;
                    if (fineCount[f] == 0) continue;
                    int b = coarseRow + (fx >> ratio);
                    sumX[b] += fineSumX[f];
                    sumZ[b] += fineSumZ[f];
                    sumSq[b] += fineSumSq[f];
                    cellCount[b] += fineCount[f];
                }
            }

            if (outdoorCells > 0)
            {
                float rms = Mathf.Sqrt((float)(outdoorSq / outdoorCells));
                float alpha = 1f - Mathf.Exp(-elapsed / PhaseSmoothingTicks);
                MeanOutdoorSpeed = HasMean ? Mathf.Lerp(MeanOutdoorSpeed, rms, alpha) : rms;
                HasMean = true;
            }
            else
            {
                HasMean = false;
            }

            float t1 = Mathf.Max(0f, s.PlantSwayLevel1Speed);
            float t2 = Mathf.Max(t1, s.PlantSwayLevel2Speed);
            float t3 = Mathf.Max(t2, s.PlantSwayLevel3Speed);
            Level3Speed = t3;
            float down = 1f - Mathf.Clamp01(s.PlantSwayHysteresis);
            int hold = Mathf.Max(0, s.PlantSwayMinHoldTicks);

            bool gpu = PlantShaderManager.Active;
            float speedAlpha = 1f - Mathf.Exp(-elapsed / BlockSpeedSmoothingTicks);
            for (int b = 0; b < blocks; b++)
            {
                byte previous = target[b];
                byte code = 0;
                int n = cellCount[b];
                if (gpu) UpdateRates(b, n > 0 ? Mathf.Sqrt(sumSq[b] / n) : 0f, speedAlpha);
                if (n > 0)
                {
                    float rms = Mathf.Sqrt(sumSq[b] / n);
                    int level = previous >> 3;

                    int up = rms >= t3 ? 3 : rms >= t2 ? 2 : rms >= t1 ? 1 : 0;
                    if (up > level) level = up;
                    else
                    {
                        while (level > 0 && rms < Threshold(level, t1, t2, t3) * down) level--;
                    }
                    if (level > 0)
                    {
                        float mx = sumX[b] / n, mz = sumZ[b] / n;
                        int dir = previous & 7;

                        if (mx * mx + mz * mz > 0.0625f * rms * rms)
                        {
                            float angle = Mathf.Atan2(mz, mx);
                            int candidate = ((Mathf.RoundToInt(angle / (Mathf.PI / 4f)) % 8) + 8) % 8;
                            if ((previous >> 3) == 0) dir = candidate;
                            else
                            {
                                float centre = (previous & 7) * (Mathf.PI / 4f);
                                float delta = Mathf.Abs(Mathf.DeltaAngle(centre * Mathf.Rad2Deg, angle * Mathf.Rad2Deg));
                                if (delta > 32.5f) dir = candidate;
                            }
                        }
                        code = (byte)((level << 3) | dir);
                    }
                }
                if (code == previous) continue;
                if (tick - lastChangeTick[b] < hold) continue;
                target[b] = code;
                lastChangeTick[b] = tick;
                if (code != committed[b] && !gpu) QueueSectionsOf(b);
            }
            if (gpu) EncodeFineTexels(t1, t2, t3, ratio, elapsed);
        }

                private void EncodeFineTexels(float t1, float t2, float t3, int ratio, int elapsed)
        {
            float alpha = responseTicks <= 0f ? 1f : 1f - Mathf.Exp(-elapsed / responseTicks);
            for (int fz = 0; fz < fineZ; fz++)
            {
                int coarseRow = (fz >> ratio) * blocksX;
                for (int fx = 0; fx < fineX; fx++)
                {
                    int f = fz * fineX + fx;
                    float mx = 0f, mz = 0f, rms = 0f;
                    int n = fineCount[f];
                    if (n > 0)
                    {
                        mx = fineSumX[f] / n;
                        mz = fineSumZ[f] / n;
                        rms = Mathf.Sqrt(fineSumSq[f] / n);
                    }
                    else
                    {
                        int b = coarseRow + (fx >> ratio);
                        int m = cellCount[b];
                        if (m > 0)
                        {
                            mx = sumX[b] / m;
                            mz = sumZ[b] / m;
                            rms = Mathf.Sqrt(sumSq[b] / m);
                        }
                    }
                    if (smoothRms[f] < 0f)
                    {
                        smoothX[f] = mx;
                        smoothZ[f] = mz;
                        smoothRms[f] = rms;
                    }
                    else
                    {
                        smoothX[f] += (mx - smoothX[f]) * alpha;
                        smoothZ[f] += (mz - smoothZ[f]) * alpha;
                        smoothRms[f] += (rms - smoothRms[f]) * alpha;
                    }
                    windPixels[f] = EncodeTexel(smoothX[f], smoothZ[f], smoothRms[f], t1, t2, t3);
                }
            }
        }

                private Color32 EncodeTexel(float meanX, float meanZ, float rms, float t1, float t2, float t3, int fixedLevel = -1)
        {

            float speed = Mathf.Sqrt(meanX * meanX + meanZ * meanZ);
            float vx = 0f, vz = 0f;
            if (speed > 1e-4f)
            {
                float len = Mathf.Sqrt(Mathf.Min(1f, speed / extremeSpeed));
                vx = meanX / speed * len;
                vz = meanZ / speed * len;
            }
            float amplitude = fixedLevel >= 0 ? Amplitude[fixedLevel]
                : Interpolate(rms, t1, t2, t3, Amplitude[0], Amplitude[1], Amplitude[2], Amplitude[3]);
            float lean = fixedLevel >= 0 ? Lean[fixedLevel] : Interpolate(rms, t1, t2, t3, 0f, Lean[1], Lean[2], Lean[3]);
            if (fixedLevel < 0 && rms > t3) lean = Mathf.Lerp(Lean[3], leanExtreme, (rms - t3) / (extremeSpeed - t3));
            float leanMaxFraction = Mathf.Max(1e-4f, leanExtreme);
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt((vx * 0.5f + 0.5f) * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt((vz * 0.5f + 0.5f) * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(amplitude / amplitudeMax * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(lean / leanMaxFraction * 255f), 0, 255));
        }

                private void UpdateRates(int b, float speed, float alpha)
        {
            float u = blockSpeed[b] < 0f ? speed : Mathf.Lerp(blockSpeed[b], speed, alpha);
            blockSpeed[b] = u;
            swayRate[b] = VanillaPhasePerTick * Mathf.Lerp(PhaseFloor, phaseStorm, Mathf.Clamp01(u / ReferenceSpeed));
            gustRate[b] = shaderGustFrequency * Mathf.Max(1f, u * gustSpeed) / 60f;
        }

                private void AdvancePhases()
        {
            int blocks = swayPhase.Length;
            if (blocks == 0) return;
            for (int b = 0; b < blocks; b++)
            {
                float a = swayPhase[b] + swayRate[b];
                swayPhase[b] = a >= TwoPi ? a - TwoPi : a;
                float g = gustPhase[b] + gustRate[b];
                gustPhase[b] = g >= TwoPi ? g - TwoPi : g;
            }
            int frame = Time.frameCount;
            if (frame == phaseUploadFrame) return;
            phaseUploadFrame = frame;
            for (int b = 0; b < blocks; b++)
            {
                float a = swayPhase[b], g = gustPhase[b];
                phasePixels[b] = new Color32(EncodeUnit(Mathf.Cos(a)), EncodeUnit(Mathf.Sin(a)), EncodeUnit(Mathf.Cos(g)), EncodeUnit(Mathf.Sin(g)));
            }
            if (phaseTexture == null)
            {
                phaseTexture = new Texture2D(blocksX, blocksZ, TextureFormat.RGBA32, false, true)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    name = "AO plant phase"
                };
            }
            phaseTexture.SetPixels32(phasePixels);
            phaseTexture.Apply(false);
            Shader.SetGlobalTexture(PlantShaderManager.PhaseTexId, phaseTexture);
            Shader.SetGlobalVector(PlantShaderManager.WindParams2Id,
                new Vector4(shaderAlign, 1f, 1f / (blocksX << BlockShift), 1f / (blocksZ << BlockShift)));
        }

        private static byte EncodeUnit(float v)
        {
            return (byte)Mathf.Clamp(Mathf.RoundToInt(v * 127.5f + 127.5f), 0, 255);
        }

        private static float Interpolate(float x, float t1, float t2, float t3, float v0, float v1, float v2, float v3)
        {
            if (x <= 0f) return v0;
            if (x < t1) return Mathf.Lerp(v0, v1, x / Mathf.Max(1e-4f, t1));
            if (x < t2) return Mathf.Lerp(v1, v2, (x - t1) / Mathf.Max(1e-4f, t2 - t1));
            if (x < t3) return Mathf.Lerp(v2, v3, (x - t2) / Mathf.Max(1e-4f, t3 - t2));
            return v3;
        }

                private void PublishWindTexture(bool snap)
        {
            if (windPixels.Length == 0 || blocksX == 0) return;
            if (windTexture == null || windTexturePrevious == null)
            {
                windTexture = NewWindTexture("AO plant wind A");
                windTexturePrevious = NewWindTexture("AO plant wind B");
                snap = true;
            }
            Texture2D latest = windTexturePrevious;
            windTexturePrevious = windTexture;
            windTexture = latest;
            windTexture.SetPixels32(windPixels);
            windTexture.Apply(false);
            if (snap)
            {
                windTexturePrevious.SetPixels32(windPixels);
                windTexturePrevious.Apply(false);
            }
            Shader.SetGlobalTexture(PlantShaderManager.WindTexId, windTexture);
            Shader.SetGlobalTexture(PlantShaderManager.WindTexPreviousId, windTexturePrevious);
            Shader.SetGlobalVector(PlantShaderManager.WindParams3Id,
                new Vector4(extremeSpeed / Mathf.Max(0.1f, Level3Speed), gustExtreme, 0f, 0f));
            Shader.SetGlobalVector(PlantShaderManager.WindTexScaleId,
                new Vector4(1f / (fineX << fineShift), 1f / (fineZ << fineShift), 1f, shaderLeanMax));
            Shader.SetGlobalVector(PlantShaderManager.WindParamsId,
                new Vector4(LeanZShare, shaderGustCells, shaderGustFrequency, amplitudeMax));
            PlantShaderManager.PublishedOwner = this;
        }

        private Texture2D NewWindTexture(string name)
        {
            return new Texture2D(fineX, fineZ, TextureFormat.RGBA32, false, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = name
            };
        }

        private static float Threshold(int level, float t1, float t2, float t3)
        {
            return level == 3 ? t3 : level == 2 ? t2 : t1;
        }

        private void QueueSectionsOf(int b)
        {
            int bx = b % blocksX, bz = b / blocksX;
            int x0 = bx << BlockShift, z0 = bz << BlockShift;
            int x1 = Mathf.Min(width - 1, x0 + (1 << BlockShift) - 1);
            int z1 = Mathf.Min(height - 1, z0 + (1 << BlockShift) - 1);
            for (int sz = z0 / SectionSize; sz <= z1 / SectionSize; sz++)
            {
                for (int sx = x0 / SectionSize; sx <= x1 / SectionSize; sx++)
                {
                    int section = sz * sectionsX + sx;
                    if (sectionQueued[section]) continue;
                    sectionQueued[section] = true;
                    queue[(queueHead + queueCount) % queue.Length] = section;
                    queueCount++;
                }
            }
        }

        private void DirtyStep(Map map, int sections)
        {
            if (map.mapDrawer == null) return;
            for (int k = 0; k < sections && queueCount > 0; k++)
            {
                int section = queue[queueHead];
                queueHead = (queueHead + 1) % queue.Length;
                queueCount--;
                sectionQueued[section] = false;
                int sx = section % sectionsX, sz = section / sectionsX;
                int x0 = sx * SectionSize, z0 = sz * SectionSize;
                int x1 = Mathf.Min(width - 1, x0 + SectionSize - 1);
                int z1 = Mathf.Min(height - 1, z0 + SectionSize - 1);

                for (int bz = z0 >> BlockShift; bz <= z1 >> BlockShift; bz++)
                    for (int bx = x0 >> BlockShift; bx <= x1 >> BlockShift; bx++)
                        committed[bz * blocksX + bx] = target[bz * blocksX + bx];
                map.mapDrawer.MapMeshDirty(new IntVec3(x0, 0, z0), MapMeshFlagDefOf.Things);
                SectionsDirtiedTotal++;
            }
        }

                public bool TryGetPrintParams(IntVec3 cell, out float amplitude, out float leanX, out float leanZ)
        {
            amplitude = 1f;
            leanX = 0f;
            leanZ = 0f;
            if (!Enabled || committed.Length == 0) return false;
            if (cell.x < 0 || cell.z < 0 || cell.x >= width || cell.z >= height) return false;
            byte code = committed[(cell.z >> BlockShift) * blocksX + (cell.x >> BlockShift)];
            int level = Mathf.Min(3, code >> 3);
            int dir = code & 7;
            amplitude = Amplitude[level];
            float lean = Lean[level];
            if (lean != 0f)
            {
                leanX = DirX[dir] * lean;
                leanZ = DirZ[dir] * lean * LeanZShare;
            }
            return true;
        }

                public float PhaseWindSpeed()
        {
            return Mathf.Lerp(PhaseFloor, 1f, Mathf.Clamp01(MeanOutdoorSpeed / ReferenceSpeed));
        }
    }
}
