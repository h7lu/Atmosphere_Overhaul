using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
                internal void BlendCellTowardAmbient(int i, float w, float celsius, float vapor, float oxygenPercent, LocalAtmosphereSettings settings)
        {
            if ((uint)i >= (uint)Size || ObstacleMask[i] <= 0f || w <= 0f) return;
            w = Mathf.Clamp01(w);
            float[] t = Temperature.Read, e = Moisture.Read, m = Mist.Read;
            t[i] += (celsius - t[i]) * w;
            e[i] = Mathf.Max(0f, e[i] + (vapor - e[i]) * w);
            m[i] = Mathf.Max(0f, m[i] * (1f - w));
            if (oxygenResidual == null || oxygenResidual.Length != Size) { oxygenResidual = new float[Size]; oxygenResidualWrite = new float[Size]; }
            float o = Oxygen.Read[i] + oxygenResidual[i];
            o = Mathf.Clamp(o + (oxygenPercent - o) * w, 0f, 100f);
            byte whole = QuantizeOxygen(o);
            Oxygen.Read[i] = whole;
            oxygenResidual[i] = o - whole;
            RelativeHumidity.Read[i] = Mathf.Clamp01(e[i] / AtmosphereThermodynamicKernel.VaporCapacity(t[i], settings));
        }
    }
}
