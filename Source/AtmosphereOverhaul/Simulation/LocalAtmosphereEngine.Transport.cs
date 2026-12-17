using System;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
        private float[] freeLeft, freeRight, freeDown, freeUp;
        private float[] traceBackupX, traceBackupZ;
        private int freeDistanceStamp = -1;

        private void RebuildFreeDistances()
        {
            if (freeLeft == null || freeLeft.Length != Size)
            { freeLeft = new float[Size]; freeRight = new float[Size]; freeDown = new float[Size]; freeUp = new float[Size]; }
            for (int z = 0; z < Height; z++)
            {
                int row = z * Width;
                freeLeft[row] = 0f;
                for (int x = 1; x < Width; x++) { int i = row + x; freeLeft[i] = FaceOpenX[i - 1] > 0f ? freeLeft[i - 1] + 1f : 0f; }
                freeRight[row + Width - 1] = 0f;
                for (int x = Width - 2; x >= 0; x--) { int i = row + x; freeRight[i] = FaceOpenX[i] > 0f ? freeRight[i + 1] + 1f : 0f; }
            }
            for (int x = 0; x < Width; x++)
            {
                freeDown[x] = 0f;
                for (int z = 1; z < Height; z++) { int i = z * Width + x; freeDown[i] = FaceOpenZ[i - Width] > 0f ? freeDown[i - Width] + 1f : 0f; }
                freeUp[(Height - 1) * Width + x] = 0f;
                for (int z = Height - 2; z >= 0; z--) { int i = z * Width + x; freeUp[i] = FaceOpenZ[i] > 0f ? freeUp[i + Width] + 1f : 0f; }
            }
            freeDistanceStamp = airMoverConnectivityStamp;
        }

                private void LimitScalarTraceToWalls(float dt)
        {
            if (freeLeft == null || freeDistanceStamp != airMoverConnectivityStamp || airMoverConnectivityDirty) RebuildFreeDistances();
            if (traceBackupX == null || traceBackupX.Length != Size) { traceBackupX = new float[Size]; traceBackupZ = new float[Size]; }
            float[] vx = VelocityX.Read, vz = VelocityZ.Read;
            Array.Copy(vx, traceBackupX, Size);
            Array.Copy(vz, traceBackupZ, Size);
            if (dt <= 0f) return;
            for (int i = 0; i < Size; i++)
            {
                float u = vx[i];
                if (u != 0f)
                {
                    float free = u > 0f ? freeLeft[i] : freeRight[i];
                    float reach = Mathf.Abs(u) * dt;
                    if (reach > free) vx[i] = u > 0f ? free / dt : -free / dt;
                }
                float w = vz[i];
                if (w != 0f)
                {
                    float free = w > 0f ? freeDown[i] : freeUp[i];
                    float reach = Mathf.Abs(w) * dt;
                    if (reach > free) vz[i] = w > 0f ? free / dt : -free / dt;
                }
            }
        }

        private void RestoreWindAfterScalarTransport()
        {
            if (traceBackupX == null) return;
            Array.Copy(traceBackupX, VelocityX.Read, Size);
            Array.Copy(traceBackupZ, VelocityZ.Read, Size);
        }

        private double[] regionAir, regionVapor, regionMist, regionOxygen;
        internal static bool ConserveOxygenInTransport = true;

        private double AbsolutePressure(int i)
        {
            return Math.Max(1d, AmbientSurfacePressurePa + StoredPressureAt(i));
        }

        private void BeginScalarConservation()
        {
            EnsureAirMoverConnectivity();
            int components = airMoverComponentStart.Count;
            if (regionAir == null || regionAir.Length < components)
            { regionAir = new double[components * 2]; regionVapor = new double[components * 2]; regionMist = new double[components * 2]; regionOxygen = new double[components * 2]; }
            float[] t = Temperature.Read, v = Moisture.Read, m = Mist.Read;
            byte[] o = Oxygen.Read;
            float[] res = oxygenResidual;
            for (int comp = 1; comp < components; comp++)
            {
                regionAir[comp] = regionVapor[comp] = regionMist[comp] = regionOxygen[comp] = 0d;
                if (airMoverOpenComponents[comp] || airMoverSkyComponents[comp]) continue;
                int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
                double air = 0d, vap = 0d, mist = 0d, oxy = 0d;
                for (int n = 0; n < count; n++)
                {
                    int i = airMoverComponentCells[start + n];
                    if (ObstacleMask[i] <= 0f) continue;
                    air += AbsolutePressure(i) / Math.Max(1d, t[i] + 273.15d);
                    vap += Math.Max(0f, v[i]);
                    mist += Math.Max(0f, m[i]);
                    oxy += o[i] + (res != null ? res[i] : 0f);
                }
                regionAir[comp] = air; regionVapor[comp] = vap; regionMist[comp] = mist; regionOxygen[comp] = oxy;
            }
        }

        private void EndScalarConservation(LocalAtmosphereSettings settings)
        {
            if (regionAir == null) return;
            int components = Math.Min(airMoverComponentStart.Count, regionAir.Length);
            float[] t = Temperature.Read, v = Moisture.Read, m = Mist.Read;
            byte[] o = Oxygen.Read;
            bool fixOxygen = ConserveOxygenInTransport;
            if (fixOxygen && (oxygenResidual == null || oxygenResidual.Length != Size)) { oxygenResidual = new float[Size]; oxygenResidualWrite = new float[Size]; }
            float[] res = oxygenResidual;
            for (int comp = 1; comp < components; comp++)
            {
                if (airMoverOpenComponents[comp] || airMoverSkyComponents[comp] || regionAir[comp] <= 0d) continue;
                int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
                double air = 0d, vap = 0d, mist = 0d, oxy = 0d;
                for (int n = 0; n < count; n++)
                {
                    int i = airMoverComponentCells[start + n];
                    if (ObstacleMask[i] <= 0f) continue;
                    air += AbsolutePressure(i) / Math.Max(1d, t[i] + 273.15d);
                    vap += Math.Max(0f, v[i]);
                    mist += Math.Max(0f, m[i]);
                    oxy += o[i] + (res != null ? res[i] : 0f);
                }
                if (fixOxygen && oxy > 0d && regionOxygen[comp] > 0d && Math.Abs(oxy - regionOxygen[comp]) > 1e-6d * regionOxygen[comp])
                {
                    double ko = regionOxygen[comp] / oxy;
                    for (int n = 0; n < count; n++)
                    {
                        int i = airMoverComponentCells[start + n];
                        if (ObstacleMask[i] <= 0f) continue;
                        float value = Mathf.Clamp((float)((o[i] + res[i]) * ko), 0f, 100f);
                        byte whole = QuantizeOxygen(value);
                        o[i] = whole; res[i] = value - whole;
                    }
                }

                double k = air / regionAir[comp];
                float kv = vap > 0d && regionVapor[comp] > 0d ? (float)(regionVapor[comp] / vap) : 1f;
                float km = mist > 0d && regionMist[comp] > 0d ? (float)(regionMist[comp] / mist) : 1f;
                bool fixT = k > 0d && Math.Abs(k - 1d) > 1e-7d;
                if (!fixT && kv == 1f && km == 1f) continue;
                for (int n = 0; n < count; n++)
                {
                    int i = airMoverComponentCells[start + n];
                    if (ObstacleMask[i] <= 0f) continue;
                    if (fixT) t[i] = ClampTemperature((float)((t[i] + 273.15d) * k - 273.15d), settings);
                    if (kv != 1f) v[i] *= kv;
                    if (km != 1f) m[i] *= km;
                }
            }
        }
    }
}
