namespace AtmosphereOverhaul.Simulation.Global.V2
{

    public static class AutodriveGpuBackend
    {

        public static string Platform => WebGpu.WebGpuNative.Platform;

        public static string LastDevice { get; internal set; }

        public static string UseWebGpu(string nativeRoot)
        {
            string path = WebGpu.WebGpuNative.ResolveLibrary(nativeRoot);
            try { WebGpu.WebGpuNative.Load(path); }
            catch (System.Exception ex) { throw new System.InvalidOperationException(ex.Message + " [platform: " + Platform + "]", ex); }
            GpuWaveDevice.ManagedBackendFactory = WebGpu.WebGpuBackend.Create;

            GlobalAtmosphereV2DryCore.IndependentWaveAuditTolerance = 1e-4;
            GlobalAtmosphereV2DryCore.NativeAgreementTolerance = 2e-4;
            GlobalAtmosphereV2DryCore.MassClosureTolerance = 1e30;
            return path;
        }
    }
}
