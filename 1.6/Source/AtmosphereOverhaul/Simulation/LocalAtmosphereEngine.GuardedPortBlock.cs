using System;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        // Bitwise equality used by the affine Record and jet terminal checks.
        private static bool GuardedSame(float[] a,float[] b)
        {
            if(a.Length!=b.Length)return false;
            for(int i=0;i<a.Length;i++)if(BitConverter.SingleToInt32Bits(a[i])!=BitConverter.SingleToInt32Bits(b[i]))return false;
            return true;
        }
        private static bool GuardedSame(double[] a,double[] b)
        {
            if(a.Length!=b.Length)return false;
            for(int i=0;i<a.Length;i++)if(BitConverter.DoubleToInt64Bits(a[i])!=BitConverter.DoubleToInt64Bits(b[i]))return false;
            return true;
        }
    }
}
