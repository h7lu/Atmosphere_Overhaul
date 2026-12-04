extern alias Perf81;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using AtmosphereOverhaul.RimWorld;
using AutodriveSession = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveSession;
using AutodriveGpuBackend = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveGpuBackend;
using AutodriveMode = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveMode;
using AutodriveSurface = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveSurface;
using AutodriveExternalInputs = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveExternalInputs;
using TenMeterDiagnostics = Perf81::AtmosphereOverhaul.Simulation.Global.V2.TenMeterDiagnostics;
using AtmosphereOverhaul.RimWorld.Global;

namespace AtmosphereOverhaul.Simulation.Global
{
    public sealed class GpuAutodriveGlobalClimateEngine : IGlobalClimateEngine
    {
        private static string root;

        public static string InitializationError { get; private set; }
        public static string Platform => AutodriveGpuBackend.Platform;
        public static string LastDevice => AutodriveGpuBackend.LastDevice;

        public static string ModRoot => root;

        private static byte[] adaptationSource;
        public static void SetAdaptationSource(byte[] checkpoint) { adaptationSource = checkpoint; }

        public static void Initialize(string modRoot)
        {
            root = modRoot;
            try
            {
                string library = AutodriveGpuBackend.UseWebGpu(Path.Combine(modRoot, "1.6", "Native", "WebGpu"));
                Verse.Log.Message("[AtmosphereOverhaul] GPU climate engine: WebGPU/FP32 (" + library + "; " + Platform + ")");
            }
            catch (Exception ex)
            {
                InitializationError = ex.Message;
                Verse.Log.Error("[AtmosphereOverhaul] WebGPU climate engine unavailable: " + ex.Message);
            }
        }
        public GlobalClimateEngineMode Mode { get { return GlobalClimateEngineMode.GpuAutodrive; } }
        public object CreateWorkspace() { return new Workspace(); }

        private sealed class Workspace : IGlobalClimateWorkspace
        {
            internal readonly CancellationTokenSource Cancellation = new CancellationTokenSource();
            internal AutodriveSession Session;
            internal int[] Columns;
            internal int[] IceColumns;
            internal int[] PublicationColumns;
            internal float[] PublicationWeights;
            internal byte[] PublicationCounts;
            internal GlobalClimateTileCache Cache;
            internal double[] ColumnTileArea;
            internal float[] ColumnElevation;

            internal string SetupTimings;
            public void Cancel() { Cancellation.Cancel(); }
            public void Dispose() { Session?.Dispose(); Cancellation.Dispose(); }
            internal Perf81::AtmosphereOverhaul.Simulation.Global.V2.FrontDetector FrontDetector;

            internal int[] ColumnTileOffsets, ColumnTileIds, ColumnNeighborOffsets, ColumnNeighborIds, GasMark;
            internal int GasStamp, WorldSeed, GasSourceDay = -1;
            internal bool GasLogged;
            internal readonly System.Collections.Generic.List<int> GasColumns = new System.Collections.Generic.List<int>();
            internal readonly System.Collections.Generic.List<int> GasTileList = new System.Collections.Generic.List<int>();
            internal readonly System.Collections.Generic.List<byte> GasValueList = new System.Collections.Generic.List<byte>();

            internal readonly System.Collections.Generic.SortedDictionary<int, System.Collections.Generic.List<TrackPoint>> CycloneTracks
                = new System.Collections.Generic.SortedDictionary<int, System.Collections.Generic.List<TrackPoint>>();
            internal bool TracksSeeded;

            internal readonly System.Collections.Generic.Dictionary<int, CycloneDisplayMemory> CycloneDisplay
                = new System.Collections.Generic.Dictionary<int, CycloneDisplayMemory>();

            internal readonly System.Collections.Generic.Dictionary<long, int[]> DeviceColumns
                = new System.Collections.Generic.Dictionary<long, int[]>();
            internal readonly System.Collections.Generic.Dictionary<long, int[]> DeviceRings
                = new System.Collections.Generic.Dictionary<long, int[]>();
        }

        internal struct TrackPoint
        {
            public float Latitude, Longitude;
            public byte Category;
        }

        private const int TrackIntervalHours = 6;

        private static void SeedTracks(Workspace owned, GlobalWeatherSystems systems)
        {
            owned.CycloneTracks.Clear();
            if (systems == null) return;
            for (int t = 0; t < systems.TrackCount; t++)
            {
                var list = new System.Collections.Generic.List<TrackPoint>();
                for (int i = systems.TrackStart[t]; i < systems.TrackStart[t + 1] - 1; i++)
                    list.Add(new TrackPoint { Latitude = systems.TrackLatitudeRadians[i], Longitude = systems.TrackLongitudeRadians[i], Category = systems.TrackCategory[i] });
                owned.CycloneTracks[systems.TrackId[t]] = list;
            }
        }

        private static void PublishTracks(Workspace owned, Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone[] storms,
            long hour, GlobalWeatherSystems systems)
        {
            var alive = new System.Collections.Generic.HashSet<int>();
            foreach (var storm in storms) alive.Add(storm.Id);
            var dead = new System.Collections.Generic.List<int>();
            foreach (int id in owned.CycloneTracks.Keys) if (!alive.Contains(id)) dead.Add(id);
            foreach (int id in dead) owned.CycloneTracks.Remove(id);
            var lat = new System.Collections.Generic.List<float>(); var lon = new System.Collections.Generic.List<float>();
            var cat = new System.Collections.Generic.List<byte>(); var ids = new System.Collections.Generic.List<int>();
            var starts = new System.Collections.Generic.List<int> { 0 };
            var windKm = new System.Collections.Generic.List<float>(); var eyeKm = new System.Collections.Generic.List<float>();
            var byId = new System.Collections.Generic.SortedDictionary<int, Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone>();
            foreach (var storm in storms) byId[storm.Id] = storm;
            foreach (var pair in byId)
            {
                var storm = pair.Value;
                var now = new TrackPoint
                {
                    Latitude = (float)storm.DisplayLatitudeRadians, Longitude = (float)storm.DisplayLongitudeRadians,
                    Category = (byte)Perf81::AtmosphereOverhaul.Simulation.Global.V2.FrontDetector.CycloneCategory(storm.MaximumWindMps)
                };
                if (!owned.CycloneTracks.TryGetValue(storm.Id, out var list))
                {
                    list = new System.Collections.Generic.List<TrackPoint>();
                    owned.CycloneTracks[storm.Id] = list;
                }
                if (list.Count == 0 || hour % TrackIntervalHours == 0) list.Add(now);
                ids.Add(storm.Id);
                foreach (var point in list) { lat.Add(point.Latitude); lon.Add(point.Longitude); cat.Add(point.Category); }
                lat.Add(now.Latitude); lon.Add(now.Longitude); cat.Add(now.Category);
                starts.Add(lat.Count);
                windKm.Add((float)GaleRadiusKm(storm));
                eyeKm.Add(owned.CycloneDisplay.TryGetValue(storm.Id, out var display) ? (float)display.EyeKm : 0f);
            }
            systems.TrackCount = ids.Count; systems.TrackId = ids.ToArray(); systems.TrackStart = starts.ToArray();
            systems.TrackLatitudeRadians = lat.ToArray(); systems.TrackLongitudeRadians = lon.ToArray(); systems.TrackCategory = cat.ToArray();
            systems.TrackWindKm = windKm.ToArray(); systems.TrackEyeKm = eyeKm.ToArray();
        }

        private const double GaleWindMps = 17.5;
        private static double GaleRadiusKm(Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone storm)
        {
            double start = storm.DisplayRmwKm;
            if (storm.DisplayWindMps(start) < GaleWindMps) return 0;
            double reach = start;
            for (double km = start; km <= 4400; km += 10)
            {
                if (storm.DisplayWindMps(km) < GaleWindMps) break;
                reach = km;
            }
            return reach;
        }

        private sealed class CycloneDisplayMemory
        {
            public double PeakWind, EyeOpenness, Organization, EyeKm, RingScale, LastHour;
            public bool EyeOpen;
            public Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone Last;
        }

