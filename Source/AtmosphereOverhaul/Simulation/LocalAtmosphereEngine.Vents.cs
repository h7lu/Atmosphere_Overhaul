using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
        public sealed class VentCells
        {
            public int Count;
            public int[] Cell;
            public bool[] AxisX;
            public float[] Limit;
            public int[] Face;
            public float[] Conductance;
        }

                public VentCells Vents;

                public const float VentInitialConductance = 0.01f;
        private const float VentMinConductance = 1e-4f;

                private void ApplyVentConductance()
        {
            VentCells v = Vents;
            if (v == null) return;
            for (int k = 0; k < v.Count; k++)
            {
                float[] faces = v.AxisX[k] ? FaceOpenX : FaceOpenZ;
                for (int s = 0; s < 2; s++)
                {
                    int f = v.Face[2 * k + s];
                    if (f >= 0 && faces[f] > 0f) faces[f] = v.Conductance[2 * k + s];
                }
            }
        }

                private void UpdateVentConductance(float h)
        {
            VentCells v = Vents;
            if (v == null) return;
            float[] p = Pressure.Read;
            for (int k = 0; k < v.Count; k++)
            {
                bool axisX = v.AxisX[k];
                float[] faces = axisX ? FaceOpenX : FaceOpenZ;
                float[] wind = axisX ? VelocityX.Read : VelocityZ.Read;
                int step = axisX ? 1 : Width;
                float limit = v.Limit[k];
                for (int s = 0; s < 2; s++)
                {
                    int f = v.Face[2 * k + s];
                    if (f < 0 || faces[f] <= 0f) continue;

                    float u = 0.5f * (wind[f] + wind[f + step]) + h * (p[f] - p[f + step]);
                    float a = Mathf.Abs(u);
                    v.Conductance[2 * k + s] = a <= limit ? 1f : Mathf.Max(VentMinConductance, limit / a);
                }
            }
        }

                private void ClampVentVelocities()
        {
            VentCells v = Vents;
            if (v == null) return;
            float[] vx = VelocityX.Read, vz = VelocityZ.Read;
            for (int k = 0; k < v.Count; k++)
            {
                int i = v.Cell[k];
                float limit = v.Limit[k];
                if (v.AxisX[k])
                {
                    vx[i] = Mathf.Clamp(vx[i], -limit, limit); vz[i] = 0f;
                    if (i - 1 >= 0 && ObstacleMask[i - 1] > 0f) vx[i - 1] = Mathf.Clamp(vx[i - 1], -limit, limit);
                    if (i + 1 < Size && ObstacleMask[i + 1] > 0f) vx[i + 1] = Mathf.Clamp(vx[i + 1], -limit, limit);
                }
                else
                {
                    vz[i] = Mathf.Clamp(vz[i], -limit, limit); vx[i] = 0f;
                    if (i - Width >= 0 && ObstacleMask[i - Width] > 0f) vz[i - Width] = Mathf.Clamp(vz[i - Width], -limit, limit);
                    if (i + Width < Size && ObstacleMask[i + Width] > 0f) vz[i + Width] = Mathf.Clamp(vz[i + Width], -limit, limit);
                }
            }
        }
    }
}
