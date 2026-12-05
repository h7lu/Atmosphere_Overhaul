using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;

namespace AtmosphereOverhaul.Simulation
{
    internal enum LocalAtmosphereProfileMode
    {
        Off = 0,
        Summary = 1,
        Detailed = 2
    }

    internal enum LocalAtmosphereProfileEvent
    {
        LocalSimulationStep,
        EngineStep,
        TemporalPatchAdvance,
        AdvanceProvisional,
        ProjectAndFinalize,
        Projection,
        CompressibleSolve,
        CompressiblePressureSetup,
        SorPass,
        PackedSorPreparation,
        PackedSorRepacking,
        PackedSorExecution,
        JacobiExecution,
        DuctsBeginSolve,
        DuctsAfterSweep,
        NozzlePressureEdges,
        ChokeUpdate,
        DeflateEnclosures,
        DeflateRegionMeans,
        DuctCoarseBegin,
        DuctCoarseBlock,
        DuctCoarseEnclosures,
        DuctCoarseEnd,
        DuctsEndSolve,
        FinishDucts,
        DuctGasTransport,
        DuctGasTransfer,
        DuctNetworkAdvection,
        VelocityAdvection,
        ScalarAdvection,
        OxygenAdvection,
        // Experimental coupled solver stages: Detailed mode only.
        CoupledDuctRhsPrepare,
        CoupledDuctRhsRefresh,
        CoupledDuctFlowRefresh,
        CoupledCoarseCorrection,
        CoupledCoarseAssembly,
        CoupledCoarseResidual,
        CoupledCoarseDenseSolve,
        CoupledCoarseBacktracking,
        CoupledCoarseRollback,
        CoupledDuctFinalFlow,
        Count
    }

    internal enum LocalAtmosphereSolverPath
    {
        None = 0,
        Sor = 1,
        PackedSor = 2,
        AdaptiveSor = 3,
        Jacobi = 4,
        CoupledRhsSor = 5,
        CoupledRhsJacobi = 6,
        CoupledCoarseSor = 7,
        CoupledCoarseJacobi = 8
    }

    internal struct LocalAtmosphereProfileContext
    {
        internal int GameTick;
        internal int SimulationIntervalGameTicks;
        internal int LastSimulationElapsedGameTicks;
        internal int MapId;
        internal int MapWidth;
        internal int MapHeight;
        internal int ActiveCells;
        internal int DuctPorts;
        internal int DuctNodes;
        internal int DuctConnectedComponents;
        internal int NozzlePumps;
        internal int EnclosureComponents;
        internal int AirMoverComponents;
        internal int PressureIterations;
        internal int CompressibleMinSweeps;
        internal int CompressibleMaxSweeps;
        internal int DeflationEvery;
        internal int ChokeEvery;
        internal float TimeStep;
        internal float PressureAccelerationScale;
        internal float CompressibleSolver;
        internal float CompressibleAdaptive;
        internal float CompressibleSolveTolerance;
        internal bool CompressibleActive;
        internal bool DiagnoseCompressibleSolve;
        internal bool TemporalPatchesActive;
        internal bool GlobalSubcyclingActive;
    }

    internal static class LocalAtmosphereProfiler
    {
        private const int SampleCapacity = 512;
        private const int MaxNestingDepth = 32;

        private static int mode;
        private static int generation;
        // Record/reset/snapshot share this gate. Off-mode scopes never enter it.
        private static readonly object statisticsGate = new object();
        private static EventStatistics[] eventStatistics;
        private static int[] solverPathCounts;
        private static long[] coupledCoarseOutcomeCounts;
        private static int[] sweepSamples;
        private static long sweepSampleSequence;
        private static long solveCount;
        private static long totalSweeps;
        private static int lastSweeps;
        private static int maximumSweeps;
        private static int lastSolverPath;
        private static long lastResidualBits = BitConverter.DoubleToInt64Bits(double.NaN);
        private static LocalAtmosphereProfileContext context;
        private static long sessionStartTimestamp;
        private static long processManagedHeapBytesAtStart;
        private static int gc0AtStart, gc1AtStart, gc2AtStart;
#if RW17
        private static long processAllocatedBytesAtStart;
#endif

        [ThreadStatic] private static ProfileFrame[] frames;
        [ThreadStatic] private static int frameDepth;

        internal static LocalAtmosphereProfileMode Mode
        {
            get { return (LocalAtmosphereProfileMode)Volatile.Read(ref mode); }
        }

        internal static int ActiveGeneration
        {
            get
            {
                return Volatile.Read(ref mode) == (int)LocalAtmosphereProfileMode.Off
                    ? -1 : Volatile.Read(ref generation);
            }
        }

        internal static void SetMode(LocalAtmosphereProfileMode nextMode, LocalAtmosphereProfileContext nextContext)
        {
            ResetSession(nextMode, nextContext);
        }

        internal static void Reset(LocalAtmosphereProfileContext nextContext)
        {
            ResetSession(Mode, nextContext);
        }

