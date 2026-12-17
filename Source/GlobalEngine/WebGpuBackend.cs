using System.Reflection;
using System.Runtime.InteropServices;

namespace AtmosphereOverhaul.Simulation.Global.V2.WebGpu
{

    internal sealed class WebGpuBackend : IManagedGpuBackend
    {

        internal static double RelativeTolerance = 1e-5, FinalTolerance = 3e-5;

        [StructLayout(LayoutKind.Sequential)]
        private struct Params
        {
            public uint N, E, C, M, Source, Destination, Mode, Force;
            public float A, Top, Gas, Kappa, TolSq, FinalTolSq, Pad0, Pad1;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct SurfaceParams { public uint N, Refresh, Pad1; public float SolarScale, Seconds, DayProgress, YearProgress, OpticalScale; }

        private readonly WebGpuContext gpu;
        private readonly DispatchBatch batch, surfaceBatch;
        private Params p;
        private readonly int n, e;
        private readonly IntPtr mesh, geo, frozen, work, scalars, partial;
        private readonly IntPtr waveGroup;
        private readonly IntPtr[] wavePipelines = new IntPtr[7];
        private readonly float[] frozenStage, vectorStage, statusStage = new float[16], xStage, duStage;
        private IntPtr donors, dynamicsGeometry, dynamicsState, dynamicsScratch, dynamicsOutput;
        private IntPtr dynamicsGroup;
        private readonly IntPtr[] dynamicsPipelines = new IntPtr[5];
        private IntPtr surfaceStatic, surfaceInput, surfaceOutput, surfaceClouds, surfaceOptics;
        private IntPtr surfaceGroup;
        private IntPtr surfacePipeline;
        public string Description { get; }

        public static IManagedGpuBackend Create(int n, int e, int[] meshData, double[] geometry, double top, double gas, double kappa)
            => new WebGpuBackend(n, e, meshData, geometry, top, gas, kappa);

        private WebGpuBackend(int n, int e, int[] meshData, double[] geometry, double top, double gas, double kappa)
        {
            this.n = n; this.e = e;
            gpu = new WebGpuContext();
            p = new Params { N = (uint)n, E = (uint)e, C = (uint)(9 * n), M = (uint)Math.Max(9 * n, 8 * e),
                Top = (float)top, Gas = (float)gas, Kappa = (float)kappa,
                TolSq = (float)(RelativeTolerance * RelativeTolerance), FinalTolSq = (float)(FinalTolerance * FinalTolerance) };
            mesh = gpu.CreateStorage((ulong)meshData.Length * 4); gpu.Write(mesh, 0, meshData);
            geo = gpu.CreateStorage((ulong)geometry.Length * 4); gpu.Write(geo, 0, ToFloat(geometry));
            frozen = gpu.CreateStorage(73UL * (ulong)n * 4);
            work = gpu.CreateStorage(19UL * p.M * 4);
            scalars = gpu.CreateStorage(16 * 4);
            partial = gpu.CreateStorage(2UL * ((p.C + 255) / 256) * 4);
            batch = new DispatchBatch(gpu, 512); surfaceBatch = new DispatchBatch(gpu, 4);
            var layout = gpu.CreateLayout("rrrwwwu");
            waveGroup = gpu.CreateBindGroup(layout, (mesh, (ulong)meshData.Length * 4), (geo, (ulong)geometry.Length * 4),
                (frozen, 73UL * (ulong)n * 4), (work, 19UL * p.M * 4), (scalars, 64),
                (partial, 2UL * ((p.C + 255) / 256) * 4), (batch.ParameterTable, (ulong)WebGpuContext.ParameterBlockBytes));
            var module = gpu.CreateShader(Shader("Waves.wgsl"), "Waves.wgsl");
            string[] entries = { "PressureColumn", "PressureEdge", "Transport", "VectorOp", "ReducePartial", "ReduceFinal", "FinishEarly" };
            for (int i = 0; i < entries.Length; i++) wavePipelines[i] = gpu.CreatePipeline(module, layout, entries[i]);
            frozenStage = new float[73 * n]; vectorStage = new float[Math.Max(9 * n, 8 * e)];
            xStage = new float[9 * n]; duStage = new float[8 * e];
            Description = gpu.Description + "; waves=FP32-BiCGStab(tol " + RelativeTolerance.ToString("g2") + ")";
            AutodriveGpuBackend.LastDevice = gpu.Description;
        }

