namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal sealed partial class GpuWaveDevice
    {
        private int residentDryCount, residentMoistCount, residentTracerCount;

        partial void InitializeResidentBindings(GlobalAtmosphereV2DryCore core)
        {
            Pack(core, out float[] managedDry, out double[] managedMoist, out double[] managedTracer);
            residentDryCount = managedDry.Length; residentMoistCount = managedMoist.Length; residentTracerCount = managedTracer.Length;
            managed.ResidentInit(managedDry, managedMoist, managedTracer);
            Description += "; resident=transaction-v1";
        }

        private static void Pack(GlobalAtmosphereV2DryCore core, out float[] dry, out double[] moist, out double[] tracer)
        {
            int n = core.Mesh.CellCount, e = core.Mesh.EdgeCount;
            dry = new float[9 * n + 8 * e];
            Array.Copy(core.State.SurfacePressurePascals, 0, dry, 0, n);
            Array.Copy(core.State.PotentialTemperatureKelvin, 0, dry, n, 8 * n);
            Array.Copy(core.State.EdgeNormalWindMetersPerSecond, 0, dry, 9 * n, 8 * e);
            moist = new double[18 * n];
            Array.Copy(core.Moisture.Vapor, 0, moist, 0, 8 * n); Array.Copy(core.Moisture.Cloud, 0, moist, 8 * n, 8 * n);
            Array.Copy(core.Moisture.RainKg, 0, moist, 16 * n, n); Array.Copy(core.Moisture.SurfaceTemperature, 0, moist, 17 * n, n);
            core.EnsureExternalInputs(); tracer = (double[])core.PassiveTracers.Burden.Clone();
        }
    }
}