        public void FillFrame(GlobalClimateTileCache cache, GlobalAtmosphereFrame frame, GlobalAtmosphereFrame previousFrame, object workspace)
        {
            var wall = Stopwatch.StartNew();
            var owned = workspace as Workspace;
            if (owned == null) throw new ArgumentException("GPU autodrive needs its owned workspace.");
            owned.Cancellation.Token.ThrowIfCancellationRequested();
            bool initializeSurfaceDynamic = false;
            double startPackage = -1, startSession = -1, startMapping = -1, startStencils = -1, startSurface = -1, startIce = -1,
                startCurrents = -1, startGas = -1, setupEnd = -1;
            if (owned.Session == null)
            {
                startPackage = wall.Elapsed.TotalMilliseconds;
                if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("GPU autodrive assets were not initialized.");
                if (InitializationError != null) throw new InvalidOperationException("WebGPU engine unavailable: " + InitializationError);
                byte[] checkpoint = previousFrame != null && previousFrame.EngineMode == Mode ? previousFrame.EngineCheckpoint : null;
                if (previousFrame != null && previousFrame.EngineMode == Mode && checkpoint == null)
                    throw new InvalidDataException("GPU frame has no restart state; refusing a silent climate reset.");
                AtmosphereOverhaulSettings settings = AtmosphereOverhaulMod.Settings;
                double latentHeatingFactor = settings != null ? settings.globalLatentHeatingFactor : 0.6553;
                float surfaceDragFactor = settings != null ? settings.globalSurfaceDragFactor : 0.45f;
                double hyperviscosityHours = settings != null ? settings.globalHyperviscosityHours : 6.0;

                if (checkpoint == null && previousFrame == null)
                {
                    string frameCacheReport = null;
                    byte[] stored = Interlocked.Exchange(ref adaptationSource, null);
                    if (stored != null)
                    {
                        checkpoint = AtmosphereOverhaul.RimWorld.Global.AtmosphereFrameCacheLibrary.TryBuildAdaptedCheckpoint(
                            cache, stored, frame.FrameTick, latentHeatingFactor, surfaceDragFactor, out frameCacheReport);
                        if (frameCacheReport != null) Verse.Log.Message("[AtmosphereOverhaul] Stored atmosphere: " + frameCacheReport);
                        frameCacheReport = null;
                    }
                    if (checkpoint == null)
                        checkpoint = AtmosphereOverhaul.RimWorld.Global.AtmosphereFrameCacheLibrary.TryBuildStartCheckpoint(
                            cache, frame.FrameTick, latentHeatingFactor, surfaceDragFactor, out frameCacheReport);
                    if (frameCacheReport != null) Verse.Log.Message("[AtmosphereOverhaul] New world atmosphere: " + frameCacheReport);
                }
                startSession = wall.Elapsed.TotalMilliseconds;
                owned.Session = new AutodriveSession(81, Path.Combine(root, "1.6", "Native", "WebGpu"),
                    AutodriveMode.BoundedThermal, frame.FrameTick, checkpoint, true,
                    latentHeatingFactor, surfaceDragFactor, hyperviscosityHours);
                initializeSurfaceDynamic = checkpoint == null;
                owned.Session.CycloneTranslationScale = settings != null ? settings.globalCycloneTranslationScale : 1.2;
                double genesisPerDay = settings != null ? settings.globalCycloneGenesisPerDay : 0.4;
                owned.Session.CycloneGenesisPerDay = genesisPerDay;
                owned.Session.CycloneMaxStorms = settings != null ? settings.globalCycloneMaxStorms : 6;
                owned.Session.CycloneDetectionGenesis = settings == null || settings.globalCycloneDetectionGenesis;
                owned.Session.CycloneGenesis = genesisPerDay > 0 || owned.Session.CycloneDetectionGenesis;
                owned.Session.MoistConvection = settings != null && settings.globalMoistConvection;
                owned.Session.AtmosphericRadiation = settings == null || settings.globalAtmosphericRadiation;
                var planetTemperature = cache != null ? cache.PlanetTemperature : global::RimWorld.Planet.OverallTemperature.Normal;
                owned.Session.SolarScale = AutodriveSession.SolarScaleForPlanetTemperature((int)planetTemperature);
                Verse.Log.Message("[AtmosphereOverhaul] Global climate session started: atmospheric radiation "
                    + (owned.Session.AtmosphericRadiation ? "ON" : "off")
                    + ", sun x" + owned.Session.SolarScale.ToString("F3") + " (" + planetTemperature + ")"
                    + ", latent factor " + owned.Session.LatentHeatingFactor.ToString("F4")
                    + ", moist convection " + (owned.Session.MoistConvection ? "on" : "off")
                    + ", cyclone genesis " + (owned.Session.CycloneDetectionGenesis ? "from detected disturbances" : "random " + genesisPerDay.ToString("F2") + "/day")
                    + ", at most " + owned.Session.CycloneMaxStorms + " storms.");
                string clockNote = AlignSessionClock(owned.Session, checkpoint == null || previousFrame == null ? frame.FrameTick : previousFrame.FrameTick);
                if (clockNote != null) Verse.Log.Message("[AtmosphereOverhaul] " + clockNote);
            }
            var session = owned.Session;
            EnsureCalendarAligned(session);
            if (!owned.TracksSeeded)
            {
                owned.TracksSeeded = true;
                SeedTracks(owned, previousFrame != null && previousFrame.EngineMode == Mode ? previousFrame.Weather : null);
            }
            if (owned.Cache != cache)
            {
                startMapping = wall.Elapsed.TotalMilliseconds;
                owned.Columns = new int[cache.TileCount]; int seed = 0;
                owned.ColumnTileArea = new double[session.ColumnCount];
                var surface = new AutodriveSurface(session.ColumnCount);
                double tileArea = 4 * Math.PI * 6371000.0 * 6371000.0 / cache.TileCount;
                for (int i = 0; i < cache.TileCount; i++)
                {
                    if ((i & 1023) == 0) owned.Cancellation.Token.ThrowIfCancellationRequested();
                    seed = session.FindNearestColumn(cache.LatitudeRadians[i], cache.LongitudeRadians[i], seed);
                    owned.Columns[i] = seed;
                    owned.ColumnTileArea[seed] += tileArea;
                    float w = 1f; surface.Weight[seed] += w;
                    surface.BaseTemperatureK[seed] += (cache.BaseTemperature[i] + cache.OceanCurrentHeat[i] + 273.15f) * w;
                    surface.CurrentOffsetK[seed] += cache.OceanCurrentHeat[i] * w;
                    surface.Albedo[seed] += cache.Albedo[i] * w; surface.HeatCapacity[seed] += cache.HeatCapacity[i] * w;
                    surface.Roughness[seed] += cache.SurfaceFriction[i] * w;
                    surface.MoistureAvailability[seed] += cache.EvaporationBase[i] * w;
                    surface.OceanFraction[seed] += (cache.UnderlyingOcean[i] ? 1f : 0f) * w;
                    surface.IceFraction[seed] += cache.PhysicsSeaIceFraction[i] * w;
                    surface.ElevationMeters[seed] += cache.AerodynamicElevation[i] * w;
                    if (cache.SeasonalCos != null)
                    { surface.SeasonalCos[seed] += cache.SeasonalCos[i] * w; surface.SeasonalSin[seed] += cache.SeasonalSin[i] * w; }
                }
                startStencils = wall.Elapsed.TotalMilliseconds;
                BuildPublicationStencils(owned, cache);
                startSurface = wall.Elapsed.TotalMilliseconds;
                session.ConfigureSurface(surface, initializeSurfaceDynamic && session.SimulationSeconds == 0);
                owned.ColumnElevation = new float[session.ColumnCount];
                for (int c = 0; c < session.ColumnCount; c++) owned.ColumnElevation[c] = session.ColumnElevationMeters(c);
                startIce = wall.Elapsed.TotalMilliseconds;
                owned.IceColumns = new int[cache.TileCount];
                for (int i = 0; i < cache.TileCount; i++)
                    owned.IceColumns[i] = cache.UnderlyingOcean[i]
                        ? session.NearestOceanColumn(cache.LatitudeRadians[i], cache.LongitudeRadians[i], owned.Columns[i])
                        : owned.Columns[i];

                startCurrents = wall.Elapsed.TotalMilliseconds;
                for (int i = 0; i < cache.TileCount; i++)
                {
                    if ((i & 1023) == 0) owned.Cancellation.Token.ThrowIfCancellationRequested();
                    if (!cache.UnderlyingOcean[i]) continue;
                    session.OceanCurrentSmoothed(cache.LatitudeRadians[i], cache.LongitudeRadians[i], owned.Columns[i], out float east, out float north);
                    cache.OceanCurrentEast[i] = east; cache.OceanCurrentNorth[i] = north;
                }
                owned.Cache = cache;
                startGas = wall.Elapsed.TotalMilliseconds;
                BuildGasIndexes(owned, cache, session);
                ConfigureGasSources(owned, cache, session);
                setupEnd = wall.Elapsed.TotalMilliseconds;
            }
            double initialized = wall.Elapsed.TotalMilliseconds;
            if (setupEnd >= 0)
            {

                string S(double from, double to) => from >= 0 && to >= 0 ? ((to - from) / 1000).ToString("F1") : "-";
                owned.SetupTimings = "tile cache (main thread) " + (cache.BuildMilliseconds / 1000).ToString("F1") + " s"
                    + ", start atmosphere " + S(startPackage, startSession) + " s, session " + S(startSession, startMapping)
                    + " s, tile mapping " + S(startMapping, startStencils) + " s, stencils " + S(startStencils, startSurface)
                    + " s, surface " + S(startSurface, startIce) + " s, ice columns " + S(startIce, startCurrents)
                    + " s, currents " + S(startCurrents, startGas) + " s, gas " + S(startGas, setupEnd) + " s";
            }
            if (session.Mode != AutodriveMode.BoundedThermal) session.SetMode(AutodriveMode.BoundedThermal);

            int displayOrigin = session.OriginGameTick < 0
                ? session.OriginGameTick - ((session.OriginGameTick % GlobalClimateConstants.TicksPerHour) + GlobalClimateConstants.TicksPerHour) % GlobalClimateConstants.TicksPerHour
                : GlobalClimateConstants.FrameStartTick(session.OriginGameTick);
            long targetSeconds = ((long)frame.FrameTick - displayOrigin) / GlobalClimateConstants.TicksPerHour * 3600;
            if (targetSeconds < session.SimulationSeconds) throw new InvalidOperationException("GPU forecast clock moved backwards.");
            bool advanced = false;
            while (session.SimulationSeconds < targetSeconds)
            {
                SeedCyclones(session, displayOrigin);
                ConfigureCellInputs(owned, cache, session,
                    checked(displayOrigin + (int)(session.SimulationSeconds / 3600) * GlobalClimateConstants.TicksPerHour));
                int sourceDay = (int)(session.SimulationSeconds / 86400);
                if (sourceDay != owned.GasSourceDay) ConfigureGasSources(owned, cache, session);
                session.AdvanceHour(owned.Cancellation.Token); advanced = true;
            }
            double integrated = wall.Elapsed.TotalMilliseconds;
            owned.Cancellation.Token.ThrowIfCancellationRequested();
            if (!advanced && previousFrame != null && previousFrame.EngineMode == Mode)
            {
                frame.CopyValuesFrom(previousFrame);
                return;
            }
            var view = session.CreateView();
            double viewed = wall.Elapsed.TotalMilliseconds;

            for (int t = 0; t < cache.TileCount; t++)
            {
                for (int layer = 0; layer < 7; layer++)
                {
                    int destination = layer * cache.TileCount + t;
                    frame.LayerTemperature[destination] = GlobalQuantization.EncodeLayerTemperature(Blend(owned, view.LayerTemperatureK, t, layer) - 273.15f);
                    frame.LayerHumidity[destination] = GlobalQuantization.EncodeHumidity01(Blend(owned, view.LayerHumidity, t, layer));
                    frame.LayerPressure[destination] = GlobalQuantization.EncodeLayerPressure(Blend(owned, view.LayerPressurePa, t, layer));
                    frame.LayerWindEast[destination] = GlobalQuantization.EncodeWind(Blend(owned, view.LayerEast, t, layer));
                    frame.LayerWindNorth[destination] = GlobalQuantization.EncodeWind(Blend(owned, view.LayerNorth, t, layer));
                    frame.LayerCloudWater[destination] = GlobalQuantization.EncodeCloudWaterMillimeters(Blend(owned, view.LayerCloudMm, t, layer));
                }

                bool water = cache.UnderlyingOcean[t];
                double dz = cache.AerodynamicElevation[t] - Blend(owned, owned.ColumnElevation, t);
                double kelvin10 = Blend(owned, water ? view.TenMeterSeaTemperatureK : view.TenMeterTemperatureK, t);
                double heightFactor = TenMeterDiagnostics.PressureFactorForHeight(dz, kelvin10);
                kelvin10 -= TenMeterDiagnostics.LapseRateKPerMeter * dz;
                double pressure10 = Blend(owned, view.TenMeterPressurePa, t) * heightFactor;
                float lowerMixing = Blend(owned, water ? view.TenMeterSeaMixingRatio : view.TenMeterMixingRatio, t);
                float temperature10 = (float)(kelvin10 - 273.15), humidity10 = (float)TenMeterDiagnostics.RelativeHumidity(lowerMixing, kelvin10, pressure10);
                float east10 = Blend(owned, view.TenMeterEast, t), north10 = Blend(owned, view.TenMeterNorth, t);
                int bottom = 7 * cache.TileCount + t;
                frame.LayerTemperature[bottom] = GlobalQuantization.EncodeLayerTemperature(temperature10);
                frame.LayerHumidity[bottom] = GlobalQuantization.EncodeHumidity01(humidity10);
                frame.LayerPressure[bottom] = GlobalQuantization.EncodeLayerPressure((float)pressure10);
                frame.LayerWindEast[bottom] = GlobalQuantization.EncodeWind(east10);
                frame.LayerWindNorth[bottom] = GlobalQuantization.EncodeWind(north10);
                frame.LayerCloudWater[bottom] = GlobalQuantization.EncodeCloudWaterMillimeters(Blend(owned, view.LayerCloudMm, t, 7));
                float surfaceTemperature = (float)(Blend(owned, water ? view.SurfaceSeaTemperatureK : view.SurfaceLandTemperatureK, t)
                    - TenMeterDiagnostics.LapseRateKPerMeter * dz);
                frame.GroundTemperature[t] = GlobalQuantization.EncodeLowerTemperature(surfaceTemperature - 273.15f);
                frame.LowerTemperature[t] = GlobalQuantization.EncodeLowerTemperature(temperature10);
                frame.GroundHeat[t] = GlobalQuantization.EncodeGroundHeat(surfaceTemperature - 273.15f - cache.BaseTemperature[t]);
                frame.OceanCurrentHeat[t] = GlobalQuantization.EncodeOceanHeat(cache.OceanCurrentHeat[t]);
                frame.LowerHumidity[t] = GlobalQuantization.EncodeHumidity01(humidity10);
                frame.LowerSpecificHumidity[t] = GlobalQuantization.EncodeSpecificHumidity(lowerMixing / (1 + lowerMixing));
                frame.LowerPressure[t] = GlobalQuantization.EncodeLowerPressure((float)((Blend(owned, view.SurfacePressurePa, t) * heightFactor - 100000) / AtmosphereColorUtility.SolverPressureToPascals));
                frame.LowerMassAnomaly[t] = GlobalQuantization.EncodeLayerMassAnomaly(0);
                frame.LowerWindEast[t] = GlobalQuantization.EncodeWind(east10); frame.LowerWindNorth[t] = GlobalQuantization.EncodeWind(north10);
                frame.LowerVorticity[t] = GlobalQuantization.EncodeVorticity(0);
                frame.UpperTemperature[t] = GlobalQuantization.EncodeUpperTemperature(Blend(owned, view.UpperTemperatureK, t) - 273.15f);
                frame.UpperHumidity[t] = GlobalQuantization.EncodeHumidity01(Blend(owned, view.UpperHumidity, t));
                float upperMixing = Blend(owned, view.UpperMixingRatio, t);
                frame.UpperSpecificHumidity[t] = GlobalQuantization.EncodeSpecificHumidity(upperMixing / (1 + upperMixing));
                frame.UpperPressure[t] = GlobalQuantization.EncodeUpperPressure(0);
                frame.Height500Meters[t] = (ushort)Math.Max(0, Math.Min(65535, Math.Round(Blend(owned, view.Height500Meters, t))));
                frame.UpperMassAnomaly[t] = GlobalQuantization.EncodeLayerMassAnomaly(0);
                frame.UpperWindEast[t] = GlobalQuantization.EncodeWind(Blend(owned, view.UpperEast, t)); frame.UpperWindNorth[t] = GlobalQuantization.EncodeWind(Blend(owned, view.UpperNorth, t));
                frame.CloudCoverage[t] = GlobalQuantization.EncodeCloud01(Blend(owned, view.CloudCoverage, t));
                frame.CloudWater[t] = GlobalQuantization.EncodeCloudWaterMillimeters(Blend(owned, view.LowerCloudMm, t));
                frame.UpperCloudWater[t] = GlobalQuantization.EncodeCloudWaterMillimeters(Blend(owned, view.UpperCloudMm, t));
                frame.Precipitation[t] = GlobalQuantization.EncodeCloud01(GlobalPrecipitationUtility.IntensityFromMillimetersPerHour(Blend(owned, view.RainMmPerHour, t)));
                frame.FrontStrength[t] = frame.SubgridEddyEnergy[t] = 0;

                int column = owned.IceColumns[t];
                frame.SeaIceCover[t] = (byte)Math.Max(0, Math.Min(255, Math.Round(view.SeaIceCover[column] * 255)));
                frame.SeaIceThicknessDm[t] = (byte)Math.Max(0, Math.Min(255, Math.Round(view.SeaIceThicknessMeters[column] * 10)));
            }
            double tilesPublished = wall.Elapsed.TotalMilliseconds;
            var storms = session.Cyclones;
            if (storms.Length > 0 || owned.CycloneDisplay.Count > 0)
                PublishCycloneCores(cache, frame, storms, owned.CycloneDisplay, session.SimulationSeconds / 3600);
            double cyclonesPainted = wall.Elapsed.TotalMilliseconds;
            frame.Weather = DetectWeatherSystems(owned, session, view, storms);
            double systemsDetected = wall.Elapsed.TotalMilliseconds;
            frame.HasLayerData = true;
            frame.EngineMode = Mode;
            double projected = wall.Elapsed.TotalMilliseconds;
            frame.EngineSimulationTick = checked(displayOrigin + (int)(session.SimulationSeconds / 3600) * GlobalClimateConstants.TicksPerHour);
            frame.EngineCheckpoint = session.CreateCheckpoint();
            frame.EngineStatus = session.Status + "; " + session.Mode + "; GPU-native RHS; " + session.LastTotalMs.ToString("F0") + " ms/hour";
            double end = wall.Elapsed.TotalMilliseconds;
            if (owned.SetupTimings != null)
            {
                Verse.Log.Message("[AtmosphereOverhaul] Global climate first frame " + (end / 1000).ToString("F1") + " s: " + owned.SetupTimings
                    + "; model hours " + ((integrated - initialized) / 1000).ToString("F1") + " s, view " + ((viewed - integrated) / 1000).ToString("F1")
                    + " s, tile publication " + ((tilesPublished - viewed) / 1000).ToString("F1") + " s, cyclone paint "
                    + ((cyclonesPainted - tilesPublished) / 1000).ToString("F1") + " s, weather systems " + ((systemsDetected - cyclonesPainted) / 1000).ToString("F1")
                    + " s, checkpoint " + ((end - projected) / 1000).ToString("F1") + " s.");
                owned.SetupTimings = null;
            }
        }

