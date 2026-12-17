namespace AtmosphereOverhaul.Gases
{
    public sealed class AtmosphereGasTransferSetting
    {
        public float advectionRate = 1f;
        public float diffusionRate = 0.4f;
        public int diffusionIterations = 1;
        public float naturalVanishRatePerTick = 0.01f;

        public float roofedVanishFactor = 0.5f;

        public float unroofedRelativeVanishPerTick;

        public float extinctionDensityFraction = 0.01f;
        public float vacuumVanishMultiplier = 25f;
        public bool scheduled = true;
    }
}
