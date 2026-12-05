using System;
using System.Threading.Tasks;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
                internal static int PackedSorMode = 1;
        private const int PackStride = 6;
        private float[] packRecords;

        private static bool BurstBackend_IsActive()
        {
            return Burst.BurstBackend.Enabled && Burst.BurstBackend.Available;
        }

        private bool PackedAvailable()
        {
            return PackedSorMode > 0 && nozzlePumps.Count == 0;
        }

        private void PackedBegin(float[] alpha, float[] beta, float[] pn, float[] rhs, float[] omegaMap)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.PackedSorPreparation))
            {
            if (packRecords == null || packRecords.Length != Size * PackStride) packRecords = new float[Size * PackStride];
            PackedPack(alpha, beta, pn, rhs, omegaMap);
            }
        }

        private void PackedPack(float[] alpha, float[] beta, float[] pn, float[] rhs, float[] omegaMap)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.PackedSorRepacking))
            {
            float[] target = packRecords;
            Parallel.For(1, Height - 1, z =>
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = z * Width + x, at = i * PackStride;
                    float l = 0f, r = 0f, d = 0f, u = 0f, c = 0f, keep = 0f;
                    if (ObstacleMask[i] > 0f)
                    {
                        float fl = FaceOpenX[i - 1], fr = FaceOpenX[i], fd = FaceOpenZ[i - Width], fu = FaceOpenZ[i];
                        float diag = fl + fr + fd + fu + alpha[i] + beta[i];
                        if (diag > 0f)
                        {
                            float w = omegaMap[i], k = w / diag;
                            l = fl * k; r = fr * k; d = fd * k; u = fu * k;
                            c = (rhs[i] + alpha[i] * pn[i]) * k; keep = 1f - w;
                        }
                    }
                    target[at] = l; target[at + 1] = r; target[at + 2] = d; target[at + 3] = u; target[at + 4] = c; target[at + 5] = keep;
                }
            });
            }
        }

                private unsafe void PackedSweep(float[] p)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.PackedSorExecution))
            {
            if (BurstEnabled && BurstBackend_IsActive())
            {
                CompressiblePackedSorPass(p, packRecords, 0);
                CompressiblePackedSorPass(p, packRecords, 1);
                return;
            }
            fixed (float* pp = p, rec = packRecords)
            {
                IntPtr pPtr = (IntPtr)pp, rPtr = (IntPtr)rec;
                int width = Width;
                for (int color = 0; color < 2; color++)
                {
                    int col = color;
                    Parallel.For(1, Height - 1, z =>
                    {
                        float* P = (float*)pPtr; float* R = (float*)rPtr;
                        for (int x = ((1 + z) & 1) == col ? 1 : 2; x < width - 1; x += 2)
                        {
                            int i = z * width + x;
                            float* c = R + i * PackStride;
                            P[i] = c[5] * P[i] + c[4] + c[0] * P[i - 1] + c[1] * P[i + 1] + c[2] * P[i - width] + c[3] * P[i + width];
                        }
                    });
                }
            }
            }
        }
    }
}