        private static void ResetSession(LocalAtmosphereProfileMode nextMode, LocalAtmosphereProfileContext nextContext)
        {
            if ((int)nextMode < (int)LocalAtmosphereProfileMode.Off
                || (int)nextMode > (int)LocalAtmosphereProfileMode.Detailed)
                nextMode = LocalAtmosphereProfileMode.Off;

            lock (statisticsGate)
            {
                Volatile.Write(ref mode, (int)LocalAtmosphereProfileMode.Off);
                Interlocked.Increment(ref generation);
                if (nextMode != LocalAtmosphereProfileMode.Off) EnsureStatistics();
                ClearStatistics();
                context = nextContext;
                sessionStartTimestamp = Stopwatch.GetTimestamp();
                processManagedHeapBytesAtStart = GC.GetTotalMemory(false);
                gc0AtStart = GC.CollectionCount(0);
                gc1AtStart = GC.CollectionCount(1);
                gc2AtStart = GC.CollectionCount(2);
#if RW17
                processAllocatedBytesAtStart = GC.GetTotalAllocatedBytes(false);
#endif
                Volatile.Write(ref mode, (int)nextMode);
            }
        }

        internal static Scope Begin(LocalAtmosphereProfileEvent profileEvent)
        {
            int currentMode = Volatile.Read(ref mode);
            if (currentMode == (int)LocalAtmosphereProfileMode.Off
                || (currentMode == (int)LocalAtmosphereProfileMode.Summary && !IsSummaryEvent(profileEvent)))
                return default(Scope);

            int currentGeneration = Volatile.Read(ref generation);
            if (currentMode != Volatile.Read(ref mode)) return default(Scope);
            EventStatistics[] statistics = eventStatistics;
            if (statistics == null) return default(Scope);

            if (frameDepth > 0 && frames[frameDepth - 1].Generation != currentGeneration)
                return default(Scope);

            if (frames == null) frames = new ProfileFrame[MaxNestingDepth];
            int frame = frameDepth;
            if (frame < MaxNestingDepth)
            {
                frames[frame] = new ProfileFrame { Generation = currentGeneration };
                frameDepth = frame + 1;
            }
            else frame = -1;

            long startTicks = Stopwatch.GetTimestamp();
            long startAllocatedBytes = GC.GetAllocatedBytesForCurrentThread();
            return new Scope((int)profileEvent, currentGeneration, startTicks, startAllocatedBytes, frame);
        }

        internal static void RecordSolve(int expectedGeneration, LocalAtmosphereSolverPath solverPath,
            int sweeps, float residual, bool residualDiagnosticEnabled)
        {
            if (!TryEnterWriter(expectedGeneration)) return;
            try
            {
                solveCount++;
                totalSweeps += Math.Max(0, sweeps);
                lastSweeps = sweeps;
                maximumSweeps = Math.Max(maximumSweeps, sweeps);
                lastSolverPath = (int)solverPath;
                if (solverPathCounts != null && (int)solverPath >= 0 && (int)solverPath < solverPathCounts.Length)
                    solverPathCounts[(int)solverPath]++;
                if (sweepSamples != null)
                {
                    sweepSamples[(int)(sweepSampleSequence % SampleCapacity)] = Math.Max(0, sweeps);
                    sweepSampleSequence++;
                }
                if (residualDiagnosticEnabled && IsFinite(residual))
                    lastResidualBits = BitConverter.DoubleToInt64Bits(residual);
            }
            finally { Monitor.Exit(statisticsGate); }
        }

        // Count every scheduled coarse invocation (including skips and already
        // converged results) in the same generation as the enclosing solve.
        internal static void RecordCoupledCoarseOutcome(int expectedGeneration,
            LocalAtmosphereEngine.CoupledCoarseStatus outcome)
        {
            if (!TryEnterWriter(expectedGeneration)) return;
            try
            {
                int index = (int)outcome;
                if (coupledCoarseOutcomeCounts != null && (uint)index < (uint)coupledCoarseOutcomeCounts.Length)
                    coupledCoarseOutcomeCounts[index]++;
            }
            finally { Monitor.Exit(statisticsGate); }
        }

        private sealed class ExportSnapshot
        {
            internal LocalAtmosphereProfileMode Mode;
            internal LocalAtmosphereProfileContext Context;
            internal EventStatistics[] Events;
            internal int[] Paths, SweepSamples;
            internal long[] Outcomes;
            internal long SweepSequence, SolveCount, TotalSweeps, ResidualBits;
            internal int LastSweeps, MaximumSweeps, LastPath;
            internal long SessionTicks, HeapStart, HeapEnd;
            internal int Gc0, Gc1, Gc2;
#if RW17
            internal long ProcessAllocatedBytes;
#endif
        }

