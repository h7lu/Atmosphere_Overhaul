using System;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private const float JetRateDefectLimit=1e-6f;
        // At a fixed point the old free-pressure recovery cancels its local
        // resistance denominator. Evaluate the existing clipped law at the
        // represented (loaded) endpoints, without a second pressure write.
        private static float NozzleLoadedInlet(NozzlePump pump,float[] p)
        {
            if(pump.InletCells==null)return p[pump.Inlet];
            float inlet=0f;
            for(int i=0;i<pump.InletCells.Length;i++)inlet+=pump.InletWeights[i]*p[pump.InletCells[i]];
            return inlet;
        }
    }
}
