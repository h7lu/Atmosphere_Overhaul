namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class GpuWaveDevice
    {
        internal const int SurfaceStaticFields = 19, SurfaceInputFields = 11, SurfaceOutputFields = 6;
        private float[] surfaceInput, surfaceOutput;

        internal void InitializeSurface(float[] data)
        {
            if (managed == null)
                throw new InvalidOperationException("The archived D3D11 surface kernel does not support the land/sea surface; use the WebGPU backend.");
            int n = data.Length / SurfaceStaticFields;
            managed.InitializeSurface(data);
            surfaceInput ??= new float[SurfaceInputFields * n]; surfaceOutput ??= new float[SurfaceOutputFields * n];
            if (!Description.Contains("; surface=")) Description += "; surface=GPU-energy-v3-landsea-forcerestore-WebGPU-FP32";
        }

        internal void Surface(double[] landSkin, double[] landSlab, double[] seaSkin, double[] seaSlab, double[] iceSkin, float[] air, float[] airOffset,
            float[] transmission, float[] capacity, float[] externalHeat, float[] clouds, double opticalScale, double solarScale, float[] delta,
            double seconds, double clockSeconds, uint longwaveMode = 0, float[] downLongwave = null)
        {
            int n = air.Length;
            for (int i = 0; i < n; i++)
            {
                surfaceInput[i] = (float)landSkin[i]; surfaceInput[n + i] = (float)landSlab[i];
                surfaceInput[2 * n + i] = (float)seaSkin[i]; surfaceInput[3 * n + i] = (float)seaSlab[i];
                surfaceInput[9 * n + i] = (float)iceSkin[i];
                surfaceInput[10 * n + i] = downLongwave == null ? 0f : downLongwave[i];
            }
            Array.Copy(air, 0, surfaceInput, 4 * n, n); Array.Copy(airOffset, 0, surfaceInput, 5 * n, n);
            Array.Copy(transmission, 0, surfaceInput, 6 * n, n);
            Array.Copy(capacity, 0, surfaceInput, 7 * n, n); Array.Copy(externalHeat, 0, surfaceInput, 8 * n, n);
            managed.Surface(surfaceInput, clouds, surfaceOutput, seconds, clockSeconds, opticalScale, solarScale, longwaveMode);
            for (int i = 0; i < n; i++)
            {
                landSkin[i] = surfaceOutput[i]; landSlab[i] = surfaceOutput[n + i];
                seaSkin[i] = surfaceOutput[2 * n + i]; seaSlab[i] = surfaceOutput[3 * n + i]; iceSkin[i] = surfaceOutput[5 * n + i];
            }
            Array.Copy(surfaceOutput, 4 * n, delta, 0, n);
        }
    }
}
