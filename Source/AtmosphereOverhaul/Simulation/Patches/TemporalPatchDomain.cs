using System;
using System.Collections;
using AtmosphereOverhaul.RimWorld;
using UnityEngine;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation.Patches
{
        public sealed class TemporalPatchDomain
    {
        private TemporalPatchTopology topology;
        private float[] velocityX, velocityZ, pressure, temperature, moisture, mist, humidity, oxygen, groundTemperature, explosionResidue;
        private float[] scratchA, scratchB, divergence, targetDivergence;
        private float[] coarseTargetDivergence;
        private float coarseUnroofedThermalLoss, coarseConfinedThermalGain;

        public TemporalPatchDomain(TemporalPatchTopology topology, LocalAtmosphereEngine global, int simulationTick)
        {
            if (topology == null) throw new ArgumentNullException("topology");
            if (global == null) throw new ArgumentNullException("global");
            this.topology = topology;
            Allocate(topology.ActiveCells.Length);
            CopyFromGlobal(global);
            ResetExchangeLedger();
            SimulationTick = simulationTick;
            Publish();
        }

        public int SimulationTick { get; private set; }
        public TemporalPatchTopology Topology { get { return topology; } }
        public TemporalPatchSnapshot Snapshot { get; private set; }
        public PatchExchangeLedger ExchangeLedger { get; private set; } = new PatchExchangeLedger();

        public void RebuildTopology(TemporalPatchTopology next, LocalAtmosphereEngine global)
        {
            if (next == null) throw new ArgumentNullException("next");
            TemporalPatchTopology oldTopology = topology;
            float[] oldVx = velocityX, oldVz = velocityZ, oldP = pressure, oldT = temperature;
            float[] oldM = moisture, oldMist = mist, oldRh = humidity, oldO2 = oxygen, oldGround = groundTemperature;
            float[] oldExplosionResidue = explosionResidue;
            float[] oldCoarseTarget = coarseTargetDivergence;
            topology = next;
            Allocate(next.ActiveCells.Length);
            for (int slot = 0; slot < next.ActiveCells.Length; slot++)
            {
                int mapIndex = next.ActiveCells[slot];
                int oldSlot;
                if (oldTopology != null && oldTopology.TryGetSlot(mapIndex, out oldSlot))
                {
                    velocityX[slot] = oldVx[oldSlot]; velocityZ[slot] = oldVz[oldSlot]; pressure[slot] = oldP[oldSlot];
                    temperature[slot] = oldT[oldSlot]; moisture[slot] = oldM[oldSlot]; mist[slot] = oldMist[oldSlot];
                    humidity[slot] = oldRh[oldSlot]; oxygen[slot] = oldO2[oldSlot]; groundTemperature[slot] = oldGround[oldSlot];
                    explosionResidue[slot] = oldExplosionResidue[oldSlot];
                    coarseTargetDivergence[slot] = oldCoarseTarget[oldSlot];
                }
                else CopyCellFromGlobal(global, mapIndex, slot);
            }
            ResetExchangeLedger();
            Publish();
        }

        public void Advance(LocalAtmosphereSettings settings, LocalAtmosphereEngine global,
            int stepTicks, float sunPower, float meanOutdoorTemperature)
        {
            if (settings == null || global == null || stepTicks <= 0) return;
            ApplyGroundEnergy(settings, global, sunPower);
            DiffusePair(velocityX, velocityZ, settings.VelocityDiffusion, global.VelocityX.Snapshot, global.VelocityZ.Snapshot);
            AdvectPair(velocityX, velocityZ, settings.TimeStep, global.VelocityX.Snapshot,
                global.VelocityZ.Snapshot, settings.AmbientWindSpeed,
                settings.AmbientWindNorthSpeed, settings.AmbientWindNudgeFraction, global.RoofMask);
            ApplyCoriolis(settings.CoriolisParameter, settings.TimeStep);
            AdvanceExplosionResidue(settings, global);
            AdvectScalar(temperature, settings.TimeStep, global.Temperature.Snapshot, global.ObstacleMask);
            AdvectScalar(moisture, settings.TimeStep, global.Moisture.Snapshot, global.ObstacleMask);
            AdvectScalar(mist, settings.TimeStep, global.Mist.Snapshot, global.ObstacleMask);
            AdvectScalar(oxygen, settings.TimeStep, null, global.ObstacleMask);
            DiffuseScalar(temperature, settings.TemperatureDiffusion, settings.ScalarDiffusionIterations, global.Temperature.Snapshot);
            DiffuseScalar(moisture, settings.MoistureDiffusion, settings.ScalarDiffusionIterations, global.Moisture.Snapshot);
            DiffuseScalar(oxygen, settings.GasDiffusion, settings.GasDiffusionIterations, null);
            UpdateThermodynamics(settings, global);
            BuildThermalTargetDivergence(settings, global);
            Project(settings, global);
            DampAndCouple(settings, global);
            ApplyPressureBaseline(settings, global);
            ApplyExplosionResidue(settings, global);
            SimulationTick += stepTicks;
        }

        public void Publish()
        {
            Snapshot = new TemporalPatchSnapshot(SimulationTick, topology,
                Clone(velocityX), Clone(velocityZ), Clone(pressure), Clone(temperature),
                Clone(moisture), Clone(mist), Clone(humidity), Clone(oxygen), Clone(groundTemperature));
        }

        public void StoreInto(TemporalPatchSavedState state)
        {
            state.SimulationTick = SimulationTick;
            state.VelocityX = ListOf(velocityX); state.VelocityZ = ListOf(velocityZ); state.Pressure = ListOf(pressure);
            state.Temperature = ListOf(temperature); state.Moisture = ListOf(moisture); state.Mist = ListOf(mist);
            state.RelativeHumidity = ListOf(humidity); state.Oxygen = ListOf(oxygen);
            state.GroundTemperature = ListOf(groundTemperature);
            state.ExplosionPressureResidue = ListOf(explosionResidue);
            state.CoarseTargetDivergence = ListOf(coarseTargetDivergence);
            state.CoarseUnroofedThermalLoss = coarseUnroofedThermalLoss;
            state.CoarseConfinedThermalGain = coarseConfinedThermalGain;
            state.InitialTemperature = ExchangeLedger.InitialTemperature;
            state.InitialMoisture = ExchangeLedger.InitialMoisture; state.InitialMist = ExchangeLedger.InitialMist;
            state.InitialOxygen = ExchangeLedger.InitialOxygen;
            state.TemperatureSources = ExchangeLedger.TemperatureSources;
            state.MoistureSources = ExchangeLedger.MoistureSources; state.MistSources = ExchangeLedger.MistSources;
            state.OxygenSources = ExchangeLedger.OxygenSources;
            state.TemperatureSinks = ExchangeLedger.TemperatureSinks;
            state.MoistureSinks = ExchangeLedger.MoistureSinks; state.MistSinks = ExchangeLedger.MistSinks;
            state.OxygenSinks = ExchangeLedger.OxygenSinks;
        }

        public bool RestoreFrom(TemporalPatchSavedState state)
        {
            int count = topology.ActiveCells.Length;
            if (!Copy(state.VelocityX, velocityX, count) || !Copy(state.VelocityZ, velocityZ, count)
                || !Copy(state.Pressure, pressure, count) || !Copy(state.Temperature, temperature, count)
                || !Copy(state.Moisture, moisture, count) || !Copy(state.Mist, mist, count)
                || !Copy(state.RelativeHumidity, humidity, count) || !Copy(state.Oxygen, oxygen, count)
                || !Copy(state.GroundTemperature, groundTemperature, count)
                || !Copy(state.ExplosionPressureResidue, explosionResidue, count)
                || !Copy(state.CoarseTargetDivergence, coarseTargetDivergence, count)) return false;
            coarseUnroofedThermalLoss = state.CoarseUnroofedThermalLoss;
            coarseConfinedThermalGain = state.CoarseConfinedThermalGain;
            SimulationTick = state.SimulationTick;
            ExchangeLedger.InitialTemperature = state.InitialTemperature;
            ExchangeLedger.InitialMoisture = state.InitialMoisture; ExchangeLedger.InitialMist = state.InitialMist;
            ExchangeLedger.InitialOxygen = state.InitialOxygen;
            ExchangeLedger.TemperatureSources = state.TemperatureSources;
            ExchangeLedger.MoistureSources = state.MoistureSources; ExchangeLedger.MistSources = state.MistSources;
            ExchangeLedger.OxygenSources = state.OxygenSources;
            ExchangeLedger.TemperatureSinks = state.TemperatureSinks;
            ExchangeLedger.MoistureSinks = state.MoistureSinks; ExchangeLedger.MistSinks = state.MistSinks;
            ExchangeLedger.OxygenSinks = state.OxygenSinks;
            Publish();
            return true;
        }

        public void MergeIntoGlobal(LocalAtmosphereEngine global)
        {
            double coarseMoisture = SumGlobalCore(global.Moisture.Read);
            double coarseMist = SumGlobalCore(global.Mist.Read);
            double coarseOxygen = SumGlobalCore(global.Oxygen.Read);
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int mapIndex = topology.ActiveCells[slot];
                float w = topology.CoreWeight[mapIndex];
                if (w <= 0f) continue;
                global.VelocityX.Read[mapIndex] = Lerp(global.VelocityX.Read[mapIndex], velocityX[slot], w);
                global.VelocityZ.Read[mapIndex] = Lerp(global.VelocityZ.Read[mapIndex], velocityZ[slot], w);
                global.Temperature.Read[mapIndex] = Lerp(global.Temperature.Read[mapIndex], temperature[slot], w);
                global.Moisture.Read[mapIndex] = Math.Max(0f, Lerp(global.Moisture.Read[mapIndex], moisture[slot], w));
                global.Mist.Read[mapIndex] = Math.Max(0f, Lerp(global.Mist.Read[mapIndex], mist[slot], w));
                global.RelativeHumidity.Read[mapIndex] = Clamp01(Lerp(global.RelativeHumidity.Read[mapIndex], humidity[slot], w));
                global.GroundTemperature[mapIndex] = Lerp(global.GroundTemperature[mapIndex], groundTemperature[slot], w);
                global.SetExplosionPressureResidue(mapIndex,
                    Lerp(global.GetExplosionPressureResidue(mapIndex), explosionResidue[slot], w));
                global.Oxygen.Read[mapIndex] = (byte)Math.Max(0, Math.Min(100, (int)Math.Round(Lerp(global.Oxygen.Read[mapIndex], oxygen[slot], w))));
            }
            RefluxScalar(global.Moisture.Read, moisture, coarseMoisture,
                ExchangeLedger.InitialMoisture, ExchangeLedger.MoistureSources, ExchangeLedger.MoistureSinks);
            RefluxScalar(global.Mist.Read, mist, coarseMist,
                ExchangeLedger.InitialMist, ExchangeLedger.MistSources, ExchangeLedger.MistSinks);
            RefluxOxygen(global, coarseOxygen);
        }

        public void RebaseAfterGlobalProjection(LocalAtmosphereEngine global)
        {
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                velocityX[slot] = global.VelocityX.Read[i];
                velocityZ[slot] = global.VelocityZ.Read[i];
                pressure[slot] = global.Pressure.Read[i];
                explosionResidue[slot] = global.GetExplosionPressureResidue(i);
                if (topology.Region[i] != (byte)TemporalPatchRegion.Core)
                {
                    temperature[slot] = global.Temperature.Read[i]; moisture[slot] = global.Moisture.Read[i];
                    mist[slot] = global.Mist.Read[i]; humidity[slot] = global.RelativeHumidity.Read[i];
                    oxygen[slot] = global.Oxygen.Read[i]; groundTemperature[slot] = global.GroundTemperature[i];
                }
            }
            ResetExchangeLedger();
        }

        internal void AcceptAirMoverOutlet(LocalAtmosphereEngine global, int index)
        {
            int slot;
            if (!topology.TryGetSlot(index, out slot)) return;
            temperature[slot] = global.Temperature.Read[index];
            moisture[slot] = global.Moisture.Read[index];
            mist[slot] = global.Mist.Read[index];
            oxygen[slot] = global.Oxygen.Read[index];
            humidity[slot] = global.RelativeHumidity.Read[index];
        }

        public void SetCoarseTargetDivergence(float[] fullMapTarget,
            LocalAtmosphereSettings coarseSettings)
        {
            coarseUnroofedThermalLoss = coarseSettings.UnroofedThermalPressureLoss;
            coarseConfinedThermalGain = coarseSettings.ConfinedThermalPressureGain;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                coarseTargetDivergence[slot] = fullMapTarget != null
                    && (uint)i < (uint)fullMapTarget.Length ? fullMapTarget[i] : 0f;
            }
        }

        public bool CollectWarningBandExpansionSeeds(BitArray destination, float timeStep, float cflLimit)
        {
            bool any = false;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                if (topology.Region[i] != (byte)TemporalPatchRegion.Coupling || topology.CoreWeight[i] > 0.55f) continue;
                float travel = Mathf.Sqrt(velocityX[slot] * velocityX[slot] + velocityZ[slot] * velocityZ[slot]) * timeStep;
                if (travel >= cflLimit) { destination[i] = true; any = true; }
            }
            return any;
        }

        public bool ApplySource(int mapIndex, float temperatureDelta, float moistureDelta,
            float mistDelta, float groundDelta, float velocityXDelta, float velocityZDelta,
            float pressureDelta, float oxygenDelta)
        {
            int slot;
            if (!topology.TryGetSlot(mapIndex, out slot)
                || topology.Region[mapIndex] != (byte)TemporalPatchRegion.Core) return false;
            temperature[slot] += temperatureDelta;
            moisture[slot] = Math.Max(0f, moisture[slot] + moistureDelta);
            mist[slot] = Math.Max(0f, mist[slot] + mistDelta);
            groundTemperature[slot] += groundDelta;
            velocityX[slot] += velocityXDelta; velocityZ[slot] += velocityZDelta;
            pressure[slot] += pressureDelta;
            oxygen[slot] = Math.Max(0f, Math.Min(100f, oxygen[slot] + oxygenDelta));
            ExchangeLedger.TemperatureSources += temperatureDelta;
            ExchangeLedger.MoistureSources += moistureDelta;
            ExchangeLedger.MistSources += mistDelta;
            ExchangeLedger.OxygenSources += oxygenDelta;
            return true;
        }

        public void RouteExplosionResidue(float[] deltas, float maxPositiveKPa,
            float maxNegativeKPa)
        {
            if (deltas == null) return;
            float maxPositive = 0f, minNegative = 0f;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                if (topology.Region[i] != (byte)TemporalPatchRegion.Core
                    || (uint)i >= (uint)deltas.Length || deltas[i] == 0f) continue;
                explosionResidue[slot] += deltas[i];
                deltas[i] = 0f;
            }
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                maxPositive = Mathf.Max(maxPositive, explosionResidue[slot]);
                minNegative = Mathf.Min(minNegative, explosionResidue[slot]);
            }
            float scale = 1f;
            float positiveCap = Mathf.Max(0.01f, maxPositiveKPa);
            float negativeCap = Mathf.Clamp(maxNegativeKPa, 0.01f, 99f);
            if (maxPositive > positiveCap) scale = positiveCap / maxPositive;
            if (minNegative < -negativeCap) scale = Mathf.Min(scale, negativeCap / -minNegative);
            if (scale >= 1f) return;
            for (int slot = 0; slot < explosionResidue.Length; slot++) explosionResidue[slot] *= scale;
        }

        public void ApplyTargetWind(int mapIndex, Vector2 target, float blendPerTick, int elapsedTicks,
            float maxWindSpeed)
        {
            int slot;
            if (elapsedTicks <= 0 || blendPerTick <= 0f || !topology.TryGetSlot(mapIndex, out slot)
                || topology.Region[mapIndex] != (byte)TemporalPatchRegion.Core) return;
            target = Vector2.ClampMagnitude(target, Math.Max(0f, maxWindSpeed));
            float blend = 1f - Mathf.Pow(1f - Clamp01(blendPerTick), elapsedTicks);
            velocityX[slot] = Lerp(velocityX[slot], target.x, blend);
            velocityZ[slot] = Lerp(velocityZ[slot], target.y, blend);
        }

        private void Allocate(int length)
        {
            velocityX = new float[length]; velocityZ = new float[length]; pressure = new float[length];
            temperature = new float[length]; moisture = new float[length]; mist = new float[length]; humidity = new float[length];
            oxygen = new float[length]; groundTemperature = new float[length]; scratchA = new float[length]; scratchB = new float[length];
            explosionResidue = new float[length];
            divergence = new float[length]; targetDivergence = new float[length];
            coarseTargetDivergence = new float[length];
        }

        private void CopyFromGlobal(LocalAtmosphereEngine global)
        {
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++) CopyCellFromGlobal(global, topology.ActiveCells[slot], slot);
        }

        private void CopyCellFromGlobal(LocalAtmosphereEngine global, int mapIndex, int slot)
        {
            velocityX[slot] = global.VelocityX.Read[mapIndex]; velocityZ[slot] = global.VelocityZ.Read[mapIndex];
            pressure[slot] = global.Pressure.Read[mapIndex]; temperature[slot] = global.Temperature.Read[mapIndex];
            moisture[slot] = global.Moisture.Read[mapIndex]; mist[slot] = global.Mist.Read[mapIndex];
            humidity[slot] = global.RelativeHumidity.Read[mapIndex]; oxygen[slot] = global.Oxygen.Read[mapIndex];
            groundTemperature[slot] = global.GroundTemperature[mapIndex];
            explosionResidue[slot] = global.GetExplosionPressureResidue(mapIndex);
        }

        private void ApplyGroundEnergy(LocalAtmosphereSettings s, LocalAtmosphereEngine global, float sunPower)
        {
            if (s.EnableGroundHeating <= 0f || s.TimeStep <= 0f) return;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                if (topology.Region[i] == (byte)TemporalPatchRegion.Halo) continue;
                bool roofed = global.RoofMask[i] > 0.5f;
                AtmosphereGroundEnergyKernel.Result energy = AtmosphereGroundEnergyKernel.Advance(
                    groundTemperature[slot], temperature[slot], roofed,
                    global.GroundAlbedo[i], global.GroundThermalRate[i],
                    global.GroundMinTemp[i], global.GroundMaxTemp[i], global.RoofAlbedo[i],
                    global.RoofThermalRate[i], global.CanopyShade[i],
                    global.TranspirationRate[i], s, sunPower);
                groundTemperature[slot] = energy.GroundTemperature;
                float delta = energy.AirTemperatureDelta;
                float outdoorRelax = s.OutdoorTemperatureRelaxation * (s.EnableGroundHeating > 0f ? 0.5f : 1f);
                if (!roofed)
                {
                    delta += (s.AmbientTemperatureCelsius - temperature[slot]) * outdoorRelax;
                    float outdoorVapor = global.RelativeHumidityToAbsoluteVapor(s.AmbientTemperatureCelsius,
                        s.AmbientRelativeHumidity, s);
                    float humidityDelta = (outdoorVapor - moisture[slot]) * s.OutdoorHumidityRelaxation;
                    moisture[slot] += humidityDelta;
                    ExchangeLedger.MoistureSources += humidityDelta;
                }
                temperature[slot] += delta;
                moisture[slot] += energy.MoistureDelta;
                ExchangeLedger.TemperatureSources += delta;
                ExchangeLedger.MoistureSources += energy.MoistureDelta;
            }
        }

        private void BuildThermalTargetDivergence(LocalAtmosphereSettings s, LocalAtmosphereEngine global)
        {
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                bool roofed = global.RoofMask[i] > 0.5f;
                float denominator = roofed ? coarseConfinedThermalGain : coarseUnroofedThermalLoss;
                float numerator = roofed ? s.ConfinedThermalPressureGain : s.UnroofedThermalPressureLoss;
                targetDivergence[slot] = denominator > 0.000001f
                    ? coarseTargetDivergence[slot] * numerator / denominator : 0f;
            }
        }

        private void DiffusePair(float[] x, float[] z, float amount, float[] boundaryX, float[] boundaryZ)
        {
            if (amount <= 0f) return;
            amount = Math.Min(0.24f, amount);
            DiffuseOne(x, scratchA, amount, boundaryX); Swap(ref x, ref scratchA); velocityX = x;
            DiffuseOne(z, scratchB, amount, boundaryZ); Swap(ref z, ref scratchB); velocityZ = z;
        }

        private void DiffuseScalar(float[] field, float amount, int iterations, float[] boundary)
        {
            amount = Math.Min(0.24f, Math.Max(0f, amount));
            for (int n = 0; n < iterations && amount > 0f; n++)
            {
                DiffuseOne(field, scratchA, amount, boundary);
                Array.Copy(scratchA, field, field.Length);
            }
        }

        private void DiffuseOne(float[] source, float[] target, float amount, float[] boundary)
        {
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                float sum = 0f, weight = 0f;
                VisitOpenNeighbors(i, delegate(int j, float face) { sum += ValueAt(source, boundary, j) * face; weight += face; });
                target[slot] = weight > 0f ? source[slot] + (sum / weight - source[slot]) * amount : source[slot];
            }
        }

        private void AdvectPair(float[] x, float[] z, float dt, float[] boundaryX, float[] boundaryZ,
            float ambientEast, float ambientNorth, float ambientNudge, float[] roofMask)
        {
            ambientNudge = Mathf.Clamp01(ambientNudge);
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; int ix = i % topology.Width, iz = i / topology.Width;
                float px = ix - x[slot] * dt, pz = iz - z[slot] * dt;
                scratchA[slot] = Sample(x, boundaryX, px, pz, x[slot]);
                scratchB[slot] = Sample(z, boundaryZ, px, pz, z[slot]);
                if (roofMask != null && roofMask[i] > 0.5f) continue;
                scratchA[slot] += (ambientEast - scratchA[slot]) * ambientNudge;
                scratchB[slot] += (ambientNorth - scratchB[slot]) * ambientNudge;
            }
            Swap(ref velocityX, ref scratchA); Swap(ref velocityZ, ref scratchB);
        }

        private void AdvectScalar(float[] field, float dt, float[] boundary, float[] obstacleMask)
        {
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; int x = i % topology.Width, z = i / topology.Width;
                scratchA[slot] = SampleOpenAir(field, boundary,
                    x - velocityX[slot] * dt, z - velocityZ[slot] * dt,
                    field[slot], obstacleMask);
            }
            Array.Copy(scratchA, field, field.Length);
        }

        private void Project(LocalAtmosphereSettings s, LocalAtmosphereEngine global)
        {
            Array.Clear(pressure, 0, pressure.Length);
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; float right = 0f, left = 0f, up = 0f, down = 0f;
                int x = i % topology.Width, z = i / topology.Width;
                if (x + 1 < topology.Width) right = ValueAt(velocityX, global.VelocityX.Snapshot, i + 1) * global.FaceOpenX[i];
                if (x > 0) left = ValueAt(velocityX, global.VelocityX.Snapshot, i - 1) * global.FaceOpenX[i - 1];
                if (z + 1 < topology.Height) up = ValueAt(velocityZ, global.VelocityZ.Snapshot, i + topology.Width) * global.FaceOpenZ[i];
                if (z > 0) down = ValueAt(velocityZ, global.VelocityZ.Snapshot, i - topology.Width) * global.FaceOpenZ[i - topology.Width];
                divergence[slot] = -0.5f * (right - left + up - down) + targetDivergence[slot];
            }
            for (int iteration = 0; iteration < s.PressureIterations; iteration++)
            {
                for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
                {
                    int i = topology.ActiveCells[slot]; float sum = 0f, weight = 0f;
                    VisitOpenNeighbors(i, delegate(int j, float face) { sum += ValueAt(pressure, null, j) * face; weight += face; });
                    scratchA[slot] = weight > 0f ? (divergence[slot] + sum) / weight : 0f;
                }
                Swap(ref pressure, ref scratchA);
            }
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; int x = i % topology.Width, z = i / topology.Width;
                float gx = 0f, gz = 0f, wx = 0f, wz = 0f, center = pressure[slot];
                if (x > 0) { float f = global.FaceOpenX[i - 1]; gx += (center - ValueAt(pressure, null, i - 1)) * f; wx += f; }
                if (x + 1 < topology.Width) { float f = global.FaceOpenX[i]; gx += (ValueAt(pressure, null, i + 1) - center) * f; wx += f; }
                if (z > 0) { float f = global.FaceOpenZ[i - topology.Width]; gz += (center - ValueAt(pressure, null, i - topology.Width)) * f; wz += f; }
                if (z + 1 < topology.Height) { float f = global.FaceOpenZ[i]; gz += (ValueAt(pressure, null, i + topology.Width) - center) * f; wz += f; }
                scratchA[slot] = velocityX[slot] - s.PressureAccelerationScale * (wx > 0f ? gx / wx : 0f);
                scratchB[slot] = velocityZ[slot] - s.PressureAccelerationScale * (wz > 0f ? gz / wz : 0f);
            }
            Swap(ref velocityX, ref scratchA); Swap(ref velocityZ, ref scratchB);
        }

        private void DampAndCouple(LocalAtmosphereSettings s, LocalAtmosphereEngine global)
        {
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; float retained = Math.Max(0f, 1f - s.VelocityDamping * Math.Max(0f, global.DampingMask[i]));
                velocityX[slot] *= retained; velocityZ[slot] *= retained;
                float boundaryWeight = 1f - topology.CoreWeight[i];
                if (boundaryWeight > 0f)
                {
                    float nudge = boundaryWeight * s.BoundaryVelocityRelaxation;
                    velocityX[slot] = Lerp(velocityX[slot], global.VelocityX.Snapshot[i], nudge);
                    velocityZ[slot] = Lerp(velocityZ[slot], global.VelocityZ.Snapshot[i], nudge);
                    float scalarNudge = boundaryWeight * s.PatchScalarBoundaryRelaxation;
                    temperature[slot] = Lerp(temperature[slot], global.Temperature.Snapshot[i], scalarNudge);
                    moisture[slot] = Lerp(moisture[slot], global.Moisture.Snapshot[i], scalarNudge);
                    mist[slot] = Lerp(mist[slot], global.Mist.Snapshot[i], scalarNudge);
                    oxygen[slot] = Lerp(oxygen[slot], global.Oxygen.Snapshot[i], scalarNudge);
                }
                float speed = Mathf.Sqrt(velocityX[slot] * velocityX[slot] + velocityZ[slot] * velocityZ[slot]);
                if (s.MaxWindSpeed > 0f && speed > s.MaxWindSpeed) { float scale = s.MaxWindSpeed / speed; velocityX[slot] *= scale; velocityZ[slot] *= scale; }
            }
        }

        private void UpdateThermodynamics(LocalAtmosphereSettings s, LocalAtmosphereEngine global)
        {
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                AtmosphereThermodynamicKernel.Result result = AtmosphereThermodynamicKernel.Advance(
                    temperature[slot], moisture[slot], mist[slot], velocityX[slot], velocityZ[slot],
                    pressure[slot], global.WaterMask[i], global.RoofMask[i] <= 0.5f, s);
                ExchangeLedger.MoistureSources += result.WaterEvaporated + result.MistEvaporated;
                ExchangeLedger.MistSinks += result.MistEvaporated + result.MistRemoved;
                ExchangeLedger.MoistureSinks += result.Condensed;
                ExchangeLedger.MistSources += result.Condensed;
                temperature[slot] = result.Temperature;
                moisture[slot] = result.Vapor;
                mist[slot] = result.Mist;
                humidity[slot] = result.RelativeHumidity;
                if (global.RoofMask[i] <= 0.5f && s.OutdoorOxygenRelaxation > 0f)
                {
                    float beforeOxygen = oxygen[slot];
                    oxygen[slot] = Lerp(oxygen[slot], s.OxygenPercent, s.OutdoorOxygenRelaxation);
                    ExchangeLedger.OxygenSources += oxygen[slot] - beforeOxygen;
                }
                oxygen[slot] = Math.Max(0f, Math.Min(100f, oxygen[slot]));
            }
        }

        private void ApplyPressureBaseline(LocalAtmosphereSettings s, LocalAtmosphereEngine global)
        {
            float ambientK = Math.Max(1f, s.AmbientTemperatureCelsius + 273.15f);
            float scale = AtmosphereColorUtility.CurrentSolverPressureToPascals();
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                float roomOffset = (global.SealedPressurePa != null ? global.SealedPressurePa[i] : 0f)
                    + (global.PressureOddityPa != null ? global.PressureOddityPa[i] : 0f);
                float ambientPa = global.AmbientSurfacePressurePa;
                float total = ambientPa + pressure[slot] * scale + roomOffset;
                if (global.RoofMask[i] > 0.5f) total = ambientPa * (Math.Max(1f, temperature[slot] + 273.15f) / ambientK) + pressure[slot] * scale + roomOffset;
                pressure[slot] = (Math.Max(0f, total) - AtmosphereColorUtility.StandardPressurePascals) / scale;
            }
        }

        private void AdvanceExplosionResidue(LocalAtmosphereSettings s, LocalAtmosphereEngine global)
        {
            float rate = Mathf.Clamp(s.ExplosionPressureResidueDiffusion, 0f, 0.24f);
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; float center = explosionResidue[slot], flux = 0f;
                VisitOpenNeighbors(i, delegate(int neighbor, float face)
                { flux += (ResidueAt(neighbor, global) - center) * face; });
                float value = center + rate * flux;

                if (global.RoofMask[i] <= 0.5f)
                    value *= (1f - Mathf.Clamp01(s.ExplosionPressureResidueDamping)) * (1f - Mathf.Clamp01(s.ExplosionUnroofedResidueDecay));
                scratchA[slot] = Mathf.Abs(value) < 0.001f ? 0f : value;
            }
            Array.Copy(scratchA, explosionResidue, explosionResidue.Length);
        }

        private void ApplyExplosionResidue(LocalAtmosphereSettings s, LocalAtmosphereEngine global)
        {
            float response = Mathf.Max(0f, s.ExplosionPressureResidueWindResponse);
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot]; float center = explosionResidue[slot];
                pressure[slot] += center;
                if (response <= 0f) continue;
                int x = i % topology.Width, z = i / topology.Width; float gx = 0f, gz = 0f;
                if (x > 0 && topology.FaceOpenX[i - 1] > 0f)
                    gx += 0.5f * (center - ResidueAt(i - 1, global)) * topology.FaceOpenX[i - 1];
                if (x + 1 < topology.Width && topology.FaceOpenX[i] > 0f)
                    gx += 0.5f * (ResidueAt(i + 1, global) - center) * topology.FaceOpenX[i];
                if (z > 0 && topology.FaceOpenZ[i - topology.Width] > 0f)
                    gz += 0.5f * (center - ResidueAt(i - topology.Width, global)) * topology.FaceOpenZ[i - topology.Width];
                if (z + 1 < topology.Height && topology.FaceOpenZ[i] > 0f)
                    gz += 0.5f * (ResidueAt(i + topology.Width, global) - center) * topology.FaceOpenZ[i];
                velocityX[slot] -= response * gx; velocityZ[slot] -= response * gz;
            }
        }

        private float ResidueAt(int mapIndex, LocalAtmosphereEngine global)
        {
            int slot; return topology.TryGetSlot(mapIndex, out slot)
                ? explosionResidue[slot] : global.GetExplosionPressureResidue(mapIndex);
        }

        private void ApplyCoriolis(float f, float dt)
        {
            if (f == 0f || dt <= 0f) return; float a = f * dt, c = Mathf.Cos(a), s = Mathf.Sin(a);
            for (int i = 0; i < velocityX.Length; i++) { float x = velocityX[i], z = velocityZ[i]; velocityX[i] = c * x + s * z; velocityZ[i] = -s * x + c * z; }
        }

        private float Sample(float[] local, float[] boundary, float x, float z, float fallback)
        {
            x = Math.Max(0f, Math.Min(topology.Width - 1.001f, x)); z = Math.Max(0f, Math.Min(topology.Height - 1.001f, z));
            int x0 = (int)Math.Floor(x), z0 = (int)Math.Floor(z), x1 = Math.Min(topology.Width - 1, x0 + 1), z1 = Math.Min(topology.Height - 1, z0 + 1);
            float tx = x - x0, tz = z - z0;
            float a = Lerp(ValueAt(local, boundary, z0 * topology.Width + x0, fallback), ValueAt(local, boundary, z0 * topology.Width + x1, fallback), tx);
            float b = Lerp(ValueAt(local, boundary, z1 * topology.Width + x0, fallback), ValueAt(local, boundary, z1 * topology.Width + x1, fallback), tx);
            return Lerp(a, b, tz);
        }

        private float SampleOpenAir(float[] local, float[] boundary, float x, float z,
            float fallback, float[] obstacleMask)
        {
            x = Math.Max(0f, Math.Min(topology.Width - 1.001f, x));
            z = Math.Max(0f, Math.Min(topology.Height - 1.001f, z));
            int x0 = (int)Math.Floor(x), z0 = (int)Math.Floor(z);
            int x1 = Math.Min(topology.Width - 1, x0 + 1), z1 = Math.Min(topology.Height - 1, z0 + 1);
            float tx = x - x0, tz = z - z0;
            int i00 = z0 * topology.Width + x0, i01 = z1 * topology.Width + x0;
            int i10 = z0 * topology.Width + x1, i11 = z1 * topology.Width + x1;
            float w00 = (1f - tx) * (1f - tz) * MaskAt(obstacleMask, i00);
            float w01 = (1f - tx) * tz * MaskAt(obstacleMask, i01);
            float w10 = tx * (1f - tz) * MaskAt(obstacleMask, i10);
            float w11 = tx * tz * MaskAt(obstacleMask, i11);
            float total = w00 + w01 + w10 + w11;
            if (total <= 0.0001f) return fallback;
            return (ValueAt(local, boundary, i00, fallback) * w00
                + ValueAt(local, boundary, i01, fallback) * w01
                + ValueAt(local, boundary, i10, fallback) * w10
                + ValueAt(local, boundary, i11, fallback) * w11) / total;
        }

        private static float MaskAt(float[] mask, int index)
        {
            return mask != null && (uint)index < (uint)mask.Length ? mask[index] : 1f;
        }

        private float ValueAt(float[] local, float[] boundary, int mapIndex, float fallback = 0f)
        {
            int slot; if (topology.TryGetSlot(mapIndex, out slot)) return local[slot];
            return boundary != null && (uint)mapIndex < (uint)boundary.Length ? boundary[mapIndex] : fallback;
        }

        private void VisitOpenNeighbors(int i, Action<int, float> visitor)
        {
            int x = i % topology.Width, z = i / topology.Width;
            if (x > 0 && Face(topology.FaceOpenX, i - 1) > 0f) visitor(i - 1, Face(topology.FaceOpenX, i - 1));
            if (x + 1 < topology.Width && Face(topology.FaceOpenX, i) > 0f) visitor(i + 1, Face(topology.FaceOpenX, i));
            if (z > 0 && Face(topology.FaceOpenZ, i - topology.Width) > 0f) visitor(i - topology.Width, Face(topology.FaceOpenZ, i - topology.Width));
            if (z + 1 < topology.Height && Face(topology.FaceOpenZ, i) > 0f) visitor(i + topology.Width, Face(topology.FaceOpenZ, i));
        }

        private static float Face(float[] faces, int index)
        { return faces != null && (uint)index < (uint)faces.Length ? faces[index] : 1f; }

        private void ResetExchangeLedger()
        {
            ExchangeLedger.Clear();
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            {
                int i = topology.ActiveCells[slot];
                if (topology.Region[i] != (byte)TemporalPatchRegion.Core) continue;
                ExchangeLedger.InitialTemperature += temperature[slot]; ExchangeLedger.InitialMoisture += moisture[slot];
                ExchangeLedger.InitialMist += mist[slot]; ExchangeLedger.InitialOxygen += oxygen[slot];
            }
        }

        private double SumGlobalCore(float[] field)
        {
            double total = 0d;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            { int i = topology.ActiveCells[slot]; if (topology.Region[i] == (byte)TemporalPatchRegion.Core) total += field[i]; }
            return total;
        }

        private double SumGlobalCore(byte[] field)
        {
            double total = 0d;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            { int i = topology.ActiveCells[slot]; if (topology.Region[i] == (byte)TemporalPatchRegion.Core) total += field[i]; }
            return total;
        }

        private double SumLocalCore(float[] field)
        {
            double total = 0d;
            for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
            { int i = topology.ActiveCells[slot]; if (topology.Region[i] == (byte)TemporalPatchRegion.Core) total += field[slot]; }
            return total;
        }

        private void RefluxScalar(float[] globalField, float[] localField, double coarseFinal,
            double initial, double sources, double sinks)
        {
            double fineFlux = SumLocalCore(localField) - initial - sources + sinks;
            double coarseFlux = coarseFinal - initial;
            double remaining = coarseFlux - fineFlux;
            for (int pass = 0; pass < 3 && Math.Abs(remaining) > 1e-6; pass++)
            {
                int eligible = 0;
                for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
                { int i = topology.ActiveCells[slot]; if (topology.Region[i] == (byte)TemporalPatchRegion.Coupling && (remaining > 0d || globalField[i] > 0f)) eligible++; }
                if (eligible == 0) break;
                float share = (float)(remaining / eligible); double applied = 0d;
                for (int slot = 0; slot < topology.ActiveCells.Length; slot++)
                {
                    int i = topology.ActiveCells[slot];
                    if (topology.Region[i] != (byte)TemporalPatchRegion.Coupling || (remaining < 0d && globalField[i] <= 0f)) continue;
                    float before = globalField[i]; globalField[i] = Math.Max(0f, before + share); applied += globalField[i] - before;
                }
                remaining -= applied;
            }
        }

        private void RefluxOxygen(LocalAtmosphereEngine global, double coarseFinal)
        {
            double fineFlux = SumLocalCore(oxygen) - ExchangeLedger.InitialOxygen
                - ExchangeLedger.OxygenSources + ExchangeLedger.OxygenSinks;
            int remaining = (int)Math.Round((coarseFinal - ExchangeLedger.InitialOxygen) - fineFlux);
            if (remaining == 0) return;
            int direction = remaining > 0 ? 1 : -1; remaining = Math.Abs(remaining);
            for (int pass = 0; pass < 100 && remaining > 0; pass++)
            {
                bool applied = false;
                for (int slot = 0; slot < topology.ActiveCells.Length && remaining > 0; slot++)
                {
                    int i = topology.ActiveCells[slot];
                    if (topology.Region[i] != (byte)TemporalPatchRegion.Coupling) continue;
                    int next = global.Oxygen.Read[i] + direction;
                    if (next < 0 || next > 100) continue;
                    global.Oxygen.Read[i] = (byte)next; remaining--; applied = true;
                }
                if (!applied) break;
            }
        }

        private static float[] Clone(float[] source) { float[] result = new float[source.Length]; Array.Copy(source, result, source.Length); return result; }
        private static List<float> ListOf(float[] source) { return new List<float>(source); }
        private static bool Copy(List<float> source, float[] target, int count)
        { if (source == null || source.Count != count) return false; source.CopyTo(target); return true; }
        private static float Clamp01(float v) { return Math.Max(0f, Math.Min(1f, v)); }
        private static float Lerp(float a, float b, float t) { return a + (b - a) * Math.Max(0f, Math.Min(1f, t)); }
        private static void Swap(ref float[] a, ref float[] b) { float[] t = a; a = b; b = t; }
    }
}
