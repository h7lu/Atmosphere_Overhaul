using System.Diagnostics;
using System.Globalization;

namespace AtmosphereOverhaul.Simulation.Global.V2
{

    public sealed partial class AutodriveSession : IDisposable
    {
        internal readonly GlobalAtmosphereV2DryCore Core;
        internal readonly ClimateSupervisor Supervisor;
        private readonly AutodriveRollback rollback;
        private AutodriveWork cumulative, hourWork;
        private double initialEnergy, initialKe, initialMass, hourEnergy, hourLatent, hourEvaporation;
        private double targetHour, lastHourKe, maximumCfl;
        private int allowedStep = 300, healthyHours;

        private const int KeHistoryHours = 48;
        private readonly double[] keHistory = new double[KeHistoryHours];
        private int keHistoryCount, keHistoryIndex;
        private void RecordHourlyKineticEnergy(double ke)
        {
            keHistory[keHistoryIndex] = ke; keHistoryIndex = (keHistoryIndex + 1) % KeHistoryHours;
            keHistoryCount = Math.Min(KeHistoryHours, keHistoryCount + 1);
        }

        private double KineticEnergyYesterdayMaximum()
        {
            double maximum = 0;
            for (int age = 24; age <= KeHistoryHours && age <= keHistoryCount; age++)
                maximum = Math.Max(maximum, keHistory[((keHistoryIndex - age) % KeHistoryHours + KeHistoryHours) % KeHistoryHours]);
            return maximum;
        }
        private int maximumInternalSeconds = 300;
        private long acceptedSteps;
        private bool disposed;
        private int hourRetries;
        private bool terrainBaselineEstablished;
        private readonly double[] previousRain;
        public double SimulationSeconds => Core.State.ElapsedSeconds;

        public AutodriveMode Mode => Supervisor.Mode;
        public string ThermalProfileId => AutodriveThermalProfile.Id;
        public string PhysicsProfileId => "latent" + Core.Moisture.LatentHeatingFraction.ToString("F4", CultureInfo.InvariantCulture)
            + "-drag" + Core.SurfaceDragBaseFactor.ToString("F2", CultureInfo.InvariantCulture)
            + "-windevap-cloudshade10-sedimentation-v2-orography-v1-hillrough-v1"
            + (Core.VectorInvariantMomentum
                ? "-vi-trisk-clust25-v1-hyper" + Core.HyperviscosityRotationalHours.ToString("0.##", CultureInfo.InvariantCulture) + "h"
                    + (Core.KineticEnergyVertexBlend > 0 ? "-keblend" + Core.KineticEnergyVertexBlend.ToString("0.###", CultureInfo.InvariantCulture) : "")
                : "-coriolis-reconstructed-v1")
            + "-geometry-double-v1"
            + (Core.SeasonalSurface ? "-seasonal-v1" : "")
            + (Core.OceanHeatCapacityScale < 1 ? "-oceanC" + Core.OceanHeatCapacityScale.ToString("0.##", CultureInfo.InvariantCulture) : "")
            + (Core.LandHeatCapacityScale < 1 ? "-landC" + Core.LandHeatCapacityScale.ToString("0.##", CultureInfo.InvariantCulture) : "")
            + (Core.PrognosticSeaIce ? "-seaice-v2-energymelt" : "")
            + "-forcerestore-v1-stablex-v1-localsun" + (Core.DryConvectiveAdjustment ? "-dryadjust-v1" : "")
            + "-landsea-v1-wetskin-v1-bulkevap-v1-cloudtau" + Core.CloudOpticalScale.ToString("0.###", CultureInfo.InvariantCulture)
            + "-icelead-v1"
            + (Core.SolarScale != 1 ? "-sun" + Core.SolarScale.ToString("0.###", CultureInfo.InvariantCulture) : "")
            + (Core.AtmosphericRadiation ? "-atmrad-v1-tau" + Core.RadiationDryDepth.ToString("0.##", CultureInfo.InvariantCulture)
                + "k" + Core.RadiationVaporOpacity.ToString("0.###", CultureInfo.InvariantCulture)
                + "c" + Core.RadiationCloudEmissivity.ToString("0.##", CultureInfo.InvariantCulture)
                + "u" + Core.RadiationUpperDepth.ToString("0.##", CultureInfo.InvariantCulture)
                + (Core.RadiationLayerFloor > 0 ? "f" + Core.RadiationLayerFloor.ToString("0.###", CultureInfo.InvariantCulture) : "")
                + (Core.RadiationOpaqueFraction > 0 ? "-2band" + Core.RadiationOpaqueFraction.ToString("0.##", CultureInfo.InvariantCulture)
                    + "d" + Core.RadiationOpaqueDryDepth.ToString("0.##", CultureInfo.InvariantCulture) + "k" + Core.RadiationOpaqueVaporOpacity.ToString("0.###", CultureInfo.InvariantCulture) : "")
                + (Core.RadiationContinuumOpacity > 0 ? "-cont" + Core.RadiationContinuumOpacity.ToString("0.###", CultureInfo.InvariantCulture) : "") : "")
            + (Core.RelaxationScale != 1 ? "-relaxscale" + Core.RelaxationScale.ToString("0.##", CultureInfo.InvariantCulture) : "")
            + (Core.SnowCover ? "-snow-v1" : "")
            + (Core.OceanSeasonalShare != 0.25 ? "-oceanseason" + Core.OceanSeasonalShare.ToString("0.##", CultureInfo.InvariantCulture) : "")
            + (Core.Moisture.FullSurfaceLatent ? "-surflatent-v1" : "") + (Core.OceanTargetDamping ? "-oceantarget-v1" : "")
            + (Core.SeaRestoringDays != 90 ? "-searestore" + Core.SeaRestoringDays.ToString("0.#", CultureInfo.InvariantCulture) + "d" : "")
            + (Core.OceanDiffusivity > 0 ? "-oceanmix" + Core.OceanDiffusivity.ToString("0.#e0", CultureInfo.InvariantCulture)
                + (Core.OceanDiffusivityTaper > 0 ? "cos" + Core.OceanDiffusivityTaper.ToString("0.#", CultureInfo.InvariantCulture) : "") : "")
            + (Core.OceanCirculation ? "-oceancirc-v1-d" + Core.OceanTransportDepthMeters.ToString("0", CultureInfo.InvariantCulture)
                + (Core.OceanEkmanCells ? "-ekman" + (Core.EkmanReturnTemperatureK - 273.15).ToString("0", CultureInfo.InvariantCulture) : "") : "")
            + (Core.Moisture.MoistConvection ? "-moistconv-v1" : "")
            + (GpuWaveDevice.ManagedBackendFactory != null ? "-webgpu-fp32" : "");
        public double LatentHeatingFactor => Core.Moisture.LatentHeatingFraction;

