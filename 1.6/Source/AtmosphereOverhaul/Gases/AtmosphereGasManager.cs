using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.Simulation.Patches;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Gases
{
    public sealed partial class AtmosphereGasManager
    {
        private const int BucketSize = 64;

        private readonly Map map;
        private readonly List<AtmosphereGasState> gases = new List<AtmosphereGasState>();
        private readonly Dictionary<AtmosphereGasDef, AtmosphereGasState> byDef = new Dictionary<AtmosphereGasDef, AtmosphereGasState>();
        private readonly Dictionary<AtmosphereGasType, AtmosphereGasDef> legacyGasTypes = new Dictionary<AtmosphereGasType, AtmosphereGasDef>();

        private float[] cachedRoofDissipationFactors;
        private float[] cachedVacuumDissipationFactors;
        private float cachedVacuumFactor = -1f;
        private bool dissipationFactorsDirty = true;
        private uint gasBatchSerial;

        private float[] obstacleMaskClone;
        private float[] velocityXClone;
        private float[] velocityZClone;
        private bool obstacleMaskCloneStale = true;
        private bool velocityCloneStale = true;
        private TemporalPatchSnapshot temporalPatchSnapshot;
        private int temporalPatchSnapshotTick = int.MinValue;
        private int lastTemporalGasTick = int.MinValue;
        private readonly Dictionary<AtmosphereGasDef, PatchGasBuffers> patchGasBuffers =
            new Dictionary<AtmosphereGasDef, PatchGasBuffers>();

        private readonly List<AtmosphereGasState> scheduledGases = new List<AtmosphereGasState>();
        private int scheduledGasesRevision = -1;
        private int gasCycleStartTick = int.MinValue;
        private int gasCycleCursor;
        private int nextDispatchTick = int.MinValue;

        private Task<GasBatchResult> scheduledGasTask;
        private Exception scheduledGasException;
        private bool initialized;

        public AtmosphereGasManager(Map map)
        {
            this.map = map;
        }

        // Observes the unconsumed scheduled task handle. No wait or collection.
        internal Task PendingGasTask { get { return scheduledGasTask; } }

        public bool HasRunningTask
        {
            get { return scheduledGasTask != null && !scheduledGasTask.IsCompleted; }
        }

        public int NextDispatchTick
        {
            get { return nextDispatchTick; }
        }

        public void SetTemporalPatchSnapshot(TemporalPatchSnapshot snapshot)
        {
            int tick = snapshot != null ? snapshot.SimulationTick : int.MinValue;
            if (ReferenceEquals(snapshot, temporalPatchSnapshot) && tick == temporalPatchSnapshotTick) return;
            temporalPatchSnapshot = snapshot;
            temporalPatchSnapshotTick = tick;
            velocityCloneStale = true;
        }

        public void AdvanceTemporalPatchGases(TemporalPatchSnapshot snapshot,
            LocalAtmosphereSettings coarseSettings, LocalAtmosphereEngine engine, int nominalCadenceTicks)
        {
            if (snapshot == null || snapshot.Topology == null || coarseSettings == null || engine == null)
            { lastTemporalGasTick = int.MinValue; return; }
            if (lastTemporalGasTick == int.MinValue || snapshot.SimulationTick <= lastTemporalGasTick)
            { lastTemporalGasTick = snapshot.SimulationTick; return; }
            int elapsed = snapshot.SimulationTick - lastTemporalGasTick;
            int cadence = nominalCadenceTicks;
            if (cadence != 3 && cadence != 6 && cadence != 12) cadence = 6;
            int[] schedule = TemporalPatchSubstepSchedule.Build(elapsed, cadence);
            EnsureDissipationFactors(map.cellIndices.NumGridCells, coarseSettings);
            for (int step = 0; step < schedule.Length; step++)
            {
                int ticks = schedule[step];
                LocalAtmosphereSettings stepSettings = ticks == cadence
                    ? AtmosphereTuningManager.GetSettingsForInterval(ticks, snapshot.SimulationTick)
                    : AtmosphereTuningManager.GetSettingsForExactTail(ticks, snapshot.SimulationTick);
                for (int gasIndex = 0; gasIndex < gases.Count; gasIndex++)
                    AdvanceOnePatchGas(gases[gasIndex], snapshot, stepSettings, ticks);
            }
            lastTemporalGasTick = snapshot.SimulationTick;
        }

        private void AdvanceOnePatchGas(AtmosphereGasState state, TemporalPatchSnapshot patch,
            LocalAtmosphereSettings settings, int intervalTicks)
        {
            TemporalPatchTopology topology = patch.Topology;
            PatchGasBuffers buffers;
            if (!patchGasBuffers.TryGetValue(state.Def, out buffers))
            { buffers = new PatchGasBuffers(); patchGasBuffers[state.Def] = buffers; }
            buffers.Ensure(topology);
            float[] source = buffers.Source, target = buffers.Target, scratch = buffers.Scratch;
            bool any = false;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                source[slot] = ReadGasDensity(state, topology.ActiveCells[slot]);
                if (source[slot] > 0f) any = true;
            }
            if (!any) return;
            AtmosphereGasTransferSetting transfer = state.Def.AO_transferSetting ?? new AtmosphereGasTransferSetting();
            float dt = settings.TimeStep * Mathf.Max(0f, transfer.advectionRate);
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int mapIndex = topology.ActiveCells[slot]; int x = mapIndex % topology.Width, z = mapIndex / topology.Width;
                target[slot] = SamplePatchGas(state, topology, source,
                    x - patch.VelocityX[slot] * dt, z - patch.VelocityZ[slot] * dt, source[slot]);
            }
            float diffusion = Mathf.Min(0.24f, Mathf.Max(0f, transfer.diffusionRate));
            int iterations = Mathf.Max(0, transfer.diffusionIterations);
            for (int iteration = 0; iteration < iterations && diffusion > 0f; iteration++)
            {
                for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
                {
                    int mapIndex = topology.ActiveCells[slot]; float sum = 0f, weight = 0f;
                    VisitPatchGasNeighbors(topology, mapIndex, delegate(int neighbor, float face)
                    { sum += PatchGasValue(state, topology, target, neighbor) * face; weight += face; });
                    scratch[slot] = weight > 0f ? target[slot] + (sum / weight - target[slot]) * diffusion : target[slot];
                }
                float[] swap = target; target = scratch; scratch = swap;
            }
            double beforeMass = 0d, afterMass = 0d;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; if (topology.Region[i] != (byte)TemporalPatchRegion.Core) continue;
                beforeMass += Math.Max(0f, source[slot]); afterMass += Math.Max(0f, target[slot]);
            }
            float massScale = afterMass > beforeMass + 0.001d && afterMass > 0d ? (float)(beforeMass / afterMass) : 1f;
            float extinction = Mathf.Max(0f, transfer.extinctionDensityFraction) * Mathf.Max(1f, state.Def.maxDensity);
            float maxDensity = Mathf.Max(1f, state.Def.maxDensity);
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; if (topology.Region[i] != (byte)TemporalPatchRegion.Core) continue;
                float value = Dissipated(target[slot] * massScale, cachedRoofDissipationFactors[i], cachedVacuumDissipationFactors[i],
                    Mathf.Max(0f, transfer.naturalVanishRatePerTick), transfer.roofedVanishFactor,
                    Mathf.Max(0f, transfer.vacuumVanishMultiplier), UnroofedKeep(transfer, intervalTicks), intervalTicks);
                value = value < extinction ? 0f : Mathf.Clamp(value, 0f, maxDensity);
                WriteGasDensity(state, i, value);
            }
            buffers.Target = target; buffers.Scratch = scratch;
        }

        private float ReadGasDensity(AtmosphereGasState state, int index)
        {
            return state.Def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge
                ? GetPackedDensity(map.gasGrid.GetDirect(index), state.Def.backingVanillaGasType)
                : state.Density[index];
        }

        private void WriteGasDensity(AtmosphereGasState state, int index, float value)
        {
            if (state.Def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
            {
                uint current = map.gasGrid.GetDirect(index);
                byte next = ClampGasDensity(value);
                if (GetPackedDensity(current, state.Def.backingVanillaGasType) == next) return;
                SetPackedDirect(index, SetPackedDensity(current, state.Def.backingVanillaGasType, next));
                DirtyGasCell(index);
            }
            else { state.Density[index] = value; ManagedRevision++; }
        }

        private float SamplePatchGas(AtmosphereGasState state, TemporalPatchTopology topology,
            float[] local, float x, float z, float fallback)
        {
            x = Mathf.Clamp(x, 0f, topology.Width - 1.001f); z = Mathf.Clamp(z, 0f, topology.Height - 1.001f);
            int x0 = Mathf.FloorToInt(x), z0 = Mathf.FloorToInt(z), x1 = Mathf.Min(topology.Width - 1, x0 + 1), z1 = Mathf.Min(topology.Height - 1, z0 + 1);
            float tx = x - x0, tz = z - z0;
            float a = Mathf.Lerp(PatchGasValue(state, topology, local, z0 * topology.Width + x0, fallback), PatchGasValue(state, topology, local, z0 * topology.Width + x1, fallback), tx);
            float b = Mathf.Lerp(PatchGasValue(state, topology, local, z1 * topology.Width + x0, fallback), PatchGasValue(state, topology, local, z1 * topology.Width + x1, fallback), tx);
            return Mathf.Lerp(a, b, tz);
        }

        private float PatchGasValue(AtmosphereGasState state, TemporalPatchTopology topology,
            float[] local, int mapIndex, float fallback = 0f)
        {
            int slot; return topology.TryGetSlot(mapIndex, out slot) ? local[slot]
                : ((uint)mapIndex < (uint)map.cellIndices.NumGridCells ? ReadGasDensity(state, mapIndex) : fallback);
        }

        private static void VisitPatchGasNeighbors(TemporalPatchTopology topology, int i, Action<int, float> visitor)
        {
            int x = i % topology.Width, z = i / topology.Width;
            if (x > 0 && topology.FaceOpenX[i - 1] > 0f) visitor(i - 1, topology.FaceOpenX[i - 1]);
            if (x + 1 < topology.Width && topology.FaceOpenX[i] > 0f) visitor(i + 1, topology.FaceOpenX[i]);
            if (z > 0 && topology.FaceOpenZ[i - topology.Width] > 0f) visitor(i - topology.Width, topology.FaceOpenZ[i - topology.Width]);
            if (z + 1 < topology.Height && topology.FaceOpenZ[i] > 0f) visitor(i + topology.Width, topology.FaceOpenZ[i]);
        }

        public void EnsureInitialized(int size)
        {
            if (initialized && AllStatesMatchSize(size))
            {
                return;
            }

            gases.Clear();
            byDef.Clear();
            legacyGasTypes.Clear();

            List<AtmosphereGasDef> defs = DefDatabase<AtmosphereGasDef>.AllDefsListForReading;
            for (int i = 0; i < defs.Count; i++)
            {
                AtmosphereGasDef def = defs[i];
                if (def == null || !def.IsAvailableInCurrentGame)
                {
                    continue;
                }

                AtmosphereGasState state = new AtmosphereGasState(def, size);
                gases.Add(state);
                byDef[def] = state;
            }

            RegisterLegacyGas(AtmosphereGasType.BlindSmoke, DefDatabase<AtmosphereGasDef>.GetNamedSilentFail("AO_BlindSmoke"));
            RegisterLegacyGas(AtmosphereGasType.ToxGas, DefDatabase<AtmosphereGasDef>.GetNamedSilentFail("AO_ToxGas"));
            RegisterLegacyGas(AtmosphereGasType.RotStink, DefDatabase<AtmosphereGasDef>.GetNamedSilentFail("AO_RotStink"));
            RegisterLegacyGas(AtmosphereGasType.DeadlifeDust, DefDatabase<AtmosphereGasDef>.GetNamedSilentFail("AO_DeadlifeDust"));

            scheduledGasesRevision = -1;
            gasCycleStartTick = int.MinValue;
            gasCycleCursor = 0;
            nextDispatchTick = int.MinValue;
            initialized = true;

            AtmosphereGasWorkerContext context = CreateWorkerContext(null);
            for (int i = 0; i < gases.Count; i++)
            {
                InitializeWorkers(gases[i], context);
            }
        }

        public void TickWorkers(LocalAtmosphereEngine engine)
        {
            if (!initialized)
            {
                return;
            }

            int currentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            AtmosphereGasWorkerContext context = null;
            for (int gasIndex = 0; gasIndex < gases.Count; gasIndex++)
            {
                AtmosphereGasState gas = gases[gasIndex];
                for (int workerIndex = 0; workerIndex < gas.Workers.Count; workerIndex++)
                {
                    AtmosphereGasWorker worker = gas.Workers[workerIndex];
                    int tickInterval = worker.TickInterval;
                    if (tickInterval > 1 && currentTick % tickInterval != 0)
                    {
                        continue;
                    }

                    if (context == null)
                    {
                        context = CreateWorkerContext(engine);
                    }

                    worker.TickRareEffects(context, gas);
                }
            }
        }

        public void NotifyMapDataDirty()
        {
            dissipationFactorsDirty = true;

            obstacleMaskClone = null;
            obstacleMaskCloneStale = true;

            nextDispatchTick = int.MinValue;
        }

        public void NotifySnapshotPublished()
        {
            velocityCloneStale = true;
        }

        public void ExposeData()
        {
            EnsureInitialized(map.cellIndices.NumGridCells);
            ExposeAirMoverGasTransfers();
            for (int i = 0; i < gases.Count; i++)
            {
                AtmosphereGasState state = gases[i];
                if (state.Def.storageMode != AtmosphereGasStorageMode.ManagedScalar)
                {
                    continue;
                }

                string saveKey = "managedGas_" + state.Def.defName;
                List<int> indices = null;
                List<float> densities = null;

                if (Scribe.mode == LoadSaveMode.Saving)
                {
                    indices = new List<int>();
                    densities = new List<float>();
                    for (int index = 0; index < state.Density.Length; index++)
                    {
                        float density = state.Density[index];
                        if (density <= 0.001f)
                        {
                            continue;
                        }

                        indices.Add(index);
                        densities.Add(density);
                    }
                }

                Scribe_Collections.Look(ref indices, saveKey + "Indices", LookMode.Value);
                Scribe_Collections.Look(ref densities, saveKey + "Densities", LookMode.Value);

                if (Scribe.mode == LoadSaveMode.LoadingVars)
                {
                    Array.Clear(state.Density, 0, state.Density.Length);
                    if (indices == null || densities == null)
                    {
                        continue;
                    }

                    int count = Mathf.Min(indices.Count, densities.Count);
                    for (int entryIndex = 0; entryIndex < count; entryIndex++)
                    {
                        int cellIndex = indices[entryIndex];
                        if (cellIndex >= 0 && cellIndex < state.Density.Length)
                        {
                            state.Density[cellIndex] = Mathf.Clamp(densities[entryIndex], 0f, state.Def.maxDensity);
                        }
                    }
                }
            }
        }

        public bool TryGetDensity(AtmosphereGasDef def, IntVec3 cell, out float density)
        {
            density = 0f;
            if (def == null || !cell.InBounds(map))
            {
                return false;
            }

            int index = map.cellIndices.CellToIndex(cell);
            if (def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
            {
                density = GetPackedDensity(map.gasGrid.GetDirect(index), def.backingVanillaGasType);
                return true;
            }

            AtmosphereGasState state;
            if (!byDef.TryGetValue(def, out state))
            {
                return false;
            }

            density = state.Density[index];
            return true;
        }

        public void ForEachCellAboveThreshold(AtmosphereGasDef def, Action<IntVec3, float> action)
        {
            if (def == null || action == null)
            {
                return;
            }

            float threshold = Mathf.Max(0f, def.activeThreshold);
            int width = map.Size.x;
            int size = map.cellIndices.NumGridCells;
            if (def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
            {
                for (int index = 0; index < size; index++)
                {
                    float density = GetPackedDensity(map.gasGrid.GetDirect(index), def.backingVanillaGasType);
                    if (density < threshold)
                    {
                        continue;
                    }

                    action(new IntVec3(index % width, 0, index / width), density);
                }

                return;
            }

            AtmosphereGasState state;
            if (!byDef.TryGetValue(def, out state))
            {
                return;
            }

            for (int index = 0; index < size; index++)
            {
                float density = state.Density[index];
                if (density >= threshold)
                {
                    action(new IntVec3(index % width, 0, index / width), density);
                }
            }
        }

        public void AppendReadoutLines(IntVec3 cell, List<string> lines)
        {
            if (lines == null || !cell.InBounds(map))
            {
                return;
            }

            for (int i = 0; i < gases.Count; i++)
            {
                AtmosphereGasState state = gases[i];
                if (state.Def.storageMode != AtmosphereGasStorageMode.ManagedScalar)
                {
                    continue;
                }

                float density;
                if (!TryGetDensity(state.Def, cell, out density) || density <= state.Def.activeThreshold)
                {
                    continue;
                }

                float normalizedDensity = Mathf.Clamp01(density / Mathf.Max(1f, state.Def.maxDensity));
                lines.Add(state.Def.LabelCap + " " + normalizedDensity.ToStringPercent("F0"));
            }
        }

        public void CompleteScheduledBatchIfReady() => CompleteScheduledBatchIfReady(false);

        internal void CompleteScheduledBatchIfReady(bool rejectFailedWorker, bool allowDuctDrain = true)
        {
            if (scheduledGasTask == null || !scheduledGasTask.IsCompleted)
            {
                if (scheduledGasTask == null) ApplyPendingAirMoverGasTransfers(allowDuctDrain);
                return;
            }

            // Recheck the settled handle at the actual collection boundary:
            // it may have completed since the map's earlier preflight.
            if (rejectFailedWorker) AffineCycleFence.RequireSettledSuccess(scheduledGasTask, scheduledGasException);
            if (scheduledGasException != null)
            {
                Log.Error("[AtmosphereOverhaul] Scheduled gas transport failed: " + scheduledGasException);
            }
            else if (scheduledGasTask.Status == TaskStatus.RanToCompletion)
            {
                ApplyGasBatchResult(scheduledGasTask.Result);
            }

            scheduledGasTask = null;
            scheduledGasException = null;
            ApplyPendingAirMoverGasTransfers(allowDuctDrain);
        }

        public void TickGasScheduler(LocalAtmosphereEngine engine, LocalAtmosphereSettings settings, int simulationIntervalTicks, int currentTick, bool isSolverLaunchTick)
        {
            if (!initialized || engine == null || settings == null)
            {
                nextDispatchTick = currentTick + 1;
                return;
            }

            RebuildScheduledGasesIfNeeded();
            int gasCount = scheduledGases.Count;
            if (gasCount == 0)
            {

                nextDispatchTick = currentTick + Mathf.Max(simulationIntervalTicks, 30);
                return;
            }

            int cycleLength = Mathf.Max(simulationIntervalTicks, gasCount + 1);

            if (gasCycleStartTick == int.MinValue || currentTick - gasCycleStartTick >= cycleLength)
            {
                gasCycleStartTick = currentTick;
                gasCycleCursor = 0;
            }

            // A completed but uncollected batch still owns its result.
            if (scheduledGasTask != null || isSolverLaunchTick)
            {
                nextDispatchTick = currentTick + 1;
                return;
            }

            if (gasCycleCursor >= gasCount)
            {

                nextDispatchTick = gasCycleStartTick + cycleLength;
                return;
            }

            AtmosphereGasState gas = scheduledGases[gasCycleCursor];

            TryDispatchSingleGas(gas, engine, settings, cycleLength);
            gasCycleCursor++;

            if (gasCycleCursor >= gasCount)
            {
                nextDispatchTick = gasCycleStartTick + cycleLength;
            }
            else
            {
                nextDispatchTick = currentTick + 1;
            }
        }

        private void RebuildScheduledGasesIfNeeded()
        {
            if (scheduledGasesRevision == gases.Count)
            {
                return;
            }

            scheduledGases.Clear();
            for (int i = 0; i < gases.Count; i++)
            {
                AtmosphereGasState gas = gases[i];
                if (gas.Def.AO_transferSetting != null && gas.Def.AO_transferSetting.scheduled)
                {
                    scheduledGases.Add(gas);
                }
            }

            scheduledGasesRevision = gases.Count;
            gasCycleStartTick = int.MinValue;
            gasCycleCursor = 0;
            nextDispatchTick = int.MinValue;
        }

        private bool TryDispatchSingleGas(AtmosphereGasState gas, LocalAtmosphereEngine engine, LocalAtmosphereSettings settings, int intervalTicks)
        {
            GasBatchContext context = CaptureSingleGasBatch(gas, engine, settings, intervalTicks);
            if (context == null)
            {
                return false;
            }

            scheduledGasException = null;
            scheduledGasTask = Task.Factory.StartNew(() =>
            {
                try
                {
                    return ComputeGasBatch(context);
                }
                catch (Exception ex)
                {
                    scheduledGasException = ex;
                    throw;
                }
            }, TaskCreationOptions.DenyChildAttach);
            return true;
        }

        public void WaitForRunningTask(int millisecondsTimeout)
        {
            if (scheduledGasTask == null)
            {
                return;
            }

            try
            {
                scheduledGasTask.Wait(millisecondsTimeout);
            }
            catch (Exception ex)
            {
                Log.Warning("[AtmosphereOverhaul] Scheduled gas transport ended during map removal: " + ex);
            }
        }

        public void AddGas(IntVec3 origin, AtmosphereGasType gasType, float amount)
        {
            if (!origin.InBounds(map) || amount <= 0f)
            {
                return;
            }

            AtmosphereGasDef def;
            if (!legacyGasTypes.TryGetValue(gasType, out def) || def == null)
            {
                return;
            }

            if (def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
            {
                map.gasGrid.AddGas(origin, def.backingVanillaGasType, Mathf.RoundToInt(amount));
                map.mapDrawer.MapMeshDirty(origin, MapMeshFlagDefOf.Gas);
            }

            AtmosphereGasState state;
            if (byDef.TryGetValue(def, out state))
            {
                AtmosphereGasWorkerContext context = CreateWorkerContext(null);
                for (int i = 0; i < state.Workers.Count; i++)
                {
                    state.Workers[i].OnDensityApplied(context, state, origin, amount);
                }
            }
        }

        public bool FillGasPercentage(AtmosphereGasType gasType, float densityPercent)
        {
            AtmosphereGasDef def;
            if (!legacyGasTypes.TryGetValue(gasType, out def) || def == null || def.storageMode != AtmosphereGasStorageMode.VanillaGasGridBridge)
            {
                return false;
            }

            byte targetDensity = ClampGasDensity(def.maxDensity * Mathf.Clamp01(densityPercent));
            for (int index = 0; index < map.cellIndices.NumGridCells; index++)
            {
                uint packed = map.gasGrid.GetDirect(index);
                uint updated = SetPackedDensity(packed, def.backingVanillaGasType, targetDensity);
                if (packed == updated)
                {
                    continue;
                }

                SetPackedDirect(index, updated);
                DirtyGasCell(index);
            }

            return true;
        }

        public bool TryGetDensity(IntVec3 cell, AtmosphereGasType gasType, out float density)
        {
            density = 0f;
            if (!cell.InBounds(map))
            {
                return false;
            }

            AtmosphereGasDef def;
            if (!legacyGasTypes.TryGetValue(gasType, out def) || def == null)
            {
                return false;
            }

            if (def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
            {
                density = map.gasGrid.DensityAt(cell, def.backingVanillaGasType);
                return true;
            }

            AtmosphereGasState state;
            if (!byDef.TryGetValue(def, out state))
            {
                return false;
            }

            density = state.Density[map.cellIndices.CellToIndex(cell)];
            return true;
        }

        private bool AllStatesMatchSize(int size)
        {
            for (int i = 0; i < gases.Count; i++)
            {
                if (gases[i].Density.Length != size)
                {
                    return false;
                }
            }

            return true;
        }

        private void RegisterLegacyGas(AtmosphereGasType gasType, AtmosphereGasDef def)
        {
            if (def == null || !def.IsAvailableInCurrentGame)
            {
                return;
            }

            legacyGasTypes[gasType] = def;
        }

        private GasBatchContext CaptureSingleGasBatch(AtmosphereGasState state, LocalAtmosphereEngine engine, LocalAtmosphereSettings settings, int intervalTicks)
        {
            int size = map.cellIndices.NumGridCells;
            int bucketCount = BucketCount(size);
            EnsureDissipationFactors(size, settings);
            state.EnsureBuffers(size, bucketCount);
            EnsureMaskClones(engine, size);

            GasBatchGasContext gasContext = CaptureSingleGasContext(state, size, intervalTicks);
            if (gasContext == null)
            {
                return null;
            }

            CallBeforeTransport(state, engine);

            return new GasBatchContext
            {
                Width = map.Size.x,
                Height = map.Size.z,
                ObstacleMask = obstacleMaskClone,
                VelocityX = velocityXClone,
                VelocityZ = velocityZClone,
                RoofDissipationFactors = cachedRoofDissipationFactors,
                VacuumDissipationFactors = cachedVacuumDissipationFactors,
                TimeStep = settings.TimeStep,
                IntervalTicks = intervalTicks,
                Gas = gasContext
            };
        }

        private void EnsureMaskClones(LocalAtmosphereEngine engine, int size)
        {
            if (obstacleMaskClone == null || obstacleMaskClone.Length != size)
            {
                obstacleMaskClone = new float[size];
                obstacleMaskCloneStale = true;
            }

            if (velocityXClone == null || velocityXClone.Length != size)
            {
                velocityXClone = new float[size];
                velocityCloneStale = true;
            }

            if (velocityZClone == null || velocityZClone.Length != size)
            {
                velocityZClone = new float[size];
                velocityCloneStale = true;
            }

            if (obstacleMaskCloneStale)
            {
                Array.Copy(engine.ObstacleMask, obstacleMaskClone, size);
                obstacleMaskCloneStale = false;
            }

            if (velocityCloneStale)
            {
                Array.Copy(engine.VelocityXSnapshot, velocityXClone, size);
                Array.Copy(engine.VelocityZSnapshot, velocityZClone, size);
                TemporalPatchSnapshot patch = temporalPatchSnapshot;
                if (patch != null && patch.Topology != null)
                {
                    int[] cells = patch.Topology.ActiveCells;
                    for (int slot = 0; slot < cells.Length; slot++)
                    {
                        int mapIndex = cells[slot];
                        float weight = patch.Topology.CoreWeight[mapIndex];
                        if (weight <= 0f) continue;
                        velocityXClone[mapIndex] = Mathf.Lerp(velocityXClone[mapIndex], patch.VelocityX[slot], weight);
                        velocityZClone[mapIndex] = Mathf.Lerp(velocityZClone[mapIndex], patch.VelocityZ[slot], weight);
                    }
                }
                velocityCloneStale = false;
            }
        }

        private static AccessTools.FieldRef<GasGrid, bool> anyGasEverAddedRef;
        private static bool anyGasEverAddedRefAttempted;

        private static bool GasGridHasAnyGas(GasGrid grid)
        {
            if (grid == null)
            {
                return false;
            }

            if (!anyGasEverAddedRefAttempted)
            {
                anyGasEverAddedRefAttempted = true;
                try
                {
                    anyGasEverAddedRef = AccessTools.FieldRefAccess<GasGrid, bool>("anyGasEverAdded");
                }
                catch
                {
                    anyGasEverAddedRef = null;
                }
            }

            if (anyGasEverAddedRef == null)
            {

                return true;
            }

            return anyGasEverAddedRef(grid);
        }

        private GasBatchGasContext CaptureSingleGasContext(AtmosphereGasState state, int size, int intervalTicks)
        {
            AtmosphereGasDef def = state.Def;
            float[] density = state.SourceDensityBuffer;
            uint[] snapshotPacked = state.SnapshotPackedBuffer;
            bool anyGas = false;
            AtmosphereGasTransferSetting transfer = def.AO_transferSetting ?? new AtmosphereGasTransferSetting();

            if (def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
            {

                if (!GasGridHasAnyGas(map.gasGrid))
                {
                    return null;
                }

                GasType backing = def.backingVanillaGasType;
                float threshold = def.activeThreshold;
                for (int index = 0; index < size; index++)
                {
                    uint packed = map.gasGrid.GetDirect(index);
                    snapshotPacked[index] = packed;
                    byte raw = GetPackedDensity(packed, backing);
                    density[index] = raw;
                    if (raw >= threshold)
                    {
                        anyGas = true;
                    }
                }
            }
            else
            {
                Array.Copy(state.Density, density, size);
                float threshold = def.activeThreshold;
                for (int index = 0; index < size; index++)
                {
                    if (density[index] >= threshold
                        || (density[index] > 0f
                            && density[index] < Mathf.Max(0f, transfer.extinctionDensityFraction)
                                * Mathf.Max(1f, def.maxDensity)))
                    {
                        anyGas = true;
                        break;
                    }
                }
            }

            if (!anyGas)
            {
                return null;
            }

            Array.Clear(state.AlternateBuffer, 0, size);
            Array.Clear(state.DirtyBuckets, 0, state.DirtyBuckets.Length);

            return new GasBatchGasContext
            {
                Def = def,
                StorageMode = def.storageMode,
                BackingVanillaGasType = def.backingVanillaGasType,
                ActiveThreshold = Mathf.Max(0f, def.activeThreshold),
                MaxDensity = Mathf.Max(1f, def.maxDensity),
                SourceDensity = density,
                SnapshotPacked = snapshotPacked,
                Scratch = state.ScratchBuffer,
                Alternate = state.AlternateBuffer,
                ActiveBuckets = state.ActiveBuckets,
                WorkBuckets = state.WorkBuckets,
                DirtyBuckets = state.DirtyBuckets,
                AdvectionRate = Mathf.Max(0f, transfer.advectionRate),
                DiffusionRate = Mathf.Max(0f, transfer.diffusionRate),
                DiffusionIterations = Mathf.Max(0, transfer.diffusionIterations),
                NaturalVanishRatePerTick = Mathf.Max(0f, transfer.naturalVanishRatePerTick),
                ExtinctionDensity = Mathf.Max(0f, transfer.extinctionDensityFraction)
                    * Mathf.Max(1f, def.maxDensity),
                VacuumVanishMultiplier = Mathf.Max(0f, transfer.vacuumVanishMultiplier),
                RoofedVanishFactor = Mathf.Max(0f, transfer.roofedVanishFactor),
                UnroofedKeep = UnroofedKeep(transfer, intervalTicks),

                DirtyThreshold = def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge ? 0.49f : 0.001f,
                BatchSerial = ++gasBatchSerial
            };
        }

        private static GasBatchResult ComputeGasBatch(GasBatchContext context)
        {
            GasBatchGasContext gas = context.Gas;
            RebuildActiveAndWorkBuckets(context, gas, gas.SourceDensity);
            if (!HasAnyBucket(gas.ActiveBuckets))
            {
                return null;
            }

            Array.Clear(gas.Scratch, 0, gas.Scratch.Length);
            AdvectGas(context, gas, gas.SourceDensity, gas.Scratch, context.TimeStep * gas.AdvectionRate);
            float[] updated = gas.Scratch;
            float[] alternate = gas.Alternate;

            if (gas.DiffusionRate > 0f && gas.DiffusionIterations > 0)
            {
                RebuildActiveAndWorkBuckets(context, gas, updated);
                updated = DiffuseGas(context, gas, updated, alternate);
            }

            EnforceNonIncreasingGasMass(gas.SourceDensity, updated, gas.MaxDensity);
            DissipateGas(context, gas, updated);
            if (gas.StorageMode == AtmosphereGasStorageMode.VanillaGasGridBridge) RoundBridgeDensity(updated, gas.BatchSerial);
            return BuildGasResult(gas, updated);
        }

        private static void EnforceNonIncreasingGasMass(float[] source, float[] updated, float maxDensity)
        {
            double sourceMass = 0.0;
            double updatedMass = 0.0;
            int length = Math.Min(source.Length, updated.Length);
            for (int i = 0; i < length; i++)
            {
                sourceMass += Math.Max(0f, source[i]);
                updatedMass += Math.Max(0f, updated[i]);
            }

            if (updatedMass <= sourceMass + 0.001 || updatedMass <= 0.0) return;
            float scale = (float)(sourceMass / updatedMass);
            float cap = Mathf.Max(0f, maxDensity);
            for (int i = 0; i < length; i++)
                updated[i] = Mathf.Clamp(updated[i] * scale, 0f, cap);
        }

        private static void RoundBridgeDensity(float[] density, uint serial)
        {
            uint salt = serial * 2246822519u;
            for (int i = 0; i < density.Length; i++)
            {
                float v = density[i];
                if (v <= 0f) continue;
                float whole = Mathf.Floor(v), fraction = v - whole;
                if (fraction <= 0f) continue;
                uint h = (uint)i * 2654435761u ^ salt;
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
                density[i] = whole + ((h & 0xFFFFFFu) * (1f / 16777216f) < fraction ? 1f : 0f);
            }
        }

        private static void RebuildActiveAndWorkBuckets(GasBatchContext context, GasBatchGasContext gas, float[] density)
        {
            Array.Clear(gas.ActiveBuckets, 0, gas.ActiveBuckets.Length);
            Array.Clear(gas.WorkBuckets, 0, gas.WorkBuckets.Length);

            for (int index = 0; index < density.Length; index++)
            {
                if (density[index] < gas.ActiveThreshold
                    && !(density[index] > 0f && density[index] < gas.ExtinctionDensity))
                {
                    continue;
                }

                SetBucketBit(gas.ActiveBuckets, index);
                MarkWorkCell(context, gas, index);

                int x = index % context.Width;
                int z = index / context.Width;
                int targetX = Mathf.Clamp(Mathf.RoundToInt(x + context.VelocityX[index] * context.TimeStep * gas.AdvectionRate), 1, context.Width - 2);
                int targetZ = Mathf.Clamp(Mathf.RoundToInt(z + context.VelocityZ[index] * context.TimeStep * gas.AdvectionRate), 1, context.Height - 2);
                MarkWorkCellAndNeighbors(context, gas, targetX, targetZ);
            }
        }

        private static void AdvectGas(GasBatchContext context, GasBatchGasContext gas, float[] source, float[] target, float dt)
        {
            ForEachWorkCell(context, gas.WorkBuckets, delegate(int index)
            {
                if (context.ObstacleMask[index] <= 0f)
                {
                    target[index] = 0f;
                    return;
                }

                int x = index % context.Width;
                int z = index / context.Width;
                TraceBackward(context, x, z, context.VelocityX[index], context.VelocityZ[index], dt, out float pastX, out float pastZ);
                target[index] = BilinearSampleOpenAir(context, source, pastX, pastZ, source[index]);
            });

            ZeroBoundary(context.Width, context.Height, target);
        }

        private static float[] DiffuseGas(GasBatchContext context, GasBatchGasContext gas, float[] source, float[] scratch)
        {
            float diffusion = gas.DiffusionRate;
            if (diffusion > 0.24f)
            {
                diffusion = 0.24f;
            }

            float[] readBuffer = source;
            float[] writeBuffer = scratch;
            for (int iteration = 0; iteration < gas.DiffusionIterations; iteration++)
            {
                Array.Copy(readBuffer, writeBuffer, readBuffer.Length);
                float[] read = readBuffer;
                float[] write = writeBuffer;
                ForEachWorkCell(context, gas.WorkBuckets, delegate(int index)
                {
                    if (context.ObstacleMask[index] <= 0f)
                    {
                        write[index] = read[index];
                        return;
                    }

                    int x = index % context.Width;
                    int z = index / context.Width;
                    if (x <= 0 || z <= 0 || x >= context.Width - 1 || z >= context.Height - 1)
                    {
                        write[index] = 0f;
                        return;
                    }

                    int rightIndex = Index(context.Width, x + 1, z);
                    int leftIndex = Index(context.Width, x - 1, z);
                    int upIndex = Index(context.Width, x, z + 1);
                    int downIndex = Index(context.Width, x, z - 1);
                    float neighborWeight = context.ObstacleMask[leftIndex] + context.ObstacleMask[rightIndex] + context.ObstacleMask[downIndex] + context.ObstacleMask[upIndex];
                    if (neighborWeight <= 0f)
                    {
                        write[index] = read[index];
                        return;
                    }

                    float weightedSum =
                        read[leftIndex] * context.ObstacleMask[leftIndex] +
                        read[rightIndex] * context.ObstacleMask[rightIndex] +
                        read[downIndex] * context.ObstacleMask[downIndex] +
                        read[upIndex] * context.ObstacleMask[upIndex];
                    write[index] = read[index] + (weightedSum / neighborWeight - read[index]) * diffusion;
                });

                float[] swap = readBuffer;
                readBuffer = writeBuffer;
                writeBuffer = swap;
                RebuildActiveAndWorkBuckets(context, gas, readBuffer);
            }

            ZeroBoundary(context.Width, context.Height, readBuffer);
            return readBuffer;
        }

        private static void DissipateGas(GasBatchContext context, GasBatchGasContext gas, float[] density)
        {
            RebuildActiveAndWorkBuckets(context, gas, density);
            ForEachWorkCell(context, gas.ActiveBuckets, delegate(int index)
            {
                float updated = Dissipated(density[index], context.RoofDissipationFactors[index], context.VacuumDissipationFactors[index],
                    gas.NaturalVanishRatePerTick, gas.RoofedVanishFactor, gas.VacuumVanishMultiplier, gas.UnroofedKeep, context.IntervalTicks);
                if (updated < gas.ExtinctionDensity)
                {
                    updated = 0f;
                }

                if (updated > gas.MaxDensity)
                {
                    updated = gas.MaxDensity;
                }

                density[index] = updated;
            });
        }

        private static float Dissipated(float value, float roofFactor, float vacuumFactor, float naturalRate, float roofedVanishFactor,
            float vacuumMultiplier, float unroofedKeep, int intervalTicks)
        {
            bool roofed = roofFactor < 1f;
            value -= naturalRate * ((roofed ? roofedVanishFactor : 1f) + vacuumFactor * vacuumMultiplier) * intervalTicks;
            if (!roofed) value *= unroofedKeep;
            return value;
        }

        private static float UnroofedKeep(AtmosphereGasTransferSetting transfer, int intervalTicks)
        {
            return transfer.unroofedRelativeVanishPerTick > 0f ? Mathf.Exp(-transfer.unroofedRelativeVanishPerTick * intervalTicks) : 1f;
        }

        private static GasBatchResult BuildGasResult(GasBatchGasContext gas, float[] updated)
        {

            Array.Clear(gas.DirtyBuckets, 0, gas.DirtyBuckets.Length);
            bool anyDirty = false;
            float[] source = gas.SourceDensity;
            for (int index = 0; index < updated.Length; index++)
            {
                if ((source[index] > 0f && updated[index] <= 0f)
                    || Mathf.Abs(updated[index] - source[index]) > gas.DirtyThreshold)
                {
                    SetBucketBit(gas.DirtyBuckets, index);
                    anyDirty = true;
                }
            }

            if (!anyDirty)
            {
                return null;
            }

            return new GasBatchResult
            {
                Def = gas.Def,
                StorageMode = gas.StorageMode,
                BackingVanillaGasType = gas.BackingVanillaGasType,
                SnapshotPacked = gas.SnapshotPacked,
                SourceDensity = gas.SourceDensity,
                UpdatedDensity = updated,
                DirtyBuckets = gas.DirtyBuckets
            };
        }

        private void ApplyGasBatchResult(GasBatchResult result)
        {
            if (result == null)
            {
                return;
            }

            if (result.StorageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
            {
                ApplyVanillaBridgeGasResult(result);
            }
            else
            {
                ApplyManagedGasResult(result);
            }

            AtmosphereGasState state;
            if (byDef.TryGetValue(result.Def, out state))
            {
                CallAfterTransport(state, null);
            }
        }

        public float GetShootLineObscuranceFactor(ShootLine shootLine)
        {
            float additionalBunkerRate = 0f;
            for (int i = 0; i < gases.Count; i++)
            {
                AtmosphereGasDef def = gases[i].Def;
                if (def.shootObscuranceFactor <= 0f && !def.blocksVision)
                {
                    continue;
                }

                foreach (IntVec3 cell in shootLine.Points())
                {
                    float density;
                    if (!TryGetDensity(def, cell, out density) || density < def.activeThreshold)
                    {
                        continue;
                    }

                    float normalized = Mathf.Clamp01(density / Mathf.Max(1f, def.maxDensity));
                    if (def.blocksVision && normalized >= 0.999f)
                    {
                        return 0f;
                    }

                    additionalBunkerRate += def.shootObscuranceFactor * normalized;
                    if (additionalBunkerRate >= 1f)
                    {
                        return 0f;
                    }
                }
            }

            return Mathf.Clamp01(1f - additionalBunkerRate);
        }

        private AtmosphereGasWorkerContext CreateWorkerContext(LocalAtmosphereEngine engine)
        {
            return new AtmosphereGasWorkerContext
            {
                Map = map,
                Manager = this,
                Engine = engine,
                CurrentTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0
            };
        }

        private void InitializeWorkers(AtmosphereGasState state, AtmosphereGasWorkerContext context)
        {
            state.Workers.Clear();
            AddWorkersFromClassNames(state, state.Def.workerClasses);
            if (state.Def.workers != null)
            {
                for (int i = 0; i < state.Def.workers.Count; i++)
                {
                    AtmosphereGasWorkerDef workerDef = state.Def.workers[i];
                    if (workerDef != null && !string.IsNullOrEmpty(workerDef.Class))
                    {
                        AddWorkerFromClassName(state, workerDef.Class);
                    }
                }
            }

            for (int i = 0; i < state.Workers.Count; i++)
            {
                state.Workers[i].OnMapInit(context, state);
            }
        }

        private static void AddWorkersFromClassNames(AtmosphereGasState state, List<string> classNames)
        {
            if (classNames == null)
            {
                return;
            }

            for (int i = 0; i < classNames.Count; i++)
            {
                AddWorkerFromClassName(state, classNames[i]);
            }
        }

        private static void AddWorkerFromClassName(AtmosphereGasState state, string className)
        {
            if (string.IsNullOrEmpty(className))
            {
                return;
            }

            Type workerType = FindType(className);
            if (workerType == null || !typeof(AtmosphereGasWorker).IsAssignableFrom(workerType))
            {
                Log.Warning("[AtmosphereOverhaul] Could not resolve gas worker class " + className + " for " + state.Def.defName + ".");
                return;
            }

            AtmosphereGasWorker worker = (AtmosphereGasWorker)Activator.CreateInstance(workerType);
            worker.Def = state.Def;
            state.Workers.Add(worker);
        }

        private static Type FindType(string className)
        {
            Type type = Type.GetType(className);
            if (type != null)
            {
                return type;
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                type = assemblies[i].GetType(className);
                if (type != null)
                {
                    return type;
                }
            }

            return null;
        }

        private void CallBeforeTransport(AtmosphereGasState state, LocalAtmosphereEngine engine)
        {
            AtmosphereGasWorkerContext context = CreateWorkerContext(engine);
            for (int i = 0; i < state.Workers.Count; i++)
            {
                state.Workers[i].BeforeTransport(context, state);
            }
        }

        private void CallAfterTransport(AtmosphereGasState state, LocalAtmosphereEngine engine)
        {
            AtmosphereGasWorkerContext context = CreateWorkerContext(engine);
            for (int i = 0; i < state.Workers.Count; i++)
            {
                state.Workers[i].AfterTransport(context, state);
            }
        }

        private void ApplyVanillaBridgeGasResult(GasBatchResult gas)
        {
            int width = map.Size.x;
            int height = map.Size.z;
            int sectionCountX = Mathf.CeilToInt(width / 17f);
            int sectionCountZ = Mathf.CeilToInt(height / 17f);
            bool[] dirtySections = new bool[sectionCountX * sectionCountZ];

            ulong[] buckets = gas.DirtyBuckets;
            uint[] snapshotPacked = gas.SnapshotPacked;
            float[] updatedDensity = gas.UpdatedDensity;
            GasType backing = gas.BackingVanillaGasType;
            int size = width * height;

            for (int bucketIndex = 0; bucketIndex < buckets.Length; bucketIndex++)
            {
                ulong bucket = buckets[bucketIndex];
                if (bucket == 0ul)
                {
                    continue;
                }

                int baseIndex = bucketIndex * BucketSize;
                for (int bit = 0; bit < BucketSize; bit++)
                {
                    if ((bucket & (1ul << bit)) == 0ul)
                    {
                        continue;
                    }

                    int index = baseIndex + bit;
                    if (index >= size)
                    {
                        break;
                    }
                    if (IsTemporalPatchCore(index)) continue;

                    uint currentPacked = map.gasGrid.GetDirect(index);
                    byte current = GetPackedDensity(currentPacked, backing);
                    byte snapshot = GetPackedDensity(snapshotPacked[index], backing);
                    byte updated = ClampGasDensity(updatedDensity[index]);
                    byte merged = ApplyGasDelta(current, snapshot, updated);
                    if (current == merged)
                    {
                        continue;
                    }

                    uint mergedPacked = SetPackedDensity(currentPacked, backing, merged);
                    SetPackedDirect(index, mergedPacked);

                    int x = index % width;
                    int z = index / width;
                    dirtySections[(z / 17) * sectionCountX + (x / 17)] = true;
                }
            }

            DirtyGasSections(dirtySections, sectionCountX, sectionCountZ);
        }

        private void ApplyManagedGasResult(GasBatchResult gas)
        {
            AtmosphereGasState state;
            if (!byDef.TryGetValue(gas.Def, out state))
            {
                return;
            }

            ulong[] buckets = gas.DirtyBuckets;
            float[] updatedDensity = gas.UpdatedDensity;
            float[] sourceDensity = gas.SourceDensity;
            float maxDensity = Mathf.Max(1f, state.Def.maxDensity);
            float[] density = state.Density;
            int size = density.Length;

            for (int bucketIndex = 0; bucketIndex < buckets.Length; bucketIndex++)
            {
                ulong bucket = buckets[bucketIndex];
                if (bucket == 0ul)
                {
                    continue;
                }

                int baseIndex = bucketIndex * BucketSize;
                for (int bit = 0; bit < BucketSize; bit++)
                {
                    if ((bucket & (1ul << bit)) == 0ul)
                    {
                        continue;
                    }

                    int index = baseIndex + bit;
                    if (index >= size)
                    {
                        break;
                    }
                    if (IsTemporalPatchCore(index)) continue;

                    density[index] = Mathf.Clamp(density[index] + updatedDensity[index] - sourceDensity[index], 0f, maxDensity);
                }
            }
            ManagedRevision++;
        }

                public int ManagedRevision { get; private set; }

                public float[] ManagedDensity(AtmosphereGasDef def)
        {
            AtmosphereGasState state;
            return def != null && def.storageMode == AtmosphereGasStorageMode.ManagedScalar && byDef.TryGetValue(def, out state)
                ? state.Density : null;
        }

                public void AddDensity(AtmosphereGasDef def, IntVec3 cell, float amount)
        {
            if (def == null || amount <= 0f || !cell.InBounds(map)) return;
            if (def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
            {
                map.gasGrid.AddGas(cell, def.backingVanillaGasType, Mathf.RoundToInt(amount));
                map.mapDrawer.MapMeshDirty(cell, MapMeshFlagDefOf.Gas);
                return;
            }
            EnsureInitialized(map.cellIndices.NumGridCells);
            AtmosphereGasState state;
            if (!byDef.TryGetValue(def, out state)) return;
            int index = map.cellIndices.CellToIndex(cell);
            state.Density[index] = Mathf.Min(state.Density[index] + amount, Mathf.Max(1f, def.maxDensity));
            ManagedRevision++;
            if (state.Workers.Count > 0)
            {
                AtmosphereGasWorkerContext context = CreateWorkerContext(null);
                for (int i = 0; i < state.Workers.Count; i++) state.Workers[i].OnDensityApplied(context, state, cell, amount);
            }
        }

        private void SetPackedDirect(int index, uint packed)
        {
            UnpackGas(packed, out byte blindSmoke, out byte tox, out byte rotStink, out byte deadlifeDust);
            map.gasGrid.SetDirect(index, blindSmoke, tox, rotStink, deadlifeDust);
        }

        private void DirtyGasCell(int index)
        {
            int x = index % map.Size.x;
            int z = index / map.Size.x;
            map.mapDrawer.MapMeshDirty(new IntVec3(x, 0, z), MapMeshFlagDefOf.Gas);
        }

        private void DirtyGasSections(bool[] dirtySections, int sectionCountX, int sectionCountZ)
        {
            if (dirtySections == null)
            {
                return;
            }

            for (int sectionZ = 0; sectionZ < sectionCountZ; sectionZ++)
            {
                for (int sectionX = 0; sectionX < sectionCountX; sectionX++)
                {
                    if (!dirtySections[sectionZ * sectionCountX + sectionX])
                    {
                        continue;
                    }

                    map.mapDrawer.MapMeshDirty(new IntVec3(sectionX * 17, 0, sectionZ * 17), MapMeshFlagDefOf.Gas);
                }
            }
        }

        private void EnsureDissipationFactors(int size, LocalAtmosphereSettings settings)
        {
            float vacuumFactor = settings != null ? settings.VacuumGasDissipationPerTickFactor : 0f;
            if (!dissipationFactorsDirty && cachedRoofDissipationFactors != null && cachedVacuumDissipationFactors != null && cachedRoofDissipationFactors.Length == size && Mathf.Abs(cachedVacuumFactor - vacuumFactor) < 0.0001f)
            {
                return;
            }

            cachedRoofDissipationFactors = new float[size];
            cachedVacuumDissipationFactors = new float[size];
            cachedVacuumFactor = vacuumFactor;

            for (int z = 0; z < map.Size.z; z++)
            {
                for (int x = 0; x < map.Size.x; x++)
                {
                    IntVec3 cell = new IntVec3(x, 0, z);
                    int index = map.cellIndices.CellToIndex(cell);
                    cachedRoofDissipationFactors[index] = cell.Roofed(map) ? 0.5f : 1f;
                    cachedVacuumDissipationFactors[index] = cell.GetVacuum(map) * vacuumFactor;
                }
            }

            dissipationFactorsDirty = false;
        }

        private static void MarkWorkCellAndNeighbors(GasBatchContext context, GasBatchGasContext gas, int x, int z)
        {
            for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
            {
                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    int targetX = x + offsetX;
                    int targetZ = z + offsetZ;
                    if (targetX <= 0 || targetZ <= 0 || targetX >= context.Width - 1 || targetZ >= context.Height - 1)
                    {
                        continue;
                    }

                    MarkWorkCell(context, gas, Index(context.Width, targetX, targetZ));
                }
            }
        }

        private static void MarkWorkCell(GasBatchContext context, GasBatchGasContext gas, int index)
        {
            if (index < 0 || index >= context.Width * context.Height)
            {
                return;
            }

            SetBucketBit(gas.WorkBuckets, index);
        }

        private static void ForEachWorkCell(GasBatchContext context, ulong[] buckets, Action<int> action)
        {
            int size = context.Width * context.Height;
            for (int bucketIndex = 0; bucketIndex < buckets.Length; bucketIndex++)
            {
                ulong bucket = buckets[bucketIndex];
                if (bucket == 0ul)
                {
                    continue;
                }

                int baseIndex = bucketIndex * BucketSize;
                for (int bit = 0; bit < BucketSize; bit++)
                {
                    ulong mask = 1ul << bit;
                    if ((bucket & mask) == 0ul)
                    {
                        continue;
                    }

                    int index = baseIndex + bit;
                    if (index >= size)
                    {
                        break;
                    }

                    action(index);
                }
            }
        }

        private static bool HasAnyBucket(ulong[] buckets)
        {
            for (int i = 0; i < buckets.Length; i++)
            {
                if (buckets[i] != 0ul)
                {
                    return true;
                }
            }

            return false;
        }

        private static void SetBucketBit(ulong[] buckets, int index)
        {
            int bucket = index / BucketSize;
            int bit = index % BucketSize;
            buckets[bucket] |= 1ul << bit;
        }

        private static int BucketCount(int size)
        {
            return (size + BucketSize - 1) / BucketSize;
        }

        private static void TraceBackward(GasBatchContext context, int x, int z, float velocityX, float velocityZ, float dt, out float pastX, out float pastZ)
        {
            pastX = x - dt * velocityX;
            pastZ = z - dt * velocityZ;

            if (pastX < 0.5f)
            {
                pastX = 0.5f;
            }
            else if (pastX > context.Width - 1.5f)
            {
                pastX = context.Width - 1.5f;
            }

            if (pastZ < 0.5f)
            {
                pastZ = 0.5f;
            }
            else if (pastZ > context.Height - 1.5f)
            {
                pastZ = context.Height - 1.5f;
            }
        }

        private static float BilinearSampleOpenAir(GasBatchContext context, float[] source, float x, float z, float fallback)
        {
            int x0 = (int)x;
            int x1 = x0 + 1;
            int z0 = (int)z;
            int z1 = z0 + 1;

            float s1 = x - x0;
            float s0 = 1f - s1;
            float t1 = z - z0;
            float t0 = 1f - t1;

            int index00 = Index(context.Width, x0, z0);
            int index01 = Index(context.Width, x0, z1);
            int index10 = Index(context.Width, x1, z0);
            int index11 = Index(context.Width, x1, z1);
            float weight00 = s0 * t0 * context.ObstacleMask[index00];
            float weight01 = s0 * t1 * context.ObstacleMask[index01];
            float weight10 = s1 * t0 * context.ObstacleMask[index10];
            float weight11 = s1 * t1 * context.ObstacleMask[index11];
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

        private static void ZeroBoundary(int width, int height, float[] field)
        {
            if (field == null || width < 1 || height < 1)
            {
                return;
            }

            for (int x = 0; x < width; x++)
            {
                field[Index(width, x, 0)] = 0f;
                field[Index(width, x, height - 1)] = 0f;
            }

            for (int z = 0; z < height; z++)
            {
                field[Index(width, 0, z)] = 0f;
                field[Index(width, width - 1, z)] = 0f;
            }
        }

        private static int Index(int width, int x, int z)
        {
            return z * width + x;
        }

        private static byte ClampGasDensity(float value)
        {
            if (value <= 0f)
            {
                return 0;
            }

            if (value >= 255f)
            {
                return byte.MaxValue;
            }

            return (byte)Mathf.RoundToInt(value);
        }

        private static byte ApplyGasDelta(byte currentValue, byte snapshotValue, byte updatedValue)
        {
            int merged = currentValue + updatedValue - snapshotValue;
            if (merged <= 0)
            {
                return 0;
            }

            if (merged >= byte.MaxValue)
            {
                return byte.MaxValue;
            }

            return (byte)merged;
        }

        private static byte GetPackedDensity(uint packed, GasType gasType)
        {
            switch (gasType)
            {
                case GasType.BlindSmoke:
                    return (byte)(packed & 255u);
                case GasType.ToxGas:
                    return (byte)((packed >> 8) & 255u);
                case GasType.RotStink:
                    return (byte)((packed >> 16) & 255u);
                case GasType.DeadlifeDust:
                    return (byte)((packed >> 24) & 255u);
                default:
                    return 0;
            }
        }

        private static uint SetPackedDensity(uint packed, GasType gasType, byte density)
        {
            switch (gasType)
            {
                case GasType.BlindSmoke:
                    return (packed & 0xffffff00u) | density;
                case GasType.ToxGas:
                    return (packed & 0xffff00ffu) | ((uint)density << 8);
                case GasType.RotStink:
                    return (packed & 0xff00ffffu) | ((uint)density << 16);
                case GasType.DeadlifeDust:
                    return (packed & 0x00ffffffu) | ((uint)density << 24);
                default:
                    return packed;
            }
        }

        private static void UnpackGas(uint packed, out byte blindSmoke, out byte tox, out byte rotStink, out byte deadlifeDust)
        {
            blindSmoke = (byte)(packed & 255u);
            tox = (byte)((packed >> 8) & 255u);
            rotStink = (byte)((packed >> 16) & 255u);
            deadlifeDust = (byte)((packed >> 24) & 255u);
        }

        private sealed class GasBatchContext
        {
            public int Width;
            public int Height;
            public float[] ObstacleMask;
            public float[] VelocityX;
            public float[] VelocityZ;
            public float[] RoofDissipationFactors;
            public float[] VacuumDissipationFactors;
            public float TimeStep;
            public int IntervalTicks;
            public GasBatchGasContext Gas;
        }

        private bool IsTemporalPatchCore(int index)
        {
            TemporalPatchSnapshot patch = temporalPatchSnapshot;
            return patch != null && patch.Topology != null && (uint)index < (uint)patch.Topology.Size
                && patch.Topology.Region[index] == (byte)TemporalPatchRegion.Core;
        }

        private sealed class PatchGasBuffers
        {
            public TemporalPatchTopology Topology;
            public float[] Source;
            public float[] Target;
            public float[] Scratch;

            public void Ensure(TemporalPatchTopology topology)
            {
                int count = topology.ActiveCells.Length;
                if (!ReferenceEquals(Topology, topology) || Source == null || Source.Length != count)
                {
                    Topology = topology;
                    Source = new float[count]; Target = new float[count]; Scratch = new float[count];
                }
            }
        }

        private sealed class GasBatchGasContext
        {
            public AtmosphereGasDef Def;
            public AtmosphereGasStorageMode StorageMode;
            public GasType BackingVanillaGasType;
            public float ActiveThreshold;
            public float MaxDensity;
            public float[] SourceDensity;
            public uint[] SnapshotPacked;
            public float[] Scratch;
            public float[] Alternate;
            public ulong[] ActiveBuckets;
            public ulong[] WorkBuckets;
            public ulong[] DirtyBuckets;
            public float AdvectionRate;
            public float DiffusionRate;
            public int DiffusionIterations;
            public float NaturalVanishRatePerTick;
            public float ExtinctionDensity;
            public float VacuumVanishMultiplier;
            public float RoofedVanishFactor;
            public float UnroofedKeep;
            public float DirtyThreshold;
            public uint BatchSerial;
        }

        private sealed class GasBatchResult
        {
            public AtmosphereGasDef Def;
            public AtmosphereGasStorageMode StorageMode;
            public GasType BackingVanillaGasType;
            public uint[] SnapshotPacked;
            public float[] SourceDensity;
            public float[] UpdatedDensity;
            public ulong[] DirtyBuckets;
        }
    }
}
