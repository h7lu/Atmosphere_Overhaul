using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public struct AtmosphereSourceRates
    {
        public float TemperaturePerTick;
        public float GroundTemperaturePerTick;
        public float MoisturePerTick;
        public float MistPerTick;
        public Vector2 WindPerTick;
        public float PressurePerTick;
        public float OxygenPercentPerTick;

                public bool MaintainTargetWind;
        public Vector2 TargetWind;
        public float TargetWindBlendPerTick;
    }

        public struct AtmosphereDeltas
    {
        public float Temperature;
        public float GroundTemperature;
        public float Moisture;
        public float Mist;
        public Vector2 Wind;
        public float Pressure;
        public float OxygenPercent;
    }

        public struct AtmosphereSourceHandle
    {
        public readonly int MapId;
        public readonly int SourceId;
        public AtmosphereSourceHandle(int mapId, int sourceId) { MapId = mapId; SourceId = sourceId; }
        public bool IsValid { get { return SourceId != 0; } }
        public static readonly AtmosphereSourceHandle Invalid = new AtmosphereSourceHandle(0, 0);
    }

        public static partial class AtmosphereInterface
    {

        private static AtmosphereMapComponent Component(Map map)
        {
            AtmosphereMapComponent component = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            if (component != null) component.EnsureInterfaceReady();
            return component;
        }

        private static bool ResolveIndex(AtmosphereMapComponent c, IntVec3 cell, out int index)
        {
            index = 0;
            if (c == null || c.EngineWidth <= 0) return false;
            if (!cell.InBounds(c.map)) return false;
            index = cell.z * c.EngineWidth + cell.x;
            return (uint)index < (uint)c.EngineSize;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector2 value)
        {
            return IsFinite(value.x) && IsFinite(value.y);
        }

        private static bool AreFinite(AtmosphereSourceRates rates)
        {
            return IsFinite(rates.TemperaturePerTick)
                && IsFinite(rates.GroundTemperaturePerTick)
                && IsFinite(rates.MoisturePerTick)
                && IsFinite(rates.MistPerTick)
                && IsFinite(rates.WindPerTick)
                && IsFinite(rates.PressurePerTick)
                && IsFinite(rates.OxygenPercentPerTick)
                && IsFinite(rates.TargetWind)
                && IsFinite(rates.TargetWindBlendPerTick)
                && rates.TargetWindBlendPerTick >= 0f
                && rates.TargetWindBlendPerTick <= 1f;
        }

        private static bool AreFinite(AtmosphereDeltas deltas)
        {
            return IsFinite(deltas.Temperature) && IsFinite(deltas.GroundTemperature)
                && IsFinite(deltas.Moisture) && IsFinite(deltas.Mist)
                && IsFinite(deltas.Wind) && IsFinite(deltas.Pressure)
                && IsFinite(deltas.OxygenPercent);
        }

                public static bool TryGetTemperature(Map map, IntVec3 cell, out float celsius)
        {
            AtmosphereMapComponent c = Component(map);
            LocalAtmosphereSample s;
            if (c != null && c.TryGetSample(cell, out s)) { celsius = s.Temperature; return true; }
            celsius = 0f; return false;
        }

                public static bool TryGetGroundTemperature(Map map, IntVec3 cell, out float celsius)
        {
            AtmosphereMapComponent c = Component(map);
            if (c != null && c.TryGetGroundTemperature(cell, out celsius)) return true;
            celsius = 0f; return false;
        }

                public static bool TryGetRelativeHumidity(Map map, IntVec3 cell, out float rh01)
        {
            AtmosphereMapComponent c = Component(map);
            LocalAtmosphereSample s;
            if (c != null && c.TryGetSample(cell, out s)) { rh01 = Mathf.Clamp01(s.Moisture); return true; }
            rh01 = 0f; return false;
        }

                public static bool TryGetAbsoluteVapor(Map map, IntVec3 cell, out float vapor)
        {
            AtmosphereMapComponent c = Component(map);
            if (c != null && c.TryGetMoistureAbsolute(cell, out vapor)) return true;
            vapor = 0f; return false;
        }

                public static bool TryGetPressurePascals(Map map, IntVec3 cell, out float pascals)
        {
            AtmosphereMapComponent c = Component(map);
            if (c != null && c.TryGetStaticPressurePascals(cell, out pascals)) return true;
            pascals = 0f; return false;
        }

                public static bool TryGetWind(Map map, IntVec3 cell, out Vector2 wind)
        {
            AtmosphereMapComponent c = Component(map);
            LocalAtmosphereSample s;
            if (c != null && c.TryGetSample(cell, out s)) { wind = new Vector2(s.VelocityX, s.VelocityZ); return true; }
            wind = Vector2.zero; return false;
        }

                public static bool TryGetMist(Map map, IntVec3 cell, out float mist)
        {
            AtmosphereMapComponent c = Component(map);
            if (c != null && c.TryGetMist(cell, out mist)) return true;
            mist = 0f; return false;
        }

                public static bool AddGas(Map map, AtmosphereOverhaul.Gases.AtmosphereGasDef def, IntVec3 cell, float amount)
        {
            AtmosphereMapComponent c = Component(map);
            if (c == null || c.GasManager == null || def == null) return false;
            c.GasManager.AddDensity(def, cell, amount);
            return true;
        }

                public static bool TryGetGas(Map map, AtmosphereOverhaul.Gases.AtmosphereGasDef def, IntVec3 cell, out float density)
        {
            AtmosphereMapComponent c = Component(map);
            if (c != null && c.GasManager != null && c.GasManager.TryGetDensity(def, cell, out density)) return true;
            density = 0f; return false;
        }

                public static void ForEachGasCell(Map map, AtmosphereOverhaul.Gases.AtmosphereGasDef def, System.Action<IntVec3, float> action)
        {
            AtmosphereMapComponent c = Component(map);
            if (c != null && c.GasManager != null) c.GasManager.ForEachCellAboveThreshold(def, action);
        }

                public static bool TryGetOxygenPercent(Map map, IntVec3 cell, out byte percent)
        {
            AtmosphereMapComponent c = Component(map);
            LocalAtmosphereSample s;
            if (c != null && c.TryGetSample(cell, out s))
            {
                percent = s.OxygenPercent;
                return true;
            }
            percent = 0;
            return false;
        }

                public static bool AddVolumeSource(Map map, IntVec3 cell, float cellVolumes, float oxygenPercent, float temperatureOffsetCelsius)
        {
            if (!IsFinite(cellVolumes) || cellVolumes == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
#if RW17
            if (cellVolumes > 0f) c.RequireStableReleaseTemperature();
#endif
            c.SubmitPointVolume(index, cellVolumes);

            if (cellVolumes > 0f)
                c.MixReleasedGas(index, cellVolumes, IsFinite(oxygenPercent) ? oxygenPercent : 21f,
                    IsFinite(temperatureOffsetCelsius) ? temperatureOffsetCelsius : 0f);
            return true;
        }

                public static bool AddVolumeSourceAtTemperature(Map map, IntVec3 cell, float cellVolumes, float oxygenPercent, float gasCelsius)
        {
            if (!IsFinite(cellVolumes) || cellVolumes == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
            c.SubmitVolumeAtTemperature(index, cellVolumes, IsFinite(oxygenPercent) ? oxygenPercent : 21f,
                IsFinite(gasCelsius) ? gasCelsius : 20f);
            return true;
        }

        public static bool AddTemperatureDelta(Map map, IntVec3 cell, float deltaCelsius)
        {
            if (!IsFinite(deltaCelsius) || deltaCelsius == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
#if RW17
            if (!c.CanAcceptRecoveryOffer(index)) return false;
#endif
            c.EnqueueTemperatureExternalDelta(index, deltaCelsius);
            return true;
        }

                public static bool AddGroundTemperatureDelta(Map map, IntVec3 cell, float deltaCelsius)
        {
            if (!IsFinite(deltaCelsius) || deltaCelsius == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
            c.EnqueueGroundTemperatureExternalDelta(index, deltaCelsius);
            return true;
        }

                public static bool AddMoistureDelta(Map map, IntVec3 cell, float deltaVapor)
        {
            if (!IsFinite(deltaVapor) || deltaVapor == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
#if RW17
            if (!c.CanAcceptRecoveryOffer(index)) return false;
#endif
            c.EnqueueMoistureExternalDelta(index, deltaVapor);
            return true;
        }

                public static bool AddMistDelta(Map map, IntVec3 cell, float deltaMist)
        {
            if (!IsFinite(deltaMist) || deltaMist == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
#if RW17
            if (!c.CanAcceptRecoveryOffer(index)) return false;
#endif
            c.EnqueueMistExternalDelta(index, deltaMist);
            return true;
        }

                public static bool AddWindImpulse(Map map, IntVec3 cell, Vector2 deltaWind)
        {
            if (!IsFinite(deltaWind) || deltaWind == Vector2.zero) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
#if RW17
            // Recovery cuts carry queued velocity; gate it like other impulses.
            if (!c.CanAcceptRecoveryOffer(index)) return false;
#endif
            c.EnqueueVelocityExternalDelta(index, deltaWind.x, deltaWind.y);
            return true;
        }

                public static bool AddPressureDelta(Map map, IntVec3 cell, float deltaSolverUnits)
        {
            if (!IsFinite(deltaSolverUnits) || deltaSolverUnits == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
            c.EnqueuePressureExternalDelta(index, deltaSolverUnits);
            return true;
        }

                public static AtmosphereSourceHandle RegisterContinuousSource(Map map, Thing owner, string sourceKey,
            IntVec3 cell, AtmosphereSourceRates ratesPerGameTick)
        {
            if (owner == null || owner.Destroyed || owner.Map != map || string.IsNullOrEmpty(sourceKey)
                || !AreFinite(ratesPerGameTick))
                return AtmosphereSourceHandle.Invalid;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return AtmosphereSourceHandle.Invalid;
            int id = c.RegisterContinuousSource(owner, sourceKey, index, ratesPerGameTick);
            if (id == 0) return AtmosphereSourceHandle.Invalid;
            return new AtmosphereSourceHandle(map.uniqueID, id);
        }

                public static bool UpdateContinuousSource(Map map, Thing owner, AtmosphereSourceHandle handle, AtmosphereSourceRates ratesPerGameTick)
        {
            if (!handle.IsValid || map == null || owner == null || map.uniqueID != handle.MapId
                || owner.Destroyed || owner.Map != map || !AreFinite(ratesPerGameTick)) return false;
            AtmosphereMapComponent c = Component(map);
            return c != null && c.UpdateContinuousSource(owner, handle.SourceId, null, ratesPerGameTick);
        }

                public static bool UpdateContinuousSource(Map map, Thing owner, AtmosphereSourceHandle handle,
            IntVec3 cell, AtmosphereSourceRates ratesPerGameTick)
        {
            if (!handle.IsValid || map == null || owner == null || map.uniqueID != handle.MapId
                || owner.Destroyed || owner.Map != map || !cell.InBounds(map)
                || !AreFinite(ratesPerGameTick)) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
            return c.UpdateContinuousSource(owner, handle.SourceId, index, ratesPerGameTick);
        }

                public static bool UnregisterContinuousSource(Map map, Thing owner, AtmosphereSourceHandle handle)
        {
            if (!handle.IsValid || map == null || owner == null || map.uniqueID != handle.MapId) return false;
            AtmosphereMapComponent c = Component(map);
            return c != null && c.UnregisterContinuousSource(owner, handle.SourceId);
        }

                public static int UnregisterContinuousSources(Map map, Thing owner)
        {
            AtmosphereMapComponent c = Component(map);
            return c != null && owner != null ? c.UnregisterContinuousSources(owner) : 0;
        }

                public static bool TryGetContinuousSourceHandle(Map map, Thing owner, string sourceKey,
            out AtmosphereSourceHandle handle)
        {
            handle = AtmosphereSourceHandle.Invalid;
            AtmosphereMapComponent c = Component(map);
            int id;
            if (c == null || owner == null || string.IsNullOrEmpty(sourceKey)
                || !c.TryGetContinuousSourceId(owner, sourceKey, out id)) return false;
            handle = new AtmosphereSourceHandle(map.uniqueID, id);
            return true;
        }

                public static bool AddOxygenPercentDelta(Map map, IntVec3 cell, float deltaPercent)
        {
            if (!IsFinite(deltaPercent) || deltaPercent == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
#if RW17
            if (!c.CanAcceptRecoveryOffer(index)) return false;
#endif
            c.EnqueueOxygenExternalDelta(index, deltaPercent);
            return true;
        }

                public static bool SetAmbientWind(Map map, Vector2 wind)
        {
            if (!IsFinite(wind)) return false;
            AtmosphereMapComponent c = Component(map);
            if (c == null) return false;
            c.SetAmbientWind(wind);
            return true;
        }

        public static bool TryGetAmbientWind(Map map, out Vector2 wind)
        {
            AtmosphereMapComponent c = Component(map);
            if (c == null) { wind = Vector2.zero; return false; }
            wind = c.EffectiveAmbientWind;
            return true;
        }

                public static bool AddDeltas(Map map, IntVec3 cell, AtmosphereDeltas deltas)
        {
            if (!AreFinite(deltas)) return false;
            AtmosphereMapComponent c = Component(map);
            int index;
            if (!ResolveIndex(c, cell, out index)) return false;
#if RW17
            if (!c.CanAcceptRecoveryOffer(index)) return false;
#endif
            c.EnqueueExternalDeltas(index, deltas, 1f);
            return true;
        }

                public static int AddDeltas(Map map, CellRect cells, AtmosphereDeltas deltas)
        {
            if (map == null || !AreFinite(deltas)) return 0;
            int count = 0;
            foreach (IntVec3 cell in cells.Cells)
                if (AddDeltas(map, cell, deltas)) count++;
            return count;
        }

                public static int AddDeltasInRadius(Map map, IntVec3 center, float radius,
            AtmosphereDeltas deltas, bool linearFalloff = false)
        {
            if (map == null || !IsFinite(radius) || radius < 0f || !AreFinite(deltas)) return 0;
            AtmosphereMapComponent c = Component(map);
            if (c == null) return 0;
            int extent = Mathf.CeilToInt(radius);
            float radiusSquared = radius * radius;
            int count = 0;
            for (int z = center.z - extent; z <= center.z + extent; z++)
            for (int x = center.x - extent; x <= center.x + extent; x++)
            {
                IntVec3 cell = new IntVec3(x, 0, z);
                int index;
                if (!ResolveIndex(c, cell, out index)) continue;
                float dx = x - center.x;
                float dz = z - center.z;
                float distanceSquared = dx * dx + dz * dz;
                if (distanceSquared > radiusSquared) continue;
#if RW17
                if (!c.CanAcceptRecoveryOffer(index)) continue;
#endif
                float scale = linearFalloff && radius > 0f
                    ? Mathf.Clamp01(1f - Mathf.Sqrt(distanceSquared) / radius) : 1f;
                c.EnqueueExternalDeltas(index, deltas, scale);
                count++;
            }
            return count;
        }
    }
}
