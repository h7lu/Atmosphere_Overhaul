extern alias Perf81;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{
    public sealed partial class GlobalAtmosphereWorldComponent : WorldComponent
    {
        private const int SaveSchemaVersion = 2;
        private static GlobalAtmosphereWorldComponent owner;

        private int schemaVersion = SaveSchemaVersion;

        private int engineAtSave;
        private GlobalForecastRingBuffer forecast;
        private GlobalForecastReader reader;
        private GlobalSimulationScheduler scheduler;
        private GlobalAtmosphereFrameSnapshot savedCurrentFrameSnapshot;
        private GlobalAtmosphereCellInputRegistry cellInputs = new GlobalAtmosphereCellInputRegistry();
        private float lastRateSampleRealTime = -1f;
        private int lastRateSampleGameTick;
        private float smoothedActualTicksPerSecond = 60f;
        private readonly GlobalWeatherClockGate weatherClock = new GlobalWeatherClockGate();
        private bool changingWeatherSpeed;
        public int CachedFutureFrames { get { return scheduler != null ? scheduler.FutureReserveCount : 0; } }
                public bool WaitingForForecast { get { return scheduler != null && scheduler.WorkerFailure == null && !scheduler.Paused && weatherClock.OwnsPause; } }
        public string WeatherClockStatus
        {
            get
            {
                if (scheduler == null) return "AO_WeatherStatus_Initializing".Translate();
                if (scheduler.WorkerFailure != null) return "AO_WeatherStatus_Stopped".Translate();
                if (scheduler.Paused) return "AO_WeatherStatus_Paused".Translate();
                if (weatherClock.OwnsPause) return "AO_WeatherStatus_Waiting".Translate();
                return string.Empty;
            }
        }
        private readonly List<OverlayDirtyKind> pendingOverlayDirties = new List<OverlayDirtyKind>();

        public void NotifyTimeSpeedChanged(TimeSpeed speed)
        {
            if (!changingWeatherSpeed) weatherClock.UserChangedSpeed((int)speed);
        }

        private void SetWeatherTimeSpeed(TimeSpeed speed)
        {
            changingWeatherSpeed = true;
            try
            {
                if (speed == TimeSpeed.Paused) Find.TickManager.Pause();
                else Find.TickManager.CurTimeSpeed = speed;
            }
            finally { changingWeatherSpeed = false; }
        }

        public bool AllowNextGameTick()
        {
            if (!WeatherEngineChoice.UsesSimulator) return true;
            EnsureInitialized();
            EnsureSurfaceLayer();
            if (scheduler == null || scheduler.TileCache == null || scheduler.TileCache.TileCount == 0) return true;
            int nextTick = Find.TickManager.TicksGame + (DebugSettings.fastEcology ? 2000 : 1);
            GlobalAtmosphereFrame readyFrame;
            if (!weatherClock.OwnsPause && scheduler.TryGetFrameForTick(nextTick, out readyFrame))
            {
                GlobalAtmosphereFrame frame;
                if (scheduler.TryPromoteDisplayFrame(nextTick, out frame))
                {
                    reader.SetPublishedFrame(frame);
                    return true;
                }
            }
            weatherClock.Wait(nextTick, (int)Find.TickManager.CurTimeSpeed);
            Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_WaitingForWeather);
            SetWeatherTimeSpeed(TimeSpeed.Paused);
            return false;
        }

        private void UpdateWeatherClock(int currentGameTick)
        {
            int required = weatherClock.OwnsPause ? weatherClock.RequiredTick : currentGameTick + 1;
            bool producerStopped = scheduler.Paused || scheduler.WorkerFailure != null;
            int speed;
            if (weatherClock.TryResume(scheduler.ContiguousReadyFrameCount(required), producerStopped, out speed))
                SetWeatherTimeSpeed((TimeSpeed)speed);
            else if (weatherClock.OwnsPause && Find.TickManager.CurTimeSpeed != TimeSpeed.Paused)
                SetWeatherTimeSpeed(TimeSpeed.Paused);
        }

        public static void ReleaseWorkers()
        {
            if (owner == null) return;
            owner.scheduler?.Dispose();
            owner = null;
        }

        private enum OverlayDirtyKind
        {
            LowerTemperature,
            LowerHumidity,
            LowerPressure,
            LowerWind,
            UpperTemperature,
            UpperHumidity,
            UpperPressure,
            UpperWind,
            Clouds,
            SurfaceTemperature,
            Altitude,
            Precipitation
        }

        public GlobalAtmosphereWorldComponent(World world)
            : base(world)
        {
            EnsureInitialized();
        }

        public static GlobalAtmosphereWorldComponent Current
        {
            get
            {
                World currentWorld = Find.World;
                return currentWorld != null ? currentWorld.GetComponent<GlobalAtmosphereWorldComponent>() : null;
            }
        }

        internal GlobalAtmosphereCellInputRegistry CellInputs
        {
            get { if (cellInputs == null) cellInputs = new GlobalAtmosphereCellInputRegistry(); return cellInputs; }
        }
        internal static GlobalAtmosphereCellInputRegistry WorkerCellInputs => owner?.CellInputs;

        public GlobalForecastReader Reader
        {
            get
            {
                EnsureInitialized();
                return reader;
            }
        }

        public bool TryGetOceanCurrentDisplay(int tileId, out float east, out float north, out float heat)
        {
            EnsureInitialized();
            if (scheduler != null)
            {
                return scheduler.TryGetOceanCurrentDisplay(tileId, out east, out north, out heat);
            }

            east = 0f;
            north = 0f;
            heat = 0f;
            return false;
        }

        public override void FinalizeInit(bool fromLoad)
        {
            base.FinalizeInit(fromLoad);
            EnsureInitialized();
            EnsureSurfaceLayer();
            if (!WeatherEngineChoice.UsesSimulator) return;
            if (fromLoad)
            {
                RestoreSavedCurrentFrame();
            }
            QueueWeatherWarmUp();
        }

        public override void WorldComponentTick()
        {
            EnsureInitialized();
            EnsureSurfaceLayer();

            if (scheduler == null || !WeatherEngineChoice.UsesSimulator)
            {
                return;
            }

            int currentGameTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            SyncAtmosphericHeaters(currentGameTick);
            SyncClimateDevices(currentGameTick);
            GlobalGasMapCoupling.Tick(currentGameTick, reader);
            if (currentGameTick % 60000 == 30000) scheduler.TileCache?.RefreshPollution(Find.WorldGrid?.Surface);
            GlobalAtmosphereFrame displayFrame;
            scheduler.TryPromoteDisplayFrame(currentGameTick, out displayFrame);
            reader.SetPublishedFrame(displayFrame);
            ProcessQueuedOverlayDirty();
        }

        public override void WorldComponentUpdate()
        {
            if (!WeatherEngineChoice.UsesSimulator) return;
            WeatherForecastPreview.WorldUpdate();
            EnsureInitialized();
            EnsureSurfaceLayer();
            ReportGpuEngineState();
            if (scheduler == null || Find.TickManager == null)
            {
                return;
            }

            int currentGameTick = Find.TickManager.TicksGame;
            float now = Time.realtimeSinceStartup;
            UpdateActualTickRate(currentGameTick, now, Find.TickManager.Paused);

            scheduler.Pump(currentGameTick, now, smoothedActualTicksPerSecond, Find.TickManager.Paused);

            GlobalAtmosphereFrame displayFrame;
            scheduler.TryPromoteDisplayFrame(currentGameTick, out displayFrame);
            reader.SetPublishedFrame(displayFrame);
            SyncSeaIceBiomes(displayFrame);
            UpdateWeatherClock(currentGameTick);
        }

        private static string reportedGpuFailure, reportedGpuDevice;

        private void ReportGpuEngineState()
        {
            if (scheduler == null || scheduler.ActiveEngineMode != GlobalClimateEngineMode.GpuAutodrive) return;
            string device = GpuAutodriveGlobalClimateEngine.LastDevice;
            if (device != null && device != reportedGpuDevice)
            {
                reportedGpuDevice = device;
                Log.Message("[AtmosphereOverhaul] GPU climate device: " + device + " (" + GpuAutodriveGlobalClimateEngine.Platform + ")");
            }
            string failure = GpuAutodriveGlobalClimateEngine.InitializationError != null
                ? "WebGPU engine unavailable: " + GpuAutodriveGlobalClimateEngine.InitializationError : scheduler.WorkerFailure;
            if (failure == null || failure == reportedGpuFailure) return;
            reportedGpuFailure = failure;
            Log.Error("[AtmosphereOverhaul] GPU climate engine stopped: " + failure);
            Find.WindowStack?.Add(new Dialog_MessageBox("AO_GpuEngineFailed".Translate(failure, GpuAutodriveGlobalClimateEngine.Platform,
                device ?? "AO_GpuEngineNoDevice".Translate().Resolve(), Application.consoleLogPath)));
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref schemaVersion, "aoGlobalClimateSchemaVersion", SaveSchemaVersion);
            if (Scribe.mode == LoadSaveMode.Saving) engineAtSave = (int)WeatherEngineChoice.Active;
            Scribe_Values.Look(ref engineAtSave, "aoWeatherEngine", 0);

            if (Scribe.mode == LoadSaveMode.Saving && WeatherEngineChoice.UsesSimulator)
            {
                savedCurrentFrameSnapshot = GlobalAtmosphereFrameSnapshot.FromFrame(CurrentDisplayFrameForSave());
            }

            Scribe_Deep.Look(ref savedCurrentFrameSnapshot, "aoGlobalClimateCurrentFrame");
            Scribe_Deep.Look(ref cellInputs, "aoGlobalClimateCellInputs");
            ExposeSeaIceWatches();
            ExposeClimateDevices();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (cellInputs == null) cellInputs = new GlobalAtmosphereCellInputRegistry();
                EnsureInitialized();
            }
        }

        private GlobalAtmosphereFrame CurrentDisplayFrameForSave()
        {
            EnsureInitialized();
            if (scheduler == null || Find.TickManager == null)
            {
                return null;
            }

            return scheduler.PublishedFrame;
        }

        private void RestoreSavedCurrentFrame()
        {
            if (engineAtSave == (int)WeatherEngineKind.VanillaDerivation && AdaptSavedFrame()) return;
            if (savedCurrentFrameSnapshot == null || scheduler == null)
            {
                if (scheduler != null)
                {
                    Log.Warning("[AtmosphereOverhaul] No saved global climate frame was present; scheduling a fresh current frame.");
                }
                return;
            }

            GlobalAtmosphereFrame frame;
            if (savedCurrentFrameSnapshot.TryCreateFrame(out frame) && !FrameFitsThisWorld(frame))
            {

                savedCurrentFrameSnapshot = null;
                return;
            }
            if (frame != null)
            {

                int currentFrameTick = Find.TickManager != null ? GlobalClimateConstants.FrameStartTick(Find.TickManager.TicksGame) : frame.FrameTick;
                if (frame.FrameTick != currentFrameTick)
                {
                    Log.Message("[AtmosphereOverhaul] Re-anchored saved global climate frame from tick " + frame.FrameTick + " to " + currentFrameTick + ".");
                    frame.RelabelFrameTick(currentFrameTick);
                }
                scheduler.RestoreCurrentFrame(frame);
                reader.SetPublishedFrame(frame, true);
                Log.Message("[AtmosphereOverhaul] Restored global climate frame at tick " + frame.FrameTick + "; forecast refill will continue from this state.");
            }
            else
            {
                if (savedCurrentFrameSnapshot.RequiresFullState)
                {
                    scheduler.Pause();
                    Log.Error("[AtmosphereOverhaul] GPU weather save is incomplete. Forecasting paused; refusing a silent atmosphere reset.");
                }
                else Log.Warning("[AtmosphereOverhaul] Saved global climate frame was incomplete and could not be restored; rebuilding from the current world state.");
            }

            savedCurrentFrameSnapshot = null;
        }

        private bool FrameFitsThisWorld(GlobalAtmosphereFrame frame)
        {
            int worldTiles = scheduler != null && scheduler.TileCache != null ? scheduler.TileCache.TileCount : 0;
            if (frame.EngineMode == GlobalClimateEngineMode.GpuAutodrive && (worldTiles <= 0 || frame.TileCount == worldTiles)) return true;
            Log.Message("[AtmosphereOverhaul] The saved weather (" + frame.EngineMode + " engine, " + frame.TileCount + " tiles) does not fit this world (GPU engine, "
                + worldTiles + " tiles); starting the weather like a new world.");
            return false;
        }

        private void UpdateActualTickRate(int currentGameTick, float realTime, bool paused)
        {
            if (paused)
            {
                smoothedActualTicksPerSecond = 0f;
                lastRateSampleRealTime = realTime;
                lastRateSampleGameTick = currentGameTick;
                return;
            }

            if (lastRateSampleRealTime < 0f)
            {
                lastRateSampleRealTime = realTime;
                lastRateSampleGameTick = currentGameTick;
                return;
            }

            float elapsed = realTime - lastRateSampleRealTime;
            if (elapsed < 0.5f)
            {
                return;
            }

            float measured = Mathf.Max(0f, (currentGameTick - lastRateSampleGameTick) / Mathf.Max(0.001f, elapsed));
            smoothedActualTicksPerSecond = smoothedActualTicksPerSecond <= 1f
                ? measured
                : Mathf.Lerp(smoothedActualTicksPerSecond, measured, 0.25f);
            lastRateSampleRealTime = realTime;
            lastRateSampleGameTick = currentGameTick;
        }

        private void EnsureInitialized()
        {
            if (Find.TickManager != null) GlobalSolarUtility.SetGameStartAbsTick(Find.TickManager.gameStartAbsTick);
            if (forecast == null)
            {
                forecast = new GlobalForecastRingBuffer(GlobalClimateConstants.ForecastLeadFrames);
            }

            if (reader == null)
            {
                reader = new GlobalForecastReader(forecast);
            }

            if (scheduler == null)
            {
                if (owner != null && owner != this) ReleaseWorkers();
                scheduler = new GlobalSimulationScheduler(forecast);
                owner = this;
            }
        }

        private void EnsureSurfaceLayer()
        {
            PlanetLayer surface = Find.WorldGrid != null ? Find.WorldGrid.Surface : null;
            if (scheduler != null && WeatherEngineChoice.UsesSimulator)
            {
                scheduler.SetPlanetLayer(surface);
            }
        }

        private void EnqueueAtmosphereWorldOverlayLayersDirty()
        {
            if (AtmosphereOverlaySettings.ShowGlobalLowerTemperatureOverlay)
            {
                EnqueueOverlayDirty(OverlayDirtyKind.LowerTemperature);
            }

            if (AtmosphereOverlaySettings.ShowGlobalLowerHumidityOverlay)
            {
                EnqueueOverlayDirty(OverlayDirtyKind.LowerHumidity);
            }

            if (AtmosphereOverlaySettings.ShowGlobalLowerAirPressureOverlay)
            {
                EnqueueOverlayDirty(OverlayDirtyKind.LowerPressure);
            }

            if (AtmosphereOverlaySettings.ShowGlobalLowerWindOverlay)
            {
                EnqueueOverlayDirty(OverlayDirtyKind.LowerWind);
            }

            if (AtmosphereOverlaySettings.ShowGlobalCloudOverlay || AtmosphereOverlaySettings.ShowGlobalAllCloudsOverlay)
            {
                EnqueueOverlayDirty(OverlayDirtyKind.Clouds);
            }

            if (AtmosphereOverlaySettings.ShowGlobalSurfaceTemperatureOverlay)
            {
                EnqueueOverlayDirty(OverlayDirtyKind.SurfaceTemperature);
            }

            if (AtmosphereOverlaySettings.ShowGlobalAltitudeOverlay)
            {
                EnqueueOverlayDirty(OverlayDirtyKind.Altitude);
            }

            if (AtmosphereOverlaySettings.ShowGlobalPrecipitationOverlay)
            {
                EnqueueOverlayDirty(OverlayDirtyKind.Precipitation);
            }
        }

        private void EnqueueOverlayDirty(OverlayDirtyKind kind)
        {
            if (!pendingOverlayDirties.Contains(kind))
            {
                pendingOverlayDirties.Add(kind);
            }
        }

        private void ProcessQueuedOverlayDirty()
        {
            if (pendingOverlayDirties.Count == 0 || Find.World == null || Find.World.renderer == null || Find.WorldGrid == null)
            {
                return;
            }

            PlanetLayer surface = Find.WorldGrid.Surface;
            if (surface == null)
            {
                pendingOverlayDirties.Clear();
                return;
            }

            OverlayDirtyKind kind = pendingOverlayDirties[0];
            pendingOverlayDirties.RemoveAt(0);
            switch (kind)
            {
                case OverlayDirtyKind.LowerTemperature:
                    Find.World.renderer.SetDirty<AtmosphereWorldLowerTemperatureLayer>(surface);
                    break;
                case OverlayDirtyKind.LowerHumidity:
                    Find.World.renderer.SetDirty<AtmosphereWorldLowerHumidityLayer>(surface);
                    break;
                case OverlayDirtyKind.LowerPressure:
                    Find.World.renderer.SetDirty<AtmosphereWorldLowerAirPressureLayer>(surface);
                    break;
                case OverlayDirtyKind.LowerWind:
                    Find.World.renderer.SetDirty<AtmosphereWorldLowerWindLayer>(surface);
                    break;
                case OverlayDirtyKind.UpperTemperature:
                    Find.World.renderer.SetDirty<AtmosphereWorldUpperTemperatureLayer>(surface);
                    break;
                case OverlayDirtyKind.UpperHumidity:
                    Find.World.renderer.SetDirty<AtmosphereWorldUpperHumidityLayer>(surface);
                    break;
                case OverlayDirtyKind.UpperPressure:
                    Find.World.renderer.SetDirty<AtmosphereWorldUpperAirPressureLayer>(surface);
                    break;
                case OverlayDirtyKind.UpperWind:
                    Find.World.renderer.SetDirty<AtmosphereWorldUpperWindLayer>(surface);
                    break;
                case OverlayDirtyKind.Clouds:
                    Find.World.renderer.SetDirty<AtmosphereWorldCloudLayer>(surface);
                    Find.World.renderer.SetDirty<AtmosphereWorldUpperCloudLayer>(surface);
                    Find.World.renderer.SetDirty<AtmosphereWorldCloudShadeLayer>(surface);
                    break;
                case OverlayDirtyKind.SurfaceTemperature:
                    Find.World.renderer.SetDirty<AtmosphereWorldSurfaceTemperatureLayer>(surface);
                    break;
                case OverlayDirtyKind.Altitude:
                    Find.World.renderer.SetDirty<AtmosphereWorldAltitudeLayer>(surface);
                    break;
                case OverlayDirtyKind.Precipitation:
                    Find.World.renderer.SetDirty<AtmosphereWorldPrecipitationLayer>(surface);
                    break;
            }
        }
    }
}
