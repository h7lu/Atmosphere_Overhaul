using System.Threading.Tasks;
using RimWorld.Planet;
using Verse;

namespace AtmosphereOverhaul.Simulation.Global
{
    public sealed class GlobalSimulationScheduler
    {
        private readonly GlobalForecastRingBuffer forecast;
        private PlanetLayer layer;
        private GlobalClimateTileCache tileCache;
        private IGlobalClimateEngine activeEngine;
        private object engineWorkspace;
        private Task<GlobalAtmosphereFrame> buildTask;
        private int buildTaskVersion;
        private int cacheVersion;
        private int buildingFrameTick = -1;
        private int buildingInputFrameTick = -1;
        private int buildStartGameTick;
        private int lastPublishedFrameTick = -1;
        private int lastFrameBuildTicks;
        private int completedFrameCount;
        private GlobalAtmosphereFrame publishedFrame;
        private double lastTaskStartRealTime = double.NegativeInfinity;
        private object buildingWorkspace;
        public bool Paused { get; private set; }
        public string WorkerFailure { get; private set; }

        public void Pause() { Paused = true; }

        public void Dispose()
        {
            Paused = true; cacheVersion++;
            RetireWorkspace();
        }

        private void RetireWorkspace()
        {
            var owned = engineWorkspace as IGlobalClimateWorkspace;
            engineWorkspace = null;
            if (owned == null) return;
            owned.Cancel();
            if (buildTask != null && ReferenceEquals(buildingWorkspace, owned))
                buildTask.ContinueWith(t => owned.Dispose(), TaskScheduler.Default);
            else owned.Dispose();
        }

        public GlobalSimulationScheduler(GlobalForecastRingBuffer forecast)
        {
            this.forecast = forecast;
        }

        public GlobalClimateTileCache TileCache
        {
            get { return tileCache; }
        }

        public GlobalAtmosphereFrame PublishedFrame
        {
            get { return publishedFrame; }
        }

        public GlobalClimateEngineMode ActiveEngineMode
        {
            get { return activeEngine != null ? activeEngine.Mode : GlobalClimateEngineMode.Performative; }
        }

        public int FutureReserveCount
        {
            get
            {
                return forecast != null && publishedFrame != null
                    ? forecast.CountFutureFrames(publishedFrame.FrameTick, GlobalClimateConstants.ForecastLeadFrames - 1)
                    : 0;
            }
        }

        public bool TryGetOceanCurrentDisplay(int tileId, out float east, out float north, out float heat)
        {
            if (tileCache != null
                && (uint)tileId < (uint)tileCache.TileCount
                && tileCache.Ocean[tileId])
            {
                east = tileCache.OceanCurrentEast[tileId];
                north = tileCache.OceanCurrentNorth[tileId];
                heat = tileCache.OceanCurrentHeat[tileId];
                return true;
            }

            east = 0f;
            north = 0f;
            heat = 0f;
            return false;
        }

        public void SetPlanetLayer(PlanetLayer newLayer)
        {
            if (layer == newLayer)
            {
                return;
            }

            RebuildPlanetLayer(newLayer);
        }

        public void RebuildPlanetLayer(PlanetLayer newLayer)
        {
            RetireWorkspace();
            layer = newLayer;
            tileCache = GlobalClimateTileCache.Build(newLayer);
            cacheVersion++;
            buildingFrameTick = -1;
            lastPublishedFrameTick = -1;
            lastFrameBuildTicks = 0;
            completedFrameCount = 0;
            publishedFrame = null;
            activeEngine = null;
            engineWorkspace = null;
            WorkerFailure = null;
            if (forecast != null)
            {
                forecast.Clear();
            }
        }

        public bool Pump(int currentGameTick, double realTimeSeconds, float actualTicksPerSecond, bool paused)
        {
            if (layer == null || tileCache == null || forecast == null || tileCache.TileCount <= 0)
            {
                return false;
            }

            EnsureConfiguredEngine(GlobalClimateConstants.FrameStartTick(currentGameTick));

            if (buildTask != null)
            {
                return CompleteTaskIfReady(currentGameTick);
            }
            if (Paused || WorkerFailure != null) return false;

            int currentFrameTick = GlobalClimateConstants.FrameStartTick(currentGameTick);
            bool hasExactCurrentFrame = publishedFrame != null && publishedFrame.FrameTick == currentFrameTick;
            int reserve = hasExactCurrentFrame
                ? forecast.CountFutureFrames(currentFrameTick, GlobalClimateConstants.ForecastLeadFrames - 1)
                : 0;
            if (reserve >= GlobalClimateConstants.ForecastLeadFrames - 1)
            {
                return false;
            }

            int missingFrameTick;
            if (!TryFindMissingFrameTick(currentGameTick, out missingFrameTick))
            {
                return false;
            }

            bool urgent = paused || !hasExactCurrentFrame || reserve == 0;
            if (!urgent)
            {
                float targetSolverTicksPerSecond = TargetSolverTicksPerSecond(reserve, actualTicksPerSecond);
                double desiredGapSeconds = GlobalClimateConstants.GlobalFrameIntervalTicks / System.Math.Max(1.0, targetSolverTicksPerSecond);
                if (realTimeSeconds - lastTaskStartRealTime < desiredGapSeconds)
                {
                    return false;
                }
            }

            StartFrame(missingFrameTick, currentGameTick, realTimeSeconds);
            return false;
        }