        private static string Shader(string name)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WebGpu." + name)
                ?? throw new FileNotFoundException("Embedded shader missing: " + name);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        private static float[] ToFloat(double[] source)
        {
            var result = new float[source.Length];
            for (int i = 0; i < source.Length; i++) result[i] = (float)source[i];
            return result;
        }

        private void Dispatch(int pipeline, uint elements, uint threads)
        {
            batch.Add(wavePipelines[pipeline], waveGroup, elements, threads, p);
        }
        private void Vector(uint mode) { p.Mode = mode; Dispatch(3, mode == 7 ? 8 * p.E : p.C, 256); }
        private void Reduce(uint mode) { p.Mode = mode; Dispatch(4, p.C, 256); Dispatch(5, 256, 256); }
        private void Pressure(uint source) { p.Source = source; Dispatch(0, p.N, 128); Dispatch(1, 8 * p.E, 128); }
        private void Transport(uint source) { p.Source = source; Dispatch(2, p.N, 128); }
        private void Apply(uint source, uint destination) { Pressure(source); Transport(13); p.Source = source; p.Destination = destination; Vector(5); }

        private void Upload(uint slot, double[] data, int length)
        {
            for (int i = 0; i < length; i++) vectorStage[i] = (float)data[i];
            gpu.Write(work, (ulong)slot * p.M * 4, vectorStage, 0, length);
        }

        private void Status(double[] state)
        {
            batch.Flush();
            gpu.Read(scalars, 0, statusStage);
            for (int i = 0; i < 16; i++) state[i] = statusStage[i];
        }

        public void Solve(double[] frozenField, double[] bq, double[] bu, double[] x, double[] du, double a, int limit, int batchSize,
            bool uploadFrozen, Func<bool> cancelled, out int iterations, out double residual)
        {
            if (uploadFrozen)
            {
                for (int i = 0; i < frozenStage.Length; i++) frozenStage[i] = (float)frozenField[i];
                gpu.Write(frozen, 0, frozenStage);
            }
            Upload(10, bq, (int)p.C); Upload(11, bu, 8 * e);
            var state = new double[16];
            var initial = new float[16]; initial[4] = initial[5] = initial[6] = 1;
            gpu.Write(scalars, 0, initial);
            p.A = (float)a; p.Force = 1;
            Transport(11); Vector(0); Reduce(0); p.Force = 0;
            for (int done = 0; done < limit;)
            {
                if (cancelled != null && cancelled()) { batch.Flush(); throw new OperationCanceledException(); }
                int end = Math.Min(limit, done + batchSize);
                for (; done < end; done++)
                {
                    Reduce(1); Vector(1); Apply(7, 4); Reduce(2); Vector(2); Reduce(3); Vector(3);
                    Dispatch(6, 1, 1); Apply(8, 6); Reduce(4); Vector(4);
                }
                Status(state);
                if (state[0] < 0) throw new InvalidOperationException("GPU BiCGStab breakdown status=" + state[0]);
                if (state[0] == 1) break;
            }
            p.Force = 1; Apply(0, 4); Reduce(5); Status(state);
            iterations = (int)state[1]; residual = Math.Sqrt(state[9]);
            if (state[0] != 1 || double.IsNaN(residual) || double.IsInfinity(residual))
                throw new InvalidOperationException("GPU true residual check failed: " + residual);
            Pressure(0); Vector(7); batch.Flush();
            gpu.Read(work, 0, xStage); gpu.Read(work, 12UL * p.M * 4, duStage);
            for (int i = 0; i < xStage.Length; i++) x[i] = xStage[i];
            for (int i = 0; i < duStage.Length; i++) du[i] = duStage[i];
        }