        private static ExportSnapshot CaptureExportSnapshot()
        {
            lock (statisticsGate)
            {
                bool hasSession = sessionStartTimestamp != 0L;
                long exportTimestamp = Stopwatch.GetTimestamp();
                long processHeapBytesAtEnd = GC.GetTotalMemory(false);
                long processHeapBytesAtReset = hasSession ? processManagedHeapBytesAtStart : processHeapBytesAtEnd;
                int gc0Delta = hasSession ? GC.CollectionCount(0) - gc0AtStart : 0;
                int gc1Delta = hasSession ? GC.CollectionCount(1) - gc1AtStart : 0;
                int gc2Delta = hasSession ? GC.CollectionCount(2) - gc2AtStart : 0;
#if RW17
                long processAllocatedBytes = hasSession
                    ? Math.Max(0L, GC.GetTotalAllocatedBytes(false) - processAllocatedBytesAtStart) : 0L;
#endif
                long sessionTicks = hasSession ? Math.Max(0L, exportTimestamp - sessionStartTimestamp) : 0L;
                var snapshot = new ExportSnapshot
                {
                    Mode = Mode, Context = context,
                    Paths = solverPathCounts == null ? null : (int[])solverPathCounts.Clone(),
                    Outcomes = coupledCoarseOutcomeCounts == null ? null : (long[])coupledCoarseOutcomeCounts.Clone(),
                    SweepSamples = sweepSamples == null ? null : (int[])sweepSamples.Clone(),
                    SweepSequence = sweepSampleSequence, SolveCount = solveCount, TotalSweeps = totalSweeps,
                    LastSweeps = lastSweeps, MaximumSweeps = maximumSweeps, LastPath = lastSolverPath,
                    ResidualBits = lastResidualBits, SessionTicks = sessionTicks,
                    HeapStart = processHeapBytesAtReset, HeapEnd = processHeapBytesAtEnd,
                    Gc0 = gc0Delta, Gc1 = gc1Delta, Gc2 = gc2Delta,
#if RW17
                    ProcessAllocatedBytes = processAllocatedBytes,
#endif
                };
                if (eventStatistics != null && snapshot.Mode != LocalAtmosphereProfileMode.Off)
                {
                    snapshot.Events = new EventStatistics[eventStatistics.Length];
                    for (int i = 0; i < eventStatistics.Length; i++)
                        snapshot.Events[i] = eventStatistics[i].Snapshot();
                }
                return snapshot;
            }
        }

        private static long ReadCoarseOutcomeCount(ExportSnapshot snapshot, LocalAtmosphereEngine.CoupledCoarseStatus outcome)
        {
            return snapshot.Outcomes == null ? 0L : snapshot.Outcomes[(int)outcome];
        }

        internal static string ExportJson(int exportGameTick)
        {
            ExportSnapshot snapshot = CaptureExportSnapshot();
            StringBuilder json = new StringBuilder(8192);
            json.Append("{\"schema\":\"ao.native-profile.v1\",\"mode\":\"")
                .Append(ModeName(snapshot.Mode)).Append("\",\"sampleWindowPerEvent\":").Append(SampleCapacity)
                .Append(",\"timingSemantics\":\"inclusive durations overlap; exclusive durations subtract timed child scopes on the same managed thread\"")
                .Append(",\"allocationSemantics\":\"per-event current-thread allocations exclude parallel worker threads; process-wide allocation is session-wide and includes concurrent process activity\"")
                .Append(",\"context\":");
            AppendContext(json, snapshot.Context, exportGameTick);
            json.Append(",\"session\":{\"elapsedMs\":"); AppendMilliseconds(json, snapshot.SessionTicks);
            json.Append(",\"processManagedHeapBytesAtReset\":").Append(snapshot.HeapStart)
                .Append(",\"processManagedHeapBytesAtExport\":").Append(snapshot.HeapEnd)
                .Append(",\"processManagedHeapBytesDelta\":").Append(snapshot.HeapEnd - snapshot.HeapStart)
#if RW17
                .Append(",\"processWideManagedAllocatedBytes\":").Append(snapshot.ProcessAllocatedBytes)
#else
                .Append(",\"processWideManagedAllocatedBytes\":null")
#endif
                .Append(",\"gcCollectionDeltas\":[").Append(Math.Max(0, snapshot.Gc0)).Append(',')
                .Append(Math.Max(0, snapshot.Gc1)).Append(',').Append(Math.Max(0, snapshot.Gc2)).Append("]}")
                .Append(",\"solver\":");
            AppendSolver(json, snapshot);
            json.Append(",\"residualDiagnostic\":{\"enabledAtReset\":")
                .Append(snapshot.Context.DiagnoseCompressibleSolve ? "true" : "false")
                .Append(",\"lastCompressibleCellEquationResidual\":");
            double residual = BitConverter.Int64BitsToDouble(snapshot.ResidualBits);
            AppendNullableNumber(json, snapshot.Context.DiagnoseCompressibleSolve && IsFinite(residual) ? residual : double.NaN);
            json.Append(",\"scope\":\"compressible cell equation only; duct and nozzle coupling residuals are excluded\"}")
                .Append(",\"events\":[");

            bool first = true;
            EventStatistics[] statistics = snapshot.Events;
            if (statistics != null && snapshot.Mode != LocalAtmosphereProfileMode.Off)
            {
                for (int i = 0; i < statistics.Length; i++)
                {
                    EventStatistics item = statistics[i];
                    if (snapshot.Mode == LocalAtmosphereProfileMode.Summary && Interlocked.Read(ref item.Invocations) == 0) continue;
                    if (!first) json.Append(',');
                    first = false;
                    AppendEvent(json, (LocalAtmosphereProfileEvent)i, item);
                }
            }
            json.Append("]}");
            return json.ToString();
        }

