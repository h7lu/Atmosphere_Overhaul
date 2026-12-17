using System.Diagnostics;

namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        private WaveSolve waves;
        public int LastWaveIterations { get; private set; }
        public double LastWaveResidual { get; private set; }
        public double LastWaveSolveMs { get; private set; }
        public double LastMoistPhysicsMs { get; private set; }
        internal double LastWavePreparationMs, LastWaveStoreMs, LastImplicitCflMs, LastImplicitFinalizeMs;

        internal long WaveCpuAuditCount;
        internal double WaveCpuAuditMs;

        public int WaveIterationLimit { get; set; } = 160;
        private GpuWaveDevice gpuWaveDevice;
        internal MoistPhysics Moisture { get; private set; }
        internal void EnableMoisture() { Moisture = new MoistPhysics(this); }

        public void EnableGpuWaves(string directory)
        {
            if (gpuWaveDevice != null) throw new InvalidOperationException("GPU already enabled.");
            gpuWaveDevice = new GpuWaveDevice(this, directory);
        }
        public void ReleaseGpuWaves() { gpuWaveDevice?.Dispose(); gpuWaveDevice = null; }

        public void StepImplicit(float dt, CancellationToken cancellation)
            => StepImplicit(dt, cancellation, GlobalAtmosphereV2DryStepOptions.FullDry);

        internal bool UseArs232 = true;
        private const double ArsGamma = 0.29289321881345248, ArsDelta = -0.94280904158206337;
        private GlobalAtmosphereV2State arsStageState;

        internal void StepImplicit(float dt, CancellationToken cancellation, GlobalAtmosphereV2DryStepOptions options)
        {
            if (UseArs232) { StepArs232(dt, cancellation, options); return; }
            LastMoistPhysicsMs = 0;
            LastWavePreparationMs = LastWaveStoreMs = LastImplicitCflMs = LastImplicitFinalizeMs = 0;
            if (dt <= 0 || dt > 900) throw new ArgumentOutOfRangeException(nameof(dt));
            if (WaveIterationLimit < 1 || WaveIterationLimit > 1024) throw new ArgumentOutOfRangeException(nameof(WaveIterationLimit));
            cancellation.ThrowIfCancellationRequested();
            if (waves == null) waves = new WaveSolve(this);
            var dynamicsTimer = Stopwatch.StartNew();
            EvaluateRightHandSide(State, options, firstSurfacePressureTendency, firstThetaContentTendency, firstWindTendency);
            LastDynamicsMs = dynamicsTimer.Elapsed.TotalMilliseconds;
            var detailTimer = Stopwatch.StartNew();
            double hCfl = 0, vCfl = 0;
            for (int l = 0; l < GlobalAtmosphereV2Constants.LayerCount; l++)
            {
                for (int e = 0; e < Mesh.EdgeCount; e++)
                    hCfl = Math.Max(hCfl, Math.Abs(State.EdgeNormalWindMetersPerSecond[l * Mesh.EdgeCount + e]) * dt / Mesh.PrimalEdgeDistanceMeters[e]);
                for (int c = 0; c < Mesh.CellCount; c++)
                {
                    double flux = Math.Max(Math.Abs(VerticalMassFluxPascalsPerSecond[l * Mesh.CellCount + c]),
                        Math.Abs(VerticalMassFluxPascalsPerSecond[(l + 1) * Mesh.CellCount + c]));
                    vCfl = Math.Max(vCfl, flux * dt / (VerticalCoordinate.LayerDeltaB[l] * pressureDepthPascals[c]));
                }
            }
            if (hCfl > 0.9 || vCfl > 0.9)
                throw new InvalidOperationException("900s experiment exceeded explicit transport CFL: horizontal=" + hCfl + ", vertical=" + vCfl);
            LastImplicitCflMs += detailTimer.Elapsed.TotalMilliseconds; detailTimer.Restart();
            waves.Freeze();
            waves.FillRhs(dt, firstSurfacePressureTendency, firstThetaContentTendency, firstWindTendency);
            LastWavePreparationMs += detailTimer.Elapsed.TotalMilliseconds;
            var waveTimer = Stopwatch.StartNew();
            waves.Solve(dt, true, cancellation);
            double waveMs = waveTimer.Elapsed.TotalMilliseconds;
            int iterations = waves.Iterations; double residual = waves.Residual;
            detailTimer.Restart();
            waves.Store(predictorState);
            if (AutodriveCandidateChecks) ValidateAutodriveState(predictorState, dt);
            waves.RememberMoistPredictor();
            LastWaveStoreMs += detailTimer.Elapsed.TotalMilliseconds;
            dynamicsTimer.Restart();
            EvaluateRightHandSide(predictorState, options, secondSurfacePressureTendency, secondThetaContentTendency, secondWindTendency);
            LastDynamicsMs += dynamicsTimer.Elapsed.TotalMilliseconds;
            detailTimer.Restart();

            waves.CorrectorRhs(dt, firstSurfacePressureTendency, firstThetaContentTendency, firstWindTendency,
                secondSurfacePressureTendency, secondThetaContentTendency, secondWindTendency);
            LastWavePreparationMs += detailTimer.Elapsed.TotalMilliseconds;
            waveTimer.Restart();
            waves.Solve(0.5 * dt, false, cancellation);
            waveMs += waveTimer.Elapsed.TotalMilliseconds;
            detailTimer.Restart();
            waves.Store(correctorState);
            if (AutodriveCandidateChecks) ValidateAutodriveState(correctorState, dt);
            LastWaveStoreMs += detailTimer.Elapsed.TotalMilliseconds;
            waves.PrepareMoisture(dt, cancellation);

            if (AutodriveCandidateChecks) ValidateAutodriveTemperature(correctorState);
            cancellation.ThrowIfCancellationRequested();
            detailTimer.Restart();
            Array.Copy(correctorState.SurfacePressurePascals, State.SurfacePressurePascals, Mesh.CellCount);
            Array.Copy(correctorState.PotentialTemperatureKelvin, State.PotentialTemperatureKelvin, State.PotentialTemperatureKelvin.Length);
            Array.Copy(correctorState.EdgeNormalWindMetersPerSecond, State.EdgeNormalWindMetersPerSecond, State.EdgeNormalWindMetersPerSecond.Length);
            State.ElapsedSeconds += dt;
            Moisture?.Commit();
            LastEffectiveInternalTimeStepSeconds = dt;
            LastWaveIterations = iterations + waves.Iterations;
            LastWaveResidual = Math.Max(residual, waves.Residual);
            LastWaveSolveMs = waveMs;
            ReconstructHydrostaticState();
            LastImplicitFinalizeMs += detailTimer.Elapsed.TotalMilliseconds;
        }

        private void StepArs232(float dt, CancellationToken cancellation, GlobalAtmosphereV2DryStepOptions options)
        {
            LastMoistPhysicsMs = 0;
            LastWavePreparationMs = LastWaveStoreMs = LastImplicitCflMs = LastImplicitFinalizeMs = 0;
            if (dt <= 0 || dt > 900) throw new ArgumentOutOfRangeException(nameof(dt));
            if (WaveIterationLimit < 1 || WaveIterationLimit > 1024) throw new ArgumentOutOfRangeException(nameof(WaveIterationLimit));
            cancellation.ThrowIfCancellationRequested();
            if (waves == null) waves = new WaveSolve(this);
            if (arsStageState == null) arsStageState = new GlobalAtmosphereV2State(Mesh.CellCount, Mesh.EdgeCount);
            double h = dt;

            var dynamicsTimer = Stopwatch.StartNew();
            EvaluateRightHandSide(State, options, firstSurfacePressureTendency, firstThetaContentTendency, firstWindTendency);
            LastDynamicsMs = dynamicsTimer.Elapsed.TotalMilliseconds;
            var detailTimer = Stopwatch.StartNew();
            double hCfl = 0, vCfl = 0;
            for (int l = 0; l < GlobalAtmosphereV2Constants.LayerCount; l++)
            {
                for (int e = 0; e < Mesh.EdgeCount; e++)
                    hCfl = Math.Max(hCfl, Math.Abs(State.EdgeNormalWindMetersPerSecond[l * Mesh.EdgeCount + e]) * dt / Mesh.PrimalEdgeDistanceMeters[e]);
                for (int c = 0; c < Mesh.CellCount; c++)
                {
                    double flux = Math.Max(Math.Abs(VerticalMassFluxPascalsPerSecond[l * Mesh.CellCount + c]),
                        Math.Abs(VerticalMassFluxPascalsPerSecond[(l + 1) * Mesh.CellCount + c]));
                    vCfl = Math.Max(vCfl, flux * dt / (VerticalCoordinate.LayerDeltaB[l] * pressureDepthPascals[c]));
                }
            }
            if (hCfl > 0.9 || vCfl > 0.9)
                throw new InvalidOperationException("900s experiment exceeded explicit transport CFL: horizontal=" + hCfl + ", vertical=" + vCfl);
            LastImplicitCflMs += detailTimer.Elapsed.TotalMilliseconds; detailTimer.Restart();

            waves.Freeze();
            waves.FillRhs(ArsGamma * h, firstSurfacePressureTendency, firstThetaContentTendency, firstWindTendency);
            LastWavePreparationMs += detailTimer.Elapsed.TotalMilliseconds;
            var waveTimer = Stopwatch.StartNew();
            waves.Solve(ArsGamma * h, true, cancellation);
            double waveMs = waveTimer.Elapsed.TotalMilliseconds;
            int iterations = waves.Iterations; double residual = waves.Residual;
            detailTimer.Restart();
            waves.Store(predictorState);
            waves.RememberStage();
            if (AutodriveCandidateChecks) ValidateAutodriveState(predictorState, dt);
            LastWaveStoreMs += detailTimer.Elapsed.TotalMilliseconds;
            dynamicsTimer.Restart();
            EvaluateRightHandSide(predictorState, options, secondSurfacePressureTendency, secondThetaContentTendency, secondWindTendency);
            LastDynamicsMs += dynamicsTimer.Elapsed.TotalMilliseconds;

            detailTimer.Restart();
            waves.ArsStageThreeRhs(h, ArsGamma, ArsDelta, firstSurfacePressureTendency, firstThetaContentTendency, firstWindTendency,
                secondSurfacePressureTendency, secondThetaContentTendency, secondWindTendency);
            LastWavePreparationMs += detailTimer.Elapsed.TotalMilliseconds;
            waveTimer.Restart();
            waves.Solve(ArsGamma * h, false, cancellation);
            waveMs += waveTimer.Elapsed.TotalMilliseconds;
            detailTimer.Restart();
            waves.Store(arsStageState);
            if (AutodriveCandidateChecks) ValidateAutodriveState(arsStageState, dt);
            LastWaveStoreMs += detailTimer.Elapsed.TotalMilliseconds;
            dynamicsTimer.Restart();
            EvaluateRightHandSide(arsStageState, options, thirdSurfacePressureTendency, thirdThetaContentTendency, thirdWindTendency);
            LastDynamicsMs += dynamicsTimer.Elapsed.TotalMilliseconds;

            detailTimer.Restart();
            waves.ArsFinalIncrement(h, ArsGamma, secondSurfacePressureTendency, secondThetaContentTendency, secondWindTendency,
                thirdSurfacePressureTendency, thirdThetaContentTendency, thirdWindTendency);
            waves.Store(correctorState);
            if (AutodriveCandidateChecks) ValidateAutodriveState(correctorState, dt);
            LastWaveStoreMs += detailTimer.Elapsed.TotalMilliseconds;
            if (Moisture != null)
            {
                var moistTimer = Stopwatch.StartNew();
                try { Moisture.PrepareStages(State, predictorState, 1 - ArsGamma, arsStageState, ArsGamma, correctorState, dt, cancellation); }
                finally { LastMoistPhysicsMs = moistTimer.Elapsed.TotalMilliseconds; }
            }
            if (AutodriveCandidateChecks) ValidateAutodriveTemperature(correctorState);
            cancellation.ThrowIfCancellationRequested();
            detailTimer.Restart();
            Array.Copy(correctorState.SurfacePressurePascals, State.SurfacePressurePascals, Mesh.CellCount);
            Array.Copy(correctorState.PotentialTemperatureKelvin, State.PotentialTemperatureKelvin, State.PotentialTemperatureKelvin.Length);
            Array.Copy(correctorState.EdgeNormalWindMetersPerSecond, State.EdgeNormalWindMetersPerSecond, State.EdgeNormalWindMetersPerSecond.Length);
            State.ElapsedSeconds += dt;
            Moisture?.Commit();
            LastEffectiveInternalTimeStepSeconds = dt;
            LastWaveIterations = iterations + waves.Iterations;
            LastWaveResidual = Math.Max(residual, waves.Residual);
            LastWaveSolveMs = waveMs;
            ReconstructHydrostaticState();
            LastImplicitFinalizeMs += detailTimer.Elapsed.TotalMilliseconds;
        }

        private sealed class WaveSolve
        {
            private double[] moistPredictorIncrement;
            public void RememberMoistPredictor()
            {
                if (core.Moisture == null) return;
                if (moistPredictorIncrement == null) moistPredictorIncrement = new double[du.Length];
                Array.Copy(du, moistPredictorIncrement, du.Length);
            }
            public void PrepareMoisture(double dt, CancellationToken cancellation)
            {
                if (core.Moisture == null) return;
                var timer = Stopwatch.StartNew();
                try { core.Moisture.Prepare(core.State, core.predictorState, core.correctorState,
                    moistPredictorIncrement, du, dt, cancellation); }
                finally { core.LastMoistPhysicsMs = timer.Elapsed.TotalMilliseconds; }
            }
            private readonly GlobalAtmosphereV2DryCore core;
            private readonly int n, e, levels, count;
            private const double QScale = 300;
            private readonly double[] bq, bu, x, du, rhs, r, shadow, p, v, s, t, temp;
            private readonly double[] windWork, thermoWork, phi, alphaDelta, hd, qd;
            private readonly double[] exner, temperature, pressure, logCenter, logDepth, centerDerivative, depthDerivative, alpha;
            private readonly double[] diagonal, phat, shat, geometry;
            private double[] gpuFrozen;
            private long lastGpuAuditDay = long.MinValue;
            public int Iterations; public double Residual;
            public WaveSolve(GlobalAtmosphereV2DryCore core)
            {
                this.core = core; n = core.Mesh.CellCount; e = core.Mesh.EdgeCount;
                levels = GlobalAtmosphereV2Constants.LayerCount; count = (levels + 1) * n;
                bq = new double[count]; bu = new double[levels * e]; x = new double[count]; du = new double[levels * e];
                rhs = new double[count]; r = new double[count]; shadow = new double[count]; p = new double[count];
                v = new double[count]; s = new double[count]; t = new double[count]; temp = new double[count];
                windWork = new double[levels * e]; thermoWork = new double[count];
                phi = new double[levels * n]; alphaDelta = new double[levels * n]; hd = new double[levels * n]; qd = new double[levels * n];
                exner = new double[levels * n]; temperature = new double[levels * n]; pressure = new double[levels * n];
                logCenter = new double[levels * n]; logDepth = new double[levels * n];
                centerDerivative = new double[levels * n]; depthDerivative = new double[levels * n]; alpha = new double[levels * n];
                diagonal = new double[count]; phat = new double[count]; shat = new double[count]; geometry = new double[n];
                for (int c = 0; c < n; c++)
                    for (int slot = core.Mesh.CellEdgeOffsets[c]; slot < core.Mesh.CellEdgeOffsets[c + 1]; slot++)
                    {
                        int edge = core.Mesh.CellEdgeIds[slot];
                        geometry[c] += core.Mesh.DualEdgeLengthMeters[edge]
                            / ((double)core.Mesh.PrimalEdgeDistanceMeters[edge] * core.Mesh.CellAreaSquareMeters[c]);
                    }
            }
            public void Freeze()
            {
                var coord = core.VerticalCoordinate;
                double gas = GlobalAtmosphereV2Constants.GasConstantDryAir;
                double kappa = gas / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
                V2Parallel.For(n, c =>
                {
                    for (int l = 0; l < levels; l++)
                    {
                        int i = l * n + c; double ps = core.State.SurfacePressurePascals[c];
                        double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps;
                        double pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                        double pc = 0.5 * (pu + pl), bc = coord.LayerCenterB[l];
                        pressure[i] = pc; exner[i] = Math.Pow(pc / 100000, kappa);
                        temperature[i] = core.State.PotentialTemperatureKelvin[i] * exner[i];
                        alpha[i] = gas * temperature[i] / pc;
                        logCenter[i] = Math.Log(pl / pc); logDepth[i] = Math.Log(pl / pu);
                        centerDerivative[i] = coord.InterfaceB[l + 1] / pl - bc / pc;
                        depthDerivative[i] = coord.InterfaceB[l + 1] / pl - coord.InterfaceB[l] / pu;
                    }
                });
                if (core.gpuWaveDevice != null)
                {
                    if (gpuFrozen == null) gpuFrozen = new double[73 * n];
                    V2Parallel.For(n, c => gpuFrozen[c] = core.State.SurfacePressurePascals[c]);
                    V2Parallel.For(levels * n, i => gpuFrozen[n + i] = core.State.PotentialTemperatureKelvin[i]);
                    var fields = new[] { exner, temperature, pressure, logCenter, logDepth, centerDerivative, depthDerivative, alpha };
                    for (int f = 0; f < fields.Length; f++) Array.Copy(fields[f], 0, gpuFrozen, n + (f + 1) * levels * n, levels * n);
                }
            }
            public void FillRhs(double dt, float[] ps, float[] q, float[] wind)
            {
                V2Parallel.For(n, c => bq[c] = dt * ps[c]);
                V2Parallel.For(q.Length, i => bq[n + i] = dt * q[i] / QScale);
                V2Parallel.For(bu.Length, i => bu[i] = dt * wind[i]);
            }
            private double[] stageX, stageDu;
            public void RememberStage()
            {
                if (stageX == null) { stageX = new double[x.Length]; stageDu = new double[du.Length]; }
                Array.Copy(x, stageX, x.Length); Array.Copy(du, stageDu, du.Length);
            }

            public void ArsStageThreeRhs(double h, double gamma, double delta, float[] ps1, float[] q1, float[] u1,
                float[] ps2, float[] q2, float[] u2)
            {
                Pressure(stageX, windWork); Transport(stageDu, thermoWork);
                double linear = delta - gamma;
                V2Parallel.For(n, c => bq[c] = h * (delta * ps1[c] + (1 - delta) * (double)ps2[c] + linear * thermoWork[c]));
                V2Parallel.For(q1.Length, i => bq[n + i] = h * ((delta * q1[i] + (1 - delta) * (double)q2[i]) / QScale + linear * thermoWork[n + i]));
                V2Parallel.For(bu.Length, i => bu[i] = h * (delta * u1[i] + (1 - delta) * (double)u2[i] + linear * windWork[i]));
            }

            public void ArsFinalIncrement(double h, double gamma, float[] ps2, float[] q2, float[] u2, float[] ps3, float[] q3, float[] u3)
            {
                V2Parallel.For(n, c => x[c] = h * ((1 - gamma) * ps2[c] + gamma * (double)ps3[c]));
                V2Parallel.For(q2.Length, i => x[n + i] = h * ((1 - gamma) * q2[i] + gamma * (double)q3[i]) / QScale);
                V2Parallel.For(du.Length, i => du[i] = h * ((1 - gamma) * u2[i] + gamma * (double)u3[i]));
            }
            public void CorrectorRhs(double dt, float[] ps1, float[] q1, float[] u1, float[] ps2, float[] q2, float[] u2)
            {
                Pressure(x, windWork); Transport(du, thermoWork);
                V2Parallel.For(n, c => bq[c] = 0.5 * dt * (ps1[c] + (double)ps2[c] - thermoWork[c]));
                V2Parallel.For(q1.Length, i => bq[n + i] = 0.5 * dt * ((q1[i] + (double)q2[i]) / QScale - thermoWork[n + i]));
                V2Parallel.For(bu.Length, i => bu[i] = 0.5 * dt * (u1[i] + (double)u2[i] - windWork[i]));
            }
            private void Pressure(double[] q, double[] output)
            {
                double gas = GlobalAtmosphereV2Constants.GasConstantDryAir, kappa = gas / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
                var coord = core.VerticalCoordinate; var mesh = core.Mesh;
                V2Parallel.For(n, c =>
                {
                    double lowerPhi = 0, depth = (double)core.State.SurfacePressurePascals[c] - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
                    for (int l = levels - 1; l >= 0; l--)
                    {
                        int i = l * n + c; double theta = core.State.PotentialTemperatureKelvin[i], db = coord.LayerDeltaB[l];
                        double thetaDelta = (QScale * q[n + i] - db * theta * q[c]) / (db * depth);
                        double td = exner[i] * thetaDelta + temperature[i] * kappa * coord.LayerCenterB[l] * q[c] / pressure[i];
                        phi[i] = lowerPhi + gas * (td * logCenter[i] + temperature[i] * centerDerivative[i] * q[c]);
                        lowerPhi += gas * (td * logDepth[i] + temperature[i] * depthDerivative[i] * q[c]);
                        alphaDelta[i] = gas * td / pressure[i] - alpha[i] * coord.LayerCenterB[l] * q[c] / pressure[i];
                    }
                });
                V2Parallel.For(levels * e, i =>
                {
                    int l = i / e, edge = i % e, a = mesh.EdgeCellA[edge], b = mesh.EdgeCellB[edge];
                    int ia = l * n + a, ib = l * n + b; double d = mesh.PrimalEdgeDistanceMeters[edge];
                    double baseGradient = ((double)core.State.SurfacePressurePascals[b] - core.State.SurfacePressurePascals[a]) / d;
                    output[i] = -(phi[ib] - phi[ia]) / d - 0.5 * coord.LayerCenterB[l]
                        * ((alphaDelta[ia] + alphaDelta[ib]) * baseGradient + (alpha[ia] + alpha[ib]) * (q[b] - q[a]) / d);
                });
            }
            private void Transport(double[] wind, double[] output)
            {
                var mesh = core.Mesh; var coord = core.VerticalCoordinate; var state = core.State;
                V2Parallel.For(n, c =>
                {
                    double total = 0;
                    for (int l = 0; l < levels; l++)
                    {
                        double massFlux = 0, thetaFlux = 0;
                        for (int slot = mesh.CellEdgeOffsets[c]; slot < mesh.CellEdgeOffsets[c + 1]; slot++)
                        {
                            int edge = mesh.CellEdgeIds[slot], a = mesh.EdgeCellA[edge], b = mesh.EdgeCellB[edge];
                            double depth = 0.5 * ((double)state.SurfacePressurePascals[a] + state.SurfacePressurePascals[b]) - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
                            double flux = mesh.CellEdgeSigns[slot] * (double)mesh.DualEdgeLengthMeters[edge]
                                * wind[l * e + edge] * coord.LayerDeltaB[l] * depth;
                            massFlux += flux;
                            thetaFlux += flux * 0.5 * ((double)state.PotentialTemperatureKelvin[l * n + a] + state.PotentialTemperatureKelvin[l * n + b]);
                        }
                        hd[l * n + c] = massFlux / mesh.CellAreaSquareMeters[c];
                        qd[l * n + c] = thetaFlux / mesh.CellAreaSquareMeters[c];
                        total += hd[l * n + c];
                    }
                    output[c] = -total;
                    double upper = 0;
                    for (int l = 0; l < levels; l++)
                    {
                        double lower = upper - coord.LayerDeltaB[l] * output[c] - hd[l * n + c];
                        double upperTheta = l == 0 ? 0 : 0.5 * ((double)state.PotentialTemperatureKelvin[(l - 1) * n + c] + state.PotentialTemperatureKelvin[l * n + c]);
                        double lowerTheta = l == levels - 1 ? 0 : 0.5 * ((double)state.PotentialTemperatureKelvin[(l + 1) * n + c] + state.PotentialTemperatureKelvin[l * n + c]);
                        output[n + l * n + c] = (-qd[l * n + c] - lower * lowerTheta + upper * upperTheta) / QScale;
                        upper = lower;
                    }
                });
            }
            private void Apply(double[] input, double[] output, double a)
            {
                Pressure(input, windWork); Transport(windWork, thermoWork);
                for (int i = 0; i < count; i++) output[i] = input[i] - a * a * thermoWork[i];
            }
            private static double Dot(double[] a, double[] b)
            { double sum = 0; for (int i = 0; i < a.Length; i++) sum += a[i] * b[i]; return sum; }

            public void Solve(double a, bool uploadFrozen, CancellationToken cancellation)
            {
                if (core.gpuWaveDevice != null)
                {
                    core.gpuWaveDevice.Solve(gpuFrozen, bq, bu, x, du, a, core.WaveIterationLimit, uploadFrozen,
                        cancellation, out int iterations, out double residual);
                    long day = (long)(core.State.ElapsedSeconds / 86400);
                    double checkedResidual = 0;
                    if (day != lastGpuAuditDay)
                    {
                        var auditTimer = Stopwatch.StartNew();

                        Transport(bu, thermoWork);
                        for (int i = 0; i < count; i++) rhs[i] = bq[i] + a * thermoWork[i];
                        Apply(x, temp, a);
                        for (int i = 0; i < count; i++) temp[i] = rhs[i] - temp[i];
                        checkedResidual = Math.Sqrt(Dot(temp, temp)) / Math.Max(Math.Sqrt(Dot(rhs, rhs)), 1e-12);
                        core.WaveCpuAuditMs += auditTimer.Elapsed.TotalMilliseconds; core.WaveCpuAuditCount++;
                        if (double.IsNaN(checkedResidual) || checkedResidual > GlobalAtmosphereV2DryCore.IndependentWaveAuditTolerance)
                            throw new InvalidOperationException("GPU result failed independent CPU residual check: " + checkedResidual);
                        lastGpuAuditDay = day;
                    }
                    Iterations = iterations; Residual = Math.Max(residual, checkedResidual);
                    return;
                }
                for (int i = 0; i < count; i++) diagonal[i] = 1;
                Transport(bu, thermoWork);
                for (int i = 0; i < count; i++) rhs[i] = bq[i] + a * thermoWork[i];
                Array.Clear(x, 0, count); Array.Copy(rhs, r, count); Array.Copy(r, shadow, count);
                Array.Clear(p, 0, count); Array.Clear(v, 0, count);
                double norm = Math.Sqrt(Dot(rhs, rhs)), tolerance = 1e-7 * Math.Max(norm, 1e-12);
                double oldRho = 1, alphaK = 1, omega = 1;
                Iterations = 0;
                for (; Iterations < core.WaveIterationLimit && Math.Sqrt(Dot(r, r)) > tolerance;)
                {
                    cancellation.ThrowIfCancellationRequested(); Iterations++;
                    double rho = Dot(shadow, r);
                    if (Math.Abs(rho) < 1e-280 || Math.Abs(omega) < 1e-280) throw new InvalidOperationException("Wave BiCGStab breakdown.");
                    double beta = (rho / oldRho) * (alphaK / omega);
                    for (int i = 0; i < count; i++) p[i] = r[i] + beta * (p[i] - omega * v[i]);
                    for (int i = 0; i < count; i++) phat[i] = p[i] / diagonal[i];
                    Apply(phat, v, a);
                    double denominator = Dot(shadow, v);
                    if (Math.Abs(denominator) < 1e-280) throw new InvalidOperationException("Wave BiCGStab singular direction.");
                    alphaK = rho / denominator;
                    for (int i = 0; i < count; i++) s[i] = r[i] - alphaK * v[i];
                    if (Math.Sqrt(Dot(s, s)) <= tolerance)
                    { for (int i = 0; i < count; i++) x[i] += alphaK * phat[i]; break; }
                    for (int i = 0; i < count; i++) shat[i] = s[i] / diagonal[i];
                    Apply(shat, t, a);
                    double tt = Dot(t, t);
                    if (tt < 1e-280) throw new InvalidOperationException("Wave BiCGStab zero direction.");
                    omega = Dot(t, s) / tt;
                    for (int i = 0; i < count; i++) { x[i] += alphaK * phat[i] + omega * shat[i]; r[i] = s[i] - omega * t[i]; }
                    oldRho = rho;
                }
                Apply(x, temp, a);
                for (int i = 0; i < count; i++) temp[i] = rhs[i] - temp[i];
                Residual = Math.Sqrt(Dot(temp, temp)) / Math.Max(norm, 1e-12);
                if (double.IsNaN(Residual) || Residual > 2e-7) throw new InvalidOperationException("Wave solve failed true residual check: " + Residual);
                Pressure(x, windWork);
                for (int i = 0; i < du.Length; i++) du[i] = bu[i] + a * windWork[i];
            }
            public void Store(GlobalAtmosphereV2State target)
            {
                V2Parallel.For(n, c =>
                {
                    float ps = (float)(core.State.SurfacePressurePascals[c] + x[c]);
                    float newDepth = ValidatePressureDepth(ps);
                    double oldDepth = (double)core.State.SurfacePressurePascals[c] - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
                    for (int l = 0; l < levels; l++)
                    {
                        int i = l * n + c; double db = core.VerticalCoordinate.LayerDeltaB[l];
                        target.PotentialTemperatureKelvin[i] = ValidatePotentialTemperature((float)
                            ((db * oldDepth * core.State.PotentialTemperatureKelvin[i] + QScale * x[n + i]) / (db * newDepth)));
                    }
                    target.SurfacePressurePascals[c] = ps;
                });
                V2Parallel.For(du.Length, i =>
                {
                    float wind = (float)(core.State.EdgeNormalWindMetersPerSecond[i] + du[i]);
                    if (float.IsNaN(wind) || float.IsInfinity(wind)) throw new InvalidOperationException("Non-finite implicit wind.");
                    target.EdgeNormalWindMetersPerSecond[i] = wind;
                });
            }
        }
    }
}
