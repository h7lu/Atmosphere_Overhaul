using Verse;

namespace AtmosphereOverhaul.Simulation
{
        public sealed class AtmosphereExplosionProfileDef : Def
    {
        public DamageDef damageDef;
        public bool enabled = true;
        public float eqTNTkg = -1f;

        public float equivalentTntKg = -1f;
        public float blastFactor = -1f;
        public float blastPressureScale = -1f;
        public float heatFactor = -1f;
        public float effectRadiusFactor = -1f;
        public float airMassFactor = -1f;
        public float coreRadius = -1f;
        public float coreRadiusFactor = -1f;
        public float supportRadius = -1f;
        public float maxOverpressureKPa = -1f;
        public float maxRarefactionKPa = -1f;
        public float maxWindSpeed = -1f;
        public float acousticCourant = -1f;
        public float acousticDamping = -1f;
        public float acousticWindGain = -1f;
        public int acousticLifetimeTicks = -1;
        public int acousticHandoffDelayTicks = -1;
        public float acousticHandoffRatePerTick = -1f;
        public float residualWindFraction = -1f;
        public float maxTemperatureDelta = -1f;
        public float heatEnergyJoules = -1f;
    }

    public sealed class ExplosionAtmosphereExtension : DefModExtension
    {
        public bool enabled = true;
        public float eqTNTkg = -1f;
        public float equivalentTntKg = -1f;
        public float blastFactor = -1f;
        public float blastPressureScale = -1f;
        public float heatFactor = -1f;
        public float effectRadiusFactor = -1f;
        public float airMassFactor = -1f;
        public float coreRadius = -1f;
        public float coreRadiusFactor = -1f;
        public float supportRadius = -1f;
        public float maxOverpressureKPa = -1f;
        public float maxRarefactionKPa = -1f;
        public float maxWindSpeed = -1f;
        public float acousticCourant = -1f;
        public float acousticDamping = -1f;
        public float acousticWindGain = -1f;
        public int acousticLifetimeTicks = -1;
        public int acousticHandoffDelayTicks = -1;
        public float acousticHandoffRatePerTick = -1f;
        public float residualWindFraction = -1f;
        public float maxTemperatureDelta = -1f;
        public float heatEnergyJoules = -1f;
    }
}
