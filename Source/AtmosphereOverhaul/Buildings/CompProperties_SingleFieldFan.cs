using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
    public enum FanPowerSource { Electricity, StoredEnergy, Unlimited }

    public sealed class CompProperties_SingleFieldFan : CompProperties
    {
        public FanPowerSource powerSource = FanPowerSource.Electricity;
        public float maxPowerWatts = 80f;
        public float defaultPowerWatts = 40f;
        public float ratedFreeAirFlowM3PerSecond = 0.5f;
        public float outletAreaM2 = 0.12f;
        public float windResponsePerTick = 0.1f;
        public IntVec2 windFieldSize = new IntVec2(1, 1);
        public IntVec2 windFieldOffset = new IntVec2(0, 0);
        public bool allowEasyRotation = true;
                public bool reverseOnly = false;
        public bool allowOutputAdjustment = true;
        public float storedEnergyCapacityJoules = 1000f;
        public float initialStoredEnergyJoules = 0f;
        public float lightRadius = 2.5f;
        public float lightIntensity = 0.15f;
        public ColorInt lightColor = new ColorInt(255, 244, 210, 0);

        public CompProperties_SingleFieldFan() { compClass = typeof(CompSingleFieldFan); }

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (!Finite(maxPowerWatts) || maxPowerWatts <= 0f) yield return "Fan maxPowerWatts must be finite and positive.";
            if (!Finite(defaultPowerWatts) || defaultPowerWatts < 0f || defaultPowerWatts > maxPowerWatts) yield return "Fan defaultPowerWatts must be in [0,maxPowerWatts].";
            if (!Finite(ratedFreeAirFlowM3PerSecond) || ratedFreeAirFlowM3PerSecond < 0f
                || !Finite(outletAreaM2) || outletAreaM2 <= 0f) yield return "Fan airflow must be nonnegative and outlet area positive.";
            if (!Finite(windResponsePerTick) || windResponsePerTick <= 0f || windResponsePerTick > 1f) yield return "Fan windResponsePerTick must be in (0,1].";
            if (windFieldSize.x <= 0 || windFieldSize.z <= 0 || (long)windFieldSize.x * windFieldSize.z > 4096) yield return "Fan wind field must contain 1 to 4096 cells.";
            if (!Finite(lightRadius) || lightRadius < 0f || lightRadius > 40f
                || !Finite(lightIntensity) || lightIntensity < 0f || lightIntensity > 0.5f) yield return "Fan light requires radius [0,40] and intensity [0,0.5].";
            if (!Finite(storedEnergyCapacityJoules) || storedEnergyCapacityJoules <= 0f
                || !Finite(initialStoredEnergyJoules) || initialStoredEnergyJoules < 0f
                || initialStoredEnergyJoules > storedEnergyCapacityJoules) yield return "Fan stored energy must fit its positive capacity.";
            if (parentDef.tickerType != TickerType.Normal) yield return "Single-field fan requires tickerType Normal.";
            if (powerSource == FanPowerSource.Electricity && !parentDef.comps.Any(c => c.compClass != null && typeof(CompPowerTrader).IsAssignableFrom(c.compClass))) yield return "Electric fan requires a power trader comp.";
            if (lightRadius > 0f && lightIntensity > 0f && !parentDef.comps.Any(c => c.compClass != null && typeof(CompFanIndicator).IsAssignableFrom(c.compClass))) yield return "Fan indicator requires CompFanIndicator glower.";
            if (parentDef.comps.Count(c => c.compClass != null && typeof(CompSingleFieldFan).IsAssignableFrom(c.compClass)) > 1) yield return "Only one single-field fan comp is supported per ThingDef.";
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    public static class SingleFieldFanMath
    {
        public static float WindSpeed(float powerWatts, float maxPowerWatts, float ratedFlow, float area)
        {
            if (powerWatts <= 0f || maxPowerWatts <= 0f || area <= 0f) return 0f;
            return ratedFlow / area * (float)Math.Pow(Math.Min(1f, powerWatts / maxPowerWatts), 1d / 3d);
        }

        public static IntVec3 RotateOffset(IntVec2 offset, Rot4 rotation)
        {
            switch (rotation.AsInt)
            {
                case 1: return new IntVec3(offset.z, 0, -offset.x);
                case 2: return new IntVec3(-offset.x, 0, -offset.z);
                case 3: return new IntVec3(-offset.z, 0, offset.x);
                default: return new IntVec3(offset.x, 0, offset.z);
            }
        }

        public static float ConsumeEnergy(float joules, float watts, int ticks)
        {
            return Math.Max(0f, joules - Math.Max(0f, watts) * (Math.Max(0, ticks) / 60f));
        }

        public static CellRect FieldRect(IntVec3 position, Rot4 rotation, IntVec2 size, IntVec2 offset)
        {
            return GenAdj.OccupiedRect(position + RotateOffset(offset, rotation), rotation, size);
        }
    }
}
