using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {

                internal void ReconcileOpenedCells(float[] oldMask)
        {
            if (oldMask == null || oldMask.Length != Size) return;
            float[] stored = StoredPressurePa;
            for (int z = 1; z < Height - 1; z++)
            {
                int row = z * Width;
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = row + x;
                    if (oldMask[i] > 0f || ObstacleMask[i] <= 0f) continue;
                    double p = 0, tt = 0, v = 0, m = 0, o = 0; int n = 0;
                    Accumulate(i - 1, oldMask, stored, ref p, ref tt, ref v, ref m, ref o, ref n);
                    Accumulate(i + 1, oldMask, stored, ref p, ref tt, ref v, ref m, ref o, ref n);
                    Accumulate(i - Width, oldMask, stored, ref p, ref tt, ref v, ref m, ref o, ref n);
                    Accumulate(i + Width, oldMask, stored, ref p, ref tt, ref v, ref m, ref o, ref n);
                    if (n == 0) continue;
                    if (stored != null) stored[i] = (float)(p / n);
                    float cellT = (float)(tt / n);
                    Temperature.Read[i] = cellT; Temperature.Write[i] = cellT; Temperature.Snapshot[i] = cellT;
                    float vap = (float)(v / n);
                    Moisture.Read[i] = vap; Moisture.Write[i] = vap; Moisture.Snapshot[i] = vap;
                    float mist = (float)(m / n);
                    Mist.Read[i] = mist; Mist.Write[i] = mist; Mist.Snapshot[i] = mist;
                    byte oxy = (byte)Mathf.Clamp(Mathf.RoundToInt((float)(o / n)), 0, 100);
                    Oxygen.Read[i] = oxy; Oxygen.Write[i] = oxy; Oxygen.Snapshot[i] = oxy;
                    if (oxygenResidual != null) oxygenResidual[i] = 0f;
                    VelocityX.Read[i] = 0f; VelocityX.Write[i] = 0f; VelocityX.Snapshot[i] = 0f;
                    VelocityZ.Read[i] = 0f; VelocityZ.Write[i] = 0f; VelocityZ.Snapshot[i] = 0f;
                }
            }
        }

        private void Accumulate(int j, float[] oldMask, float[] stored, ref double p, ref double t, ref double v, ref double m, ref double o, ref int n)
        {

            if ((uint)j >= (uint)Size || oldMask[j] <= 0f || ObstacleMask[j] <= 0f) return;
            p += stored != null ? stored[j] : 0f;
            t += Temperature.Read[j];
            v += Moisture.Read[j];
            m += Mist.Read[j];
            o += Oxygen.Read[j];
            n++;
        }
    }
}