        private static string AlignSessionClock(AutodriveSession session, int stateFrameTick)
        {
            if (session.SimulationSeconds == 0 && !session.LegacyClock)
            {
                session.AlignClock(stateFrameTick, stateFrameTick, GlobalClimateConstants.TicksPerHour,
                    GlobalSolarUtility.ClimateSecondsForGameTick(stateFrameTick));
                return null;
            }
            if (!session.LegacyClock) return null;
            int origin = GlobalClimateConstants.FrameStartTick(session.OriginGameTick);
            if (origin > stateFrameTick) origin = stateFrameTick;
            double before = session.SimulationSeconds;
            session.AlignClock(stateFrameTick, origin, GlobalClimateConstants.TicksPerHour,
                GlobalSolarUtility.ClimateSecondsForGameTick(origin));
            return "GPU weather clock migrated to the vanilla calendar at frame tick " + stateFrameTick + " (origin " + origin
                + "): elapsed " + (before / 86400).ToString("F2") + " -> " + (session.SimulationSeconds / 86400).ToString("F2")
                + " model days; calendar offset " + session.CalendarOffsetSeconds.ToString("F0") + " s; atmosphere state kept unchanged.";
        }

        private const double CalendarYearSeconds = 60.0 * 86400.0;
        private const double CalendarToleranceSeconds = 60.0;

