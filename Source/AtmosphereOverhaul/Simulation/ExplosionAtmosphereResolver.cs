using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Simulation
{
    internal struct ResolvedExplosionAtmosphere
    {
        public bool Enabled;
        public float EquivalentTntKg;
        public float BlastFactor;
        public float BlastPressureScale;
        public float HeatFactor;
        public float AirMassFactor;
        public float CoreRadius;
        public float SupportRadius;
        public float MaxOverpressureKPa;
        public float MaxRarefactionKPa;
        public float MaxWindSpeed;
        public float AcousticCourant;
        public float AcousticDamping;
        public float AcousticWindGain;
        public int AcousticLifetimeTicks;
        public int AcousticHandoffDelayTicks;
        public float AcousticHandoffRatePerTick;
        public float ResidualWindFraction;
        public float MaxTemperatureDelta;
        public float HeatEnergyJoules;
    }

    internal static class ExplosionAtmosphereResolver
    {
        private const float JoulesPerKgTnt = 4184000f;
        private const float AirDensityKgPerCubicMetre = 1.2f;
        private const float AirSpecificHeatJPerKgK = 1005f;

        public static bool TryResolve(
            DamageDef damageDef,
            float radius,
            int damageAmount,
            int affectedCellCount,
            LocalAtmosphereSettings settings,
            out ResolvedExplosionAtmosphere result)
        {
            result = default(ResolvedExplosionAtmosphere);
            if (damageDef == null || settings == null || radius <= 0f) return false;

            ExplosionAtmosphereExtension ext = damageDef.GetModExtension<ExplosionAtmosphereExtension>();
            AtmosphereExplosionProfileDef profile = FindProfile(damageDef);
            if ((ext != null && !ext.enabled) || (ext == null && profile != null && !profile.enabled))
                return false;

            if (ext == null && profile == null && !damageDef.harmsHealth) return false;

            float effectRadiusFactor = Pick(ext != null ? ext.effectRadiusFactor : -1f,
                profile != null ? profile.effectRadiusFactor : -1f,
                settings.ExplosionEffectRadiusFactor);
            effectRadiusFactor = Mathf.Max(0.1f, effectRadiusFactor);

            float atmosphericRadius = radius * effectRadiusFactor;
            float radiusScale = Mathf.Max(0.05f, atmosphericRadius / 2.9f);
            float damageScale = Mathf.Clamp(Mathf.Max(1, damageAmount) / 50f, 0.05f, 20f);
            float computedTnt = settings.ExplosionReferenceTntKg
                * radiusScale * radiusScale * radiusScale
                * Mathf.Pow(damageScale, settings.ExplosionDamageExponent);

            float extensionTnt = Pick(ext != null ? ext.eqTNTkg : -1f,
                ext != null ? ext.equivalentTntKg : -1f, -1f);
            float profileTnt = Pick(profile != null ? profile.eqTNTkg : -1f,
                profile != null ? profile.equivalentTntKg : -1f, -1f);
            float tnt = Pick(extensionTnt, profileTnt, computedTnt);
            float blast = Pick(ext != null ? ext.blastFactor : -1f,
                profile != null ? profile.blastFactor : -1f, 1f);
            float pressureScale = Pick(ext != null ? ext.blastPressureScale : -1f,
                profile != null ? profile.blastPressureScale : -1f, 1f);
            float defaultHeat = damageDef.explosionHeatEnergyPerCell > 0f ? 1f : 0f;
            float heat = Pick(ext != null ? ext.heatFactor : -1f,
                profile != null ? profile.heatFactor : -1f, defaultHeat);
            float airMassFactor = Pick(ext != null ? ext.airMassFactor : -1f,
                profile != null ? profile.airMassFactor : -1f,
                settings.ExplosionAirMassFactor);

            float automaticCore = Mathf.Clamp(atmosphericRadius * settings.ExplosionCoreRadiusRatio,
                settings.ExplosionMinCoreRadius, settings.ExplosionMaxCoreRadius);
            float coreFactor = Pick(ext != null ? ext.coreRadiusFactor : -1f,
                profile != null ? profile.coreRadiusFactor : -1f, 1f);
            float core = Pick(ext != null ? ext.coreRadius : -1f,
                profile != null ? profile.coreRadius : -1f, automaticCore * coreFactor);
            float support = Pick(ext != null ? ext.supportRadius : -1f,
                profile != null ? profile.supportRadius : -1f, Mathf.Min(atmosphericRadius, 2f * core));

            float maxPressure = Pick(ext != null ? ext.maxOverpressureKPa : -1f,
                profile != null ? profile.maxOverpressureKPa : -1f, settings.ExplosionMaxOverpressureKPa);
            float maxRarefaction = Pick(ext != null ? ext.maxRarefactionKPa : -1f,
                profile != null ? profile.maxRarefactionKPa : -1f,
                settings.ExplosionMaxRarefactionKPa);
            float maxWind = Pick(ext != null ? ext.maxWindSpeed : -1f,
                profile != null ? profile.maxWindSpeed : -1f, settings.ExplosionMaxWindSpeed);
            float courant = Pick(ext != null ? ext.acousticCourant : -1f,
                profile != null ? profile.acousticCourant : -1f, settings.ExplosionAcousticCourant);
            float damping = Pick(ext != null ? ext.acousticDamping : -1f,
                profile != null ? profile.acousticDamping : -1f, settings.ExplosionAcousticDamping);
            float windGain = Pick(ext != null ? ext.acousticWindGain : -1f,
                profile != null ? profile.acousticWindGain : -1f, settings.ExplosionAcousticWindGain);
            int lifetime = Pick(ext != null ? ext.acousticLifetimeTicks : -1,
                profile != null ? profile.acousticLifetimeTicks : -1, settings.ExplosionAcousticLifetimeTicks);
            int handoffDelay = Pick(ext != null ? ext.acousticHandoffDelayTicks : -1,
                profile != null ? profile.acousticHandoffDelayTicks : -1,
                settings.ExplosionAcousticHandoffDelayTicks);
            float handoffRate = Pick(ext != null ? ext.acousticHandoffRatePerTick : -1f,
                profile != null ? profile.acousticHandoffRatePerTick : -1f,
                settings.ExplosionAcousticHandoffRatePerTick);
            float residualWindFraction = Pick(ext != null ? ext.residualWindFraction : -1f,
                profile != null ? profile.residualWindFraction : -1f, settings.ExplosionResidualWindFraction);
            float maxTemperatureDelta = Pick(ext != null ? ext.maxTemperatureDelta : -1f,
                profile != null ? profile.maxTemperatureDelta : -1f, settings.ExplosionMaxTemperatureDelta);

            float cellHeatCapacity = AirDensityKgPerCubicMetre * AirSpecificHeatJPerKgK
                * Mathf.Max(0.1f, settings.ExplosionAirColumnHeight);
            float physicalHeat = JoulesPerKgTnt * Mathf.Max(0f, tnt)
                * Mathf.Clamp(damageDef.explosionHeatEnergyPerCell
                    * settings.ExplosionHeatFractionPerVanillaUnit, 0f, 0.45f);
            float vanillaEquivalentHeat = cellHeatCapacity
                * Mathf.Max(0f, damageDef.explosionHeatEnergyPerCell)
                * Math.Max(1, affectedCellCount)
                * Mathf.Pow(damageScale, Mathf.Max(0f, settings.ExplosionHeatDamageExponent));
            float computedHeatEnergy = Mathf.Max(physicalHeat, vanillaEquivalentHeat);
            float heatEnergy = Pick(ext != null ? ext.heatEnergyJoules : -1f,
                profile != null ? profile.heatEnergyJoules : -1f, computedHeatEnergy);

            result.Enabled = blast > 0f || heat > 0f;
            result.EquivalentTntKg = Mathf.Max(0.0001f, tnt);
            result.BlastFactor = Mathf.Max(0f, blast);
            result.BlastPressureScale = pressureScale * AtmosphereOverhaulSettings.BaseBlastPressureFactor * AtmosphereOverhaulSettings.ExplosionWaveScale;
            result.HeatFactor = Mathf.Max(0f, heat);
            result.AirMassFactor = Mathf.Clamp01(airMassFactor);
            result.CoreRadius = Mathf.Max(0.1f, core);
            result.SupportRadius = Mathf.Max(0.1f, support);
            result.MaxOverpressureKPa = Mathf.Max(0.01f, maxPressure);
            result.MaxRarefactionKPa = Mathf.Clamp(maxRarefaction, 0.01f, 99f);
            result.MaxWindSpeed = Mathf.Max(0f, maxWind);
            result.AcousticCourant = Mathf.Clamp(courant, 0.01f, 0.707f);
            result.AcousticDamping = Mathf.Clamp01(damping);
            result.AcousticWindGain = Mathf.Max(0f, windGain);
            result.AcousticLifetimeTicks = Math.Max(1, lifetime);
            result.AcousticHandoffDelayTicks = Math.Max(0, handoffDelay);
            result.AcousticHandoffRatePerTick = Mathf.Clamp01(handoffRate);
            result.ResidualWindFraction = Mathf.Max(0f, residualWindFraction);
            result.MaxTemperatureDelta = Mathf.Max(0f, maxTemperatureDelta);
            result.HeatEnergyJoules = Mathf.Max(0f, heatEnergy) * result.HeatFactor;
            return result.Enabled;
        }

        private static AtmosphereExplosionProfileDef FindProfile(DamageDef damageDef)
        {
            foreach (AtmosphereExplosionProfileDef profile in DefDatabase<AtmosphereExplosionProfileDef>.AllDefsListForReading)
                if (profile != null && profile.damageDef == damageDef) return profile;
            return null;
        }

        private static float Pick(float extensionValue, float profileValue, float fallback)
        {
            if (IsFiniteNonNegative(extensionValue)) return extensionValue;
            if (IsFiniteNonNegative(profileValue)) return profileValue;
            return fallback;
        }

        private static int Pick(int extensionValue, int profileValue, int fallback)
        {
            if (extensionValue >= 0) return extensionValue;
            if (profileValue >= 0) return profileValue;
            return fallback;
        }

        private static bool IsFiniteNonNegative(float value)
        {
            return value >= 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