        private static void AppendContext(StringBuilder json, LocalAtmosphereProfileContext value, int exportGameTick)
        {
            json.Append("{\"capturedAtGameTick\":").Append(value.GameTick)
                .Append(",\"exportedAtGameTick\":").Append(exportGameTick)
                .Append(",\"simulationIntervalGameTicks\":").Append(value.SimulationIntervalGameTicks)
                .Append(",\"lastSimulationElapsedGameTicks\":").Append(value.LastSimulationElapsedGameTicks)
                .Append(",\"mapId\":").Append(value.MapId)
                .Append(",\"mapWidth\":").Append(value.MapWidth)
                .Append(",\"mapHeight\":").Append(value.MapHeight)
                .Append(",\"activeCells\":").Append(value.ActiveCells)
                .Append(",\"ductPortCount\":").Append(value.DuctPorts)
                .Append(",\"ductNodeCount\":").Append(value.DuctNodes)
                .Append(",\"ductConnectedComponents\":").Append(value.DuctConnectedComponents)
                .Append(",\"nozzlePumpCount\":").Append(value.NozzlePumps)
                .Append(",\"enclosureComponentCount\":").Append(value.EnclosureComponents)
                .Append(",\"airMoverComponentCount\":").Append(value.AirMoverComponents)
                .Append(",\"timeStep\":"); AppendNullableNumber(json, value.TimeStep);
            json.Append(",\"pressureIterations\":").Append(value.PressureIterations)
                .Append(",\"pressureAccelerationScale\":"); AppendNullableNumber(json, value.PressureAccelerationScale);
            json.Append(",\"compressibleActive\":").Append(value.CompressibleActive ? "true" : "false")
                .Append(",\"compressibleSolverSetting\":"); AppendNullableNumber(json, value.CompressibleSolver);
            json.Append(",\"compressibleAdaptiveSetting\":"); AppendNullableNumber(json, value.CompressibleAdaptive);
            json.Append(",\"compressibleMinSweeps\":").Append(value.CompressibleMinSweeps)
                .Append(",\"compressibleMaxSweeps\":").Append(value.CompressibleMaxSweeps)
                .Append(",\"compressibleSolveTolerance\":"); AppendNullableNumber(json, value.CompressibleSolveTolerance);
            json.Append(",\"deflationEvery\":").Append(value.DeflationEvery)
                .Append(",\"chokeEvery\":").Append(value.ChokeEvery)
                .Append(",\"temporalPatchesActive\":").Append(value.TemporalPatchesActive ? "true" : "false")
                .Append(",\"globalSubcyclingActive\":").Append(value.GlobalSubcyclingActive ? "true" : "false")
                .Append('}');
        }

        private static void AppendSolver(StringBuilder json, ExportSnapshot snapshot)
        {
            long count = snapshot.SolveCount;
            json.Append("{\"compressibleSolveCount\":").Append(count)
                .Append(",\"lastPath\":\"").Append(PathName((LocalAtmosphereSolverPath)snapshot.LastPath)).Append('"')
                .Append(",\"pathCounts\":{\"sor\":").Append(ReadPathCount(snapshot, (int)LocalAtmosphereSolverPath.Sor))
                .Append(",\"packedSor\":").Append(ReadPathCount(snapshot, (int)LocalAtmosphereSolverPath.PackedSor))
                .Append(",\"adaptiveSor\":").Append(ReadPathCount(snapshot, (int)LocalAtmosphereSolverPath.AdaptiveSor))
                .Append(",\"jacobi\":").Append(ReadPathCount(snapshot, (int)LocalAtmosphereSolverPath.Jacobi))
                .Append(",\"coupledRhsSor\":").Append(ReadPathCount(snapshot, (int)LocalAtmosphereSolverPath.CoupledRhsSor))
                .Append(",\"coupledRhsJacobi\":").Append(ReadPathCount(snapshot, (int)LocalAtmosphereSolverPath.CoupledRhsJacobi))
                .Append(",\"coupledCoarseSor\":").Append(ReadPathCount(snapshot, (int)LocalAtmosphereSolverPath.CoupledCoarseSor))
                .Append(",\"coupledCoarseJacobi\":").Append(ReadPathCount(snapshot, (int)LocalAtmosphereSolverPath.CoupledCoarseJacobi)).Append('}')
                .Append(",\"coupledCoarseOutcomes\":{\"skipped\":").Append(ReadCoarseOutcomeCount(snapshot, LocalAtmosphereEngine.CoupledCoarseStatus.Skipped))
                .Append(",\"alreadyConverged\":").Append(ReadCoarseOutcomeCount(snapshot, LocalAtmosphereEngine.CoupledCoarseStatus.AlreadyConverged))
                .Append(",\"rejected\":").Append(ReadCoarseOutcomeCount(snapshot, LocalAtmosphereEngine.CoupledCoarseStatus.Rejected))
                .Append(",\"accepted\":").Append(ReadCoarseOutcomeCount(snapshot, LocalAtmosphereEngine.CoupledCoarseStatus.Accepted))
                .Append(",\"error\":").Append(ReadCoarseOutcomeCount(snapshot, LocalAtmosphereEngine.CoupledCoarseStatus.Error)).Append('}')
                .Append(",\"lastSweeps\":").Append(snapshot.LastSweeps)
                .Append(",\"meanSweeps\":");
            AppendNullableNumber(json, count > 0 ? (double)snapshot.TotalSweeps / count : double.NaN);
            json.Append(",\"maximumSweeps\":").Append(snapshot.MaximumSweeps)
                .Append(",\"sweepSampleCount\":");
            long sequence = snapshot.SweepSequence;
            int sampleCount = (int)Math.Min(sequence, SampleCapacity);
            json.Append(sampleCount).Append(",\"sweepMedian\":");
            AppendSweepPercentile(json, snapshot, sequence, sampleCount, 0.50d);
            json.Append(",\"sweepP95\":"); AppendSweepPercentile(json, snapshot, sequence, sampleCount, 0.95d);
            json.Append(",\"sweepP99\":"); AppendSweepPercentile(json, snapshot, sequence, sampleCount, 0.99d);
            json.Append('}');
        }