        public bool TryPromoteDisplayFrame(int currentGameTick, out GlobalAtmosphereFrame frame)
        {
            int requiredTick = GlobalClimateConstants.FrameStartTick(currentGameTick);
            if (publishedFrame != null && publishedFrame.FrameTick == requiredTick)
            {
                frame = publishedFrame;
                return true;
            }

            if (forecast != null && forecast.TryGetFrameForTick(requiredTick, out frame))
            {
                publishedFrame = frame;
                forecast.DiscardBefore(requiredTick);
                return true;
            }

            frame = publishedFrame;
            return false;
        }

        public int ContiguousReadyFrameCount(int currentGameTick)
        {
            GlobalAtmosphereFrame frame;
            if (forecast == null || !forecast.TryGetFrameForTick(currentGameTick, out frame)) return 0;
            return 1 + forecast.CountFutureFrames(frame.FrameTick, GlobalClimateConstants.ForecastLeadFrames - 1);
        }

        public bool TryGetFrameForTick(int tick, out GlobalAtmosphereFrame frame)
        {
            if (forecast == null)
            {
                frame = null;
                return false;
            }

            return forecast.TryGetFrameForTick(tick, out frame);
        }

        public bool RestoreCurrentFrame(GlobalAtmosphereFrame frame)
        {
            if (forecast == null || tileCache == null || frame == null || frame.TileCount != tileCache.TileCount)
            {
                return false;
            }

            RetireWorkspace();
            cacheVersion++;
            forecast.Clear();
            forecast.Publish(frame);
            buildingFrameTick = -1;
            lastPublishedFrameTick = frame.FrameTick;
            lastFrameBuildTicks = 0;
            completedFrameCount = 1;
            publishedFrame = frame;
            WorkerFailure = null;
            engineWorkspace = activeEngine != null ? activeEngine.CreateWorkspace() : null;
            return true;
        }

        public int TruncateForecastAfter(int keepFrameTick)
        {
            if (forecast == null) return 0;
            int dropped = forecast.DiscardAfter(keepFrameTick);
            bool buildingBeyond = buildTask != null && buildingFrameTick > keepFrameTick;
            if (dropped == 0 && !buildingBeyond) return 0;
            RetireWorkspace();
            cacheVersion++;
            engineWorkspace = activeEngine != null ? activeEngine.CreateWorkspace() : null;
            GlobalAtmosphereFrame latest;
            lastPublishedFrameTick = forecast.TryGetLatestFrameBefore(keepFrameTick + 1, out latest) && latest != null ? latest.FrameTick : -1;
            return dropped;
        }

        private bool CompleteTaskIfReady(int currentGameTick)
        {
            if (buildTask == null || !buildTask.IsCompleted)
            {
                return false;
            }

            Task<GlobalAtmosphereFrame> completedTask = buildTask;
            int completedVersion = buildTaskVersion;
            int expectedOutputTick = buildingFrameTick;
            int expectedInputTick = buildingInputFrameTick;
            buildTask = null;
            buildTaskVersion = 0;
            buildingFrameTick = -1;
            buildingInputFrameTick = -1;
            buildingWorkspace = null;

            if (completedVersion != cacheVersion) return false;

            if (completedTask.IsFaulted)
            {
                WorkerFailure = completedTask.Exception.GetBaseException().Message;
                RetireWorkspace();
                Log.Error("[AtmosphereOverhaul] Global climate worker stopped; last complete weather retained: " + completedTask.Exception);
                return false;
            }

            if (completedTask.IsCanceled)
            {
                return false;
            }

            GlobalAtmosphereFrame frame = completedTask.Result;
            if (completedVersion != cacheVersion
                || frame == null
                || frame.FrameTick != expectedOutputTick
                || (expectedInputTick >= 0 && frame.FrameTick != expectedInputTick + GlobalClimateConstants.GlobalFrameIntervalTicks))
            {
                return false;
            }

            forecast.Publish(frame);
            if (publishedFrame != null && publishedFrame.FrameTick == frame.FrameTick) publishedFrame = frame;
            lastPublishedFrameTick = frame.FrameTick;
            lastFrameBuildTicks = currentGameTick - buildStartGameTick + 1;
            completedFrameCount++;
            return true;
        }