        private static void EnsureCalendarAligned(AutodriveSession session)
        {
            if (session == null || !session.AtCompletedHour) return;
            double expected = GlobalSolarUtility.ClimateSecondsForGameTick(session.OriginGameTick);
            double diff = (expected - session.CalendarOffsetSeconds) % CalendarYearSeconds;
            if (diff > CalendarYearSeconds * 0.5) diff -= CalendarYearSeconds;
            else if (diff < -CalendarYearSeconds * 0.5) diff += CalendarYearSeconds;
            if (Math.Abs(diff) <= CalendarToleranceSeconds) return;
            long elapsedHours = Math.Max(0L, (long)Math.Ceiling((session.SimulationSeconds - 1e-6) / 3600.0));
            int currentFrameTick = checked(session.OriginGameTick + (int)elapsedHours * GlobalClimateConstants.TicksPerHour);
            double before = session.CalendarOffsetSeconds;
            session.AlignClock(currentFrameTick, session.OriginGameTick, GlobalClimateConstants.TicksPerHour, expected);
            Verse.Log.Message("[AtmosphereOverhaul] Re-aligned GPU weather calendar offset from " + before.ToString("F0")
                + " s to " + session.CalendarOffsetSeconds.ToString("F0")
                + " s (origin tick " + session.OriginGameTick
                + ", start abs tick " + GlobalSolarUtility.GetGameStartAbsTick() + ").");
        }

        private static void BuildPublicationStencils(Workspace owned, GlobalClimateTileCache cache)
        {
            const int maximumContributors = 7;
            owned.PublicationColumns = new int[cache.TileCount * maximumContributors];
            owned.PublicationWeights = new float[cache.TileCount * maximumContributors];
            owned.PublicationCounts = new byte[cache.TileCount];
            for (int tile = 0; tile < cache.TileCount; tile++)
            {
                int start = cache.NeighborOffsets[tile], end = cache.NeighborOffsets[tile + 1];
                int count = Math.Min(maximumContributors, 1 + end - start);
                int output = tile * maximumContributors;
                float meanDistance = 0f;
                for (int i = start; i < end; i++) meanDistance += cache.NeighborDistanceMeters[i];
                meanDistance = end > start ? meanDistance / (end - start) : 1f;
                float total = 2f / Math.Max(1f, meanDistance);
                owned.PublicationColumns[output] = owned.Columns[tile];
                owned.PublicationWeights[output] = total;
                for (int slot = 1; slot < count; slot++)
                {
                    int neighborIndex = start + slot - 1;
                    owned.PublicationColumns[output + slot] = owned.Columns[cache.NeighborIds[neighborIndex]];
                    float weight = 1f / Math.Max(1f, cache.NeighborDistanceMeters[neighborIndex]);
                    owned.PublicationWeights[output + slot] = weight;
                    total += weight;
                }
                for (int slot = 0; slot < count; slot++) owned.PublicationWeights[output + slot] /= total;
                owned.PublicationCounts[tile] = (byte)count;
            }
        }

        private static float Blend(Workspace owned, float[] values, int tile, int layer = -1)
        {
            const int maximumContributors = 7;
            int offset = tile * maximumContributors;
            int layerOffset = layer < 0 ? 0 : layer * owned.Session.ColumnCount;
            double result = 0;
            for (int slot = 0; slot < owned.PublicationCounts[tile]; slot++)
                result += owned.PublicationWeights[offset + slot] * values[layerOffset + owned.PublicationColumns[offset + slot]];
            return (float)result;
        }

        private const float GasSourceStrength = 0.2f;

        private static void ConfigureCellInputs(Workspace owned, GlobalClimateTileCache cache, AutodriveSession session, int stateFrameTick)
        {
            GlobalAtmosphereCellInputRegistry registry = GlobalAtmosphereWorldComponent.WorkerCellInputs;
            var hour = registry?.BeginHour(session.SimulationSeconds, stateFrameTick);
            var input = new AutodriveExternalInputs(session.ColumnCount);
            input.Version = hour == null ? 0 : unchecked(hour.Version * 1000003 + (long)(session.SimulationSeconds / 3600));
            if (hour != null)
            {
                for (int tracer = 0; tracer < input.TracerCount; tracer++)
                    input.TracerExtinctionSquareMetersPerKilogram[tracer] = registry.TracerExtinction(tracer);
                var tileTransmission = new System.Collections.Generic.Dictionary<int, float>();
                double tileArea = 4 * Math.PI * 6371000.0 * 6371000.0 / cache.TileCount;
                for (int i = 0; i < hour.Active.Count; i++)
                {
                    var effect = hour.Active[i]; if ((uint)effect.TileId >= (uint)cache.TileCount) continue;
                    float fraction = hour.Fractions[i]; int column = owned.Columns[effect.TileId];

                    if (effect.RadiusRadians > 0 || effect.RelativeTarget)
                    {
                        double departure = effect.RelativeTarget && effect.HeatingKPerHour != 0
                            ? UpwindDeparture(owned, cache, session, effect) : 0;
                        foreach (int c in DeviceAreaColumns(owned, cache, session, effect))
                        {
                            if (effect.HeatingKPerHour != 0)
                            {
                                double target = effect.RelativeTarget
                                    ? session.VanillaColumnTemperatureCelsius(c) + departure + effect.ThermostatTarget : effect.ThermostatTarget;
                                if (!double.IsNaN(target) || !effect.RelativeTarget)
                                {

                                    double control = session.ThermostatControl(c, effect.HeatingKPerHour, target) * fraction;
                                    double land = 1 - session.ColumnOceanFraction(c);
                                    double rate = effect.HeatingKPerHour / 3600;
                                    input.AtmosphericHeatWatts[c] += control * (1 - land) * session.LowestLayerHeatCapacity(c) * rate;
                                    input.SurfaceHeatWatts[c] += control * land * session.ColumnLandSkinHeatCapacity(c) * rate
                                        * session.ColumnAreaSquareMeters(c);
                                }
                            }
                            if (effect.Sunlight < 1) input.SunlightTransmission[c] *= 1 - fraction * (1 - effect.Sunlight);
                        }
                        continue;
                    }
                    input.AtmosphericHeatWatts[column] += effect.AtmosphericHeat * tileArea * fraction;
                    input.SurfaceHeatWatts[column] += effect.SurfaceHeat * tileArea * fraction;
                    input.TracerEmissionKilogramsPerSecond[effect.TracerId * session.ColumnCount + column] += effect.Emission * fraction;

                    if (effect.HeatingKPerHour != 0)
                        input.AtmosphericHeatWatts[column] += session.LowestLayerHeatingWatts(column, effect.HeatingKPerHour, effect.ThermostatTarget) * fraction;
                    float effectiveTransmission = 1 - fraction * (1 - effect.Sunlight);
                    if (!tileTransmission.TryGetValue(effect.TileId, out float current)) current = 1;
                    tileTransmission[effect.TileId] = current * effectiveTransmission;
                }
                foreach (var pair in tileTransmission)
                {
                    int column = owned.Columns[pair.Key]; double area = owned.ColumnTileArea[column];
                    if (area > 0) input.SunlightTransmission[column] += (float)(tileArea * (pair.Value - 1) / area);
                }
                for (int c = 0; c < input.ColumnCount; c++)
                    input.SunlightTransmission[c] = Math.Max(0, Math.Min(1, input.SunlightTransmission[c]));
            }
            session.ConfigureExternalInputs(input);
        }

