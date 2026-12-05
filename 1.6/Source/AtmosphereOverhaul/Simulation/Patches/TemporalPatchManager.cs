using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Simulation.Patches
{
        public sealed class TemporalPatchManager
    {
        private readonly int width, height, size;
        private BitArray detectionSeeds;
        private readonly BitArray queuedExpansionSeeds;
        private bool detectionHasAny;
        private bool queuedExpansionHasAny;
        private bool detectionRequiresTopologyBuild;
        private bool queuedExpansionChangesTopology;
        private TemporalPatchDomain domain;
        private int safeCoarseCycles;
        private int lastSynchronizedTick = -1;
        private int configuredSubstepTicks = LocalAtmosphereSettings.DefaultPatchSubstepTicks;
        private int pendingSubstepTicks = LocalAtmosphereSettings.DefaultPatchSubstepTicks;
        private float cachedOutdoorMeanTemperature = 20f;
        private volatile TemporalPatchSnapshot publishedSnapshot;
        private volatile TemporalPatchSnapshot previousPublishedSnapshot;
        private TemporalPatchSavedState savedState;
        private bool topologyDirty;
        private bool retirementPendingGlobalPublish;
        private int newlyCreatedJournalCutoffTick = int.MinValue;
        private readonly PatchSourceJournal sourceJournal = new PatchSourceJournal();
        public TemporalPatchManager(int width, int height)
        {
            this.width = width; this.height = height; size = checked(width * height);
            detectionSeeds = new BitArray(size);
            queuedExpansionSeeds = new BitArray(size);
        }

        public bool Active { get { return domain != null; } }
        public bool UseGlobalSubcycling { get; private set; }
                public int ConfiguredSubstepTicks { get { return configuredSubstepTicks; } }
        public int LastPublishedCadenceTicks { get; private set; } = LocalAtmosphereSettings.DefaultPatchSubstepTicks;
        public TemporalPatchSnapshot PublishedSnapshot { get { return publishedSnapshot; } }
        public TemporalPatchSnapshot PreviousPublishedSnapshot { get { return previousPublishedSnapshot; } }

        public bool IsFineStepDue(int currentTick)
        {
            TemporalPatchSnapshot snapshot = publishedSnapshot;
            return domain != null && snapshot != null
                && currentTick >= snapshot.SimulationTick + configuredSubstepTicks;
        }

        public void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                savedState = CaptureSavedState();
            }
            Scribe_Deep.Look(ref savedState, "localAtmosphereTemporalPatch");
            sourceJournal.ExposeData();
        }

        public void RestoreAfterMapReady(LocalAtmosphereEngine global, LocalAtmosphereSettings settings)
        {
            if (savedState == null) return;
            TemporalPatchSavedState state = savedState;
            savedState = null;
            if (state.Width != width || state.Height != height || state.SeedIndices == null) return;
            BitArray seeds = new BitArray(size);
            for (int i = 0; i < state.SeedIndices.Count; i++)
            {
                int index = state.SeedIndices[i];
                if ((uint)index < (uint)size) seeds[index] = true;
            }
            TemporalPatchTopology restoredTopology = TemporalPatchMaskBuilder.Build(width, height,
                seeds, global.ObstacleMask, global.FaceOpenX, global.FaceOpenZ,
                settings.PatchSeedFootprintSize, settings.PatchCouplingWidth, settings.PatchStencilHaloWidth);
            if (restoredTopology.ActiveCells.Length == 0) return;
            TemporalPatchDomain restored = new TemporalPatchDomain(restoredTopology, global, state.SimulationTick);
            if (!restored.RestoreFrom(state))
            {

                ReconcileIncompatibleSavedState(state, global, settings);
                return;
            }
            domain = restored;
            safeCoarseCycles = state.SafeCoarseCycles;
            pendingSubstepTicks = configuredSubstepTicks = settings.PatchSubstepTicks;
            LastPublishedCadenceTicks = configuredSubstepTicks;
            publishedSnapshot = restored.Snapshot;
            previousPublishedSnapshot = BuildPreviousSnapshot(state, restoredTopology) ?? publishedSnapshot;
        }

        public void BeginDetection(LocalAtmosphereSettings settings, int coarseInterval)
        {
            detectionSeeds.SetAll(false);
            detectionSeeds.Or(queuedExpansionSeeds);
            detectionHasAny = queuedExpansionHasAny;
            detectionRequiresTopologyBuild = queuedExpansionChangesTopology;
            queuedExpansionSeeds.SetAll(false);
            queuedExpansionHasAny = false;
            queuedExpansionChangesTopology = false;
            UseGlobalSubcycling = false;
            pendingSubstepTicks = settings.PatchSubstepTicks;
            if (domain == null) configuredSubstepTicks = pendingSubstepTicks;
            if (settings.EnableTemporalPatches <= 0f || coarseInterval < settings.PatchActivationIntervalTicks) return;
        }

        public void ConsiderCell(int index, float targetDivergenceForCoarseStep,
            float temperatureDeltaForCoarseStep, float velocityImpulseX, float velocityImpulseZ,
            LocalAtmosphereEngine global, LocalAtmosphereSettings coarseSettings, int coarseInterval)
        {
            if ((uint)index >= (uint)size || global == null || coarseSettings == null
                || coarseSettings.EnableTemporalPatches <= 0f
                || coarseInterval < coarseSettings.PatchActivationIntervalTicks) return;

            float sourceRisk = Math.Max(
                Math.Abs(targetDivergenceForCoarseStep) / coarseSettings.PatchSafeDivergence,
                Math.Max(Math.Abs(temperatureDeltaForCoarseStep) / coarseSettings.PatchSafeTemperatureStep,
                    Mathf.Sqrt(velocityImpulseX * velocityImpulseX + velocityImpulseZ * velocityImpulseZ)
                    / coarseSettings.PatchSafeVelocityImpulse));
            if (sourceRisk >= 1f)
            {
                float vx = global.VelocityX.Read[index] + velocityImpulseX;
                float vz = global.VelocityZ.Read[index] + velocityImpulseZ;
                float travel = Mathf.Sqrt(vx * vx + vz * vz) * coarseSettings.TimeStep;
                float transportRisk = travel / Math.Max(1f, coarseSettings.PatchCflLimitCells);

                if (Math.Max(sourceRisk, transportRisk) >= 1f)
                {
                    detectionSeeds[index] = true; detectionHasAny = true;
                    if (domain == null || !domain.Topology.Seeds[index])
                        detectionRequiresTopologyBuild = true;
                }
            }
        }

        public void CommitDetection(LocalAtmosphereEngine global, LocalAtmosphereSettings settings,
            int coarseInterval, int currentTick, int previousSynchronizationTick, float sunPower,
            float meanOutdoorTemperature, float[] normalizedTargetDivergence)
        {
            cachedOutdoorMeanTemperature = meanOutdoorTemperature;
            if (settings.EnableTemporalPatches <= 0f || coarseInterval < settings.PatchActivationIntervalTicks)
            {
                if (domain != null) domain.MergeIntoGlobal(global);
                if (domain != null) retirementPendingGlobalPublish = true;
                domain = null; safeCoarseCycles = 0; return;
            }
            PatchSourceJournal.Entry[] recent = sourceJournal.CaptureRange(
                previousSynchronizationTick >= 0 ? previousSynchronizationTick : currentTick - coarseInterval,
                currentTick + 1);
            for (int e = 0; e < recent.Length; e++)
            {
                PatchSourceJournal.Entry impulse = recent[e];
                ConsiderCell(impulse.MapIndex, impulse.Pressure, impulse.Temperature,
                    impulse.VelocityX, impulse.VelocityZ, global, settings, coarseInterval);
            }
            if (topologyDirty && domain != null)
            { detectionSeeds.Or(domain.Topology.Seeds); detectionHasAny = true; }
            bool any = detectionHasAny;
            if (!any)
            {
                if (domain != null)
                    domain.SetCoarseTargetDivergence(normalizedTargetDivergence, settings);
                if (domain != null && ++safeCoarseCycles >= settings.PatchRetirementCoarseCycles)
                {
                    domain.MergeIntoGlobal(global);
                    domain = null; retirementPendingGlobalPublish = true; safeCoarseCycles = 0;
                }
                return;
            }

            safeCoarseCycles = 0;

            if (domain != null) detectionSeeds.Or(domain.Topology.Seeds);
            if (domain != null && !topologyDirty && !detectionRequiresTopologyBuild)
            {
                domain.SetCoarseTargetDivergence(normalizedTargetDivergence, settings);
                lastSynchronizedTick = currentTick;
                return;
            }
            TemporalPatchTopology topology = TemporalPatchMaskBuilder.Build(width, height,
                detectionSeeds, global.ObstacleMask, global.FaceOpenX, global.FaceOpenZ,
                settings.PatchSeedFootprintSize, settings.PatchCouplingWidth, settings.PatchStencilHaloWidth);
            topologyDirty = false;
            if (topology.ActiveCells.Length == 0)
            {
                domain = null; publishedSnapshot = null; return;
            }
            UseGlobalSubcycling = topology.ActiveFraction >= settings.PatchGlobalFallbackFraction;
            if (UseGlobalSubcycling)
            {
                if (domain != null)
                {
                    domain.MergeIntoGlobal(global);
                    global.SetBlockedCellsToAmbient(settings.AmbientTemperatureCelsius);
                }
                domain = null; publishedSnapshot = null;
                return;
            }

            int initialTick = previousSynchronizationTick >= 0 ? previousSynchronizationTick : currentTick;
            if (domain == null)
            {
                domain = new TemporalPatchDomain(topology, global, initialTick);

                newlyCreatedJournalCutoffTick = currentTick + 1;
            }
            else
            {

                domain.MergeIntoGlobal(global);
                global.SetBlockedCellsToAmbient(settings.AmbientTemperatureCelsius);
                domain.RebuildTopology(topology, global);
            }
            domain.SetCoarseTargetDivergence(normalizedTargetDivergence, settings);
            lastSynchronizedTick = currentTick;
        }

        public void AdvanceTo(LocalAtmosphereEngine global, LocalAtmosphereSettings coarseSettings,
            int targetTick, float sunPower, float meanOutdoorTemperature, Action<int> afterFineStep = null)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.TemporalPatchAdvance))
            {
            if (domain == null || targetTick <= domain.SimulationTick) return;
            int elapsed = targetTick - domain.SimulationTick;
            int[] schedule = TemporalPatchSubstepSchedule.Build(elapsed, configuredSubstepTicks);
            TemporalPatchSubstepSchedule.Validate(elapsed, configuredSubstepTicks, schedule);
            for (int n = 0; n < schedule.Length; n++)
            {
                int ticks = schedule[n];
                int stepEndTick = domain.SimulationTick + ticks;
                ApplyJournalRange(domain.SimulationTick, stepEndTick);
                LocalAtmosphereSettings step = ticks == configuredSubstepTicks
                    ? AtmosphereTuningManager.GetSettingsForInterval(ticks, targetTick)
                    : AtmosphereTuningManager.GetSettingsForExactTail(ticks, targetTick);
                step.CoriolisParameter = coarseSettings.CoriolisParameter;
                step.AmbientTemperatureCelsius = coarseSettings.AmbientTemperatureCelsius;
                step.AmbientWindSpeed = coarseSettings.AmbientWindSpeed;
                step.AmbientWindNorthSpeed = coarseSettings.AmbientWindNorthSpeed;
                step.AmbientRelativeHumidity = coarseSettings.AmbientRelativeHumidity;
                domain.Advance(step, global, ticks, sunPower, meanOutdoorTemperature);
                afterFineStep?.Invoke(ticks);
                if (domain.CollectWarningBandExpansionSeeds(queuedExpansionSeeds,
                    step.TimeStep, step.PatchCflLimitCells))
                { queuedExpansionHasAny = true; queuedExpansionChangesTopology = true; }
            }
            Publish();
            }
        }

        public void RecordImpulse(int tick, int mapIndex, float temperature = 0f, float moisture = 0f,
            float mist = 0f, float groundTemperature = 0f, float velocityX = 0f,
            float velocityZ = 0f, float pressure = 0f, float oxygen = 0f)
        {

            sourceJournal.Record(tick + 1, mapIndex, temperature, moisture, mist, groundTemperature,
                velocityX, velocityZ, pressure, oxygen);
        }

        public bool ApplyOwnedSource(int mapIndex, float temperature, float moisture, float mist,
            float groundTemperature, float velocityX, float velocityZ, float pressure, float oxygen)
        {
            return domain != null && domain.ApplySource(mapIndex, temperature, moisture, mist,
                groundTemperature, velocityX, velocityZ, pressure, oxygen);
        }

        public void ApplyOwnedTargetWind(int mapIndex, Vector2 target, float blendPerTick,
            int elapsedTicks, float maxWindSpeed)
        {
            if (domain != null) domain.ApplyTargetWind(mapIndex, target, blendPerTick,
                elapsedTicks, maxWindSpeed);
        }

        internal void AcceptAirMoverOutlet(LocalAtmosphereEngine global, int index)
        {
            if (domain != null) domain.AcceptAirMoverOutlet(global, index);
        }

                public void RouteExplosionResidueHandoff(float[] residue, float maxPositiveKPa,
            float maxNegativeKPa)
        {
            if (domain == null || residue == null) return;
            domain.RouteExplosionResidue(residue, maxPositiveKPa, maxNegativeKPa);
        }

        public void AdvanceTo(LocalAtmosphereEngine global, LocalAtmosphereSettings coarseSettings,
            int targetTick, float sunPower, Action<int> afterFineStep = null)
        {
            AdvanceTo(global, coarseSettings, targetTick, sunPower, cachedOutdoorMeanTemperature, afterFineStep);
        }

        public void MergeBeforeGlobalProjection(LocalAtmosphereEngine global)
        {
            if (domain == null) return;
            domain.MergeIntoGlobal(global);
        }

        public void RebaseAfterGlobalProjection(LocalAtmosphereEngine global, int synchronizationTick)
        {
            sourceJournal.DiscardThrough(synchronizationTick);
            if (domain == null) return;
            int completedCadence = configuredSubstepTicks;
            domain.RebaseAfterGlobalProjection(global);
            lastSynchronizedTick = synchronizationTick;
            configuredSubstepTicks = pendingSubstepTicks;
            Publish(completedCadence);
        }

        public void AfterGlobalSnapshotPublished()
        {
            if (!retirementPendingGlobalPublish) return;
            publishedSnapshot = null; previousPublishedSnapshot = null;
            retirementPendingGlobalPublish = false;
        }

        public void ExcludeOwnedSources(float[] temperatureDeltas, float[] moistureDeltas,
            float[] targetDivergence, float[] velocityX, float[] velocityZ)
        {
            if (domain == null) return;
            int[] cells = domain.Topology.ActiveCells;
            for (int slot = 0; slot < cells.Length; slot++)
            {
                int i = cells[slot];
                if (domain.Topology.Region[i] != (byte)TemporalPatchRegion.Core) continue;
                if (temperatureDeltas != null) temperatureDeltas[i] = 0f;
                if (moistureDeltas != null) moistureDeltas[i] = 0f;
                if (velocityX != null) velocityX[i] = 0f;
                if (velocityZ != null) velocityZ[i] = 0f;

            }
        }

        public bool OwnsCore(int mapIndex)
        {
            return domain != null && (uint)mapIndex < (uint)size
                && domain.Topology.Region[mapIndex] == (byte)TemporalPatchRegion.Core;
        }

        public void RequestExpansion(int mapIndex)
        {
            if ((uint)mapIndex < (uint)size)
            {
                queuedExpansionSeeds[mapIndex] = true; queuedExpansionHasAny = true;
                if (domain == null || !domain.Topology.Seeds[mapIndex])
                    queuedExpansionChangesTopology = true;
            }
        }

        public void NotifyTopologyChanged()
        {
            topologyDirty = true;
        }

                public bool RefreshTopologyBeforeFineStep(LocalAtmosphereEngine global,
            LocalAtmosphereSettings settings)
        {
            if (UseGlobalSubcycling) return false;
            if (!topologyDirty || domain == null) return true;
            TemporalPatchTopology topology = TemporalPatchMaskBuilder.Build(width, height,
                domain.Topology.Seeds, global.ObstacleMask, global.FaceOpenX, global.FaceOpenZ,
                settings.PatchSeedFootprintSize, settings.PatchCouplingWidth,
                settings.PatchStencilHaloWidth);
            topologyDirty = false;
            if (topology.ActiveFraction >= settings.PatchGlobalFallbackFraction)
            {
                UseGlobalSubcycling = true;
                return false;
            }
            domain.MergeIntoGlobal(global);
            global.SetBlockedCellsToAmbient(settings.AmbientTemperatureCelsius);
            domain.RebuildTopology(topology, global);
            Publish();
            return true;
        }

        public bool TryBlendSample(int mapIndex, ref LocalAtmosphereSample sample)
        {
            TemporalPatchSnapshot snapshot = publishedSnapshot;
            return snapshot != null && snapshot.TryBlendSample(mapIndex, ref sample);
        }

        public bool TryGetMist(int mapIndex, float coarse, out float mist)
        {
            TemporalPatchSnapshot snapshot = publishedSnapshot;
            int slot;
            if (snapshot != null && snapshot.Topology.TryGetSlot(mapIndex, out slot))
            {
                float weight = snapshot.Topology.CoreWeight[mapIndex];
                if (weight > 0f) { mist = Mathf.Lerp(coarse, snapshot.Mist[slot], weight); return true; }
            }
            mist = 0f;
            return false;
        }

                public bool TryBlendVelocity(int mapIndex, ref float velocityX, ref float velocityZ)
        {
            TemporalPatchSnapshot snapshot = publishedSnapshot;
            int slot;
            if (snapshot == null || !snapshot.Topology.TryGetSlot(mapIndex, out slot)) return false;
            float weight = snapshot.Topology.CoreWeight[mapIndex];
            if (weight <= 0f) return false;
            velocityX = Mathf.Lerp(velocityX, snapshot.VelocityX[slot], weight);
            velocityZ = Mathf.Lerp(velocityZ, snapshot.VelocityZ[slot], weight);
            return true;
        }

        public bool TryGetPressure(int mapIndex, float coarse, out float value)
        { return TryGetScalar(mapIndex, coarse, delegate(TemporalPatchSnapshot s) { return s.Pressure; }, out value); }

        public bool TryGetTemperature(int mapIndex, float coarse, out float value)
        { return TryGetScalar(mapIndex, coarse, delegate(TemporalPatchSnapshot s) { return s.Temperature; }, out value); }

        public bool TryGetMoisture(int mapIndex, float coarse, out float value)
        { return TryGetScalar(mapIndex, coarse, delegate(TemporalPatchSnapshot s) { return s.Moisture; }, out value); }

        public bool TryGetGroundTemperature(int mapIndex, float coarse, out float value)
        { return TryGetScalar(mapIndex, coarse, delegate(TemporalPatchSnapshot s) { return s.GroundTemperature; }, out value); }

        private bool TryGetScalar(int mapIndex, float coarse,
            Func<TemporalPatchSnapshot, float[]> selector, out float value)
        {
            TemporalPatchSnapshot snapshot = publishedSnapshot; int slot;
            if (snapshot != null && snapshot.Topology.TryGetSlot(mapIndex, out slot))
            {
                float weight = snapshot.Topology.CoreWeight[mapIndex];
                if (weight > 0f) { value = Mathf.Lerp(coarse, selector(snapshot)[slot], weight); return true; }
            }
            value = coarse; return false;
        }

        private void Publish(int cadenceUsed = -1)
        {
            if (domain == null) { publishedSnapshot = null; return; }
            domain.Publish();
            previousPublishedSnapshot = publishedSnapshot;
            publishedSnapshot = domain.Snapshot;
            LastPublishedCadenceTicks = cadenceUsed > 0 ? cadenceUsed : configuredSubstepTicks;
        }

        private TemporalPatchSavedState CaptureSavedState()
        {
            if (domain == null) return null;
            TemporalPatchSavedState state = new TemporalPatchSavedState
            {
                Width = width, Height = height, SafeCoarseCycles = safeCoarseCycles,
                SeedIndices = new List<int>(), ActiveCellIndices = new List<int>(domain.Topology.ActiveCells),
                CoreWeights = new List<float>(domain.Topology.ActiveCells.Length)
            };
            for (int i = 0; i < size; i++) if (domain.Topology.Seeds[i]) state.SeedIndices.Add(i);
            for (int slot = 0; slot < domain.Topology.ActiveCells.Length; slot++)
                state.CoreWeights.Add(domain.Topology.CoreWeight[domain.Topology.ActiveCells[slot]]);
            domain.StoreInto(state);
            TemporalPatchSnapshot previous = previousPublishedSnapshot;
            if (previous != null && ReferenceEquals(previous.Topology, domain.Topology))
            {
                state.PreviousTick = previous.SimulationTick;
                state.PreviousVelocityX = new List<float>(previous.VelocityX);
                state.PreviousVelocityZ = new List<float>(previous.VelocityZ);
                state.PreviousPressure = new List<float>(previous.Pressure);
                state.PreviousTemperature = new List<float>(previous.Temperature);
                state.PreviousMoisture = new List<float>(previous.Moisture);
                state.PreviousMist = new List<float>(previous.Mist);
                state.PreviousRelativeHumidity = new List<float>(previous.RelativeHumidity);
                state.PreviousOxygen = new List<float>(previous.Oxygen);
                state.PreviousGroundTemperature = new List<float>(previous.GroundTemperature);
            }
            return state;
        }

        private static TemporalPatchSnapshot BuildPreviousSnapshot(TemporalPatchSavedState state,
            TemporalPatchTopology topology)
        {
            int count = topology.ActiveCells.Length;
            if (state.PreviousTick < 0 || state.PreviousVelocityX == null || state.PreviousVelocityX.Count != count) return null;
            return new TemporalPatchSnapshot(state.PreviousTick, topology,
                state.PreviousVelocityX.ToArray(), state.PreviousVelocityZ.ToArray(), state.PreviousPressure.ToArray(),
                state.PreviousTemperature.ToArray(), state.PreviousMoisture.ToArray(), state.PreviousMist.ToArray(),
                state.PreviousRelativeHumidity.ToArray(), state.PreviousOxygen.ToArray(), state.PreviousGroundTemperature.ToArray());
        }

        private void ReconcileIncompatibleSavedState(TemporalPatchSavedState state,
            LocalAtmosphereEngine global, LocalAtmosphereSettings settings)
        {
            int count = state.ActiveCellIndices != null ? state.ActiveCellIndices.Count : 0;
            if (count == 0 || state.CoreWeights == null || state.CoreWeights.Count != count
                || !HasCount(state.VelocityX, count) || !HasCount(state.VelocityZ, count)
                || !HasCount(state.Temperature, count) || !HasCount(state.Moisture, count)
                || !HasCount(state.Mist, count) || !HasCount(state.RelativeHumidity, count)
                || !HasCount(state.Oxygen, count) || !HasCount(state.GroundTemperature, count)) return;

            for (int slot = 0; slot < count; slot++)
            {
                int i = state.ActiveCellIndices[slot];
                float weight = Mathf.Clamp01(state.CoreWeights[slot]);
                if ((uint)i >= (uint)size || weight <= 0f) continue;
                global.VelocityX.Read[i] = Mathf.Lerp(global.VelocityX.Read[i], state.VelocityX[slot], weight);
                global.VelocityZ.Read[i] = Mathf.Lerp(global.VelocityZ.Read[i], state.VelocityZ[slot], weight);
                global.Temperature.Read[i] = Mathf.Lerp(global.Temperature.Read[i], state.Temperature[slot], weight);
                global.Moisture.Read[i] = Mathf.Max(0f, Mathf.Lerp(global.Moisture.Read[i], state.Moisture[slot], weight));
                global.Mist.Read[i] = Mathf.Max(0f, Mathf.Lerp(global.Mist.Read[i], state.Mist[slot], weight));
                global.RelativeHumidity.Read[i] = Mathf.Clamp01(Mathf.Lerp(global.RelativeHumidity.Read[i], state.RelativeHumidity[slot], weight));
                global.GroundTemperature[i] = Mathf.Lerp(global.GroundTemperature[i], state.GroundTemperature[slot], weight);
                global.Oxygen.Read[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(
                    Mathf.Lerp(global.Oxygen.Read[i], state.Oxygen[slot], weight)), 0, 100);
                if (HasCount(state.ExplosionPressureResidue, count))
                    global.SetExplosionPressureResidue(i, Mathf.Lerp(global.GetExplosionPressureResidue(i),
                        state.ExplosionPressureResidue[slot], weight));
            }
            global.ProjectAndFinalize(settings);
            if (state.SeedIndices != null)
                for (int i = 0; i < state.SeedIndices.Count; i++) RequestExpansion(state.SeedIndices[i]);
        }

        private static bool HasCount<T>(List<T> values, int count)
        {
            return values != null && values.Count == count;
        }

        private void ApplyJournalRange(int exclusiveStart, int inclusiveEnd)
        {
            PatchSourceJournal.Entry[] entries = sourceJournal.CaptureRange(exclusiveStart, inclusiveEnd);
            for (int i = 0; i < entries.Length; i++)
            {
                PatchSourceJournal.Entry e = entries[i];
                bool copiedDirectlyAtCreation = e.Tick <= newlyCreatedJournalCutoffTick;
                domain.ApplySource(e.MapIndex, e.Temperature, e.Moisture,
                    copiedDirectlyAtCreation ? 0f : e.Mist,
                    copiedDirectlyAtCreation ? 0f : e.GroundTemperature,
                    copiedDirectlyAtCreation ? 0f : e.VelocityX,
                    copiedDirectlyAtCreation ? 0f : e.VelocityZ,
                    copiedDirectlyAtCreation ? 0f : e.Pressure,
                    copiedDirectlyAtCreation ? 0f : e.Oxygen);
            }
            if (inclusiveEnd >= newlyCreatedJournalCutoffTick) newlyCreatedJournalCutoffTick = int.MinValue;
        }
    }
}