        public string Status { get; private set; }
        public double LastTotalMs { get; private set; }
        public double MeanTemperatureK { get; private set; }
        public double KineticEnergyJ { get; private set; }
        public double PhysicalDefectJ { get; private set; }
        public double HourDynamicsDefectJ { get; private set; }
        public int OriginGameTick { get; private set; }

        public double CalendarOffsetSeconds => Core.SurfaceCalendarOffsetSeconds;

        public bool LegacyClock { get; private set; }

        private const double LegacyCalendarOffsetSeconds = 43200;
        private const double CalendarYearSeconds = 60 * ClimateSupervisor.Day;
        public int Frequency => Core.Mesh.Frequency;
        public int ColumnCount => Core.Mesh.CellCount;

        public double MeshRadiusMeters => Core.Mesh.RadiusMeters;
        public float ColumnOceanFraction(int column) => Core.SurfaceOceanFraction(column);
        public void ColumnCenter(int column, out double x, out double y, out double z)
        {
            x = Core.Mesh.CellCenterX[column]; y = Core.Mesh.CellCenterY[column]; z = Core.Mesh.CellCenterZ[column];
        }

        internal static bool AllowedStep(int seconds) => seconds == 150 || seconds == 180 || seconds == 240 || seconds == 300;

        public AutodriveSession(int frequency, string gpuDirectory, AutodriveMode mode = AutodriveMode.Shadow,
            int originGameTick = 0, byte[] checkpoint = null, bool nativeDynamics = true,
            double latentHeatingFactor = 0.6553, float surfaceDragFactor = 0.65f,
            double hyperviscosityHours = 6, bool vectorInvariantMomentum = true)
        {
            if (frequency < 4 || frequency > 81 || !Enum.IsDefined(typeof(AutodriveMode), mode)) throw new ArgumentOutOfRangeException();
            using var execution = SolverExecutionGate.Enter(CancellationToken.None);
            var mesh = IcosahedralAtmosphereMeshV2.Build(frequency, GlobalAtmosphereV2Constants.PlanetRadiusMeters);
            Core = new GlobalAtmosphereV2DryCore(mesh) { WaveIterationLimit = 320, AutodriveCandidateChecks = true,
                VectorInvariantMomentum = vectorInvariantMomentum,
                HyperviscosityDivergentHours = hyperviscosityHours, HyperviscosityRotationalHours = hyperviscosityHours };
            Supervisor = new ClimateSupervisor { Mode = mode }; OriginGameTick = originGameTick;
            try
            {
                if (checkpoint == null) Core.InitializeAutodrivePerfState((float)(0.015 * Math.Sqrt(11.0 / 19)));
                else Core.InitializeDryRest();
                Core.EnableMoisture();
                Core.Moisture.SetLatentHeatingFraction(latentHeatingFactor);
                Core.SetSurfaceDragBaseFactor(surfaceDragFactor);
                Core.InitializeAutodriveTarget();
                rollback = new AutodriveRollback(Core); previousRain = new double[mesh.CellCount];
                Core.Cyclones = new SubgridCycloneLayer(Core);
                if (checkpoint != null) RestoreCheckpoint(checkpoint);
                Core.Cyclones.SyncClock();
                if (gpuDirectory != null)
                {
                    Core.EnableGpuWaves(gpuDirectory);
                    if (nativeDynamics) Core.EnableGpuDynamics(gpuDirectory);
                }
                Core.AutodriveInventory(out double mean, out double ke, out double mass);
                MeanTemperatureK = mean; KineticEnergyJ = ke;
                if (checkpoint == null)
                { initialEnergy = DiluteEnergy(); initialKe = lastHourKe = ke; initialMass = mass; }
                Status = "ready; thermal=" + ThermalProfileId + "; physics=" + PhysicsProfileId + "; " + Supervisor.Reason;
            }
            catch { Core.ReleaseGpuWaves(); throw; }
        }