        private static void AppendSweepPercentile(StringBuilder json, ExportSnapshot snapshot, long sequence, int sampleCount, double percentile)
        {
            if (sampleCount == 0 || snapshot.SweepSamples == null) { json.Append("null"); return; }
            int[] copy = new int[sampleCount];
            long first = sequence - sampleCount + 1;
            for (int i = 0; i < sampleCount; i++)
                copy[i] = snapshot.SweepSamples[(int)((first + i - 1) % SampleCapacity)];
            Array.Sort(copy);
            int index = Math.Max(0, (int)Math.Ceiling(percentile * sampleCount) - 1);
            json.Append(copy[index]);
        }

        private static void AppendEvent(StringBuilder json, LocalAtmosphereProfileEvent profileEvent, EventStatistics item)
        {
            long invocations = Interlocked.Read(ref item.Invocations);
            long inclusiveTicks = Interlocked.Read(ref item.InclusiveTicks);
            long exclusiveTicks = Interlocked.Read(ref item.ExclusiveTicks);
            long threadInclusiveBytes = Interlocked.Read(ref item.ThreadInclusiveBytes);
            long threadExclusiveBytes = Interlocked.Read(ref item.ThreadExclusiveBytes);
            long sequence = Interlocked.Read(ref item.SampleSequence);
            int sampleCount = (int)Math.Min(sequence, SampleCapacity);
            long[] samples = null;
            if (sampleCount > 0)
            {
                samples = new long[sampleCount];
                long firstSequence = sequence - sampleCount + 1;
                for (int i = 0; i < sampleCount; i++)
                    samples[i] = Volatile.Read(ref item.Samples[(int)((firstSequence + i - 1) % SampleCapacity)]);
                Array.Sort(samples);
            }

            json.Append("{\"name\":\"").Append(EventName(profileEvent)).Append('"')
                .Append(",\"invocations\":").Append(invocations)
                .Append(",\"timingMs\":{\"inclusiveTotal\":"); AppendMilliseconds(json, inclusiveTicks);
            json.Append(",\"inclusiveMean\":"); AppendNullableMilliseconds(json, invocations > 0 ? (double)inclusiveTicks / invocations : double.NaN);
            json.Append(",\"exclusiveTotal\":"); AppendMilliseconds(json, exclusiveTicks);
            json.Append(",\"median\":"); AppendPercentile(json, samples, 0.50d);
            json.Append(",\"p95\":"); AppendPercentile(json, samples, 0.95d);
            json.Append(",\"p99\":"); AppendPercentile(json, samples, 0.99d);
            json.Append(",\"maximum\":"); AppendMilliseconds(json, Interlocked.Read(ref item.MaximumTicks));
            json.Append(",\"percentileSamples\":").Append(sampleCount).Append('}')
                .Append(",\"currentThreadAllocatedBytes\":{\"inclusiveTotal\":").Append(threadInclusiveBytes)
                .Append(",\"exclusiveTotal\":").Append(threadExclusiveBytes).Append("}}");
        }

        private static void AppendPercentile(StringBuilder json, long[] sortedSamples, double percentile)
        {
            if (sortedSamples == null || sortedSamples.Length == 0) { json.Append("null"); return; }
            int index = Math.Max(0, (int)Math.Ceiling(percentile * sortedSamples.Length) - 1);
            AppendMilliseconds(json, sortedSamples[index]);
        }

        private static void AppendNullableMilliseconds(StringBuilder json, double ticks)
        {
            if (double.IsNaN(ticks) || double.IsInfinity(ticks)) { json.Append("null"); return; }
            AppendMilliseconds(json, ticks);
        }

        private static void AppendMilliseconds(StringBuilder json, long ticks)
        {
            AppendMilliseconds(json, (double)ticks);
        }

        private static void AppendMilliseconds(StringBuilder json, double ticks)
        {
            AppendNullableNumber(json, ticks * 1000d / Stopwatch.Frequency);
        }

        private static void AppendNullableNumber(StringBuilder json, double value)
        {
            json.Append(IsFinite(value) ? value.ToString("R", CultureInfo.InvariantCulture) : "null");
        }