        public void InitializeDynamics(string shaderName, int[] donorCells, double[] geometry)
        {
            if (shaderName != "DynamicsVI.hlsl")
                throw new NotSupportedException("WebGPU backend implements the vector-invariant dynamics only (" + shaderName + ").");

            uint[] words = MemoryMarshal.Cast<double, uint>(geometry.AsSpan()).ToArray();
            donors = gpu.CreateStorage((ulong)donorCells.Length * 4); gpu.Write(donors, 0, donorCells);
            dynamicsGeometry = gpu.CreateStorage((ulong)words.Length * 4); gpu.Write(dynamicsGeometry, 0, words);
            ulong stateCount = 33UL * (ulong)n + 8UL * (ulong)e, scratchCount = 65UL * (ulong)n + 40UL * (ulong)e, outputCount = 26UL * (ulong)n + 8UL * (ulong)e;
            dynamicsState = gpu.CreateStorage(stateCount * 4); dynamicsScratch = gpu.CreateStorage(scratchCount * 4);
            dynamicsOutput = gpu.CreateStorage(outputCount * 4);
            var layout = gpu.CreateLayout("rrrrrwwu");
            dynamicsGroup = gpu.CreateBindGroup(layout, (mesh, (ulong)(6 * e + n + 1) * 4), (geo, (ulong)(2 * e + n + 16) * 4),
                (donors, (ulong)donorCells.Length * 4), (dynamicsGeometry, (ulong)words.Length * 4),
                (dynamicsState, stateCount * 4), (dynamicsScratch, scratchCount * 4), (dynamicsOutput, outputCount * 4),
                (batch.ParameterTable, (ulong)WebGpuContext.ParameterBlockBytes));
            var module = gpu.CreateShader(Shader("DynamicsVI.wgsl"), "DynamicsVI.wgsl");
            string[] entries = { "CellVelocity", "EdgeFlux", "MassColumns", "CellTendencies", "WindFinish" };
            for (int i = 0; i < entries.Length; i++) dynamicsPipelines[i] = gpu.CreatePipeline(module, layout, entries[i]);
        }

        public void Dynamics(float[] input, float[] output)
        {
            gpu.Write(dynamicsState, 0, input);
            uint[] lengths = { 8 * p.N, 8 * p.E, p.N, 8 * p.N, 8 * p.E };
            for (int i = 0; i < 5; i++) { batch.Add(dynamicsPipelines[i], dynamicsGroup, lengths[i], 128, p); }
            batch.Flush();
            gpu.Read(dynamicsOutput, 0, output);
        }

        public void InitializeSurface(float[] data)
        {
            if (surfacePipeline == IntPtr.Zero)
            {
                ulong staticBytes = (ulong)GpuWaveDevice.SurfaceStaticFields * (ulong)n * 4, inputBytes = (ulong)GpuWaveDevice.SurfaceInputFields * (ulong)n * 4;
                ulong outputBytes = (ulong)GpuWaveDevice.SurfaceOutputFields * (ulong)n * 4;
                surfaceStatic = gpu.CreateStorage(staticBytes); surfaceInput = gpu.CreateStorage(inputBytes);
                surfaceOutput = gpu.CreateStorage(outputBytes);
                ulong cloudBytes = 16UL * (ulong)n * 4, opticsBytes = 2UL * (ulong)n * 4;
                surfaceClouds = gpu.CreateStorage(cloudBytes); surfaceOptics = gpu.CreateStorage(opticsBytes);
                var layout = gpu.CreateLayout("rrwurw");
                surfaceGroup = gpu.CreateBindGroup(layout, (surfaceStatic, staticBytes), (surfaceInput, inputBytes),
                    (surfaceOutput, outputBytes), (surfaceBatch.ParameterTable, (ulong)WebGpuContext.ParameterBlockBytes),
                    (surfaceClouds, cloudBytes), (surfaceOptics, opticsBytes));
                surfacePipeline = gpu.CreatePipeline(gpu.CreateShader(Shader("Surface.wgsl"), "Surface.wgsl"), layout, "SurfaceStep");
            }

            gpu.Write(surfaceStatic, 0, data);
        }

        public void Surface(float[] input, float[] clouds, float[] output, double seconds, double clockSeconds, double opticalScale, double solarScale, uint longwaveMode)
        {
            gpu.Write(surfaceInput, 0, input);
            if (clouds != null)
            {
                gpu.Write(surfaceClouds, 0, clouds);
            }
            double days = clockSeconds / 86400.0, years = clockSeconds / (60 * 86400.0);
            surfaceBatch.Add(surfacePipeline, surfaceGroup, (uint)n, 128, new SurfaceParams
            {
                N = (uint)n, Refresh = clouds != null ? 1u : 0u, Pad1 = longwaveMode, SolarScale = (float)solarScale, Seconds = (float)seconds, DayProgress = (float)(days - Math.Floor(days)),
                YearProgress = (float)(years - Math.Floor(years)), OpticalScale = (float)opticalScale
            });
            surfaceBatch.Flush();
            gpu.Read(surfaceOutput, 0, output);
        }

        private float[][] residentDry = new float[2][];
        private double[][] residentMoist = new double[2][], residentTracer = new double[2][];

        public void ResidentInit(float[] dry, double[] moist, double[] tracer)
        {
            for (int bank = 0; bank < 2; bank++)
            { residentDry[bank] = (float[])dry.Clone(); residentMoist[bank] = (double[])moist.Clone(); residentTracer[bank] = (double[])tracer.Clone(); }
        }

        public void Dispose() => gpu.Dispose();
    }
}