        public void AlignClock(int frameTick, int originFrameTick, int ticksPerHour, double calendarSecondsAtOrigin)
        {
            if (targetHour != 0) throw new InvalidOperationException("Align the clock only at a completed hour.");
            if (ticksPerHour <= 0 || frameTick < originFrameTick || (frameTick - originFrameTick) % ticksPerHour != 0)
                throw new ArgumentOutOfRangeException(nameof(frameTick));
            double elapsed = (double)((frameTick - originFrameTick) / ticksPerHour) * 3600;
            if (elapsed < SimulationSeconds) throw new InvalidOperationException("Model clock would move backwards.");
            Core.State.ElapsedSeconds = elapsed;
            OriginGameTick = originFrameTick;
            double offset = calendarSecondsAtOrigin % CalendarYearSeconds;
            Core.SurfaceCalendarOffsetSeconds = offset < 0 ? offset + CalendarYearSeconds : offset;
            LegacyClock = false;
            Core.Cyclones.SyncClock();
        }

        public void SetMode(AutodriveMode mode)
        {
            if (!Enum.IsDefined(typeof(AutodriveMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            if (targetHour != 0) throw new InvalidOperationException("Change supervisor only at a completed hour.");
            Supervisor.Mode = mode;

            Supervisor.ThermalKPerDay = 0;
        }

        public void ConfigureSurface(AutodriveSurface surface, bool initializeDynamic)
        {
            if (disposed || targetHour != 0) throw new InvalidOperationException("Configure the surface only at a completed model hour.");
            Core.ConfigureSurface(surface, initializeDynamic); cachedView = null;
            if (initializeDynamic || !terrainBaselineEstablished)
            {
                Core.AutodriveInventory(out double mean, out double ke, out double mass);
                MeanTemperatureK = mean; KineticEnergyJ = ke;
                initialEnergy = DiluteEnergy(); initialKe = lastHourKe = ke; initialMass = mass;
                PhysicalDefectJ = HourDynamicsDefectJ = 0;
                cumulative = default; terrainBaselineEstablished = true;
                Supervisor.ResetForThermalProfileMigration();
                Supervisor.InitializeEnergyFromCheckpoint(0, SimulationSeconds >= 60 * ClimateSupervisor.Day);
            }
        }

        public void AdvanceHour(CancellationToken cancellation)
        {
            if (disposed) throw new ObjectDisposedException(nameof(AutodriveSession));
            using var execution = SolverExecutionGate.Enter(cancellation);
            var timer = Stopwatch.StartNew();
            if (targetHour == 0)
            {
                targetHour = SimulationSeconds + 3600; hourWork = default; hourEnergy = Core.MeasureBudgetEnergy(); cachedView = null;
                hourLatent = Core.Moisture.LatentDryWorkJ; hourEvaporation = Core.Moisture.Evaporated;
                maximumCfl = 0; hourRetries = 0;
                Array.Copy(Core.Moisture.RainKg, previousRain, previousRain.Length);
            }

            while (SimulationSeconds < targetHour - 0.001)
            {
                cancellation.ThrowIfCancellationRequested();
                int dt = Math.Min(allowedStep, (int)Math.Round(targetHour - SimulationSeconds));
                rollback.Capture(Core);
                try
                {
                    double adaptive = Supervisor.Mode == AutodriveMode.BoundedThermal ? Supervisor.ThermalKPerDay : 0;
                    Core.RefreshCloudOptics = true;
                    AutodriveWork work = Core.ApplyAutodriveSources(dt * 0.5, adaptive);
                    Core.Moisture.TakeBoostWork();
                    Core.StepImplicit(dt, cancellation);
                    work.External += Core.Moisture.TakeBoostWork();
                    work.Add(Core.ApplyAutodriveSources(dt * 0.5, adaptive));
                    double cfl = Core.ValidateAutodriveState(Core.State, dt);
                    cancellation.ThrowIfCancellationRequested();
                    cumulative.Add(work); hourWork.Add(work); acceptedSteps++;
                    Core.Gas.AccumulateStep(Core.Moisture);
                    maximumCfl = Math.Max(maximumCfl, cfl);
                    if (cfl > 0.6) { allowedStep = 150; healthyHours = 0; }
                }
                catch (OperationCanceledException) { rollback.Restore(Core); throw; }
                catch (InvalidOperationException ex)
                {
                    rollback.Restore(Core); healthyHours = 0; Supervisor.ThermalKPerDay = 0;
                    if (dt > 150 && hourRetries < 3) { allowedStep = 150; hourRetries++; continue; }
                    Status = "stopped at last accepted state; minimum step failed: " + ex.Message;
                    throw new InvalidOperationException(Status, ex);
                }
                catch { rollback.Restore(Core); throw; }
            }
            Core.UpdateSlowSurface();
            Core.Gas.StepHour(SimulationSeconds - 3600, Core.Moisture.RainKg, previousRain);
            Core.AutodriveInventory(out double mean, out double ke, out double mass);
            MeanTemperatureK = mean; KineticEnergyJ = ke;
            double water = (MoistPhysics.Sum(Core.Moisture.Vapor) + MoistPhysics.Sum(Core.Moisture.Cloud)
                + Core.Moisture.Precipitated - Core.Moisture.Evaporated - Core.Moisture.InitialWater) / Core.Moisture.InitialWater;
            if (!AutodriveMath.Finite(water + mean + ke + mass) || Math.Abs(water) > 1e-8 || Math.Abs(mass / initialMass - 1) > 1e-6)
                throw new InvalidOperationException("Autodrive hourly inventory guard failed; no frame may be published.");
            double diluteEnergy = DiluteEnergy();
            PhysicalDefectJ = diluteEnergy - initialEnergy - Core.Moisture.LatentHeat * Core.Moisture.Evaporated - cumulative.Total;
            HourDynamicsDefectJ = Core.MeasureBudgetEnergy() - hourEnergy - hourWork.Total - (Core.Moisture.LatentDryWorkJ - hourLatent);

            double yesterdayMaximum = KineticEnergyYesterdayMaximum();
            bool healthy = hourRetries == 0 && maximumCfl < 0.6
                && (yesterdayMaximum <= 0 || ke < 1.3 * yesterdayMaximum)
                && Math.Abs(HourDynamicsDefectJ) < 0.05 * Math.Max(ke, lastHourKe);
            if (healthy) healthyHours++; else { healthyHours = 0; Supervisor.ThermalKPerDay = 0; allowedStep = 150; }
            if (healthyHours >= 48) allowedStep = maximumInternalSeconds;
            double energyK = (diluteEnergy - initialEnergy)
                / (initialMass * GlobalAtmosphereV2Constants.SpecificHeatDryAir);
            Supervisor.ObserveHour(mean, energyK, ke / initialKe, healthy, SimulationSeconds);
            RecordHourlyKineticEnergy(ke);
            lastHourKe = ke; targetHour = 0;

            var cyclones = Core.Cyclones;
            if (cyclones.Storms.Count > 0 || cyclones.Genesis) cyclones.UpdateHour(CreateView());
            else cyclones.SyncClock();
            Status = (healthy ? "healthy; " : "degraded; ") + "thermal=" + ThermalProfileId
                + "; physics=" + PhysicsProfileId + "; " + Supervisor.Reason;
            LastTotalMs = timer.Elapsed.TotalMilliseconds;
        }
        private double DiluteEnergy() => Core.MeasureBudgetEnergy() + Core.Moisture.LatentHeat * MoistPhysics.Sum(Core.Moisture.Vapor);

        public byte[] CreateCheckpoint()
        {
            if (targetHour != 0) throw new InvalidOperationException("Only complete-hour checkpoints may be published.");
            return AutodriveCheckpoint.Pack(w =>
            {
                w.Write(16); w.Write(ClimateSupervisor.Profile); w.Write(AutodriveThermalProfile.Id);
                w.Write(Frequency); w.Write(OriginGameTick);
                w.Write(SimulationSeconds); w.Write(acceptedSteps); w.Write(allowedStep); w.Write(healthyHours); w.Write(maximumInternalSeconds);
                w.Write(initialEnergy); w.Write(initialKe); w.Write(initialMass); w.Write(lastHourKe); w.Write(terrainBaselineEstablished);
                w.Write(Core.SurfaceCalendarOffsetSeconds);
                w.Write(keHistoryCount); w.Write(keHistoryIndex);
                for (int i = 0; i < KeHistoryHours; i++) w.Write(keHistory[i]);
                cumulative.Write(w); Supervisor.Write(w);
                AutodriveCheckpoint.WriteArray(w, Core.State.SurfacePressurePascals);
                AutodriveCheckpoint.WriteArray(w, Core.State.PotentialTemperatureKelvin);
                AutodriveCheckpoint.WriteArray(w, Core.State.EdgeNormalWindMetersPerSecond);
                Core.Moisture.WriteCheckpoint(w, rollback.Moist);
                AutodriveCheckpoint.WriteArray(w, previousRain);
                Core.WriteExternalInputs(w);
                Core.WriteSlowSurface(w);
                Core.Cyclones.Write(w);
                AutodriveCheckpoint.WriteArray(w, Core.Moisture.SurfaceDeepTemperature);
                AutodriveCheckpoint.WriteArray(w, Core.Moisture.SurfaceLandTemperature);
                AutodriveCheckpoint.WriteArray(w, Core.Moisture.SurfaceSeaTemperature);
                AutodriveCheckpoint.WriteArray(w, Core.Moisture.SurfaceSeaDeepTemperature);
                AutodriveCheckpoint.WriteArray(w, Core.Moisture.SurfaceIceTemperature);
                Core.WriteSnow(w);
                Core.Gas.Write(w);
            });
        }
        private void RestoreCheckpoint(byte[] bytes)
        {
            bool migratedLegacyProfile = false, annualReferenceMigration = false, underIceMigration = false;
            AutodriveCheckpoint.Unpack(bytes, r =>
            {
                int schema = r.ReadInt32(); string profile = r.ReadString();
                if (schema >= 3 && schema <= 16)
                {
                    if ((profile != ClimateSupervisor.Profile && profile != ClimateSupervisor.PreviousProfile)
                        || r.ReadString() != AutodriveThermalProfile.Id)
                        throw new InvalidDataException("Incompatible autodrive thermal profile.");
                    migratedLegacyProfile = profile != ClimateSupervisor.Profile;
                }
                else if (schema != 2 || profile != ClimateSupervisor.LegacyProfile)
                    throw new InvalidDataException("Incompatible autodrive checkpoint profile.");
                else migratedLegacyProfile = true;
                if (r.ReadInt32() != Frequency) throw new InvalidDataException("Incompatible autodrive checkpoint mesh.");
                OriginGameTick = r.ReadInt32(); Core.State.ElapsedSeconds = r.ReadDouble(); acceptedSteps = r.ReadInt64();
                allowedStep = r.ReadInt32(); healthyHours = r.ReadInt32(); maximumInternalSeconds = r.ReadInt32(); initialEnergy = r.ReadDouble(); initialKe = r.ReadDouble();
                initialMass = r.ReadDouble(); lastHourKe = r.ReadDouble();
                terrainBaselineEstablished = schema >= 6 && r.ReadBoolean();
                Core.SurfaceCalendarOffsetSeconds = schema >= 7 ? r.ReadDouble() : LegacyCalendarOffsetSeconds;
                keHistoryCount = keHistoryIndex = 0; Array.Clear(keHistory, 0, KeHistoryHours);
                if (schema >= 9)
                {
                    keHistoryCount = r.ReadInt32(); keHistoryIndex = r.ReadInt32();
                    for (int i = 0; i < KeHistoryHours; i++) keHistory[i] = r.ReadDouble();
                    if (keHistoryCount < 0 || keHistoryCount > KeHistoryHours || keHistoryIndex < 0 || keHistoryIndex >= KeHistoryHours)
                        throw new InvalidDataException("Invalid checkpoint kinetic-energy history.");
                }
                LegacyClock = schema < 7;
                if (!AutodriveMath.Finite(Core.SurfaceCalendarOffsetSeconds) || Core.SurfaceCalendarOffsetSeconds < 0
                    || Core.SurfaceCalendarOffsetSeconds >= CalendarYearSeconds)
                    throw new InvalidDataException("Invalid checkpoint calendar offset.");
                cumulative.Read(r, schema >= 4); Supervisor.Read(r, schema >= 5, schema >= 8, schema >= 11);
                if (!AutodriveMath.Finite(SimulationSeconds) || SimulationSeconds < 0 || SimulationSeconds % 3600 != 0
                    || acceptedSteps < 0 || !AllowedStep(allowedStep) || healthyHours < 0
                    || !AllowedStep(maximumInternalSeconds) || allowedStep > maximumInternalSeconds
                    || !AutodriveMath.Finite(initialEnergy + initialKe + initialMass + lastHourKe)
                    || initialEnergy <= 0 || initialKe <= 0 || initialMass <= 0 || lastHourKe < 0)
                    throw new InvalidDataException("Invalid checkpoint clock/inventory.");
                AutodriveCheckpoint.ReadArray(r, Core.State.SurfacePressurePascals);
                AutodriveCheckpoint.ReadArray(r, Core.State.PotentialTemperatureKelvin);
                AutodriveCheckpoint.ReadArray(r, Core.State.EdgeNormalWindMetersPerSecond);
                Core.Moisture.ReadCheckpoint(r, rollback.Moist); AutodriveCheckpoint.ReadArray(r, previousRain);
                if (schema >= 4) Core.ReadExternalInputs(r);
                if (schema >= 8) Core.ReadSlowSurface(r);
                else annualReferenceMigration = true;
                if (schema >= 10) Core.Cyclones.Read(r);

                if (schema >= 11) AutodriveCheckpoint.ReadArray(r, Core.Moisture.SurfaceDeepTemperature);
                if (schema >= 12)
                {
                    AutodriveCheckpoint.ReadArray(r, Core.Moisture.SurfaceLandTemperature);
                    AutodriveCheckpoint.ReadArray(r, Core.Moisture.SurfaceSeaTemperature);
                    AutodriveCheckpoint.ReadArray(r, Core.Moisture.SurfaceSeaDeepTemperature);
                }
                else annualReferenceMigration = true;
                underIceMigration = schema < 13;

                if (schema >= 14) AutodriveCheckpoint.ReadArray(r, Core.Moisture.SurfaceIceTemperature);
                else
                    for (int c = 0; c < Core.Moisture.SurfaceSeaTemperature.Length; c++)
                    {
                        double skin = Core.Moisture.SurfaceSeaTemperature[c];
                        Core.Moisture.SurfaceIceTemperature[c] = Math.Min(skin, 273.15);
                        Core.Moisture.SurfaceSeaTemperature[c] = Core.HasPendingIce(c) ? 271.35 : Math.Max(skin, 271.35);
                    }

                if (schema >= 15) Core.ReadSnow(r);

                if (schema >= 16) Core.Gas.Read(r);
                foreach (double[] field in new[] { Core.Moisture.SurfaceDeepTemperature, Core.Moisture.SurfaceLandTemperature,
                    Core.Moisture.SurfaceSeaTemperature, Core.Moisture.SurfaceSeaDeepTemperature, Core.Moisture.SurfaceIceTemperature })
                    foreach (double t in field)
                        if (!AutodriveMath.Finite(t) || t < 150 || t > 360) throw new InvalidDataException("Invalid checkpoint surface temperature.");
            });
            Core.ReconstructHydrostaticState(); Core.ValidateAutodriveState(Core.State, 0);
            if (migratedLegacyProfile)
            {
                Supervisor.ResetForThermalProfileMigration();
                double energyK = (DiluteEnergy() - initialEnergy)
                    / (initialMass * GlobalAtmosphereV2Constants.SpecificHeatDryAir);
                Supervisor.InitializeEnergyFromCheckpoint(energyK, SimulationSeconds >= 60 * ClimateSupervisor.Day);
            }
            if (annualReferenceMigration) Supervisor.RestartAnnualEnergyReference();
            Core.PendingUnderIceRaise = underIceMigration;
        }

        public bool AtCompletedHour => targetHour == 0;

        public int SeedCyclone(double latitudeRadians, double longitudeRadians, double maximumWindMps, string origin)
        {
            if (disposed || targetHour != 0) throw new InvalidOperationException("Seed a cyclone only at a completed model hour.");
            if (!AutodriveMath.Finite(latitudeRadians + longitudeRadians) || !(maximumWindMps >= 15 && maximumWindMps <= 90))
                throw new ArgumentOutOfRangeException(nameof(maximumWindMps));
            var storm = Core.Cyclones.Spawn(latitudeRadians, longitudeRadians, maximumWindMps, origin ?? "seed");
            Core.Cyclones.Environment(CreateView(), storm);
            return storm.Id;
        }

        public double LowestLayerHeatingWatts(int column, double kelvinPerHour, double targetCelsius)
        {
            if (disposed || (uint)column >= (uint)ColumnCount || kelvinPerHour == 0 || double.IsNaN(kelvinPerHour)) return 0;

            return ThermostatControl(column, kelvinPerHour, targetCelsius) * GlobalAtmosphereV2Constants.SpecificHeatDryAir
                * Core.Moisture.Mass(Core.State, 7, column) * kelvinPerHour / 3600;
        }

        public double ThermostatControl(int column, double kelvinPerHour, double targetCelsius)
        {
            if (disposed || (uint)column >= (uint)ColumnCount || double.IsNaN(targetCelsius)) return 1;
            int bottom = 7 * ColumnCount + column; double ps = Core.State.SurfacePressurePascals[column];
            double lowerCelsius = TenMeterDiagnostics.TemperatureK(Core.State.PotentialTemperatureKelvin[bottom], ps, Core.Moisture.SurfaceLandTemperature[column]) - 273.15;
            return Math.Max(0, Math.Min(1, kelvinPerHour > 0 ? targetCelsius - lowerCelsius : lowerCelsius - targetCelsius));
        }

        public double LowestLayerHeatCapacity(int column)
            => GlobalAtmosphereV2Constants.SpecificHeatDryAir * Core.Moisture.Mass(Core.State, 7, column);

        public double ColumnLandSkinHeatCapacity(int column) => (uint)column < (uint)ColumnCount ? Core.LandSkinHeatCapacity(column) : 0;
        public double ColumnAreaSquareMeters(int column) => (uint)column < (uint)ColumnCount ? Core.Mesh.CellAreaSquareMeters[column] : 0;

        public double VanillaColumnTemperatureCelsius(int column)
            => disposed || (uint)column >= (uint)ColumnCount ? double.NaN : Core.VanillaSurfaceTargetK(column) - 273.15;

        public float ColumnElevationMeters(int column) => (uint)column < (uint)ColumnCount ? Core.SurfaceElevationAt(column) : 0f;

        public double CycloneTranslationScale
        {
            get => Core.Cyclones.TranslationScale;
            set { if (!(value >= 0.25 && value <= 5)) throw new ArgumentOutOfRangeException(nameof(value)); Core.Cyclones.TranslationScale = value; }
        }

        public double CycloneGenesisPerDay
        {
            get => Core.Cyclones.GenesisPerDay;
            set { if (!(value >= 0 && value <= 10)) throw new ArgumentOutOfRangeException(nameof(value)); Core.Cyclones.GenesisPerDay = value; }
        }

        public int CycloneMaxStorms
        {
            get => Core.Cyclones.MaxStorms;
            set { if (value < 0 || value > 32) throw new ArgumentOutOfRangeException(nameof(value)); Core.Cyclones.MaxStorms = value; }
        }

        private float[] oceanColumnEast, oceanColumnNorth;
        public void OceanCurrentSmoothed(float latitudeRadians, float longitudeRadians, int nearColumn, out float east, out float north)
        {
            var mesh = Core.Mesh; int n = mesh.CellCount;
            if (oceanColumnEast == null)
            {
                oceanColumnEast = new float[n]; oceanColumnNorth = new float[n];
                for (int c = 0; c < n; c++) { Core.OceanCurrentAt(c, out double e, out double nn); oceanColumnEast[c] = (float)e; oceanColumnNorth[c] = (float)nn; }
            }
            double x = Math.Cos(latitudeRadians) * Math.Cos(longitudeRadians), y = Math.Sin(latitudeRadians), z = Math.Cos(latitudeRadians) * Math.Sin(longitudeRadians);

            int stamp = BeginRingWalk(nearColumn);
            int ringStart = 0, ringEnd = 1;
            for (int r = 0; r < 2; r++)
            {
                for (int k = ringStart; k < ringEnd; k++)
                {
                    int c = ringCells[k];
                    for (int s = mesh.CellEdgeOffsets[c]; s < mesh.CellEdgeOffsets[c + 1]; s++)
                    {
                        int edge = mesh.CellEdgeIds[s]; int o = mesh.EdgeCellA[edge] == c ? mesh.EdgeCellB[edge] : mesh.EdgeCellA[edge];
                        if (ringMark[o] != stamp) { ringMark[o] = stamp; AppendRingCell(o); }
                    }
                }
                ringStart = ringEnd; ringEnd = ringCount;
            }
            double se = 0, sn = 0, sw = 0, sigma = 90000.0 / mesh.RadiusMeters;
            for (int k = 0; k < ringCount; k++)
            {
                int c = ringCells[k];
                double cx = mesh.CellCenterX[c], cy = mesh.CellCenterY[c], cz = mesh.CellCenterZ[c], norm = Math.Sqrt(cx * cx + cy * cy + cz * cz);
                double angle = Math.Acos(Math.Max(-1, Math.Min(1, (x * cx + y * cy + z * cz) / norm)));
                double w = Math.Exp(-0.5 * (angle / sigma) * (angle / sigma));
                se += w * oceanColumnEast[c]; sn += w * oceanColumnNorth[c]; sw += w;
            }
            east = sw > 0 ? (float)(se / sw) : 0; north = sw > 0 ? (float)(sn / sw) : 0;
        }

        public bool AtmosphericRadiation
        {
            get => Core.AtmosphericRadiation;
            set => Core.ApplyRadiationPreset(value);
        }

                public double SolarScale
        {
            get => Core.SolarScale;
            set => Core.SolarScale = Math.Max(0.5, Math.Min(1.5, value));
        }

                public static double SolarScaleForPlanetTemperature(int step) => 1 + 0.15 * (Math.Max(0, Math.Min(6, step)) - 3) / 3.0;

        public bool MoistConvection
        {
            get => Core.Moisture.MoistConvection;
            set => Core.Moisture.MoistConvection = value;
        }

        public bool CycloneDetectionGenesis
        {
            get => Core.Cyclones.DetectionGenesis;
            set => Core.Cyclones.DetectionGenesis = value;
        }

        public bool CycloneGenesis
        {
            get => Core.Cyclones.Genesis;
            set { if (targetHour != 0) throw new InvalidOperationException("Change genesis only at a completed hour."); Core.Cyclones.Genesis = value; }
        }

        public AutodriveCyclone[] Cyclones
        {
            get
            {
                var list = Core.Cyclones.Storms; var result = new AutodriveCyclone[list.Count];
                for (int i = 0; i < list.Count; i++) result[i] = Describe(list[i]);
                return result;
            }
        }

        private static AutodriveCyclone Describe(SubgridCyclone s) => new AutodriveCyclone
        {
            Id = s.Id, AgeHours = s.AgeHours, Origin = s.Origin,
            LatitudeRadians = Math.Asin(Math.Max(-1, Math.Min(1, s.Y))), LongitudeRadians = Math.Atan2(s.Z, s.X),
            DisplayLatitudeRadians = Math.Asin(Math.Max(-1, Math.Min(1, s.ModelFound ? s.ModelY : s.Y))),
            DisplayLongitudeRadians = s.ModelFound ? Math.Atan2(s.ModelZ, s.ModelX) : Math.Atan2(s.Z, s.X),
            MaximumWindMps = s.Vmax, PotentialMps = s.Potential, OuterExponent = s.OuterExponent, Weight = s.Weight, RadiusMaxKm = s.RadiusMaxKm, OuterKm = s.RotationOuterKm,
            MotionEastMps = s.MotionEast, MotionNorthMps = s.MotionNorth, SeaSurfaceK = s.Sst, ShearMps = s.Shear,
            MidHumidity = s.MidHumidity, Ocean = s.Ocean,
            HourRainKg = s.LastHourRainKg, HourLatentJ = s.LastHourLatentJ, HourNudgeJ = s.LastHourNudgeJ
        };

        public void Dispose() { if (disposed) return; disposed = true; Core.ReleaseGpuWaves(); GC.SuppressFinalize(this); }
        ~AutodriveSession() { Core?.ReleaseGpuWaves(); }
    }
}