        private static int[] DeviceAreaColumns(Workspace owned, GlobalClimateTileCache cache, AutodriveSession session,
            GlobalAtmosphereCellInputCommand effect)
        {
            if (owned.DeviceColumns.TryGetValue(effect.CommandId, out int[] cached)) return cached;
            var result = new System.Collections.Generic.List<int> { owned.Columns[effect.TileId] };
            double lat = cache.LatitudeRadians[effect.TileId], lon = cache.LongitudeRadians[effect.TileId];

            double tx = Math.Cos(lat) * Math.Cos(lon), ty = Math.Sin(lat), tz = Math.Cos(lat) * Math.Sin(lon);
            double cosRadius = Math.Cos(effect.RadiusRadians);
            for (int c = 0; c < session.ColumnCount; c++)
            {
                if (c == result[0]) continue;
                session.ColumnCenter(c, out double x, out double y, out double z);
                double r = Math.Sqrt(x * x + y * y + z * z);
                if ((x * tx + y * ty + z * tz) / r >= cosRadius) result.Add(c);
            }
            int[] columns = result.ToArray();
            owned.DeviceColumns[effect.CommandId] = columns;
            return columns;
        }

        private static double UpwindDeparture(Workspace owned, GlobalClimateTileCache cache, AutodriveSession session,
            GlobalAtmosphereCellInputCommand effect)
        {
            int[] ring = DeviceRingColumns(owned, cache, session, effect);
            if (ring.Length == 0) return 0;
            var view = session.CreateView();
            double lat = cache.LatitudeRadians[effect.TileId], lon = cache.LongitudeRadians[effect.TileId];
            double tx = Math.Cos(lat) * Math.Cos(lon), ty = Math.Sin(lat), tz = Math.Cos(lat) * Math.Sin(lon);
            double weighted = 0, weights = 0, plain = 0; int counted = 0;
            foreach (int c in ring)
            {
                double normal = session.VanillaColumnTemperatureCelsius(c);
                if (double.IsNaN(normal)) continue;
                double departure = view.TenMeterTemperatureK[c] - 273.15 - normal;
                plain += departure; counted++;
                session.ColumnCenter(c, out double x, out double y, out double z);
                double r = Math.Sqrt(x * x + y * y + z * z); x /= r; y /= r; z /= r;

                double el = Math.Sqrt(x * x + z * z); if (el < 1e-9) continue;
                double ex = -z / el, ez = x / el;
                double nx = -ez * y, ny = ez * x - ex * z, nz = ex * y;
                double dx = tx - x, dy = ty - y, dz = tz - z;
                double toEast = dx * ex + dz * ez, toNorth = dx * nx + dy * ny + dz * nz, length = Math.Sqrt(toEast * toEast + toNorth * toNorth);
                if (length < 1e-12) continue;
                double inflow = (view.TenMeterEast[c] * toEast + view.TenMeterNorth[c] * toNorth) / length;
                if (inflow <= 0) continue;
                weighted += inflow * departure; weights += inflow;
            }
            if (counted == 0) return 0;
            return weights > 0.5 ? weighted / weights : plain / counted;
        }

        private static int[] DeviceRingColumns(Workspace owned, GlobalClimateTileCache cache, AutodriveSession session,
            GlobalAtmosphereCellInputCommand effect)
        {
            if (owned.DeviceRings.TryGetValue(effect.CommandId, out int[] cached)) return cached;
            var area = new System.Collections.Generic.HashSet<int>(DeviceAreaColumns(owned, cache, session, effect));
            double spacing = Math.Sqrt(4 * Math.PI / session.ColumnCount);
            double lat = cache.LatitudeRadians[effect.TileId], lon = cache.LongitudeRadians[effect.TileId];
            double tx = Math.Cos(lat) * Math.Cos(lon), ty = Math.Sin(lat), tz = Math.Cos(lat) * Math.Sin(lon);
            double cosOuter = Math.Cos(effect.RadiusRadians + 2 * spacing);
            var result = new System.Collections.Generic.List<int>();
            for (int c = 0; c < session.ColumnCount; c++)
            {
                if (area.Contains(c)) continue;
                session.ColumnCenter(c, out double x, out double y, out double z);
                double r = Math.Sqrt(x * x + y * y + z * z);
                if ((x * tx + y * ty + z * tz) / r >= cosOuter) result.Add(c);
            }
            int[] ring = result.ToArray();
            owned.DeviceRings[effect.CommandId] = ring;
            return ring;
        }

        private static void SeedCyclones(AutodriveSession session, int displayOrigin)
        {
            GlobalAtmosphereCellInputRegistry registry = GlobalAtmosphereWorldComponent.WorkerCellInputs;
            if (registry == null || !session.AtCompletedHour) return;
            int stateTick = checked(displayOrigin + (int)(session.SimulationSeconds / 3600) * GlobalClimateConstants.TicksPerHour);
            foreach (var seed in registry.CycloneSeedsAt(stateTick))
            {
                int id = session.SeedCyclone(seed.LatitudeDegrees * Math.PI / 180, seed.LongitudeDegrees * Math.PI / 180, seed.MaximumWindMps, "seed-" + seed.Id);
                Verse.Log.Message("[AtmosphereOverhaul] Tropical cyclone " + id + " seeded at (" + seed.LatitudeDegrees.ToString("F1") + ", "
                    + seed.LongitudeDegrees.ToString("F1") + "), " + seed.MaximumWindMps.ToString("F0") + " m/s, model frame tick " + stateTick + ".");
            }
        }

        private const double CycloneFadeHours = 10;

        private static GlobalWeatherSystems DetectWeatherSystems(Workspace owned, AutodriveSession session,
            Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveView view, Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone[] storms)
        {
            if (owned.FrontDetector == null) owned.FrontDetector = session.CreateFrontDetector();
            var fronts = owned.FrontDetector.Detect(view);
            var latitude = new System.Collections.Generic.List<float>(); var longitude = new System.Collections.Generic.List<float>();
            var rain = new System.Collections.Generic.List<float>(); var kind = new System.Collections.Generic.List<byte>();
            foreach (var storm in storms)
            {
                latitude.Add((float)storm.DisplayLatitudeRadians); longitude.Add((float)storm.DisplayLongitudeRadians);
                kind.Add((byte)Perf81::AtmosphereOverhaul.Simulation.Global.V2.FrontDetector.CycloneCategory(storm.MaximumWindMps));
            }
            int cyclones = kind.Count;
            owned.FrontDetector.DetectThunderstorms(view, storms, latitude, longitude, rain);
            while (kind.Count < latitude.Count) kind.Add(GlobalWeatherSystems.MarkerThunderstorm);
            DetectTornadoRisk(session, view, latitude, longitude);
            while (kind.Count < latitude.Count) kind.Add(GlobalWeatherSystems.MarkerTornado);
            var systems = new GlobalWeatherSystems
            {
                LineCount = fronts.LineCount, LineStart = fronts.LineStart, LatitudeRadians = fronts.LatitudeRadians,
                LongitudeRadians = fronts.LongitudeRadians, WarmEast = fronts.WarmEast, WarmNorth = fronts.WarmNorth, Kind = fronts.Kind,
                MarkerCount = latitude.Count, MarkerLatitudeRadians = latitude.ToArray(), MarkerLongitudeRadians = longitude.ToArray(),
                MarkerKind = kind.ToArray()
            };
            PublishGases(owned, view, systems);
            PublishTracks(owned, storms, (long)(session.SimulationSeconds / 3600), systems);
            return systems;
        }

        private const float TornadoMarkerIndex = 2f;
        private const double TornadoMarkerSeparationKm = 400;
        private const int MaxTornadoMarkers = 40;
        [ThreadStatic] private static System.Collections.Generic.List<int> tornadoCandidates;
        [ThreadStatic] private static float[] tornadoIndex;

