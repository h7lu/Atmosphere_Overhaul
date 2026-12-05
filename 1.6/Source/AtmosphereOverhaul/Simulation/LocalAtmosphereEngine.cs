using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;
using AtmosphereOverhaul.RimWorld;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private readonly float[] divergence;
        private readonly float[] externalDivergence;

        private readonly float[] localRainfall;
        private AtmosphereField explosionPressureResidue;
        private bool explosionPressureResidueActive;

        public LocalAtmosphereEngine(int width, int height)
        {
            if (width < 3)
            {
                throw new ArgumentOutOfRangeException("width");
            }

            if (height < 3)
            {
                throw new ArgumentOutOfRangeException("height");
            }

            Width = width;
            Height = height;
            Size = width * height;

            VelocityX = new AtmosphereField(Size);
            VelocityZ = new AtmosphereField(Size);
            Pressure = new AtmosphereField(Size);
            Temperature = new AtmosphereField(Size);
            Moisture = new AtmosphereField(Size);
            Mist = new AtmosphereField(Size);
            RelativeHumidity = new AtmosphereField(Size);
            Oxygen = new ByteAtmosphereField(Size, (byte)LocalAtmosphereSettings.DefaultOxygenPercent);
            ObstacleMask = new float[Size];
            RoofMask = new float[Size];
            SealedPressurePa = new float[Size];
            PressureOddityPa = new float[Size];
            WaterMask = new float[Size];
            DampingMask = new float[Size];
            FaceOpenX = new float[Size];
            FaceOpenZ = new float[Size];
            divergence = new float[Size];
            externalDivergence = new float[Size];
            localRainfall = new float[Size];

            GroundTemperature = new float[Size];
            GroundTemperatureSnapshot = new float[Size];
            GroundAlbedo = new float[Size];
            GroundThermalRate = new float[Size];
            GroundMinTemp = new float[Size];
            GroundMaxTemp = new float[Size];
            RoofAlbedo = new float[Size];
            RoofThermalRate = new float[Size];
            CanopyShade = new float[Size];
            TranspirationRate = new float[Size];

            for (int index = 0; index < Size; index++)
            {
                ObstacleMask[index] = 1f;
                RoofMask[index] = 0f;
                WaterMask[index] = 0f;
                DampingMask[index] = 1f;
                FaceOpenX[index] = 1f;
                FaceOpenZ[index] = 1f;
                RelativeHumidity.Read[index] = 0f;
                RelativeHumidity.Write[index] = 0f;
                RelativeHumidity.Snapshot[index] = 0f;
                GroundTemperature[index] = 21f;
                GroundAlbedo[index] = GroundMaterialTable.DefaultGroundAlbedo;
                GroundThermalRate[index] = GroundMaterialTable.DefaultGroundThermalRate;
                GroundMinTemp[index] = GroundMaterialTable.NoLowerBound;
                GroundMaxTemp[index] = GroundMaterialTable.NoUpperBound;
                RoofAlbedo[index] = 0f;
                RoofThermalRate[index] = 0f;
                CanopyShade[index] = 0f;
                TranspirationRate[index] = 0f;
            }
        }

        public int Width { get; private set; }

        public int Height { get; private set; }

        public int Size { get; private set; }

        public AtmosphereField VelocityX { get; private set; }

        public AtmosphereField VelocityZ { get; private set; }

        public AtmosphereField Pressure { get; private set; }

        public AtmosphereField Temperature { get; private set; }

        public AtmosphereField Moisture { get; private set; }

        public AtmosphereField Mist { get; private set; }

        public AtmosphereField RelativeHumidity { get; private set; }

        public ByteAtmosphereField Oxygen { get; private set; }

        public float[] ObstacleMask { get; private set; }

        public float[] RoofMask { get; private set; }

        public float[] WaterMask { get; private set; }

        public float[] DampingMask { get; private set; }

        public float[] FaceOpenX { get; private set; }

        public float[] FaceOpenZ { get; private set; }

                public float[] GroundTemperature { get; private set; }

        public float[] GroundTemperatureSnapshot { get; private set; }

        public float[] GroundAlbedo { get; private set; }

        public float[] GroundThermalRate { get; private set; }

                public float[] GroundMinTemp { get; private set; }

                public float[] GroundMaxTemp { get; private set; }

        public float[] RoofAlbedo { get; private set; }

        public float[] RoofThermalRate { get; private set; }

                public float[] CanopyShade { get; private set; }

                public float[] TranspirationRate { get; private set; }

        public float[] VelocityXSnapshot
        {
            get { return VelocityX.Snapshot; }
        }

        public float[] VelocityZSnapshot
        {
            get { return VelocityZ.Snapshot; }
        }

        public float[] PressureSnapshot
        {
            get { return Pressure.Snapshot; }
        }

        public float[] MoistureSnapshot
        {
            get { return RelativeHumidity.Snapshot; }
        }

        public float[] AbsoluteVaporSnapshot
        {
            get { return Moisture.Snapshot; }
        }

        public float[] MistSnapshot
        {
            get { return Mist.Snapshot; }
        }

        public byte[] OxygenSnapshot { get { return Oxygen.Snapshot; } }

        public float GetExplosionPressureResidue(int index)
        { return explosionPressureResidue != null && (uint)index < (uint)Size ? explosionPressureResidue.Read[index] : 0f; }

        public void SetExplosionPressureResidue(int index, float value)
        {
            if ((uint)index >= (uint)Size) return;
            if (explosionPressureResidue == null) explosionPressureResidue = new AtmosphereField(Size);
            explosionPressureResidue.Read[index] = value;
            if (Mathf.Abs(value) >= 0.001f) explosionPressureResidueActive = true;
        }

        public float[] LocalRainfall
        {

            get { return localRainfall; }
        }

        public void Tick(LocalAtmosphereSettings settings)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.EngineStep))
            {
                if (settings == null)
                {
                    throw new ArgumentNullException("settings");
                }

                AdvanceProvisional(settings);
                ProjectAndFinalize(settings);
            }
        }

                public void AdvanceProvisional(LocalAtmosphereSettings settings)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.AdvanceProvisional))
            {
            if (settings == null) throw new ArgumentNullException("settings");
            UpdatePressureMode(settings);
            DiffuseVelocity(settings.VelocityDiffusion);
            AdvectVelocity(settings.TimeStep, settings.AmbientWindSpeed,
                settings.AmbientWindNorthSpeed, settings.AmbientWindNudgeFraction);
            ApplyCoriolis(settings.CoriolisParameter, settings.TimeStep);
            if (explosionPressureResidueActive)
            {
                DiffuseExplosionPressureResidueConservative(
                    settings.ExplosionPressureResidueDiffusion);
                DampExplosionPressureResidue(
                    settings.ExplosionPressureResidueDamping,
                    settings.ExplosionUnroofedResidueDecay);
            }

            BeginScalarConservation();
            LimitScalarTraceToWalls(settings.TimeStep);
            AdvectScalar(Temperature, settings.TimeStep);
            AdvectScalar(Moisture, settings.TimeStep);
            AdvectScalar(Mist, settings.TimeStep);
            AdvectOxygen(settings.TimeStep, settings.OxygenPercent, settings.OutdoorOxygenRelaxation);
            RestoreWindAfterScalarTransport();
            EndScalarConservation(settings);
            DiffuseScalar(Temperature, settings.TemperatureDiffusion, settings.ScalarDiffusionIterations);
            DiffuseScalar(Moisture, settings.MoistureDiffusion, settings.ScalarDiffusionIterations);
            DiffuseOxygen(settings.GasDiffusion, settings.GasDiffusionIterations, settings.OxygenPercent);
            BeginPhaseChangeCapture();
            UpdateHumidityAndThermodynamics(settings);
            ClampThermodynamicFields(settings);
            EndPhaseChangeCapture();
            }
        }

        public void ProjectAndFinalize(LocalAtmosphereSettings settings)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.ProjectAndFinalize))
            {
            if (settings == null) throw new ArgumentNullException("settings");
            using (LocalAtmosphereProfiler.Scope projectionProfile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.Projection))
            {
                long projectionStart = Stopwatch.GetTimestamp();
                RefreshSealedRoomsIfNeeded();
                AddPressureOdditySources(settings);
                if (compressibleActive) AddThermalExpansionSources(settings);
                if (compressibleActive) AddWallLeakSources(settings);
                Project(settings.PressureIterations, settings.PressureAccelerationScale, settings);
                Interlocked.Add(ref projectionStopwatchTicks, Stopwatch.GetTimestamp() - projectionStart);
            }
            DampVelocity(settings.VelocityDamping);
            ApplyOpenBoundarySponge(settings);
            EnforceBoundaries(settings);
            ApplyThermodynamicPressureBaseline(settings);
            ApplyExplosionPressureResidue(settings.ExplosionPressureResidueWindResponse);
            EnforceBoundaries(settings);
            ClampVelocityMagnitude(settings.MaxWindSpeed);
            ClampVentVelocities();
            if (compressibleActive) ImprintChokedJets(settings.MaxWindSpeed);
            ApplyPressureOddityRealized(settings);
            }
        }

        private long projectionStopwatchTicks;

        public long ConsumeProjectionStopwatchTicks()
        {
            return Interlocked.Exchange(ref projectionStopwatchTicks, 0L);
        }

        public void ApplyTemperatureDeltas(float[] deltas)
        {
            ApplyTemperatureDeltas(deltas, 1f);
        }

        public void ApplyTemperatureDeltas(float[] deltas, float scale)
        {
            if (deltas == null || scale == 0f)
            {
                return;
            }

            int length = deltas.Length < Size ? deltas.Length : Size;
            for (int index = 0; index < length; index++)
            {
                if (deltas[index] != 0f && ObstacleMask[index] > 0f)
                {
                    if (compressibleActive && RoofMask[index] > 0.5f) NoteThermalExpansion(index, deltas[index] * scale);
                    AddTemperatureDelta(index, deltas[index] * scale);
                }
            }
        }

                public void ApplyGroundEnergy(float[] tempDeltas, float[] moistureDeltas, LocalAtmosphereSettings s, float sunPowerEffective)
        {
            if (tempDeltas == null || s == null)
            {
                return;
            }

            if (s.EnableGroundHeating <= 0f)
            {
                return;
            }

            float dt = s.TimeStep;
            if (dt <= 0f)
            {
                return;
            }

            int length = tempDeltas.Length < Size ? tempDeltas.Length : Size;
            if (moistureDeltas != null && moistureDeltas.Length < length)
            {
                length = moistureDeltas.Length;
            }
            float[] obstacle = ObstacleMask;
            float[] roofMask = RoofMask;
            float[] groundT = GroundTemperature;
            float[] groundA = GroundAlbedo;
            float[] groundK = GroundThermalRate;
            float[] groundMin = GroundMinTemp;
            float[] groundMax = GroundMaxTemp;
            float[] roofA = RoofAlbedo;
            float[] roofK = RoofThermalRate;
            float[] canopy = CanopyShade;
            float[] airT = Temperature.Read;

            float maxSun = s.MaxSolarPower;
            float transpActivity = (maxSun > 0f) ? (sunPowerEffective / maxSun) : 0f;
            if (transpActivity < 0f) transpActivity = 0f;
            if (transpActivity > 1f) transpActivity = 1f;
            bool doEvap = moistureDeltas != null && transpActivity > 0f;
            float[] transp = TranspirationRate;

            if (!TryBurstGroundEnergy(obstacle, roofMask, groundT, groundA, groundK, groundMin, groundMax, roofA, roofK, canopy, airT, transp, tempDeltas, moistureDeltas, sunPowerEffective, doEvap, s, 0, length))
            Parallel.For(0, length, i =>
            {
                if (obstacle[i] <= 0f)
                {
                    return;
                }

                bool isRoofed = roofMask[i] > 0.5f;

                AtmosphereGroundEnergyKernel.Result energy = AtmosphereGroundEnergyKernel.Advance(
                    groundT[i], airT[i], isRoofed, groundA[i], groundK[i],
                    groundMin[i], groundMax[i], roofA[i], roofK[i], canopy[i],
                    doEvap ? transp[i] : 0f, s, sunPowerEffective);

                groundT[i] = energy.GroundTemperature;
                tempDeltas[i] += energy.AirTemperatureDelta;
                if (moistureDeltas != null) moistureDeltas[i] += energy.MoistureDelta;
            });
        }

                public void SeedGroundTemperatureUniform(float temperatureCelsius)
        {
            if (GroundTemperature == null)
            {
                return;
            }

            for (int i = 0; i < GroundTemperature.Length; i++)
            {
                float v = temperatureCelsius;

                float gMin = GroundMinTemp != null ? GroundMinTemp[i] : GroundMaterialTable.NoLowerBound;
                float gMax = GroundMaxTemp != null ? GroundMaxTemp[i] : GroundMaterialTable.NoUpperBound;
                if (v < gMin) v = gMin;
                else if (v > gMax) v = gMax;
                GroundTemperature[i] = v;
            }
        }

        public void ApplyMoistureDeltas(float[] deltas)
        {
            ApplyMoistureDeltas(deltas, 1f);
        }

        public void ApplyMoistureDeltas(float[] deltas, float scale)
        {
            if (deltas == null || scale == 0f)
            {
                return;
            }

            int length = deltas.Length < Size ? deltas.Length : Size;
            for (int index = 0; index < length; index++)
            {
                if (deltas[index] != 0f && ObstacleMask[index] > 0f)
                {

                    if (compressibleActive && RoofMask[index] > 0.5f) NoteVaporVolume(index, deltas[index] * scale);
                    AddMoistureDelta(index, deltas[index] * scale);
                }
            }
        }

        public void ApplyDivergenceDeltas(float[] deltas)
        {
            ApplyDivergenceDeltas(deltas, 1f);
        }

        public void ApplyDivergenceDeltas(float[] deltas, float scale)
        {
            Array.Clear(externalDivergence, 0, externalDivergence.Length);
            if (deltas == null || scale == 0f)
            {
                return;
            }

            int length = deltas.Length < Size ? deltas.Length : Size;
            for (int index = 0; index < length; index++)
            {
                if (ObstacleMask[index] > 0f)
                {
                    externalDivergence[index] = deltas[index] * scale;
                }
            }
        }

        public void AddExplosionPressureResidue(
            float[] deltas,
            float maxOverpressureKPa,
            float maxRarefactionKPa)
        {
            if (deltas == null) return;
            if (compressibleActive)
            {

                float toPa = AtmosphereColorUtility.CurrentSolverPressureToPascals();
                int n = Math.Min(Size, deltas.Length);
                for (int i = 0; i < n; i++)
                    if (deltas[i] != 0f) AddStoredPressurePa(i, deltas[i] * toPa);
                return;
            }
            if (explosionPressureResidue == null) explosionPressureResidue = new AtmosphereField(Size);
            int length = Math.Min(Size, deltas.Length);
            float maxPositive = 0f;
            float minNegative = 0f;
            for (int i = 0; i < length; i++)
            {
                float value = deltas[i];
                if (ObstacleMask[i] <= 0f) continue;
                if (Mathf.Abs(value) > 0.000001f)
                {
                    explosionPressureResidue.Read[i] += value;
                    explosionPressureResidueActive = true;
                }
                float accumulated = explosionPressureResidue.Read[i];
                if (accumulated > maxPositive) maxPositive = accumulated;
                if (accumulated < minNegative) minNegative = accumulated;
            }

            float positiveCap = Mathf.Max(0.01f, maxOverpressureKPa);
            float negativeCap = Mathf.Clamp(maxRarefactionKPa, 0.01f, 99f);
            float scale = 1f;
            if (maxPositive > positiveCap) scale = positiveCap / maxPositive;
            if (minNegative < -negativeCap)
                scale = Mathf.Min(scale, negativeCap / -minNegative);
            if (scale < 1f)
            {

                for (int i = 0; i < Size; i++) explosionPressureResidue.Read[i] *= scale;
            }
        }

                public void ApplyVelocityDeltasAfterSolver(float[] deltaX, float[] deltaZ, float maxSpeed)
        {
            if (deltaX == null && deltaZ == null) return;
            float cap = Mathf.Max(0f, maxSpeed);
            for (int i = 0; i < Size; i++)
            {
                if (ObstacleMask[i] <= 0f) continue;
                float vx = VelocityX.Read[i] + (deltaX != null && i < deltaX.Length ? deltaX[i] : 0f);
                float vz = VelocityZ.Read[i] + (deltaZ != null && i < deltaZ.Length ? deltaZ[i] : 0f);
                float speedSq = vx * vx + vz * vz;
                if (cap > 0f && speedSq > cap * cap)
                {
                    float scale = cap / Mathf.Sqrt(speedSq);
                    vx *= scale;
                    vz *= scale;
                }
                VelocityX.Read[i] = vx;
                VelocityZ.Read[i] = vz;
            }
        }

        public void PublishSnapshot()
        {
            VelocityX.PublishSnapshot();
            VelocityZ.PublishSnapshot();
            Pressure.PublishSnapshot();
            Temperature.PublishSnapshot();
            Moisture.PublishSnapshot();
            Mist.PublishSnapshot();
            RelativeHumidity.PublishSnapshot();
            Oxygen.PublishSnapshot();
            Array.Copy(GroundTemperature, GroundTemperatureSnapshot, Size);
        }

        public void AdvectPassiveScalar(float[] source, float[] target, float dt)
        {
            if (source == null || target == null || source.Length < Size || target.Length < Size)
            {
                throw new ArgumentException("Passive scalar buffers must match the engine size.");
            }

            float[] velocityX = VelocityX.Snapshot;
            float[] velocityZ = VelocityZ.Snapshot;
            if (!TryBurstPassiveAdvection(velocityX, velocityZ, source, target, dt, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    if (ObstacleMask[index] <= 0f)
                    {
                        target[index] = 0f;
                        continue;
                    }

                    TraceBackward(x, z, velocityX[index], velocityZ[index], dt, out float pastX, out float pastZ);
                    target[index] = BilinearSampleOpenAir(source, pastX, pastZ, source[index]);
                }
            });

            ZeroBoundary(target);
        }

        public void DiffusePassiveScalarInPlace(float[] source, float[] scratch, float diffusion, int iterations)
        {
            if (source == null || scratch == null || source.Length < Size || scratch.Length < Size)
            {
                throw new ArgumentException("Passive scalar buffers must match the engine size.");
            }

            if (diffusion <= 0f || iterations <= 0)
            {
                return;
            }

            float clampedDiffusion = diffusion;
            if (clampedDiffusion > 0.24f)
            {
                clampedDiffusion = 0.24f;
            }

            float[] readBuffer = source;
            float[] writeBuffer = scratch;
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                if (!TryBurstPassiveDiffusion(readBuffer, writeBuffer, clampedDiffusion, 1, Height - 1))
                Parallel.For(1, Height - 1, z =>
                {
                    for (int x = 1; x < Width - 1; x++)
                    {
                        int index = Index(x, z);
                        float mask = ObstacleMask[index];
                        if (mask <= 0f)
                        {
                            writeBuffer[index] = readBuffer[index];
                            continue;
                        }

                        int rightIndex = Index(x + 1, z);
                        int leftIndex = Index(x - 1, z);
                        int upIndex = Index(x, z + 1);
                        int downIndex = Index(x, z - 1);
                        float current = readBuffer[index];
                        float weightedSum =
                            readBuffer[leftIndex] * ObstacleMask[leftIndex] +
                            readBuffer[rightIndex] * ObstacleMask[rightIndex] +
                            readBuffer[downIndex] * ObstacleMask[downIndex] +
                            readBuffer[upIndex] * ObstacleMask[upIndex];
                        float neighborWeight =
                            ObstacleMask[leftIndex] +
                            ObstacleMask[rightIndex] +
                            ObstacleMask[downIndex] +
                            ObstacleMask[upIndex];

                        if (neighborWeight <= 0f)
                        {
                            writeBuffer[index] = current;
                            continue;
                        }

                        float neighborAverage = weightedSum / neighborWeight;
                        writeBuffer[index] = current + (neighborAverage - current) * clampedDiffusion;
                    }
                });

                float[] swap = readBuffer;
                readBuffer = writeBuffer;
                writeBuffer = swap;
            }

            if (!ReferenceEquals(readBuffer, source))
            {
                Array.Copy(readBuffer, source, Size);
            }

            ZeroBoundary(source);
        }

        public void InjectWestEdgeWind(float speed, int windbandWidth = 1)
        {
            speed = ClampWindSpeed(speed, LocalAtmosphereSettings.Default.MaxWindSpeed);
            int clampedBandWidth = Mathf.Clamp(windbandWidth, 1, Mathf.Max(1, Width - 2));
            if (Mathf.Abs(speed) <= 0.0001f)
            {
                return;
            }

            if (speed >= 0f)
            {
                for (int x = 1; x <= clampedBandWidth; x++)
                {
                    for (int z = 1; z < Height - 1; z++)
                    {
                        int index = Index(x, z);
                        VelocityX.Read[index] = speed * ObstacleMask[index];
                        VelocityZ.Read[index] = 0f;
                    }
                }

                return;
            }

            for (int x = Width - 1 - clampedBandWidth; x < Width - 1; x++)
            {
                for (int z = 1; z < Height - 1; z++)
                {
                    int index = Index(x, z);
                    VelocityX.Read[index] = speed * ObstacleMask[index];
                    VelocityZ.Read[index] = 0f;
                }
            }
        }

        public void ClearFlow()
        {
            VelocityX.Clear();
            VelocityZ.Clear();
            Pressure.Clear();
            Mist.Clear();
            Array.Clear(localRainfall, 0, localRainfall.Length);
        }

        public void SetUniformAmbient(float temperatureCelsius, float humidity01, int oxygenPercent = 21)
        {
            float clampedHumidity = Clamp01(humidity01);
            float clampedTemperature = ClampTemperature(temperatureCelsius);
            float ambientVapor = RelativeHumidityToAbsoluteVapor(clampedTemperature, clampedHumidity, LocalAtmosphereSettings.Default);
            byte oxygen = ClampOxygenPercent(oxygenPercent);
            for (int index = 0; index < Size; index++)
            {
                SetTemperature(index, clampedTemperature);
                Moisture.Read[index] = ambientVapor;
                Moisture.Write[index] = ambientVapor;
                Moisture.Snapshot[index] = ambientVapor;
                Mist.Read[index] = 0f;
                Mist.Write[index] = 0f;
                Mist.Snapshot[index] = 0f;
                RelativeHumidity.Read[index] = clampedHumidity;
                RelativeHumidity.Write[index] = clampedHumidity;
                RelativeHumidity.Snapshot[index] = clampedHumidity;
                Oxygen.Read[index] = oxygen;
                Oxygen.Write[index] = oxygen;
                Oxygen.Snapshot[index] = oxygen;
                localRainfall[index] = 0f;
            }
        }

        public void SetBlockedCellsToAmbient(float temperatureCelsius)
        {
            float clampedTemperature = ClampTemperature(temperatureCelsius);
            for (int index = 0; index < Size; index++)
            {
                if (ObstacleMask[index] > 0f)
                {
                    continue;
                }

                Temperature.Read[index] = clampedTemperature;
                Temperature.Write[index] = clampedTemperature;
                Temperature.Snapshot[index] = clampedTemperature;
                Mist.Read[index] = 0f;
                Mist.Write[index] = 0f;
                Mist.Snapshot[index] = 0f;
                Oxygen.Read[index] = (byte)LocalAtmosphereSettings.DefaultOxygenPercent;
                Oxygen.Write[index] = (byte)LocalAtmosphereSettings.DefaultOxygenPercent;
                Oxygen.Snapshot[index] = (byte)LocalAtmosphereSettings.DefaultOxygenPercent;
                localRainfall[index] = 0f;
            }
        }

        public float GetTemperature(int index)
        {
            return Temperature.Read[index];
        }

        public bool TryGetTemperatureSnapshot(int index, out float value)
        {
            float[] snapshot = Temperature != null ? Temperature.Snapshot : null;
            if (snapshot == null || (uint)index >= (uint)snapshot.Length)
            {
                value = 0f;
                return false;
            }

            value = snapshot[index];
            return true;
        }

        public void SetTemperature(int index, float value)
        {
            float clampedValue = ClampTemperature(value);
            Temperature.Read[index] = clampedValue;
            Temperature.Write[index] = clampedValue;
            Temperature.Snapshot[index] = clampedValue;
        }

        public void AddTemperatureDelta(int index, float delta)
        {
            SetTemperature(index, GetTemperature(index) + delta);
        }

        public float GetMoisture(int index)
        {
            return Moisture.Read[index];
        }

        public float GetMist(int index)
        {
            return Mist.Read[index];
        }

        public void SetMoisture(int index, float value)
        {
            float clampedValue = ClampNonNegative(value);
            Moisture.Read[index] = clampedValue;
            Moisture.Write[index] = clampedValue;
            Moisture.Snapshot[index] = clampedValue;
        }

        public void AddMoistureDelta(int index, float delta)
        {
            SetMoisture(index, GetMoisture(index) + delta);
        }

        public void SetMist(int index, float value)
        {
            float clampedValue = ClampNonNegative(value);
            Mist.Read[index] = clampedValue;
            Mist.Write[index] = clampedValue;
            Mist.Snapshot[index] = clampedValue;
        }

        public void AddMistDelta(int index, float delta)
        {
            SetMist(index, GetMist(index) + delta);
        }

        public LocalAtmosphereSample SampleSnapshot(int x, int z)
        {
            int index = Index(x, z);
            return SampleSnapshot(index);
        }

        public LocalAtmosphereSample SampleSnapshot(int index)
        {
            return new LocalAtmosphereSample
            {
                VelocityX = VelocityX.Snapshot[index],
                VelocityZ = VelocityZ.Snapshot[index],
                Pressure = Pressure.Snapshot[index],
                Temperature = Temperature.Snapshot[index],
                Moisture = RelativeHumidity.Snapshot[index],
                OxygenPercent = Oxygen.Snapshot[index],
                ObstacleMask = ObstacleMask[index]
            };
        }

        public float GetRelativeHumidity(int index)
        {
            return RelativeHumidity.Read[index];
        }

        public float RelativeHumidityToAbsoluteVapor(float temperatureCelsius, float relativeHumidity01, LocalAtmosphereSettings settings)
        {
            return CalculateVaporCapacity(temperatureCelsius, settings) * Clamp01(relativeHumidity01);
        }

        public float CalculateVaporCapacity(float temperatureCelsius, LocalAtmosphereSettings settings)
        {
            return AtmosphereThermodynamicKernel.VaporCapacity(temperatureCelsius, settings);
        }

        private void AdvectVelocity(float dt, float ambientWindEast, float ambientWindNorth,
            float ambientNudgeFraction)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.VelocityAdvection))
            {
            float[] sourceX = VelocityX.Read;
            float[] sourceZ = VelocityZ.Read;
            float[] targetX = VelocityX.Write;
            float[] targetZ = VelocityZ.Write;

            ambientNudgeFraction = Mathf.Clamp01(ambientNudgeFraction);

            if (!TryBurstVelocityAdvection(sourceX, sourceZ, targetX, targetZ, dt, ambientWindEast, ambientWindNorth, ambientNudgeFraction, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    float mask = ObstacleMask[index];
                    TraceBackwardUnbounded(x, z, sourceX[index], sourceZ[index], dt, out float pastX, out float pastZ);
                    float advX = SampleVelocityXWithOpenBoundary(sourceX, pastX, pastZ, ambientWindEast);
                    float advZ = SampleVelocityZWithOpenBoundary(sourceZ, pastX, pastZ);

                    if ((ambientWindEast != 0f || ambientWindNorth != 0f) && RoofMask[index] <= 0.5f)
                    {
                        advX += (ambientWindEast - advX) * ambientNudgeFraction;
                        advZ += (ambientWindNorth - advZ) * ambientNudgeFraction;
                    }
                    targetX[index] = advX * mask;
                    targetZ[index] = advZ * mask;
                }
            });

            VelocityX.SwapReadWrite();
            VelocityZ.SwapReadWrite();
            }
        }

        private void AdvectScalar(AtmosphereField field, float dt)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.ScalarAdvection))
            {
            float[] velocityX = VelocityX.Read;
            float[] velocityZ = VelocityZ.Read;
            float[] source = field.Read;
            float[] target = field.Write;

            if (!TryBurstScalarAdvection(velocityX, velocityZ, source, target, dt, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    if (ObstacleMask[index] <= 0f)
                    {
                        target[index] = source[index];
                        continue;
                    }

                    TraceBackward(x, z, velocityX[index], velocityZ[index], dt, out float pastX, out float pastZ);
                    target[index] = BilinearSampleOpenAir(source, pastX, pastZ, source[index]);
                }
            });

            field.SwapReadWrite();
            }
        }

        private void AdvectOxygen(float dt, int ambientPercent, float outdoorRelaxation)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.OxygenAdvection))
            {
            byte ambient = ClampOxygenPercent(ambientPercent);
            float relaxation = Mathf.Clamp01(outdoorRelaxation);
            byte[] source = Oxygen.Read;
            byte[] target = Oxygen.Write;
            float[] velocityX = VelocityX.Read;
            float[] velocityZ = VelocityZ.Read;

            if (!TryBurstOxygenAdvection(velocityX, velocityZ, source, target, ambient, relaxation, dt, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    if (ObstacleMask[index] <= 0f)
                    {
                        target[index] = ambient;
                        continue;
                    }

                    TraceBackward(x, z, velocityX[index], velocityZ[index], dt,
                        out float pastX, out float pastZ);
                    float value = BilinearSampleOxygen(source, pastX, pastZ, source[index]);
                    if (RoofMask[index] <= 0.5f && relaxation > 0f)
                    {
                        value += (ambient - value) * relaxation;
                        byte relaxed = QuantizeOxygen(value);

                        if (relaxed == source[index] && relaxed != ambient)
                            relaxed = (byte)(relaxed < ambient ? relaxed + 1 : relaxed - 1);
                        target[index] = relaxed;
                    }
                    else target[index] = QuantizeOxygen(value);
                }
            });

            Oxygen.SwapReadWrite();
            SetOxygenBorder(ambient);
            DropMovedOxygenResidual();
            }
        }

        private float[] oxygenResidual, oxygenResidualWrite;

                private void SetOxygenBorder(byte ambient)
        {
            byte[] field = Oxygen.Read;
            for (int x = 0; x < Width; x++) { field[Index(x, 0)] = ambient; field[Index(x, Height - 1)] = ambient; }
            for (int z = 0; z < Height; z++) { field[Index(0, z)] = ambient; field[Index(Width - 1, z)] = ambient; }
        }

        private void DiffuseOxygen(float diffusion, int iterations, int ambientPercent)
        {
            float rate = Mathf.Clamp(diffusion, 0f, 0.24f);
            if (rate <= 0f || iterations <= 0) return;

            if (oxygenResidual == null || oxygenResidual.Length != Size)
            {
                oxygenResidual = new float[Size];
                oxygenResidualWrite = new float[Size];
            }
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                byte[] source = Oxygen.Read;
                byte[] target = Oxygen.Write;
                float[] res = oxygenResidual, resOut = oxygenResidualWrite;

                if (!TryBurstOxygenDiffusion(source, target, res, resOut, rate, 1, Height - 1))
                Parallel.For(1, Height - 1, z =>
                {
                    for (int x = 1; x < Width - 1; x++)
                    {
                        int i = Index(x, z);
                        if (ObstacleMask[i] <= 0f)
                        {
                            target[i] = source[i];
                            resOut[i] = 0f;
                            continue;
                        }

                        float center = source[i] + res[i];
                        float flux =
                            (source[i + 1] + res[i + 1] - center) * FaceOpenX[i] +
                            (source[i - 1] + res[i - 1] - center) * FaceOpenX[i - 1] +
                            (source[i + Width] + res[i + Width] - center) * FaceOpenZ[i] +
                            (source[i - Width] + res[i - Width] - center) * FaceOpenZ[i - Width];
                        float value = Mathf.Clamp(center + rate * flux, 0f, 100f);
                        byte whole = QuantizeOxygen(value);
                        target[i] = whole;
                        resOut[i] = value - whole;
                    }
                });
                Oxygen.SwapReadWrite();
                SetOxygenBorder(ClampOxygenPercent(ambientPercent));
                oxygenResidualWrite = res;
                oxygenResidual = resOut;
            }
        }

        private float BilinearSampleOxygen(byte[] source, float x, float z, byte fallback)
        {
            int x0 = (int)x;
            int x1 = x0 + 1;
            int z0 = (int)z;
            int z1 = z0 + 1;
            float sx = x - x0;
            float sz = z - z0;
            int i00 = Index(x0, z0);
            int i01 = Index(x0, z1);
            int i10 = Index(x1, z0);
            int i11 = Index(x1, z1);
            float w00 = (1f - sx) * (1f - sz) * ObstacleMask[i00];
            float w01 = (1f - sx) * sz * ObstacleMask[i01];
            float w10 = sx * (1f - sz) * ObstacleMask[i10];
            float w11 = sx * sz * ObstacleMask[i11];
            float total = w00 + w01 + w10 + w11;
            if (total <= 0.0001f) return fallback;
            return (source[i00] * w00 + source[i01] * w01
                + source[i10] * w10 + source[i11] * w11) / total;
        }

        public byte GetOxygenPercent(int index)
        {
            return Oxygen.Read[index];
        }

        public void SetOxygenPercent(int index, float percent)
        {
            byte value = QuantizeOxygen(percent);
            Oxygen.Read[index] = value;
            Oxygen.Write[index] = value;
            Oxygen.Snapshot[index] = value;
        }

        public void AddOxygenPercent(int index, float deltaPercent)
        {

            if (oxygenResidual == null || oxygenResidual.Length != Size)
            {
                oxygenResidual = new float[Size];
                oxygenResidualWrite = new float[Size];
            }
            float value = Mathf.Clamp(Oxygen.Read[index] + oxygenResidual[index] + deltaPercent, 0f, 100f);
            byte whole = QuantizeOxygen(value);
            Oxygen.Read[index] = whole;
            oxygenResidual[index] = value - whole;
        }

        private void Project(int iterations, float pressureAccelerationScale, LocalAtmosphereSettings settings)
        {
            foreach (var pump in nozzlePumps) pump.Rate = 0f;
            Array.Clear(Pressure.Read, 0, Pressure.Length);
            Array.Clear(Pressure.Write, 0, Pressure.Length);
            Array.Clear(divergence, 0, divergence.Length);

            float acceleration = pressureAccelerationScale;
            if (acceleration < 0f)
            {
                acceleration = 0f;
            }

            if (!TryBurstDivergence(1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    int rightIndex = Index(x + 1, z);
                    int leftIndex = Index(x - 1, z);
                    int upIndex = Index(x, z + 1);
                    int downIndex = Index(x, z - 1);

                    float faceRight = FaceOpenX[index];
                    float faceLeft = FaceOpenX[leftIndex];
                    float faceUp = FaceOpenZ[index];
                    float faceDown = FaceOpenZ[downIndex];

                    float right = VelocityX.Read[rightIndex] * faceRight;
                    float left = VelocityX.Read[leftIndex] * faceLeft;
                    float up = VelocityZ.Read[upIndex] * faceUp;
                    float down = VelocityZ.Read[downIndex] * faceDown;

                    divergence[index] = (-0.5f * (right - left + up - down) + externalDivergence[index]) * ObstacleMask[index];
                }
            });

            if (compressibleActive) SolveCompressible(iterations, acceleration, settings);
            else for (int iteration = 0; iteration < iterations; iteration++)
            {
                if (!TryBurstJacobi(1, Height - 1))
                Parallel.For(1, Height - 1, z =>
                {
                    for (int x = 1; x < Width - 1; x++)
                    {
                        int index = Index(x, z);
                        int rightIndex = Index(x + 1, z);
                        int leftIndex = Index(x - 1, z);
                        int upIndex = Index(x, z + 1);
                        int downIndex = Index(x, z - 1);

                        float mask = ObstacleMask[index];
                        if (mask <= 0f)
                        {
                            Pressure.Write[index] = 0f;
                            continue;
                        }

                        float faceRight = FaceOpenX[index];
                        float faceLeft = FaceOpenX[leftIndex];
                        float faceUp = FaceOpenZ[index];
                        float faceDown = FaceOpenZ[downIndex];
                        float neighborWeight = faceLeft + faceRight + faceDown + faceUp;
                        if (neighborWeight <= 0f)
                        {
                            Pressure.Write[index] = 0f;
                            continue;
                        }

                        Pressure.Write[index] = (
                            divergence[index] +
                            Pressure.Read[leftIndex] * faceLeft +
                            Pressure.Read[rightIndex] * faceRight +
                            Pressure.Read[downIndex] * faceDown +
                            Pressure.Read[upIndex] * faceUp) / neighborWeight;
                    }
                });

                SolveNozzlePressureEdges();
                if (skyPinCells.Count > 0) PinSkyPressure();
                Pressure.SwapReadWrite();
            }

            if (!TryBurstPressureGradient(acceleration, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    int rightIndex = Index(x + 1, z);
                    int leftIndex = Index(x - 1, z);
                    int upIndex = Index(x, z + 1);
                    int downIndex = Index(x, z - 1);
                    float mask = ObstacleMask[index];
                    if (mask <= 0f)
                    {
                        VelocityX.Write[index] = 0f;
                        VelocityZ.Write[index] = 0f;
                        continue;
                    }

                    float faceRight = FaceOpenX[index];
                    float faceLeft = FaceOpenX[leftIndex];
                    float faceUp = FaceOpenZ[index];
                    float faceDown = FaceOpenZ[downIndex];
                    float pressureCenter = Pressure.Read[index];
                    float gradientX = 0f;
                    float gradientZ = 0f;
                    float gradientXWeight = 0f;
                    float gradientZWeight = 0f;

                    if (faceRight > 0f)
                    {
                        gradientX += (Pressure.Read[rightIndex] - pressureCenter) * faceRight;
                        gradientXWeight += faceRight;
                    }

                    if (faceLeft > 0f)
                    {
                        gradientX += (pressureCenter - Pressure.Read[leftIndex]) * faceLeft;
                        gradientXWeight += faceLeft;
                    }

                    if (faceUp > 0f)
                    {
                        gradientZ += (Pressure.Read[upIndex] - pressureCenter) * faceUp;
                        gradientZWeight += faceUp;
                    }

                    if (faceDown > 0f)
                    {
                        gradientZ += (pressureCenter - Pressure.Read[downIndex]) * faceDown;
                        gradientZWeight += faceDown;
                    }

                    if (gradientXWeight > 0f)
                    {
                        gradientX /= gradientXWeight;
                    }

                    if (gradientZWeight > 0f)
                    {
                        gradientZ /= gradientZWeight;
                    }

                    VelocityX.Write[index] = (VelocityX.Read[index] - acceleration * gradientX) * mask;
                    VelocityZ.Write[index] = (VelocityZ.Read[index] - acceleration * gradientZ) * mask;
                }
            });

            VelocityX.SwapReadWrite();
            VelocityZ.SwapReadWrite();
            if (compressibleActive) CancelWallNormalOneSidedGradient(acceleration);
            if (compressibleActive) StoreCompressiblePressure(acceleration, settings);
            if (compressibleActive) EndChoke();
        }

        private void DiffuseVelocity(float diffusion)
        {
            if (diffusion <= 0f)
            {
                return;
            }

            float clampedDiffusion = diffusion;
            if (clampedDiffusion > 0.24f)
            {
                clampedDiffusion = 0.24f;
            }

            float[] sourceX = VelocityX.Read;
            float[] sourceZ = VelocityZ.Read;
            float[] targetX = VelocityX.Write;
            float[] targetZ = VelocityZ.Write;

            if (!TryBurstVelocityDiffusion(sourceX, sourceZ, targetX, targetZ, clampedDiffusion, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    float mask = ObstacleMask[index];
                    if (mask <= 0f)
                    {
                        targetX[index] = 0f;
                        targetZ[index] = 0f;
                        continue;
                    }

                    int rightIndex = Index(x + 1, z);
                    int leftIndex = Index(x - 1, z);
                    int upIndex = Index(x, z + 1);
                    int downIndex = Index(x, z - 1);
                    float faceRight = FaceOpenX[index];
                    float faceLeft = FaceOpenX[leftIndex];
                    float faceUp = FaceOpenZ[index];
                    float faceDown = FaceOpenZ[downIndex];
                    float neighborWeight = faceLeft + faceRight + faceDown + faceUp;
                    if (neighborWeight <= 0f)
                    {
                        targetX[index] = sourceX[index];
                        targetZ[index] = sourceZ[index];
                        continue;
                    }

                    float neighborAverageX =
                        (sourceX[leftIndex] * faceLeft +
                        sourceX[rightIndex] * faceRight +
                        sourceX[downIndex] * faceDown +
                        sourceX[upIndex] * faceUp) / neighborWeight;
                    float neighborAverageZ =
                        (sourceZ[leftIndex] * faceLeft +
                        sourceZ[rightIndex] * faceRight +
                        sourceZ[downIndex] * faceDown +
                        sourceZ[upIndex] * faceUp) / neighborWeight;

                    targetX[index] = (sourceX[index] + (neighborAverageX - sourceX[index]) * clampedDiffusion) * mask;
                    targetZ[index] = (sourceZ[index] + (neighborAverageZ - sourceZ[index]) * clampedDiffusion) * mask;
                }
            });

            VelocityX.SwapReadWrite();
            VelocityZ.SwapReadWrite();
        }

        private void DiffuseScalar(AtmosphereField field, float diffusion, int iterations)
        {
            if (diffusion <= 0f || iterations <= 0)
            {
                return;
            }

            float clampedDiffusion = diffusion;
            if (clampedDiffusion > 0.24f)
            {
                clampedDiffusion = 0.24f;
            }

            for (int iteration = 0; iteration < iterations; iteration++)
            {
                if (!TryBurstScalarDiffusion(clampedDiffusion, field, 1, Height - 1))
                Parallel.For(1, Height - 1, z =>
                {
                    for (int x = 1; x < Width - 1; x++)
                    {
                        int index = Index(x, z);
                        float mask = ObstacleMask[index];
                        if (mask <= 0f)
                        {
                            field.Write[index] = field.Read[index];
                            continue;
                        }

                        int rightIndex = Index(x + 1, z);
                        int leftIndex = Index(x - 1, z);
                        int upIndex = Index(x, z + 1);
                        int downIndex = Index(x, z - 1);
                        float current = field.Read[index];

                        float faceFlux =
                            (field.Read[leftIndex] - current) * ObstacleMask[leftIndex] +
                            (field.Read[rightIndex] - current) * ObstacleMask[rightIndex] +
                            (field.Read[downIndex] - current) * ObstacleMask[downIndex] +
                            (field.Read[upIndex] - current) * ObstacleMask[upIndex];
                        field.Write[index] = current + faceFlux * mask * clampedDiffusion * 0.25f;
                    }
                });

                field.SwapReadWrite();
            }
        }

        private void UpdateHumidityAndThermodynamics(LocalAtmosphereSettings settings)
        {
            if (!TryBurstThermodynamics(settings, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    if (ObstacleMask[index] <= 0f)
                    {
                        Moisture.Read[index] = 0f;
                        Mist.Read[index] = 0f;
                        RelativeHumidity.Read[index] = 0f;
                        localRainfall[index] = 0f;
                        continue;
                    }

                    AtmosphereThermodynamicKernel.Result result = AtmosphereThermodynamicKernel.Advance(
                        Temperature.Read[index], Moisture.Read[index], Mist.Read[index],
                        VelocityX.Read[index], VelocityZ.Read[index], Pressure.Read[index],
                        WaterMask[index], RoofMask[index] <= 0.5f, settings);
                    Temperature.Read[index] = result.Temperature;
                    Moisture.Read[index] = result.Vapor;
                    Mist.Read[index] = result.Mist;
                    RelativeHumidity.Read[index] = result.RelativeHumidity;
                    localRainfall[index] = result.RainGenerated;
                }
            });
        }

                private void ApplyCoriolis(float f, float dt)
        {
            if (f == 0f || dt <= 0f)
            {
                return;
            }

            float angle = f * dt;
            float cosA = Mathf.Cos(angle);
            float sinA = Mathf.Sin(angle);
            float[] vx = VelocityX.Read;
            float[] vz = VelocityZ.Read;
            float[] mask = ObstacleMask;
            int size = Size;

            if (!TryBurstCoriolis(vx, vz, mask, cosA, sinA, 0, size))
            Parallel.For(0, size, i =>
            {
                if (mask[i] <= 0f)
                {
                    return;
                }

                float ox = vx[i];
                float oz = vz[i];
                vx[i] = cosA * ox + sinA * oz;
                vz[i] = -sinA * ox + cosA * oz;
            });
        }

        private void DampVelocity(float damping)
        {
            if (damping <= 0f)
            {
                return;
            }

            float retainedVelocity = 1f - damping;
            if (retainedVelocity < 0f)
            {
                retainedVelocity = 0f;
            }

            if (!TryBurstDamping(damping, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    float mask = ObstacleMask[index];
                    float dampingScale = DampingMask[index];
                    if (dampingScale < 0f)
                    {
                        dampingScale = 0f;
                    }

                    float cellRetainedVelocity = 1f - damping * dampingScale;
                    if (cellRetainedVelocity < 0f)
                    {
                        cellRetainedVelocity = 0f;
                    }

                    VelocityX.Read[index] *= cellRetainedVelocity * mask;
                    VelocityZ.Read[index] *= cellRetainedVelocity * mask;
                }
            });
        }

        private void ClampVelocityMagnitude(float maxWindSpeed)
        {
            if (maxWindSpeed <= 0f)
            {
                return;
            }

            float maxWindSpeedSquared = maxWindSpeed * maxWindSpeed;
            if (!TryBurstWindClamp(maxWindSpeed, maxWindSpeedSquared, 0, Size))
            Parallel.For(0, Size, index =>
            {
                float velocityX = VelocityX.Read[index];
                float velocityZ = VelocityZ.Read[index];
                float speedSquared = velocityX * velocityX + velocityZ * velocityZ;
                if (speedSquared <= maxWindSpeedSquared)
                {
                    return;
                }

                float scale = maxWindSpeed / Mathf.Sqrt(speedSquared);
                VelocityX.Read[index] = velocityX * scale;
                VelocityZ.Read[index] = velocityZ * scale;
            });
        }

        private void ClampThermodynamicFields(LocalAtmosphereSettings settings)
        {
            for (int index = 0; index < Size; index++)
            {
            Temperature.Read[index] = ClampTemperature(Temperature.Read[index], settings);
                Moisture.Read[index] = ClampNonNegative(Moisture.Read[index]);
                Mist.Read[index] = ClampNonNegative(Mist.Read[index]);
                RelativeHumidity.Read[index] = Clamp01(RelativeHumidity.Read[index]);
            }
        }

        private const float MinAbsolutePressurePascalsBaseline = 0f;

                public float AmbientSurfacePressurePa = 101325f;

        private void ApplyThermodynamicPressureBaseline(LocalAtmosphereSettings settings)
        {
            float ambientKelvin = settings.AmbientTemperatureCelsius + 273.15f;
            float solverPressureToPascals = AtmosphereColorUtility.CurrentSolverPressureToPascals();
            if (ambientKelvin <= 0.01f)
            {
                ambientKelvin = 273.15f;
            }

            for (int index = 0; index < Size; index++)
            {
                if (ObstacleMask[index] <= 0f)
                {

                    Pressure.Read[index] = compressibleActive
                        ? (AmbientSurfacePressurePa - AtmosphereColorUtility.StandardPressurePascals) / solverPressureToPascals : 0f;
                    continue;
                }

                float dynamicPressurePascals = compressibleActive
                    ? StoredPressurePa[index]
                    : Pressure.Read[index] * solverPressureToPascals + SealedPressurePa[index] + PressureOddityPa[index];
                float ambientPa = AmbientSurfacePressurePa;
                float totalPressurePascals = ambientPa + dynamicPressurePascals;
                if (RoofMask[index] > 0.5f && !compressibleActive)
                {
                    float temperatureKelvin = ClampTemperature(Temperature.Read[index], settings) + 273.15f;
                    if (temperatureKelvin < 1f)
                    {
                        temperatureKelvin = 1f;
                    }

                    float absolutePressurePascals = ambientPa * (temperatureKelvin / ambientKelvin);
                    totalPressurePascals = absolutePressurePascals + dynamicPressurePascals;
                }

                if (totalPressurePascals < MinAbsolutePressurePascalsBaseline)
                {
                    totalPressurePascals = MinAbsolutePressurePascalsBaseline;
                }

                Pressure.Read[index] = (totalPressurePascals - AtmosphereColorUtility.StandardPressurePascals) / solverPressureToPascals;
            }
        }

        private void DampExplosionPressureResidue(float damping, float unroofedDecay)
        {
            if (!explosionPressureResidueActive || explosionPressureResidue == null) return;
            float retained = 1f - Mathf.Clamp01(damping);
            float unroofedRetained = 1f - Mathf.Clamp01(unroofedDecay);
            bool any = false;
            float[] field = explosionPressureResidue.Read;
            for (int i = 0; i < Size; i++)
            {
                if (ObstacleMask[i] <= 0f)
                {
                    field[i] = 0f;
                    continue;
                }

                float value = RoofMask[i] <= 0.5f ? field[i] * retained * unroofedRetained : field[i];
                if (Mathf.Abs(value) < 0.001f) value = 0f;
                else any = true;
                field[i] = value;
            }
            explosionPressureResidueActive = any;
        }

        private void DiffuseExplosionPressureResidueConservative(float diffusion)
        {
            if (explosionPressureResidue == null) return;
            float rate = Mathf.Clamp(diffusion, 0f, 0.24f);
            if (rate <= 0f) return;
            float[] read = explosionPressureResidue.Read;
            float[] write = explosionPressureResidue.Write;
            Array.Copy(read, write, Size);
            if (!TryBurstResidueDiffusion(read, write, rate, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = Index(x, z);
                    if (ObstacleMask[i] <= 0f) { write[i] = 0f; continue; }
                    float center = read[i];
                    float flux = 0f;

                    if (x < Width - 2) flux += (read[i + 1] - center) * FaceOpenX[i];
                    if (x > 1) flux += (read[i - 1] - center) * FaceOpenX[i - 1];
                    if (z < Height - 2) flux += (read[i + Width] - center) * FaceOpenZ[i];
                    if (z > 1) flux += (read[i - Width] - center) * FaceOpenZ[i - Width];
                    write[i] = center + rate * flux;
                }
            });
            explosionPressureResidue.SwapReadWrite();
        }

        private void ApplyExplosionPressureResidue(float windResponse)
        {
            if (!explosionPressureResidueActive || explosionPressureResidue == null) return;
            float[] residue = explosionPressureResidue.Read;
            float response = Mathf.Max(0f, windResponse);
            for (int z = 1; z < Height - 1; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = Index(x, z);
                    if (ObstacleMask[i] <= 0f) continue;
                    int left = i - 1;
                    int right = i + 1;
                    int down = i - Width;
                    int up = i + Width;
                    float center = residue[i];
                    Pressure.Read[i] += center;
                    if (response <= 0f) continue;

                    float gx = 0.5f * ((residue[right] - center) * FaceOpenX[i]
                        + (center - residue[left]) * FaceOpenX[left]);
                    float gz = 0.5f * ((residue[up] - center) * FaceOpenZ[i]
                        + (center - residue[down]) * FaceOpenZ[down]);
                    VelocityX.Read[i] -= response * gx;
                    VelocityZ.Read[i] -= response * gz;
                }
            }
        }

        private void TraceBackward(int x, int z, float velocityX, float velocityZ, float dt, out float pastX, out float pastZ)
        {
            pastX = x - dt * velocityX;
            pastZ = z - dt * velocityZ;

            if (pastX < 0.5f)
            {
                pastX = 0.5f;
            }
            else if (pastX > Width - 1.5f)
            {
                pastX = Width - 1.5f;
            }

            if (pastZ < 0.5f)
            {
                pastZ = 0.5f;
            }
            else if (pastZ > Height - 1.5f)
            {
                pastZ = Height - 1.5f;
            }
        }

        private static void TraceBackwardUnbounded(int x, int z, float velocityX, float velocityZ, float dt, out float pastX, out float pastZ)
        {
            pastX = x - dt * velocityX;
            pastZ = z - dt * velocityZ;
        }

        private float BilinearSample(float[] source, float x, float z)
        {
            int x0 = (int)x;
            int x1 = x0 + 1;
            int z0 = (int)z;
            int z1 = z0 + 1;

            float s1 = x - x0;
            float s0 = 1f - s1;
            float t1 = z - z0;
            float t0 = 1f - t1;

            return
                s0 * (t0 * source[Index(x0, z0)] + t1 * source[Index(x0, z1)]) +
                s1 * (t0 * source[Index(x1, z0)] + t1 * source[Index(x1, z1)]);
        }

        private float BilinearSampleOpenAir(float[] source, float x, float z, float fallback)
        {
            int x0 = (int)x;
            int x1 = x0 + 1;
            int z0 = (int)z;
            int z1 = z0 + 1;

            float s1 = x - x0;
            float s0 = 1f - s1;
            float t1 = z - z0;
            float t0 = 1f - t1;

            int index00 = Index(x0, z0);
            int index01 = Index(x0, z1);
            int index10 = Index(x1, z0);
            int index11 = Index(x1, z1);
            float weight00 = s0 * t0 * ObstacleMask[index00];
            float weight01 = s0 * t1 * ObstacleMask[index01];
            float weight10 = s1 * t0 * ObstacleMask[index10];
            float weight11 = s1 * t1 * ObstacleMask[index11];
            float totalWeight = weight00 + weight01 + weight10 + weight11;
            if (totalWeight <= 0.0001f)
            {
                return fallback;
            }

            return
                (source[index00] * weight00 +
                source[index01] * weight01 +
                source[index10] * weight10 +
                source[index11] * weight11) / totalWeight;
        }

        private void EnforceBoundaries(LocalAtmosphereSettings settings)
        {

            EnforceVelocityBoundary(VelocityX.Read, VelocityZ.Read, settings.AmbientWindSpeed, settings.AmbientWindNorthSpeed);

            ZeroPressureBoundary(Pressure.Read);

            CopyOpenBoundary(Temperature.Read);
            CopyOpenBoundary(Moisture.Read);

            CopyOpenBoundary(Mist.Read);
            CopyOpenBoundary(RelativeHumidity.Read);
            SetOxygenBorder(ClampOxygenPercent(settings.OxygenPercent));

            if (GroundTemperature != null)
            {
                CopyOpenBoundary(GroundTemperature);
            }
        }

                private void EnforceVelocityBoundary(float[] velocityX, float[] velocityZ, float ambientEast, float ambientNorth)
        {
            for (int z = 0; z < Height; z++)
            {
                int leftIndex      = Index(0,         z);
                int leftInner      = Index(1,         z);
                int rightIndex     = Index(Width - 1, z);
                int rightInner     = Index(Width - 2, z);

                velocityX[leftIndex]  = OpenEdge(leftIndex) ? ambientEast : 0f;
                velocityZ[leftIndex]  = velocityZ[leftInner];
                velocityX[rightIndex] = OpenEdge(rightIndex) ? ambientEast : 0f;
                velocityZ[rightIndex] = velocityZ[rightInner];
            }

            for (int x = 1; x < Width - 1; x++)
            {
                int botIndex  = Index(x, 0);
                int botInner  = Index(x, 1);
                int topIndex  = Index(x, Height - 1);
                int topInner  = Index(x, Height - 2);

                velocityX[botIndex] = velocityX[botInner];
                velocityZ[botIndex] = OpenEdge(botIndex) ? ambientNorth : 0f;
                velocityX[topIndex] = velocityX[topInner];
                velocityZ[topIndex] = OpenEdge(topIndex) ? ambientNorth : 0f;
            }

            SetCorner(velocityX, velocityZ, Index(0, 0), ambientEast, ambientNorth);
            SetCorner(velocityX, velocityZ, Index(Width - 1, 0), ambientEast, ambientNorth);
            SetCorner(velocityX, velocityZ, Index(0, Height - 1), ambientEast, ambientNorth);
            SetCorner(velocityX, velocityZ, Index(Width - 1, Height - 1), ambientEast, ambientNorth);
        }

        private void SetCorner(float[] velocityX, float[] velocityZ, int corner, float ambientEast, float ambientNorth)
        {
            bool open = OpenEdge(corner);
            velocityX[corner] = open ? ambientEast : 0f;
            velocityZ[corner] = open ? ambientNorth : 0f;
        }

        private bool OpenEdge(int index) => ObstacleMask[index] > 0f && RoofMask[index] <= 0.5f;

        private void ZeroPressureBoundary(float[] pressure)
        {
            for (int x = 0; x < Width; x++)
            {
                pressure[Index(x, 0)] = 0f;
                pressure[Index(x, Height - 1)] = 0f;
            }

            for (int z = 0; z < Height; z++)
            {
                pressure[Index(0, z)] = 0f;
                pressure[Index(Width - 1, z)] = 0f;
            }
        }

        private void ZeroBoundary(float[] field)
        {
            if (field == null || Width < 1 || Height < 1)
            {
                return;
            }

            for (int x = 0; x < Width; x++)
            {
                field[Index(x, 0)] = 0f;
                field[Index(x, Height - 1)] = 0f;
            }

            for (int z = 0; z < Height; z++)
            {
                field[Index(0, z)] = 0f;
                field[Index(Width - 1, z)] = 0f;
            }
        }

        private float SampleVelocityXWithOpenBoundary(float[] source, float x, float z, float ambientWindSpeed)
        {

            return BilinearSample(source, ClampToDomainX(x), ClampToDomainZ(z));
        }

        private float SampleVelocityZWithOpenBoundary(float[] source, float x, float z)
        {
            return BilinearSample(source, ClampToDomainX(x), ClampToDomainZ(z));
        }

        private float ClampToDomainX(float x)
        {
            if (x < 0.5f)
            {
                return 0.5f;
            }

            if (x > Width - 1.5f)
            {
                return Width - 1.5f;
            }

            return x;
        }

        private float ClampToDomainZ(float z)
        {
            if (z < 0.5f)
            {
                return 0.5f;
            }

            if (z > Height - 1.5f)
            {
                return Height - 1.5f;
            }

            return z;
        }

        private void ApplyOpenBoundarySponge(LocalAtmosphereSettings settings)
        {

        }

        private void CopyOpenBoundary(float[] field)
        {
            if (Width < 2 || Height < 2)
            {
                return;
            }

            for (int x = 1; x < Width - 1; x++)
            {
                field[Index(x, 0)] = field[Index(x, 1)];
                field[Index(x, Height - 1)] = field[Index(x, Height - 2)];
            }

            for (int z = 1; z < Height - 1; z++)
            {
                field[Index(0, z)] = field[Index(1, z)];
                field[Index(Width - 1, z)] = field[Index(Width - 2, z)];
            }

            field[Index(0, 0)] = field[Index(1, 1)];
            field[Index(Width - 1, 0)] = field[Index(Width - 2, 1)];
            field[Index(0, Height - 1)] = field[Index(1, Height - 2)];
            field[Index(Width - 1, Height - 1)] = field[Index(Width - 2, Height - 2)];
        }

        private void CopyOpenBoundary(byte[] field)
        {
            if (field == null || Width < 2 || Height < 2) return;
            for (int x = 1; x < Width - 1; x++)
            {
                field[Index(x, 0)] = field[Index(x, 1)];
                field[Index(x, Height - 1)] = field[Index(x, Height - 2)];
            }
            for (int z = 1; z < Height - 1; z++)
            {
                field[Index(0, z)] = field[Index(1, z)];
                field[Index(Width - 1, z)] = field[Index(Width - 2, z)];
            }
            field[Index(0, 0)] = field[Index(1, 1)];
            field[Index(Width - 1, 0)] = field[Index(Width - 2, 1)];
            field[Index(0, Height - 1)] = field[Index(1, Height - 2)];
            field[Index(Width - 1, Height - 1)] = field[Index(Width - 2, Height - 2)];
        }

        private static byte QuantizeOxygen(float value)
        {
            return ClampOxygenPercent(Mathf.RoundToInt(value));
        }

        private static byte ClampOxygenPercent(int value)
        {
            if (value < 0) return 0;
            if (value > 100) return 100;
            return (byte)value;
        }

        private int Index(int x, int z)
        {
            return z * Width + x;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            if (value > 1f)
            {
                return 1f;
            }

            return value;
        }

        private static float ClampNonNegative(float value)
        {
            return value < 0f ? 0f : value;
        }

        private static float ClampTemperature(float value)
        {
            return ClampTemperature(value, null);
        }

        private static float ClampTemperature(float value, LocalAtmosphereSettings settings)
        {
            float minimumTemperature = settings != null ? settings.MinimumTemperatureCelsius : LocalAtmosphereSettings.Default.MinimumTemperatureCelsius;
            if (value < minimumTemperature)
            {
                return minimumTemperature;
            }

            return value;
        }

        private static float ApplyLatentHeatWithBudget(float currentTemperature, float requestedDelta, ref float remainingBudget, LocalAtmosphereSettings settings)
        {
            if (requestedDelta == 0f || remainingBudget <= 0f)
            {
                return currentTemperature;
            }

            float appliedMagnitude = Mathf.Min(Mathf.Abs(requestedDelta), remainingBudget);
            if (appliedMagnitude <= 0f)
            {
                return currentTemperature;
            }

            remainingBudget -= appliedMagnitude;
            return ClampTemperature(currentTemperature + Mathf.Sign(requestedDelta) * appliedMagnitude, settings);
        }

        private static float ClampHumidityModelTemperature(float value, LocalAtmosphereSettings settings)
        {
            float clampedValue = ClampTemperature(value);
            float maxTemperature = settings != null ? settings.MaxHumidityModelTemperatureCelsius : LocalAtmosphereSettings.Default.MaxHumidityModelTemperatureCelsius;
            if (maxTemperature < -50f)
            {
                maxTemperature = -50f;
            }

            if (clampedValue > maxTemperature)
            {
                clampedValue = maxTemperature;
            }

            return clampedValue;
        }

        private static float ClampWindSpeed(float value, float maxWindSpeed)
        {
            if (maxWindSpeed <= 0f)
            {
                return 0f;
            }

            if (value > maxWindSpeed)
            {
                return maxWindSpeed;
            }

            if (value < -maxWindSpeed)
            {
                return -maxWindSpeed;
            }

            return value;
        }

                private void CompressibleSetupPass(float[] vx, float[] vz, float[] alpha, float[] beta, float[] pn,
            float[] rhs, float[] stored, float alphaBase, float sky, float toSolver, float h)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CompressiblePressureSetup))
            {
            if (!TryBurstCompressibleSetup(vx, vz, alpha, beta, pn, rhs, stored, alphaBase, sky, toSolver, h, 0, Height))
            Parallel.For(0, Height, z =>
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f || x == 0 || z == 0 || x == Width - 1 || z == Height - 1)
                    {
                        alpha[i] = 0f; beta[i] = 0f; pn[i] = 0f; rhs[i] = 0f;
                        continue;
                    }
                    alpha[i] = alphaBase;
                    beta[i] = RoofMask[i] <= 0.5f ? sky : 0f;
                    pn[i] = stored[i] * toSolver;
                    float outflow =
                        0.5f * (vx[i] + vx[i + 1]) * FaceOpenX[i] - 0.5f * (vx[i - 1] + vx[i]) * FaceOpenX[i - 1]
                        + 0.5f * (vz[i] + vz[i + Width]) * FaceOpenZ[i] - 0.5f * (vz[i - Width] + vz[i]) * FaceOpenZ[i - Width];
                    rhs[i] = (externalDivergence[i] * ObstacleMask[i] - outflow) / h;
                }
            });
            }
        }

                private void CompressibleSweepPass(float[] read, float[] write, float[] alpha, float[] beta, float[] pn, float[] rhs)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.JacobiExecution))
            {
            if (!TryBurstCompressibleSweep(read, write, alpha, beta, pn, rhs, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f) { write[i] = 0f; continue; }
                    float fl = FaceOpenX[i - 1], fr = FaceOpenX[i], fd = FaceOpenZ[i - Width], fu = FaceOpenZ[i];
                    float diag = fl + fr + fd + fu + alpha[i] + beta[i];
                    if (diag <= 0f) { write[i] = 0f; continue; }
                    write[i] = (rhs[i] + alpha[i] * pn[i] + read[i - 1] * fl + read[i + 1] * fr
                        + read[i - Width] * fd + read[i + Width] * fu) / diag;
                }
            });
            }
        }

                private void CompressibleSorPass(float[] p, float[] alpha, float[] beta, float[] pn, float[] rhs, float[] omegaMap, float[] rowDelta, int color)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.SorPass))
            {
            if (!TryBurstCompressibleSor(p, alpha, beta, pn, rhs, omegaMap, rowDelta, color, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                float rowMax = rowDelta[z];
                for (int x = ((1 + z) & 1) == color ? 1 : 2; x < Width - 1; x += 2)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f) { p[i] = 0f; continue; }
                    float fl = FaceOpenX[i - 1], fr = FaceOpenX[i], fd = FaceOpenZ[i - Width], fu = FaceOpenZ[i];
                    float diag = fl + fr + fd + fu + alpha[i] + beta[i];
                    if (diag <= 0f) { p[i] = 0f; continue; }
                    float gaussSeidel = (rhs[i] + alpha[i] * pn[i] + p[i - 1] * fl + p[i + 1] * fr
                        + p[i - Width] * fd + p[i + Width] * fu) / diag;
                    float change = omegaMap[i] * (gaussSeidel - p[i]);
                    p[i] = p[i] + change;
                    float magnitude = change < 0f ? -change : change;
                    if (magnitude > rowMax) rowMax = magnitude;
                }
                rowDelta[z] = rowMax;
            });
            }
        }

                private void CompressiblePackedSorPass(float[] p, float[] rec, int color)
        {
            if (!TryBurstCompressiblePackedSor(p, rec, color, 1, Height - 1))
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = ((1 + z) & 1) == color ? 1 : 2; x < Width - 1; x += 2)
                {
                    int i = z * Width + x;
                    int r = i * 6;
                    p[i] = rec[r + 5] * p[i] + rec[r + 4] + rec[r] * p[i - 1] + rec[r + 1] * p[i + 1] + rec[r + 2] * p[i - Width] + rec[r + 3] * p[i + Width];
                }
            });
        }
    }
}