        private static void EnsureStatistics()
        {
            if (eventStatistics != null) return;
            eventStatistics = new EventStatistics[(int)LocalAtmosphereProfileEvent.Count];
            for (int i = 0; i < eventStatistics.Length; i++) eventStatistics[i] = new EventStatistics();
            solverPathCounts = new int[(int)LocalAtmosphereSolverPath.CoupledCoarseJacobi + 1];
            coupledCoarseOutcomeCounts = new long[(int)LocalAtmosphereEngine.CoupledCoarseStatus.Error + 1];
            sweepSamples = new int[SampleCapacity];
        }

        private static void ClearStatistics()
        {
            if (eventStatistics != null)
                for (int i = 0; i < eventStatistics.Length; i++) eventStatistics[i].Clear();
            if (solverPathCounts != null) Array.Clear(solverPathCounts, 0, solverPathCounts.Length);
            if (coupledCoarseOutcomeCounts != null) Array.Clear(coupledCoarseOutcomeCounts, 0, coupledCoarseOutcomeCounts.Length);
            if (sweepSamples != null) Array.Clear(sweepSamples, 0, sweepSamples.Length);
            Interlocked.Exchange(ref sweepSampleSequence, 0L);
            Interlocked.Exchange(ref solveCount, 0L);
            Interlocked.Exchange(ref totalSweeps, 0L);
            Volatile.Write(ref lastSweeps, 0);
            Volatile.Write(ref maximumSweeps, 0);
            Volatile.Write(ref lastSolverPath, 0);
            Interlocked.Exchange(ref lastResidualBits, BitConverter.DoubleToInt64Bits(double.NaN));
        }

        private static bool IsSummaryEvent(LocalAtmosphereProfileEvent profileEvent)
        {
            switch (profileEvent)
            {
                case LocalAtmosphereProfileEvent.LocalSimulationStep:
                case LocalAtmosphereProfileEvent.EngineStep:
                case LocalAtmosphereProfileEvent.TemporalPatchAdvance:
                case LocalAtmosphereProfileEvent.AdvanceProvisional:
                case LocalAtmosphereProfileEvent.ProjectAndFinalize:
                case LocalAtmosphereProfileEvent.Projection:
                case LocalAtmosphereProfileEvent.CompressibleSolve:
                case LocalAtmosphereProfileEvent.FinishDucts:
                case LocalAtmosphereProfileEvent.DuctGasTransport:
                case LocalAtmosphereProfileEvent.DuctNetworkAdvection:
                    return true;
                default:
                    return false;
            }
        }

        private static void End(int eventId, int scopeGeneration, long startTicks, long startAllocatedBytes, int frame)
        {
            if (scopeGeneration != Volatile.Read(ref generation))
            {
                PopFrame(frame);
                return;
            }

            long elapsedTicks = Math.Max(0L, Stopwatch.GetTimestamp() - startTicks);
            long allocatedBytes = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - startAllocatedBytes);
            long childTicks = 0L, childBytes = 0L;
            if (frame >= 0 && frameDepth == frame + 1)
            {
                childTicks = frames[frame].ChildTicks;
                childBytes = frames[frame].ChildAllocatedBytes;
                frameDepth = frame;
                if (frame > 0)
                {
                    frames[frame - 1].ChildTicks += elapsedTicks;
                    frames[frame - 1].ChildAllocatedBytes += allocatedBytes;
                }
            }
            EventStatistics[] statistics = eventStatistics;
            if (statistics == null || (uint)eventId >= (uint)statistics.Length) return;
            if (!TryEnterWriter(scopeGeneration)) return;
            try
            {
                statistics[eventId].Record(elapsedTicks, Math.Max(0L, elapsedTicks - childTicks),
                    allocatedBytes, Math.Max(0L, allocatedBytes - childBytes));
            }
            finally { Monitor.Exit(statisticsGate); }
        }

        private static bool TryEnterWriter(int expectedGeneration)
        {
            if (expectedGeneration < 0 || expectedGeneration != Volatile.Read(ref generation)
                || Volatile.Read(ref mode) == (int)LocalAtmosphereProfileMode.Off)
                return false;
            Monitor.Enter(statisticsGate);
            if (expectedGeneration == Volatile.Read(ref generation)
                && Volatile.Read(ref mode) != (int)LocalAtmosphereProfileMode.Off)
                return true;
            Monitor.Exit(statisticsGate);
            return false;
        }

        private static void PopFrame(int frame)
        {
            if (frame >= 0 && frameDepth == frame + 1) frameDepth = frame;
        }

