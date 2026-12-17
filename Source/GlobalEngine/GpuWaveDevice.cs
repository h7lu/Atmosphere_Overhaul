namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal interface IManagedGpuBackend : IDisposable
    {
        string Description { get; }
        void Solve(double[] frozen, double[] bq, double[] bu, double[] x, double[] du, double a, int limit, int batch,
            bool uploadFrozen, Func<bool> cancelled, out int iterations, out double residual);
        void InitializeDynamics(string shaderName, int[] donors, double[] geometry);
        void Dynamics(float[] input, float[] output);
        void InitializeSurface(float[] data);

        void Surface(float[] input, float[] clouds, float[] output, double seconds, double clockSeconds, double opticalScale, double solarScale, uint longwaveMode);
        void ResidentInit(float[] dry, double[] moist, double[] tracer);
    }

    internal sealed partial class GpuWaveDevice : IDisposable
    {
        internal static Func<int, int, int[], double[], double, double, double, IManagedGpuBackend> ManagedBackendFactory;
        private IManagedGpuBackend managed;
        public string Description { get; private set; }
        public GpuWaveDevice(GlobalAtmosphereV2DryCore core, string directory)
        {
            if (ManagedBackendFactory == null) throw new InvalidOperationException("The WebGPU backend is not loaded.");
            try
            {
                BuildMeshArrays(core, out int[] mi, out double[] geo);
                double gasConstant = GlobalAtmosphereV2Constants.GasConstantDryAir;
                managed = ManagedBackendFactory(core.Mesh.CellCount, core.Mesh.EdgeCount, mi, geo,
                    GlobalAtmosphereV2Constants.ModelTopPressurePascals, gasConstant, gasConstant / GlobalAtmosphereV2Constants.SpecificHeatDryAir);
                Description = managed.Description;
                InitializeResidentBindings(core);
            }
            catch { Dispose(); throw; }
        }
        private static void BuildMeshArrays(GlobalAtmosphereV2DryCore core, out int[] mi, out double[] geo)
        {
            var mesh = core.Mesh; int n = mesh.CellCount, e = mesh.EdgeCount;
            mi = new int[6 * e + n + 1];
            Array.Copy(mesh.EdgeCellA, 0, mi, 0, e); Array.Copy(mesh.EdgeCellB, 0, mi, e, e);
            Array.Copy(mesh.CellEdgeOffsets, 0, mi, 2 * e, n + 1);
            Array.Copy(mesh.CellEdgeIds, 0, mi, 2 * e + n + 1, 2 * e);
            for (int i = 0; i < 2 * e; i++) mi[4 * e + n + 1 + i] = mesh.CellEdgeSigns[i];
            geo = new double[2 * e + n + 16];
            for (int i = 0; i < e; i++) { geo[i] = mesh.PrimalEdgeDistanceMeters[i]; geo[e + i] = mesh.DualEdgeLengthMeters[i]; }
            for (int i = 0; i < n; i++) geo[2 * e + i] = mesh.CellAreaSquareMeters[i];
            for (int l = 0; l < 8; l++) { geo[2 * e + n + l] = core.VerticalCoordinate.LayerDeltaB[l]; geo[2 * e + n + 8 + l] = core.VerticalCoordinate.LayerCenterB[l]; }
        }
        public void Solve(double[] frozen, double[] bq, double[] bu, double[] x, double[] du,
            double a, int limit, bool uploadFrozen, CancellationToken cancellation, out int iterations, out double residual)
        {
            if (managed == null) throw new ObjectDisposedException(nameof(GpuWaveDevice));
            cancellation.ThrowIfCancellationRequested();
            try { managed.Solve(frozen, bq, bu, x, du, a, limit, 12, uploadFrozen, () => cancellation.IsCancellationRequested, out iterations, out residual); }
            catch (OperationCanceledException) { throw new OperationCanceledException(cancellation); }
            catch (InvalidOperationException ex) { throw new InvalidOperationException("GPU solve failed: " + ex.Message, ex); }
        }
        public void Dispose()
        {
            if (managed != null) { managed.Dispose(); managed = null; }
        }
        partial void InitializeResidentBindings(GlobalAtmosphereV2DryCore core);
    }
}
