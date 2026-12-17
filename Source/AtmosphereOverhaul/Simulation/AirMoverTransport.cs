using System;

namespace AtmosphereOverhaul.Simulation
{
        public static class AirMoverTransport
    {
        internal static float ActiveTicks(int lastTick, int tick, double validUntil)
        { return (float)Math.Max(0d, Math.Min(tick, validUntil) - lastTick); }

        public static float Flow(float requested, float outletMinusInletPa, float maxRisePa)
        {
            if (requested <= 0f) return 0f;
            return requested * (maxRisePa > 0f
                ? Math.Max(0f, 1f - Math.Max(0f, outletMinusInletPa) / maxRisePa) : 1f);
        }

        public static float MixingFraction(float exchangedCellVolumes)
        {
            return (float)(1d - Math.Exp(-Math.Max(0f, exchangedCellVolumes)));
        }

        public static float Mix(float receiver, float donor, float fraction)
        {
            return receiver + (donor - receiver) * fraction;
        }

        public static float LimitedVolumes(float requested, float inletDemand, float outletDemand)
        {
            float demand = Math.Max(inletDemand, outletDemand);
            return demand > 0f ? requested * Math.Min(1f, 0.5f / demand) : 0f;
        }

        public static float LimitedGasAmount(float requested, float donor, float receiver, float capacity)
        {
            return Math.Max(0f, Math.Min(requested, Math.Min(donor, capacity - receiver)));
        }
    }
}