        private static int ReadPathCount(ExportSnapshot snapshot, int index)
        {
            return snapshot.Paths == null || (uint)index >= (uint)snapshot.Paths.Length
                ? 0 : snapshot.Paths[index];
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static string ModeName(LocalAtmosphereProfileMode value)
        {
            switch (value)
            {
                case LocalAtmosphereProfileMode.Summary: return "Summary";
                case LocalAtmosphereProfileMode.Detailed: return "Detailed";
                default: return "Off";
            }
        }

        private static string PathName(LocalAtmosphereSolverPath value)
        {
            switch (value)
            {
                case LocalAtmosphereSolverPath.Sor: return "Sor";
                case LocalAtmosphereSolverPath.PackedSor: return "PackedSor";
                case LocalAtmosphereSolverPath.AdaptiveSor: return "AdaptiveSor";
                case LocalAtmosphereSolverPath.Jacobi: return "Jacobi";
                case LocalAtmosphereSolverPath.CoupledRhsSor: return "CoupledRhsSor";
                case LocalAtmosphereSolverPath.CoupledRhsJacobi: return "CoupledRhsJacobi";
                case LocalAtmosphereSolverPath.CoupledCoarseSor: return "CoupledCoarseSor";
                case LocalAtmosphereSolverPath.CoupledCoarseJacobi: return "CoupledCoarseJacobi";
                default: return "None";
            }
        }

        private static string EventName(LocalAtmosphereProfileEvent value)
        {
            switch (value)
            {
                case LocalAtmosphereProfileEvent.LocalSimulationStep: return "localSimulationStep";
                case LocalAtmosphereProfileEvent.EngineStep: return "engineStep";
                case LocalAtmosphereProfileEvent.TemporalPatchAdvance: return "temporalPatchAdvance";
                case LocalAtmosphereProfileEvent.AdvanceProvisional: return "advanceProvisional";
                case LocalAtmosphereProfileEvent.ProjectAndFinalize: return "projectAndFinalize";
                case LocalAtmosphereProfileEvent.Projection: return "existingProjectionTimingScope";
                case LocalAtmosphereProfileEvent.CompressibleSolve: return "solveCompressible";
                case LocalAtmosphereProfileEvent.CompressiblePressureSetup: return "compressiblePressureSetupPass";
                case LocalAtmosphereProfileEvent.SorPass: return "sorPass";
                case LocalAtmosphereProfileEvent.PackedSorPreparation: return "packedSorPreparation";
                case LocalAtmosphereProfileEvent.PackedSorRepacking: return "packedSorRepacking";
                case LocalAtmosphereProfileEvent.PackedSorExecution: return "packedSorExecution";
                case LocalAtmosphereProfileEvent.JacobiExecution: return "jacobiExecution";
                case LocalAtmosphereProfileEvent.DuctsBeginSolve: return "ductsBeginSolve";
                case LocalAtmosphereProfileEvent.DuctsAfterSweep: return "ductsAfterSweep";
                case LocalAtmosphereProfileEvent.NozzlePressureEdges: return "solveNozzlePressureEdges";
                case LocalAtmosphereProfileEvent.ChokeUpdate: return "chokeUpdate";
                case LocalAtmosphereProfileEvent.DeflateEnclosures: return "deflateEnclosures";
                case LocalAtmosphereProfileEvent.DeflateRegionMeans: return "deflateRegionMeans";
                case LocalAtmosphereProfileEvent.DuctCoarseBegin: return "ductCoarseBegin";
                case LocalAtmosphereProfileEvent.DuctCoarseBlock: return "ductCoarseBlockCorrection";
                case LocalAtmosphereProfileEvent.DuctCoarseEnclosures: return "ductCoarseEnclosureCorrection";
                case LocalAtmosphereProfileEvent.DuctCoarseEnd: return "ductCoarseEnd";
                case LocalAtmosphereProfileEvent.DuctsEndSolve: return "ductsEndSolve";
                case LocalAtmosphereProfileEvent.FinishDucts: return "finishDucts";
                case LocalAtmosphereProfileEvent.DuctGasTransport: return "ductGasTransport";
                case LocalAtmosphereProfileEvent.DuctGasTransfer: return "ductGasTransfer";
                case LocalAtmosphereProfileEvent.DuctNetworkAdvection: return "ductNetworkAdvection";
                case LocalAtmosphereProfileEvent.VelocityAdvection: return "velocityAdvection";
                case LocalAtmosphereProfileEvent.ScalarAdvection: return "scalarAdvection";
                case LocalAtmosphereProfileEvent.OxygenAdvection: return "oxygenAdvection";
                case LocalAtmosphereProfileEvent.CoupledDuctRhsPrepare: return "coupledDuctRhsPrepare";
                case LocalAtmosphereProfileEvent.CoupledDuctRhsRefresh: return "coupledDuctRhsRefresh";
                case LocalAtmosphereProfileEvent.CoupledDuctFlowRefresh: return "coupledDuctFlowRefresh";
                case LocalAtmosphereProfileEvent.CoupledCoarseCorrection: return "coupledCoarseCorrection";
                case LocalAtmosphereProfileEvent.CoupledCoarseAssembly: return "coupledCoarseAssembly";
                case LocalAtmosphereProfileEvent.CoupledCoarseResidual: return "coupledCoarseResidual";
                case LocalAtmosphereProfileEvent.CoupledCoarseDenseSolve: return "coupledCoarseDenseSolve";
                case LocalAtmosphereProfileEvent.CoupledCoarseBacktracking: return "coupledCoarseBacktracking";
                case LocalAtmosphereProfileEvent.CoupledCoarseRollback: return "coupledCoarseRollback";
                case LocalAtmosphereProfileEvent.CoupledDuctFinalFlow: return "coupledDuctFinalFlow";
                default: return "unknown";
            }
        }

        private struct ProfileFrame
        {
            internal int Generation;
            internal long ChildTicks;
            internal long ChildAllocatedBytes;
        }

        internal struct Scope : IDisposable
        {
            private readonly int eventId;
            private readonly int scopeGeneration;
            private readonly long startTicks;
            private readonly long startAllocatedBytes;
            private readonly int frame;
            private bool active;

            internal Scope(int eventId, int scopeGeneration, long startTicks, long startAllocatedBytes, int frame)
            {
                this.eventId = eventId;
                this.scopeGeneration = scopeGeneration;
                this.startTicks = startTicks;
                this.startAllocatedBytes = startAllocatedBytes;
                this.frame = frame;
                active = true;
            }

            public void Dispose()
            {
                if (!active) return;
                active = false;
                End(eventId, scopeGeneration, startTicks, startAllocatedBytes, frame);
            }
        }

        private sealed class EventStatistics
        {
            internal long[] Samples = new long[SampleCapacity];
            internal long Invocations;
            internal long InclusiveTicks;
            internal long ExclusiveTicks;
            internal long ThreadInclusiveBytes;
            internal long ThreadExclusiveBytes;
            internal long MaximumTicks;
            internal long SampleSequence;

            internal void Record(long inclusiveTicks, long exclusiveTicks, long inclusiveBytes, long exclusiveBytes)
            {
                // Caller holds statisticsGate. Publish the ring slot before its sequence.
                Invocations++;
                InclusiveTicks += inclusiveTicks;
                ExclusiveTicks += exclusiveTicks;
                ThreadInclusiveBytes += inclusiveBytes;
                ThreadExclusiveBytes += exclusiveBytes;
                MaximumTicks = Math.Max(MaximumTicks, inclusiveTicks);
                Samples[(int)(SampleSequence % SampleCapacity)] = inclusiveTicks;
                SampleSequence++;
            }

            // Only called under statisticsGate; the detached ring is immutable to writers.
            internal EventStatistics Snapshot()
            {
                var copy = (EventStatistics)MemberwiseClone();
                copy.Samples = (long[])Samples.Clone();
                return copy;
            }

            internal void Clear()
            {
                Array.Clear(Samples, 0, Samples.Length);
                Interlocked.Exchange(ref Invocations, 0L);
                Interlocked.Exchange(ref InclusiveTicks, 0L);
                Interlocked.Exchange(ref ExclusiveTicks, 0L);
                Interlocked.Exchange(ref ThreadInclusiveBytes, 0L);
                Interlocked.Exchange(ref ThreadExclusiveBytes, 0L);
                Interlocked.Exchange(ref MaximumTicks, 0L);
                Interlocked.Exchange(ref SampleSequence, 0L);
            }
        }
    }