        private static void DetectTornadoRisk(AutodriveSession session,
            Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveView view,
            System.Collections.Generic.List<float> latitude, System.Collections.Generic.List<float> longitude)
        {
            if (!AtmosphereOverhaulSettings.NaturalTornadoes) return;
            int n = session.ColumnCount;
            if (tornadoCandidates == null) tornadoCandidates = new System.Collections.Generic.List<int>();
            if (tornadoIndex == null || tornadoIndex.Length != n) tornadoIndex = new float[n];
            tornadoCandidates.Clear();
            double clock = session.SimulationSeconds + session.CalendarOffsetSeconds;
            double utcHour = (clock % 86400) / 3600.0;
            for (int c = 0; c < n; c++)
            {
                if (session.ColumnOceanFraction(c) >= 0.5f) continue;
                session.ColumnCenter(c, out double cx, out _, out double cz);
                double lon = Math.Atan2(cz, cx) * 180 / Math.PI;
                double localHour = ((utcHour + lon / 15.0) % 24 + 24) % 24;
                if (localHour < 12 || localHour >= 21) continue;
                int L(int layer) => layer * n + c;
                float t = TornadoEnvironment.Index(
                    view.TenMeterTemperatureK[c], view.TenMeterHumidity[c], view.TenMeterPressurePa[c], view.TenMeterEast[c], view.TenMeterNorth[c],
                    view.LayerEast[L(6)], view.LayerNorth[L(6)],
                    view.LayerTemperatureK[L(5)], view.LayerPressurePa[L(5)], view.LayerTemperatureK[L(4)], view.LayerPressurePa[L(4)],
                    view.LayerTemperatureK[L(3)], view.LayerPressurePa[L(3)], view.LayerEast[L(3)], view.LayerNorth[L(3)], view.RainMmPerHour[c]);
                if (t < TornadoMarkerIndex) continue;
                tornadoIndex[c] = t;
                tornadoCandidates.Add(c);
            }
            float[] index = tornadoIndex;
            tornadoCandidates.Sort((a, b) => index[b].CompareTo(index[a]));
            double cosSeparation = Math.Cos(TornadoMarkerSeparationKm * 1000 / session.MeshRadiusMeters);
            int start = latitude.Count, accepted = 0;
            foreach (int c in tornadoCandidates)
            {
                if (accepted >= MaxTornadoMarkers) break;
                session.ColumnCenter(c, out double x, out double y, out double z);
                double r = Math.Sqrt(x * x + y * y + z * z);
                x /= r; y /= r; z /= r;
                bool free = true;
                for (int k = start; k < latitude.Count && free; k++)
                {
                    double cl = Math.Cos(latitude[k]);
                    if (x * cl * Math.Cos(longitude[k]) + y * Math.Sin(latitude[k]) + z * cl * Math.Sin(longitude[k]) > cosSeparation) free = false;
                }
                if (!free) continue;
                latitude.Add((float)Math.Asin(Math.Max(-1, Math.Min(1, y)))); longitude.Add((float)Math.Atan2(z, x));
                accepted++;
            }
        }

        private static void PublishGases(Workspace owned, Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveView view, GlobalWeatherSystems systems)
        {
            if (owned.ColumnTileOffsets == null) return;
            int n = owned.ColumnTileOffsets.Length - 1;
            for (int k = 0; k < GlobalWeatherSystems.GasCount; k++)
            {
                GlobalGasDef def = GlobalGasDef.ForTracer(k);
                if (def == null) continue;
                float[] q = view.Gas[k];

                float floor = GlobalWeatherSystems.GasMin;
                int stamp = ++owned.GasStamp;
                owned.GasColumns.Clear();
                for (int c = 0; c < n; c++)
                {
                    if (!(q[c] >= 0.5f * floor)) continue;
                    if (owned.GasMark[c] != stamp) { owned.GasMark[c] = stamp; owned.GasColumns.Add(c); }
                    for (int j = owned.ColumnNeighborOffsets[c]; j < owned.ColumnNeighborOffsets[c + 1]; j++)
                    {
                        int nb = owned.ColumnNeighborIds[j];
                        if (owned.GasMark[nb] != stamp) { owned.GasMark[nb] = stamp; owned.GasColumns.Add(nb); }
                    }
                }
                if (owned.GasColumns.Count == 0) continue;
                owned.GasTileList.Clear(); owned.GasValueList.Clear();
                foreach (int c in owned.GasColumns)
                    for (int j = owned.ColumnTileOffsets[c]; j < owned.ColumnTileOffsets[c + 1]; j++)
                    {
                        int t = owned.ColumnTileIds[j];
                        float v = Blend(owned, q, t);
                        if (v < floor) continue;
                        owned.GasTileList.Add(t); owned.GasValueList.Add(GlobalWeatherSystems.EncodeGas(v));
                    }
                if (owned.GasTileList.Count == 0) continue;
                int[] tiles = owned.GasTileList.ToArray(); byte[] values = owned.GasValueList.ToArray();
                Array.Sort(tiles, values);
                systems.GasTiles[k] = tiles; systems.GasValues[k] = values;
            }
        }

        private static void BuildGasIndexes(Workspace owned, GlobalClimateTileCache cache, AutodriveSession session)
        {
            int n = session.ColumnCount;
            var offsets = new int[n + 1];
            for (int t = 0; t < cache.TileCount; t++) offsets[owned.Columns[t] + 1]++;
            for (int c = 0; c < n; c++) offsets[c + 1] += offsets[c];
            var ids = new int[cache.TileCount]; var fill = new int[n];
            for (int t = 0; t < cache.TileCount; t++) { int c = owned.Columns[t]; ids[offsets[c] + fill[c]++] = t; }
            owned.ColumnTileOffsets = offsets; owned.ColumnTileIds = ids;
            session.GetColumnNeighbors(out owned.ColumnNeighborOffsets, out owned.ColumnNeighborIds);
            owned.GasMark = new int[n]; owned.GasStamp = 0;
            string seed = Verse.Find.World?.info?.seedString ?? "";
            owned.WorldSeed = Verse.GenText.StableStringHash(seed);
        }

        private static void ConfigureGasSources(Workspace owned, GlobalClimateTileCache cache, AutodriveSession session)
        {
            owned.GasSourceDay = (int)(session.SimulationSeconds / 86400);
            if (owned.ColumnTileOffsets == null || cache.TileBiomeName == null) return;
            int n = session.ColumnCount;
            for (int k = 0; k < GlobalWeatherSystems.GasCount; k++)
            {
                var settings = session.GasSettings(k);
                GlobalGasDef def = GlobalGasDef.ForTracer(k);
                settings.SteadyPerHour = null; settings.WindWeight = null;
                settings.EpisodeColumns = Array.Empty<int>(); settings.EpisodePerHour = Array.Empty<float>();
                if (def == null) continue;
                settings.LifetimeHours = def.lifetimeHours; settings.WashoutPerMm = def.washoutPerMm; settings.VentFraction = def.ventFraction;
                settings.WindThresholdMps = def.windThresholdMps; settings.WindScale = def.windScale * GasSourceStrength; settings.DryHours = def.dryHours;
                settings.EpisodeMeanDays = def.episodeMeanDays; settings.EpisodeMinDays = def.episodeMinDays; settings.EpisodeMaxDays = def.episodeMaxDays;
                settings.Seed = owned.WorldSeed * 31 + 7919 * (k + 1);
                float[] steady = null, wind = null;
                var episodes = new System.Collections.Generic.SortedDictionary<int, float>();
                for (int c = 0; c < n; c++)
                {
                    int start = owned.ColumnTileOffsets[c], end = owned.ColumnTileOffsets[c + 1];
                    if (end <= start) continue;
                    float share = 1f / (end - start);
                    for (int j = start; j < end; j++)
                    {
                        int t = owned.ColumnTileIds[j];
                        string biome = cache.TileBiomeName[t]; string[] mutators = cache.TileMutatorNames[t];
                        foreach (var source in def.sources)
                        {
                            bool match = source.biome != null && source.biome == biome;
                            if (!match && source.mutator != null && mutators != null)
                                for (int m = 0; m < mutators.Length; m++) if (mutators[m] == source.mutator) { match = true; break; }
                            if (!match) continue;
                            if (source.steadyPerHour > 0) { if (steady == null) steady = new float[n]; steady[c] += source.steadyPerHour * GasSourceStrength * share; }
                            if (source.windWeight > 0) { if (wind == null) wind = new float[n]; wind[c] += source.windWeight * share; }
                            if (source.episodePerHour > 0)
                            {
                                float rate;
                                episodes[c] = episodes.TryGetValue(c, out rate) ? Math.Max(rate, source.episodePerHour * GasSourceStrength) : source.episodePerHour * GasSourceStrength;
                            }
                        }
                        if (def.pollutionPerHour > 0 && cache.Pollution[t] > 0)
                        {
                            if (steady == null) steady = new float[n];
                            steady[c] += def.pollutionPerHour * GasSourceStrength * cache.Pollution[t] * share;
                        }
                    }
                    if (wind != null && wind[c] > 1f) wind[c] = 1f;
                }
                if (episodes.Count == 0 && def.randomEpisodeSources > 0)
                {

                    var picked = new System.Collections.Generic.HashSet<int>();
                    for (int i = 0; picked.Count < def.randomEpisodeSources && i < 100000; i++)
                    {
                        int c = Math.Min(n - 1, (int)(GasHash01(settings.Seed, i) * n));
                        int start = owned.ColumnTileOffsets[c], end = owned.ColumnTileOffsets[c + 1], land = 0;
                        for (int j = start; j < end; j++) if (!cache.UnderlyingOcean[owned.ColumnTileIds[j]]) land++;
                        if (end > start && land * 2 > end - start && picked.Add(c)) episodes[c] = def.randomEpisodePerHour * GasSourceStrength;
                    }
                }
                settings.SteadyPerHour = steady; settings.WindWeight = wind;
                settings.EpisodeColumns = new int[episodes.Count]; settings.EpisodePerHour = new float[episodes.Count];
                int e = 0;
                foreach (var pair in episodes) { settings.EpisodeColumns[e] = pair.Key; settings.EpisodePerHour[e] = pair.Value; e++; }
            }
            session.GasSettingsChanged();
            if (!owned.GasLogged)
            {
                owned.GasLogged = true;
                var summary = new System.Text.StringBuilder("[AtmosphereOverhaul] Global gases:");
                for (int k = 0; k < GlobalWeatherSystems.GasCount; k++)
                {
                    GlobalGasDef def = GlobalGasDef.ForTracer(k);
                    if (def == null) continue;
                    var st = session.GasSettings(k);
                    int steady = 0, wind = 0;
                    if (st.SteadyPerHour != null) foreach (float v in st.SteadyPerHour) if (v > 0) steady++;
                    if (st.WindWeight != null) foreach (float v in st.WindWeight) if (v > 0) wind++;
                    summary.Append(" ").Append(def.defName).Append(" (steady ").Append(steady).Append(", wind ").Append(wind)
                        .Append(", episodic ").Append(st.EpisodeColumns.Length).Append(" columns);");
                }
                Verse.Log.Message(summary.ToString());
            }
        }

