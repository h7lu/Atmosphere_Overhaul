namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class MoistPhysics
    {
        public const double PhysicalLatentHeat = 2.5e6;
        public const double DefaultLatentHeatingFraction = 0.6553;
        public double LatentHeatingFraction { get; private set; } = DefaultLatentHeatingFraction;
        public double LatentHeat => PhysicalLatentHeat * LatentHeatingFraction;

        public bool FullSurfaceLatent = true;

        public bool MoistConvection;
        public double ConvectionSeconds = 7200, ConvectionHumidity = 0.8, ConvectionBoundaryHumidity = 0.85, DetrainFraction = 0.3;

        public double SurfaceLatentHeat => FullSurfaceLatent ? PhysicalLatentHeat : LatentHeat;
        private static readonly double Gravity = GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared;
        private static readonly double Rd = GlobalAtmosphereV2Constants.GasConstantDryAir;
        private static readonly double Cp = GlobalAtmosphereV2Constants.SpecificHeatDryAir;
        private readonly GlobalAtmosphereV2DryCore core;
        private readonly int n, e, size;
        public double[] Vapor { get; private set; }
        public double[] Cloud { get; private set; }
        public readonly double[] SurfaceTemperature;

        public readonly double[] SurfaceDeepTemperature, SurfaceLandTemperature, SurfaceSeaTemperature, SurfaceSeaDeepTemperature, SurfaceIceTemperature;

        public readonly double[] RainKg;
        private double[] nextVapor, nextCloud;
        private readonly double[] sedimentation;
        private readonly double[] horizontal, endHorizontal, vertical, carrier, net, outgoing, dv, dc, rain;
        private readonly double[] horizontalVapor, horizontalCloud, verticalVapor, verticalCloud, columnMismatch;
        private readonly double[] columnEvaporation, columnPrecipitation, columnCondensation, columnReevaporation;
        private readonly double[] columnDryWork, columnPhaseResidual;
        public double InitialWater { get; private set; }
        public double Evaporated { get; private set; }
        public double Precipitated { get; private set; }
        public double Condensed { get; private set; }
        public double Reevaporated { get; private set; }
        public double LatentDryWorkJ { get; private set; }
        public double PhaseResidualJ { get; private set; }
        public double MaxCarrierMismatch { get; private set; }
        public int MaxTransportCycles { get; private set; }
        public bool SourcesEnabled = true;
        private double evaporation, precipitation, condensation, reevaporation, dryWork, phaseResidual, mismatch, boostWork;
        private readonly double[] columnBoost;

        internal float[] LatentBoost;

        private double committedBoostWork;
        internal double TakeBoostWork() { double w = committedBoostWork; committedBoostWork = 0; return w; }
        private int cycles;

        public MoistPhysics(GlobalAtmosphereV2DryCore core)
        {
            this.core = core; n = core.Mesh.CellCount; e = core.Mesh.EdgeCount; size = 8 * n;
            Vapor = new double[size]; Cloud = new double[size];
            nextVapor = new double[size]; nextCloud = new double[size]; sedimentation = new double[size];
            horizontal = new double[8 * e]; endHorizontal = new double[8 * e]; vertical = new double[9 * n];
            horizontalVapor = new double[8 * e]; horizontalCloud = new double[8 * e];
            verticalVapor = new double[9 * n]; verticalCloud = new double[9 * n]; columnMismatch = new double[n];
            carrier = new double[size]; net = new double[size]; outgoing = new double[size];
            dv = new double[size]; dc = new double[size]; rain = new double[n]; RainKg = new double[n];
            columnEvaporation = new double[n]; columnPrecipitation = new double[n];
            columnCondensation = new double[n]; columnReevaporation = new double[n];
            columnDryWork = new double[n]; columnPhaseResidual = new double[n]; columnBoost = new double[n];
            SurfaceTemperature = new double[n]; SurfaceDeepTemperature = new double[n];
            SurfaceLandTemperature = new double[n]; SurfaceSeaTemperature = new double[n]; SurfaceSeaDeepTemperature = new double[n];
            SurfaceIceTemperature = new double[n];
            core.ReconstructHydrostaticState();
            for (int c = 0; c < n; c++)
            {
                SurfaceTemperature[c] = SurfaceDeepTemperature[c] = SurfaceLandTemperature[c] = SurfaceSeaTemperature[c]
                    = SurfaceSeaDeepTemperature[c] = SurfaceIceTemperature[c] = core.LayerTemperatureKelvin[7 * n + c] + 2;
                for (int l = 0; l < 8; l++)
                {
                    int i = l * n + c;
                    Vapor[i] = Mass(core.State, l, c) * (0.35 + 0.45 * core.VerticalCoordinate.LayerCenterB[l])
                        * Saturation(core.LayerTemperatureKelvin[i], core.LayerCenterPressurePascals[i]);
                }
            }
            InitialWater = Sum(Vapor) + Sum(Cloud);
        }

        internal void SetLatentHeatingFraction(double value)
        {
            if (!Finite(value) || value < 0 || value > 1.25) throw new ArgumentOutOfRangeException(nameof(value));
            LatentHeatingFraction = value;
        }

        public double Mass(GlobalAtmosphereV2State state, int layer, int cell) => core.Mesh.CellAreaSquareMeters[cell]
            * core.VerticalCoordinate.LayerDeltaB[layer] * ((double)state.SurfacePressurePascals[cell] - 5000) / Gravity;

        public static double Saturation(double temperature, double pressure)
        {
            if (!Finite(temperature) || temperature < 120 || temperature > 400 || !Finite(pressure) || pressure <= 0)
                throw new InvalidOperationException("Moist thermodynamic state outside the liquid-water experiment domain.");
            double tc = temperature - 273.15;
            double es = 610.94 * Math.Exp(17.625 * tc / (tc + 243.04));
            if (es >= pressure * 0.5) throw new InvalidOperationException("Moist dilute-vapor assumption exceeded.");
            return 0.622 * es / (pressure - es);
        }

        internal static double CloudCoverage(double liquidMillimeters) => 1 - Math.Exp(-Math.Max(0, liquidMillimeters) / 0.1);

        internal static double CloudResidenceSeconds(double temperatureKelvin)
        {
            double phase = Math.Max(0, Math.Min(1, (temperatureKelvin - 233.15) / 40.0));
            return 30 * 3600 * Math.Exp(Math.Log(0.1) * phase);
        }

        internal bool Precipitation = true;
        internal const double LiquidAutoconversionThreshold = 1e-4, IceAutoconversionThreshold = 2e-5, PrecipitationEvaporationPerLayer = 0.3;
        internal static double AutoconversionSeconds(double temperatureKelvin)
        {
            double phase = Math.Max(0, Math.Min(1, (temperatureKelvin - 238.15) / 35.0));
            return 3 * 3600 * Math.Exp(Math.Log(1.0 / 6) * phase);
        }

        internal static double CloudSedimentationFraction(double temperatureKelvin, double dtSeconds) =>
            1 - Math.Exp(-dtSeconds / CloudResidenceSeconds(temperatureKelvin));

        public void PrepareStages(GlobalAtmosphereV2State old, GlobalAtmosphereV2State stage2, double weight2,
            GlobalAtmosphereV2State stage3, double weight3, GlobalAtmosphereV2State candidate, double dt, CancellationToken cancel)
            => PrepareCore(old, stage2, candidate, null, null, dt, cancel, stage3, weight2, weight3);

        public void Prepare(GlobalAtmosphereV2State old, GlobalAtmosphereV2State predictor,
            GlobalAtmosphereV2State candidate, double[] predictorDu, double[] correctorDu, double dt, CancellationToken cancel)
            => PrepareCore(old, predictor, candidate, predictorDu, correctorDu, dt, cancel, null, 0, 0);

        private void PrepareCore(GlobalAtmosphereV2State old, GlobalAtmosphereV2State predictor,
            GlobalAtmosphereV2State candidate, double[] predictorDu, double[] correctorDu, double dt, CancellationToken cancel,
            GlobalAtmosphereV2State stage3, double weight2, double weight3)
        {
            evaporation = precipitation = condensation = reevaporation = dryWork = phaseResidual = mismatch = boostWork = 0;
            Array.Clear(net, 0, size); Array.Clear(outgoing, 0, size); Array.Clear(rain, 0, n); Array.Clear(dv, 0, size);
            Array.Copy(Vapor, nextVapor, size); Array.Copy(Cloud, nextCloud, size);
            var mesh = core.Mesh; var coord = core.VerticalCoordinate;

            V2Parallel.For(8 * e, i =>
            {
                int l = i / e, edge = i % e, a = mesh.EdgeCellA[edge], b = mesh.EdgeCellB[edge];
                double depth0 = 0.5 * ((double)old.SurfacePressurePascals[a] + old.SurfacePressurePascals[b]) - 5000;
                double depthP = 0.5 * ((double)predictor.SurfacePressurePascals[a] + predictor.SurfacePressurePascals[b]) - 5000;
                double flux;
                if (stage3 != null)
                {
                    double depth3 = 0.5 * ((double)stage3.SurfacePressurePascals[a] + stage3.SurfacePressurePascals[b]) - 5000;
                    flux = dt * coord.LayerDeltaB[l] * mesh.DualEdgeLengthMeters[edge] / Gravity
                        * (weight2 * depthP * predictor.EdgeNormalWindMetersPerSecond[i] + weight3 * depth3 * stage3.EdgeNormalWindMetersPerSecond[i]);
                }
                else
                    flux = 0.5 * dt * coord.LayerDeltaB[l] * mesh.DualEdgeLengthMeters[edge] / Gravity
                        * (depth0 * (old.EdgeNormalWindMetersPerSecond[i] + correctorDu[i] - predictorDu[i])
                           + depthP * predictor.EdgeNormalWindMetersPerSecond[i]);
                if (!Finite(flux)) throw new InvalidOperationException("Non-finite moist carrier flux.");
                horizontal[i] = flux;
                double endDepth = 0.5 * ((double)candidate.SurfacePressurePascals[a] + candidate.SurfacePressurePascals[b]) - 5000;
                endHorizontal[i] = dt * coord.LayerDeltaB[l] * mesh.DualEdgeLengthMeters[edge] / Gravity
                    * endDepth * candidate.EdgeNormalWindMetersPerSecond[i];
                if (Math.Abs(candidate.EdgeNormalWindMetersPerSecond[i]) * dt / mesh.PrimalEdgeDistanceMeters[edge] > 0.9)
                    throw new InvalidOperationException("Moist candidate horizontal CFL exceeded.");
            });
            cancel.ThrowIfCancellationRequested();
            V2Parallel.For(size, i =>
            {
                int l = i / n, c = i % n; double change = 0, leaving = 0, endChange = 0;
                for (int slot = mesh.CellEdgeOffsets[c]; slot < mesh.CellEdgeOffsets[c + 1]; slot++)
                {
                    int edge = mesh.CellEdgeIds[slot]; double flux = horizontal[l * e + edge];
                    bool cellA = mesh.EdgeCellA[edge] == c;
                    change += cellA ? -flux : flux;
                    if ((flux >= 0 && cellA) || (flux < 0 && !cellA)) leaving += Math.Abs(flux);
                    double endFlux = endHorizontal[l * e + edge]; endChange += cellA ? -endFlux : endFlux;
                }
                net[i] = change; outgoing[i] = leaving; dv[i] = endChange;
            });

            V2Parallel.For(n, c =>
            {
                double localMismatch = 0;
                double endColumn = 0; for (int l = 0; l < 8; l++) endColumn += dv[l * n + c];
                double endUpper = 0;
                for (int l = 0; l < 8; l++)
                {
                    double endLower = l == 7 ? 0 : endUpper + dv[l * n + c] - coord.LayerDeltaB[l] * endColumn;
                    if (Math.Max(Math.Abs(endUpper), Math.Abs(endLower)) / Mass(candidate, l, c) > 0.9)
                        throw new InvalidOperationException("Moist candidate vertical CFL exceeded.");
                    endUpper = endLower;
                }
                double columnChange = 0; for (int l = 0; l < 8; l++) columnChange += net[l * n + c];
                double upper = 0; vertical[c] = vertical[8 * n + c] = 0;
                for (int l = 0; l < 7; l++)
                {
                    double lower = upper + net[l * n + c] - coord.LayerDeltaB[l] * columnChange;
                    vertical[(l + 1) * n + c] = lower; upper = lower;
                }
                for (int l = 0; l < 8; l++)
                {
                    int i = l * n + c;
                    double top = vertical[i], bottom = vertical[i + n];
                    net[i] += top - bottom;
                    outgoing[i] += Math.Max(0, -top) + Math.Max(0, bottom);
                    carrier[i] = Mass(old, l, c);
                    double end = carrier[i] + net[i], actual = Mass(candidate, l, c);
                    if (!Finite(end) || end <= 0) throw new InvalidOperationException("Moist carrier lost positivity.");
                    localMismatch = Math.Max(localMismatch, Math.Abs(end - actual) / actual);
                }
                columnMismatch[c] = localMismatch;
            });
            for (int c = 0; c < n; c++) mismatch = Math.Max(mismatch, columnMismatch[c]);
            if (mismatch > 2e-5) throw new InvalidOperationException("Moist/dry integrated carrier mismatch: " + mismatch);
            double maxOut = 0;
            for (int i = 0; i < size; i++) maxOut = Math.Max(maxOut, outgoing[i] / Math.Min(carrier[i], carrier[i] + net[i]));
            if (!Finite(maxOut) || maxOut > 12) throw new InvalidOperationException("Moist transport outflow too large.");
            cycles = Math.Max(1, (int)Math.Ceiling(maxOut / 0.75));
            for (int s = 0; s < cycles; s++)
            {
                cancel.ThrowIfCancellationRequested();
                V2Parallel.For(8 * e, i =>
                {
                    int l = i / e, edge = i % e, a = l * n + mesh.EdgeCellA[edge], b = l * n + mesh.EdgeCellB[edge];
                    double amount = horizontal[i] / cycles; int donor = amount >= 0 ? a : b;
                    horizontalVapor[i] = amount * nextVapor[donor] / carrier[donor];
                    horizontalCloud[i] = amount * nextCloud[donor] / carrier[donor];
                });
                V2Parallel.For(7 * n, j =>
                {
                    int l = j / n + 1, c = j % n, a = (l - 1) * n + c, b = l * n + c;
                    double amount = vertical[l * n + c] / cycles; int donor = amount >= 0 ? a : b;
                    verticalVapor[l * n + c] = amount * nextVapor[donor] / carrier[donor];
                    verticalCloud[l * n + c] = amount * nextCloud[donor] / carrier[donor];
                });
                V2Parallel.For(size, i =>
                {
                    int l = i / n, c = i % n; double vaporChange = 0, cloudChange = 0;
                    for (int slot = mesh.CellEdgeOffsets[c]; slot < mesh.CellEdgeOffsets[c + 1]; slot++)
                    {
                        int edge = mesh.CellEdgeIds[slot], f = l * e + edge; bool cellA = mesh.EdgeCellA[edge] == c;
                        vaporChange += cellA ? -horizontalVapor[f] : horizontalVapor[f];
                        cloudChange += cellA ? -horizontalCloud[f] : horizontalCloud[f];
                    }
                    if (l > 0) { vaporChange += verticalVapor[l * n + c]; cloudChange += verticalCloud[l * n + c]; }
                    if (l < 7) { vaporChange -= verticalVapor[(l + 1) * n + c]; cloudChange -= verticalCloud[(l + 1) * n + c]; }
                    nextVapor[i] += vaporChange; nextCloud[i] += cloudChange; carrier[i] += net[i] / cycles;
                    if (!Finite(nextVapor[i]) || !Finite(nextCloud[i]) || nextVapor[i] < 0 || nextCloud[i] < 0)
                        throw new InvalidOperationException("Moist transport produced negative/non-finite water.");
                });
            }
            if (SourcesEnabled) ApplySources(candidate, dt, cancel);
            cancel.ThrowIfCancellationRequested();
        }

        private void ApplySources(GlobalAtmosphereV2State state, double dt, CancellationToken cancel)
        {
            var coord = core.VerticalCoordinate;
            var thermo = core.Thermo;
            V2Parallel.For(n, c =>
            {
                if ((c & 255) == 0) cancel.ThrowIfCancellationRequested();
                double localEvaporation = 0, localPrecipitation = 0, localCondensation = 0;
                double localReevaporation = 0, localDryWork = 0, localPhaseResidual = 0, localBoost = 0;
                double ps = state.SurfacePressurePascals[c];
                thermo.Ensure(state, c);
                for (int l = 0; l < 8; l++)
                {
                    int i = l * n + c; double mass = thermo.Mass[i];
                    double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps;
                    double pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                    double pc = 0.5 * (pu + pl), pi = thermo.Exner[i];
                    double temperature = state.PotentialTemperatureKelvin[i] * pi;

                    double capacity = thermo.Capacity[i];
                    if (l == 7)
                    {
                        double normalSquares = 0;
                        int edgeCount = core.Mesh.CellEdgeOffsets[c + 1] - core.Mesh.CellEdgeOffsets[c];
                        for (int slot = core.Mesh.CellEdgeOffsets[c]; slot < core.Mesh.CellEdgeOffsets[c + 1]; slot++)
                        {
                            int edge = core.Mesh.CellEdgeIds[slot];
                            double normalWind = state.EdgeNormalWindMetersPerSecond[7 * e + edge];
                            normalSquares += normalWind * normalWind;
                        }

                        double windSpeed = Math.Sqrt(2 * normalSquares / edgeCount);
                        double added;
                        if (core.SurfaceMosaicEnabled)
                            added = core.EvaporateFromSurface(c, state, mass, nextVapor[i], pc, windSpeed, dt, SurfaceLatentHeat);
                        else
                        {

                            double deficit = Math.Max(0, Saturation(SurfaceTemperature[c], pc) * mass - nextVapor[i]);
                            double availability = SurfaceEvaporationFactor(c), windFactor = SurfaceWindEvaporationMultiplier(windSpeed);
                            added = Math.Min(deficit * (1 - Math.Exp(-dt * availability * windFactor / 172800)),
                                core.Mesh.CellAreaSquareMeters[c] * 2 * availability * windFactor * dt / 86400);
                        }
                        nextVapor[i] += added; localEvaporation += added;
                    }
                    double before = nextVapor[i];

                    double latent = LatentBoost == null ? LatentHeat : LatentHeat * (1 + LatentBoost[c]);
                    double transfer = Adjust(temperature, pc, mass, capacity, before, nextCloud[i], latent);
                    nextVapor[i] -= transfer; nextCloud[i] += transfer;
                    double updated = temperature + latent * transfer / capacity;
                    float theta = (float)(updated / pi);
                    double actualWork = capacity * (theta * pi - temperature);
                    state.PotentialTemperatureKelvin[i] = theta;
                    double boosted = (latent - LatentHeat) * transfer;
                    localBoost += boosted;
                    localDryWork += actualWork - boosted; localPhaseResidual += actualWork - latent * transfer;
                    localCondensation += Math.Max(0, transfer); localReevaporation += Math.Max(0, -transfer);
                    if (!Finite(theta) || theta <= 0 || nextVapor[i] < 0 || nextCloud[i] < 0)
                        throw new InvalidOperationException("Invalid moist source candidate.");
                }
                if (MoistConvection)
                {
                    double latentC = LatentBoost == null ? LatentHeat : LatentHeat * (1 + LatentBoost[c]);
                    Convect(state, c, dt, latentC, ref localCondensation, ref localPrecipitation, ref localDryWork, ref localPhaseResidual, ref localBoost);
                }

                for (int l = 0; l < 8; l++)
                {
                    int i = l * n + c;
                    double fallen = nextCloud[i] * CloudSedimentationFraction(core.LayerTemperatureKelvin[i], dt);
                    sedimentation[i] = fallen;
                    nextCloud[i] -= fallen;
                }
                for (int l = 0; l < 7; l++) nextCloud[(l + 1) * n + c] += sedimentation[l * n + c];
                double surfaceFallout = sedimentation[7 * n + c];
                rain[c] += surfaceFallout; localPrecipitation += surfaceFallout;
                if (Precipitation)
                {

                    double falling = 0, columnMass = 0;
                    for (int l = 0; l < 8; l++) columnMass += thermo.Mass[l * n + c];
                    for (int l = 0; l < 8; l++)
                    {
                        int i = l * n + c; double mass = thermo.Mass[i];
                        double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps, pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                        double pc = 0.5 * (pu + pl), pi = thermo.Exner[i];
                        double capacity = thermo.Capacity[i];
                        double temperature = state.PotentialTemperatureKelvin[i] * pi;
                        if (falling > 0 && LatentHeat > 0)
                        {
                            double saturation = Saturation(temperature, pc) * mass;
                            double dryness = Math.Max(0, 1 - nextVapor[i] / saturation);
                            double evaporate = Math.Min(falling * PrecipitationEvaporationPerLayer * dryness * mass * 8 / columnMass,
                                Math.Min(Math.Max(0, saturation - nextVapor[i]), Math.Max(0, (temperature - 150) * capacity / LatentHeat)));
                            if (evaporate > 0)
                            {
                                float theta = (float)((temperature - LatentHeat * evaporate / capacity) / pi);
                                double actualWork = capacity * (theta * pi - temperature);
                                state.PotentialTemperatureKelvin[i] = theta; temperature = theta * pi;
                                nextVapor[i] += evaporate; falling -= evaporate;
                                localDryWork += actualWork; localPhaseResidual += actualWork + LatentHeat * evaporate;
                                localReevaporation += evaporate;
                            }
                        }
                        double threshold = (temperature >= 253.15 ? LiquidAutoconversionThreshold : IceAutoconversionThreshold) * mass;
                        double excess = nextCloud[i] - threshold;
                        if (excess > 0)
                        {
                            double converted = excess * (1 - Math.Exp(-dt / AutoconversionSeconds(temperature)));
                            nextCloud[i] -= converted; falling += converted;
                        }
                    }
                    rain[c] += falling; localPrecipitation += falling;
                }
                columnEvaporation[c] = localEvaporation; columnPrecipitation[c] = localPrecipitation;
                columnCondensation[c] = localCondensation; columnReevaporation[c] = localReevaporation;
                columnDryWork[c] = localDryWork; columnPhaseResidual[c] = localPhaseResidual; columnBoost[c] = localBoost;
            });
            for (int c = 0; c < n; c++)
            {
                evaporation += columnEvaporation[c]; precipitation += columnPrecipitation[c];
                condensation += columnCondensation[c]; reevaporation += columnReevaporation[c];
                dryWork += columnDryWork[c]; phaseResidual += columnPhaseResidual[c]; boostWork += columnBoost[c];
            }
        }

        [ThreadStatic] private static double[] convectionScratch;

        private void Convect(GlobalAtmosphereV2State state, int c, double dt, double latent, ref double condensed, ref double precipitated,
            ref double dryWork, ref double phaseResidual, ref double boost)
        {
            if (latent <= 0) return;
            var coord = core.VerticalCoordinate; double ps = state.SurfacePressurePascals[c], g = GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared;

            var scratch = convectionScratch ??= new double[9 * 8];
            var t = new Span<double>(scratch, 0, 8); var p = new Span<double>(scratch, 8, 8); var m = new Span<double>(scratch, 16, 8);
            var cap = new Span<double>(scratch, 24, 8); var pi = new Span<double>(scratch, 32, 8); var z = new Span<double>(scratch, 40, 8);
            var tp = new Span<double>(scratch, 48, 8);
            double above = 0;
            for (int l = 0; l < 8; l++)
            {
                int i = l * n + c; double mass = Mass(state, l, c);
                double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps, pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                p[l] = 0.5 * (pu + pl); pi[l] = Math.Pow(p[l] / 100000, Rd / Cp); m[l] = mass;
                cap[l] = mass * (Cp - Rd) + Rd * (mass * Math.Log(pl / p[l]) + above * Math.Log(pl / pu)); above += mass;
                t[l] = state.PotentialTemperatureKelvin[i] * pi[l];
            }

            z[7] = 0; for (int l = 6; l >= 0; l--) z[l] = z[l + 1] + Rd * 0.5 * (t[l] + t[l + 1]) / g * Math.Log(p[l + 1] / p[l]);

            double q0 = nextVapor[7 * n + c] / m[7], h0 = Cp * t[7] + latent * q0;
            int top = -1; bool saturated = false;
            tp[7] = t[7];
            for (int l = 6; l >= 0; l--)
            {
                double dry = t[7] - g * z[l] / Cp;
                if (!saturated && q0 <= Saturation(dry, p[l])) { tp[l] = dry; continue; }
                saturated = true;

                double tt = dry;
                for (int k = 0; k < 8; k++)
                {
                    double qs = Saturation(tt, p[l]), dqs = (Saturation(tt + 0.1, p[l]) - qs) / 0.1;
                    double f = Cp * tt + g * z[l] + latent * qs - h0;
                    tt -= f / (Cp + latent * dqs);
                }
                tp[l] = tt;
                if (tt > t[l]) top = l; else break;
            }
            if (!saturated || top < 0 || top > 5) return;

            double rate = dt / ConvectionSeconds, heat = 0, capSum = 0, water = 0;
            var dT = new Span<double>(scratch, 56, 8); var dq = new Span<double>(scratch, 64, 8); dT.Clear(); dq.Clear();
            for (int l = top; l <= 7; l++)
            {
                int i = l * n + c; double vapor = nextVapor[i];
                double tRef = l == 7 ? t[7] : tp[l];
                double qRef = (l == 7 ? ConvectionBoundaryHumidity : ConvectionHumidity) * Saturation(tRef, p[l]) * m[l];
                dT[l] = l == 7 ? 0 : (tRef - t[l]) * rate;

                dq[l] = l == 7 ? Math.Max(-vapor, (Math.Min(qRef, vapor) - vapor) * rate) : Math.Max(-vapor, (qRef - vapor) * rate);
                heat += cap[l] * dT[l]; if (l < 7) capSum += cap[l]; water -= dq[l];
            }
            if (water <= 0 || capSum <= 0) return;

            double correction = (latent * water - heat) / capSum, work = 0;
            for (int l = top; l <= 7; l++)
            {
                int i = l * n + c;
                double dTl = l == 7 ? 0 : dT[l] + correction;
                float theta = (float)((t[l] + dTl) / pi[l]);
                work += cap[l] * (theta * pi[l] - t[l]);
                state.PotentialTemperatureKelvin[i] = theta;
                nextVapor[i] += dq[l];
            }
            double detrained = DetrainFraction * water, rained = water - detrained;
            int upper = top, lower = Math.Min(6, top + 1);
            nextCloud[upper * n + c] += 0.5 * detrained; nextCloud[lower * n + c] += 0.5 * detrained;
            rain[c] += rained; precipitated += rained; condensed += water;
            double boosted = (latent - LatentHeat) * water; boost += boosted;
            dryWork += work - boosted; phaseResidual += work - latent * water;
        }

        internal static double SurfaceWindEvaporationMultiplier(double windSpeed)
            => 1 + Math.Min(1.5, 0.05 * Math.Max(0, windSpeed));

        internal static double Adjust(double temperature, double pressure, double mass, double capacity, double vapor, double cloud, double latentHeat)
        {
            if (!Finite(latentHeat) || latentHeat < 0) throw new ArgumentOutOfRangeException(nameof(latentHeat));
            double saturation = Saturation(temperature, pressure) * mass;
            if (vapor <= saturation && cloud == 0) return 0;
            if (latentHeat == 0) return Math.Max(-cloud, Math.Min(vapor, vapor - saturation));
            double lo = -Math.Min(cloud, Math.Max(0, (temperature - 120) * capacity / latentHeat));

            double logPressure = Math.Log(0.499 * pressure / 610.94);
            double maximumTemperature = logPressure < 17.625
                ? Math.Min(400, 273.15 + 243.04 * logPressure / (17.625 - logPressure)) : 400;
            double hi = Math.Min(vapor, Math.Max(0, (maximumTemperature - temperature) * capacity / latentHeat));
            double Residual(double x) => vapor - x - Saturation(temperature + latentHeat * x / capacity, pressure) * mass;
            if (Residual(lo) <= 0) return lo;

            double right = 0, left = lo;
            if (vapor > saturation)
            {
                left = 0; right = Math.Min(hi, vapor - saturation);
            }
            if (Residual(right) > 0) throw new InvalidOperationException("Saturation adjustment was not bracketed.");
            for (int k = 0; k < 36; k++)
            {
                double mid = 0.5 * (left + right);
                if (Residual(mid) > 0) left = mid; else right = mid;
            }
            return 0.5 * (left + right);
        }

        public void Commit()
        {
            var v = Vapor; Vapor = nextVapor; nextVapor = v;
            var c = Cloud; Cloud = nextCloud; nextCloud = c;
            for (int i = 0; i < n; i++) RainKg[i] += rain[i];
            Evaporated += evaporation; Precipitated += precipitation; Condensed += condensation; Reevaporated += reevaporation;
            LatentDryWorkJ += dryWork; PhaseResidualJ += phaseResidual; committedBoostWork += boostWork;
            MaxCarrierMismatch = Math.Max(MaxCarrierMismatch, mismatch); MaxTransportCycles = Math.Max(MaxTransportCycles, cycles);
        }

        internal void AccumulateLayerFluxes(int layer, double[] horizontalSum, double[] verticalSum, double[] startMass)
        {
            int h = layer * e, v = layer * n;
            for (int f = 0; f < e; f++) horizontalSum[f] += horizontal[h + f];
            for (int c = 0; c < n; c++) verticalSum[c] += vertical[v + c];
            if (startMass != null)
                for (int c = 0; c < n; c++) startMass[c] = carrier[v + c] - net[v + c];
        }

        public static double Sum(double[] values) { var s = new V2CompensatedSum(); foreach (double v in values) s.Add(v); return s.Value; }
        private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
    }
}