        private void StartFrame(int frameTick, int currentGameTick, double realTimeSeconds)
        {
            EnsureConfiguredEngine(frameTick);
            GlobalClimateTileCache cacheSnapshot = tileCache;
            IGlobalClimateEngine engineSnapshot = activeEngine;
            object workspaceSnapshot = engineWorkspace;
            buildingWorkspace = workspaceSnapshot;
            GlobalAtmosphereFrame frame = forecast.TakeOrCreateFrame(frameTick, cacheSnapshot.TileCount);
            GlobalAtmosphereFrame previousFrame;
            ResolveContinuousPreviousFrame(ref frame, out previousFrame);
            int versionSnapshot = cacheVersion;
            buildTaskVersion = versionSnapshot;
            buildingFrameTick = frame.FrameTick;
            buildingInputFrameTick = previousFrame != null ? previousFrame.FrameTick : -1;
            buildStartGameTick = currentGameTick;
            lastTaskStartRealTime = realTimeSeconds;

            buildTask = Task.Run(delegate
            {
                engineSnapshot.FillFrame(cacheSnapshot, frame, previousFrame, workspaceSnapshot);
                frame.EngineMode = engineSnapshot.Mode;
                return frame;
            });
        }

        private void EnsureConfiguredEngine(int frameTick)
        {
            IGlobalClimateEngine configured = GlobalClimateEngineRegistry.Configured(frameTick);
            if (activeEngine == configured)
            {
                if (engineWorkspace == null) engineWorkspace = configured.CreateWorkspace();
                return;
            }

            RetireWorkspace();
            activeEngine = configured;
            engineWorkspace = configured.CreateWorkspace();
            cacheVersion++;
            WorkerFailure = null;
            if (forecast != null)
            {
                forecast.KeepOnly(publishedFrame);
            }
        }

        private static float TargetSolverTicksPerSecond(int reserve, float actualTicksPerSecond)
        {
            float actual = System.Math.Max(0f, actualTicksPerSecond);
            if (reserve >= 21)
            {
                return System.Math.Max(1f, actual);
            }

            float deficit = System.Math.Max(0f, System.Math.Min(1f, (21f - reserve) / 21f));
            float urgencyMultiplier = 3f + 5f * deficit * deficit;
            return System.Math.Max(180f, actual * urgencyMultiplier);
        }

        private void ResolveContinuousPreviousFrame(ref GlobalAtmosphereFrame frame, out GlobalAtmosphereFrame previousFrame)
        {
            int previousTick = frame.FrameTick - GlobalClimateConstants.GlobalFrameIntervalTicks;
            if (forecast.TryGetFrameForTick(previousTick, out previousFrame))
            {
                return;
            }

            GlobalAtmosphereFrame latestBefore;
            if (forecast.TryGetLatestFrameBefore(frame.FrameTick, out latestBefore)
                && latestBefore != null
                && latestBefore.TileCount == frame.TileCount)
            {
                int continuousFrameTick = latestBefore.FrameTick + GlobalClimateConstants.GlobalFrameIntervalTicks;
                if (continuousFrameTick != frame.FrameTick)
                {
                    frame = forecast.TakeOrCreateFrame(continuousFrameTick, frame.TileCount);
                }

                previousFrame = latestBefore;
                return;
            }

            previousFrame = null;
        }

        private bool TryFindMissingFrameTick(int currentGameTick, out int missingFrameTick)
        {
            int firstFrameTick = GlobalClimateConstants.FrameStartTick(currentGameTick);
            int lastFrameTick = firstFrameTick + (GlobalClimateConstants.ForecastLeadFrames - 1) * GlobalClimateConstants.GlobalFrameIntervalTicks;
            GlobalAtmosphereFrame latestFrame;
            if (forecast.TryGetLatestFrameBefore(lastFrameTick + GlobalClimateConstants.GlobalFrameIntervalTicks, out latestFrame)
                && latestFrame != null
                && latestFrame.FrameTick < lastFrameTick)
            {
                int nextFrameTick = latestFrame.FrameTick + GlobalClimateConstants.GlobalFrameIntervalTicks;
                if (!forecast.ContainsFrameTick(nextFrameTick)
                    && (buildTask == null || buildingFrameTick != nextFrameTick))
                {
                    missingFrameTick = nextFrameTick;
                    return true;
                }
            }

            for (int offset = 0; offset < GlobalClimateConstants.ForecastLeadFrames; offset++)
            {
                int frameTick = firstFrameTick + offset * GlobalClimateConstants.GlobalFrameIntervalTicks;
                if (!forecast.ContainsFrameTick(frameTick))
                {
                    if (buildTask == null || buildingFrameTick != frameTick)
                    {
                        missingFrameTick = frameTick;
                        return true;
                    }
                }
            }

            missingFrameTick = -1;
            return false;
        }
    }
}