        private static double GasHash01(int seed, int i)
        {
            ulong x = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)i * 0xBF58476D1CE4E5B9UL;
            x ^= x >> 30; x *= 0xBF58476D1CE4E5B9UL; x ^= x >> 27; x *= 0x94D049BB133111EBUL; x ^= x >> 31;
            return (x >> 11) * (1.0 / 9007199254740992.0);
        }

        private static void PublishCycloneCores(GlobalClimateTileCache cache, GlobalAtmosphereFrame frame, Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone[] storms,
            System.Collections.Generic.Dictionary<int, CycloneDisplayMemory> memory, double hour)
        {
            var seen = new System.Collections.Generic.HashSet<int>();
            foreach (var s in storms)
            {
                seen.Add(s.Id);
                if (!memory.TryGetValue(s.Id, out var m)) memory[s.Id] = m = new CycloneDisplayMemory { PeakWind = s.MaximumWindMps, LastHour = hour };
                double v = s.MaximumWindMps, dh = Math.Max(0, Math.Min(6, hour - m.LastHour));
                m.PeakWind = Math.Max(m.PeakWind, v);
                double threshold = 45 + 15 * Hash01(s.Id);
                if (!m.EyeOpen && v >= threshold) m.EyeOpen = true;
                else if (m.EyeOpen && v < threshold - 8) m.EyeOpen = false;
                m.EyeOpenness = Math.Max(0, Math.Min(1, m.EyeOpenness + (m.EyeOpen ? 1 : -1) * dh / 4));
                double pin = SmoothStep(30, 35, v), opened = SmoothStep(0, 1, m.EyeOpenness);
                double large = Math.Max(22, 0.6 * s.DisplayRmwKm), pinhole = 16 + 10 * SmoothStep(33, threshold, v);
                double decay = SmoothStep(0.15, 0.6, 1 - v / Math.Max(1, m.PeakWind));
                m.EyeKm = pin * (pinhole + opened * (large - pinhole)) * (1 - decay);
                m.Organization = s.Weight * SmoothStep(16, 30, v);

                double baseRmw = 60 + pin * (Math.Max(40, pinhole / 0.6) - 60);
                baseRmw += opened * (s.DisplayRmwKm - baseRmw);
                m.RingScale = baseRmw / s.DisplayRmwKm * (0.85 + 0.15 * SmoothStep(18, 40, v)) * (1 + 0.35 * decay);
                m.Last = s; m.LastHour = hour;
                PaintCyclone(cache, frame, s, m.Organization, m.EyeKm, m.RingScale, true);
            }

            var gone = new System.Collections.Generic.List<int>();
            foreach (var pair in memory)
            {
                if (seen.Contains(pair.Key)) continue;
                var m = pair.Value; double t = hour - m.LastHour;
                if (t <= 0 || t > CycloneFadeHours) { gone.Add(pair.Key); continue; }
                double fade = 1 - SmoothStep(0, CycloneFadeHours, t), grow = 1 + 0.5 * t / CycloneFadeHours;
                var ghost = m.Last;
                double km = t * 3.6, east = ghost.MotionEastMps * km, north = ghost.MotionNorthMps * km;
                ghost.DisplayLatitudeRadians += north / 6371;
                ghost.DisplayLongitudeRadians += east / (6371 * Math.Max(0.1, Math.Cos(ghost.DisplayLatitudeRadians)));
                PaintCyclone(cache, frame, ghost, m.Organization * fade, m.EyeKm * grow, m.RingScale * grow, false);
            }
            foreach (int id in gone) memory.Remove(id);
        }