    public sealed partial class LocalAtmosphereEngine
    {
        internal LocalAtmosphereProfileContext CaptureProfileContext(LocalAtmosphereSettings settings,
            DuctNetwork ductNetwork, int gameTick, int simulationIntervalGameTicks,
            int lastSimulationElapsedGameTicks, int mapId, bool temporalPatchesActive, bool globalSubcyclingActive)
        {
            EnsureAirMoverConnectivity();
            EnsureEnclosures();
            int activeCells = 0;
            for (int i = 0; i < ObstacleMask.Length; i++)
                if (ObstacleMask[i] > 0f) activeCells++;

            return new LocalAtmosphereProfileContext
            {
                GameTick = gameTick,
                SimulationIntervalGameTicks = simulationIntervalGameTicks,
                LastSimulationElapsedGameTicks = lastSimulationElapsedGameTicks,
                MapId = mapId,
                MapWidth = Width,
                MapHeight = Height,
                ActiveCells = activeCells,
                DuctPorts = ductNetwork != null && ductNetwork.Grilles != null ? ductNetwork.Grilles.Length : 0,
                DuctNodes = ductNetwork != null ? ductNetwork.NodeCount : 0,
                DuctConnectedComponents = ductNetwork != null ? ductNetwork.ComponentCount : 0,
                NozzlePumps = nozzlePumps.Count,
                EnclosureComponents = Math.Max(0, enclosureStart.Count - 1),
                AirMoverComponents = Math.Max(0, airMoverComponentStart.Count - 1),
                PressureIterations = settings != null ? settings.PressureIterations : 0,
                CompressibleMinSweeps = settings != null ? settings.CompressibleMinSweeps : 0,
                CompressibleMaxSweeps = settings != null ? settings.CompressibleMaxSweeps : 0,
                DeflationEvery = DeflationEvery,
                ChokeEvery = ChokeEvery,
                TimeStep = settings != null ? settings.TimeStep : 0f,
                PressureAccelerationScale = settings != null ? settings.PressureAccelerationScale : 0f,
                CompressibleSolver = settings != null ? settings.CompressibleSolver : 0f,
                CompressibleAdaptive = settings != null ? settings.CompressibleAdaptive : 0f,
                CompressibleSolveTolerance = settings != null ? settings.CompressibleSolveTolerance : 0f,
                CompressibleActive = CompressibleActive,
                DiagnoseCompressibleSolve = DiagnoseCompressibleSolve,
                TemporalPatchesActive = temporalPatchesActive,
                GlobalSubcyclingActive = globalSubcyclingActive
            };
        }
    }
}