        private static GlobalClimateTileCache latitudeCache;
        private static int[] latitudeOrder;
        private static float[] latitudeSorted;
        private static void EnsureLatitudeIndex(GlobalClimateTileCache cache)
        {
            if (latitudeCache == cache && latitudeOrder != null) return;
            int n = cache.TileCount; var order = new int[n]; var keys = new float[n];
            for (int t = 0; t < n; t++) { order[t] = t; keys[t] = cache.LatitudeRadians[t]; }
            Array.Sort(keys, order);
            latitudeOrder = order; latitudeSorted = keys; latitudeCache = cache;
        }
        private static int LowerBound(float[] sorted, float value)
        {
            int lo = 0, hi = sorted.Length;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (sorted[mid] < value) lo = mid + 1; else hi = mid; }
            return lo;
        }

        private static double Hash01(int id)
        {
            uint x = (uint)id * 2654435761u; x ^= x >> 15; x *= 2246822519u; x ^= x >> 13;
            return (x & 0xFFFFFF) / (double)0xFFFFFF;
        }

        private static void PaintCyclone(GlobalClimateTileCache cache, GlobalAtmosphereFrame frame, Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone s,
            double organization, double eyeKm, double ringScale, bool core)
        {
            const double earthKm = 6371, rho = 1.15, omega = 7.292e-5;
            int tiles = cache.TileCount;
            {

                double lat0 = s.DisplayLatitudeRadians, lon0 = s.DisplayLongitudeRadians, h = s.Northern ? 1 : -1;
                double cx = Math.Cos(lat0) * Math.Cos(lon0), cy = Math.Sin(lat0), cz = Math.Cos(lat0) * Math.Sin(lon0);
                double f = 2 * omega * Math.Abs(Math.Sin(lat0));
                double gridKm = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone.GridRadiusKm;

                double reachKm = 1.5 * gridKm;
                double Excess(double r) => (s.DisplayWindMps(r) - s.GridWindMps(r)) * (r <= gridKm ? 1 : 1 - SmoothStep(gridKm, reachKm, r));

                const int steps = 240; var drop = new double[steps + 1]; double dr = reachKm / steps;
                for (int i = steps - 1; i >= 0; i--)
                {
                    double r = (i + 0.5) * dr, vg = s.GridWindMps(r), vs = vg + Excess(r);
                    drop[i] = drop[i + 1] + rho * ((vs * vs - vg * vg) / (r * 1000) + f * (vs - vg)) * dr * 1000;
                }
                bool rings = organization > 0.002, eye = eyeKm > 1;
                double coreWeight = core ? s.Weight : 0;
                double ringRmw = s.DisplayRmwKm * ringScale;
                double reachAngle = Math.Max(Math.Max(core ? reachKm : 0, 1.3 * eyeKm), 4.0 * ringRmw) / earthKm;
                double cosLimit = Math.Cos(reachAngle);

                EnsureLatitudeIndex(cache);
                int first = LowerBound(latitudeSorted, (float)(lat0 - reachAngle - 1e-4)), last = LowerBound(latitudeSorted, (float)(lat0 + reachAngle + 1e-4));
                for (int k = first; k < last; k++)
                {
                    int t = latitudeOrder[k];
                    double lat = cache.LatitudeRadians[t], lon = cache.LongitudeRadians[t];
                    double px = Math.Cos(lat) * Math.Cos(lon), py = Math.Sin(lat), pz = Math.Cos(lat) * Math.Sin(lon);
                    double dot = px * cx + py * cy + pz * cz;
                    if (dot < cosLimit) continue;
                    double km = Math.Acos(Math.Min(1, dot)) * earthKm;

                    double ex = -Math.Sin(lon), ez = Math.Cos(lon);
                    double nx = -Math.Sin(lat) * Math.Cos(lon), ny = Math.Cos(lat), nz = -Math.Sin(lat) * Math.Sin(lon);
                    double rx = px * dot - cx, ry = py * dot - cy, rz = pz * dot - cz, rn = Math.Sqrt(rx * rx + ry * ry + rz * rz);
                    double a = rn > 0 ? (rx * ex + rz * ez) / rn : 1, b = rn > 0 ? (rx * nx + ry * ny + rz * nz) / rn : 0;
                    double te = -h * b, tn = h * a;
                    if (core && km < reachKm)
                    {
                        double dv = coreWeight * Excess(km);
                        for (int layer = 1; layer < 8; layer++)
                        {
                            double w = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone.LayerWeight(layer);
                            if (w <= 0) continue;
                            int i = layer * tiles + t;

                            double inward = layer >= 6 ? 0.36 : 0;
                            frame.LayerWindEast[i] = GlobalQuantization.EncodeWind(GlobalQuantization.DecodeWind(frame.LayerWindEast[i]) + (float)(w * dv * (te - inward * a)));
                            frame.LayerWindNorth[i] = GlobalQuantization.EncodeWind(GlobalQuantization.DecodeWind(frame.LayerWindNorth[i]) + (float)(w * dv * (tn - inward * b)));
                            frame.LayerPressure[i] = GlobalQuantization.EncodeLayerPressure(GlobalQuantization.DecodeLayerPressure(frame.LayerPressure[i]) - (float)(coreWeight * w * DropAt(drop, dr, km)));
                        }
                        frame.LowerWindEast[t] = GlobalQuantization.EncodeWind(GlobalQuantization.DecodeWind(frame.LowerWindEast[t]) + (float)(0.85 * dv * (te - 0.36 * a)));
                        frame.LowerWindNorth[t] = GlobalQuantization.EncodeWind(GlobalQuantization.DecodeWind(frame.LowerWindNorth[t]) + (float)(0.85 * dv * (tn - 0.36 * b)));
                        frame.UpperWindEast[t] = GlobalQuantization.EncodeWind(GlobalQuantization.DecodeWind(frame.UpperWindEast[t]) + (float)(0.75 * dv * te));
                        frame.UpperWindNorth[t] = GlobalQuantization.EncodeWind(GlobalQuantization.DecodeWind(frame.UpperWindNorth[t]) + (float)(0.75 * dv * tn));
                        frame.LowerPressure[t] = GlobalQuantization.EncodeLowerPressure(GlobalQuantization.DecodeLowerPressure(frame.LowerPressure[t])
                            - (float)(coreWeight * DropAt(drop, dr, km) / AtmosphereColorUtility.SolverPressureToPascals));
                    }

                    if (rings && km < 4.0 * ringRmw)
                    {
                        double rmw = ringRmw, total = 0, cover = 0;
                        for (int layer = 4; layer <= 7; layer++)
                        {
                            var ring = EyewallRings[layer - 4];

                            double inner = !eye ? 1 : SmoothStep(0.9 * eyeKm * ring.EyeScale, Math.Max(ring.BandStart * rmw, 1.25 * eyeKm * ring.EyeScale), km);
                            double tail = km <= ring.BandEnd * rmw ? 1 : Math.Exp(-Math.Pow((km - ring.BandEnd * rmw) / (ring.Fade * rmw), 2));
                            double shape = inner * tail;
                            int i = layer * tiles + t;
                            double current = GlobalQuantization.DecodeCloudWaterMillimeters(frame.LayerCloudWater[i]);
                            if (shape > 0.002)
                            {
                                double texture = Fbm(s.Id + 104729 + 7919 * layer, (km * (a * 0.7 + b * 0.3)) / ring.TextureKm + 0.05 * s.AgeHours, (km * (b * 0.7 - a * 0.3)) / ring.TextureKm, 0);
                                double textured = Math.Max(0, Math.Min(1, 0.75 + 0.5 * (texture - 0.5)));
                                double amount = organization * shape * (textured + (1 - textured) * Math.Pow(shape, 4));
                                double painted = ring.Millimeters * amount;
                                if (painted > current) { frame.LayerCloudWater[i] = GlobalQuantization.EncodeCloudWaterMillimeters((float)painted); current = painted; }
                                cover = Math.Max(cover, 0.95 * amount);
                            }
                            total += current;
                        }
                        if (cover > 0)
                        {
                            frame.CloudCoverage[t] = GlobalQuantization.EncodeCloud01((float)Math.Max(GlobalQuantization.DecodeCloud01(frame.CloudCoverage[t]), cover));
                            frame.CloudWater[t] = GlobalQuantization.EncodeCloudWaterMillimeters((float)Math.Max(GlobalQuantization.DecodeCloudWaterMillimeters(frame.CloudWater[t]), total));
                        }
                    }
                    if (!eye || km > 1.3 * eyeKm) continue;
                    double local = Fbm(s.Id + 7919, (km * (a * 0.7 + b * 0.3)) / 28 + 0.08 * s.AgeHours, (km * (b * 0.7 - a * 0.3)) / 28, 0);
                    double clear = 1 - SmoothStep(0.85 * eyeKm, 1.05 * eyeKm, km / (1 + 0.3 * (local - 0.5)));
                    if (clear <= 0) continue;
                    float keep = (float)(1 - 0.9 * clear);
                    frame.CloudCoverage[t] = GlobalQuantization.EncodeCloud01(GlobalQuantization.DecodeCloud01(frame.CloudCoverage[t]) * keep);
                    frame.Precipitation[t] = GlobalQuantization.EncodeCloud01(GlobalQuantization.DecodeCloud01(frame.Precipitation[t]) * keep);
                    frame.CloudWater[t] = GlobalQuantization.EncodeCloudWaterMillimeters(GlobalQuantization.DecodeCloudWaterMillimeters(frame.CloudWater[t]) * keep);
                    frame.UpperCloudWater[t] = GlobalQuantization.EncodeCloudWaterMillimeters(GlobalQuantization.DecodeCloudWaterMillimeters(frame.UpperCloudWater[t]) * keep);
                    for (int layer = 0; layer < 8; layer++)
                    {
                        int i = layer * tiles + t;
                        frame.LayerCloudWater[i] = GlobalQuantization.EncodeCloudWaterMillimeters(GlobalQuantization.DecodeCloudWaterMillimeters(frame.LayerCloudWater[i]) * keep);
                    }
                }
            }
        }

        private readonly struct EyewallRing
        {
            public readonly double Millimeters, BandStart, BandEnd, Fade, EyeScale, TextureKm;
            public EyewallRing(double mm, double start, double end, double fade, double eye, double textureKm)
            { Millimeters = mm; BandStart = start; BandEnd = end; Fade = fade; EyeScale = eye; TextureKm = textureKm; }
        }
        private static readonly EyewallRing[] EyewallRings =
        {
            new EyewallRing(0.9, 1.00, 1.35, 1.0, 1.15, 60),
            new EyewallRing(1.1, 0.95, 1.20, 0.8, 1.05, 50),
            new EyewallRing(1.2, 0.90, 1.10, 0.6, 1.00, 42),
            new EyewallRing(0.3, 0.85, 1.00, 0.5, 1.00, 35),
        };

        private static double SmoothStep(double edge0, double edge1, double x)
        {
            double t = Math.Max(0, Math.Min(1, (x - edge0) / (edge1 - edge0)));
            return t * t * (3 - 2 * t);
        }

        private static double Fbm(int seed, double u, double v, int period)
        {
            double sum = 0, amplitude = 0.5, norm = 0;
            for (int octave = 0; octave < 3; octave++)
            {
                sum += amplitude * ValueNoise(seed * 31 + octave, u, v, period); norm += amplitude;
                u *= 2; v *= 2; period *= 2; amplitude *= 0.5;
            }
            return sum / norm;
        }

        private static double ValueNoise(int seed, double u, double v, int period)
        {
            double fu = Math.Floor(u), fv = Math.Floor(v);
            int iu = (int)fu, iv = (int)fv; double tu = u - fu, tv = v - fv;
            tu = tu * tu * (3 - 2 * tu); tv = tv * tv * (3 - 2 * tv);
            int Wrap(int i) => period > 0 ? ((i % period) + period) % period : i;
            double Corner(int i, int j)
            {
                unchecked
                {
                    uint hash = (uint)(Wrap(i) * 374761393 + j * 668265263 + seed * 1274126177);
                    hash = (hash ^ (hash >> 13)) * 1274126177; hash ^= hash >> 16;
                    return (hash & 0xFFFFFF) / (double)0xFFFFFF;
                }
            }
            double a = Corner(iu, iv) + tu * (Corner(iu + 1, iv) - Corner(iu, iv));
            double b = Corner(iu, iv + 1) + tu * (Corner(iu + 1, iv + 1) - Corner(iu, iv + 1));
            return a + tv * (b - a);
        }

        private static double DropAt(double[] drop, double dr, double km)
        {
            double f = km / dr; int i = Math.Min(drop.Length - 2, (int)f);
            return drop[i] + (f - i) * (drop[i + 1] - drop[i]);
        }
    }
}
