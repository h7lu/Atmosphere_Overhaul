namespace AtmosphereOverhaul.Simulation.Global.V2
{
    public enum AutodriveMode { Fixed, Shadow, BoundedThermal }

    internal sealed class ClimateSupervisor
    {
        public const string Profile = "moist-anchored-logtheta-v3";
        public const string PreviousProfile = "moist-anchored-logtheta-v2";
        public const string LegacyProfile = "moist-compatibility-v1-trial";
        public const double Day = 86400;
        public const double ReferenceMeanK = 247.9072698;
        public const double GrossThroughputJPerDay = 1e21;
        public AutodriveMode Mode;
        public double FilteredTemperature, FilteredKeRatio = 1, RequestedThermalKPerDay, ThermalKPerDay;
        public double FilteredEnergyK, ReferenceEnergyK;
        public bool EnergyReferenceEstablished;
        public double RequestedDragMultiplier = 1;
        public int WarmDays, ColdDays, LimitDays;
        private bool healthyDay = true;

        public const int YearDays = 60;
        private readonly double[] dailyEnergy = new double[YearDays];
        private int dailyCount, dailyIndex, dayHours;
        private double daySum;

        public const double SettledYearDifferenceK = 0.5;
        private int daysObserved; private double previousYearEnergyK; private bool hasPreviousYear;
        public bool HasAnnualEnergy => dailyCount >= YearDays;
        public double AnnualEnergyK
        {
            get { double s = 0; int m = Math.Min(dailyCount, YearDays); for (int i = 0; i < m; i++) s += dailyEnergy[i]; return m > 0 ? s / m : FilteredEnergyK; }
        }
        public string Reason = "spin-up; uncalibrated trial envelope";

        public void ObserveHour(double meanK, double energyK, double keRatio, bool healthy, double seconds)
        {
            healthyDay &= healthy;
            if (healthy)
            {
                double alpha = 1 - Math.Exp(-3600 / (3 * Day));
                FilteredTemperature += alpha * (meanK - ReferenceMeanK - FilteredTemperature);
                FilteredEnergyK += alpha * (energyK - FilteredEnergyK);
                daySum += energyK; dayHours++;
                FilteredKeRatio += (1 - Math.Exp(-3600 / (7 * Day))) * (keRatio - FilteredKeRatio);
            }
            else ThermalKPerDay = 0;
            if (seconds % Day > 0.001) return;
            healthy = healthyDay; healthyDay = true;
            if (dayHours > 0)
            {
                dailyEnergy[dailyIndex] = daySum / dayHours; dailyIndex = (dailyIndex + 1) % YearDays;
                dailyCount = Math.Min(YearDays, dailyCount + 1); daySum = 0; dayHours = 0;
                daysObserved++;
                if (HasAnnualEnergy && daysObserved % YearDays == 0)
                {
                    double year = AnnualEnergyK;
                    if (!EnergyReferenceEstablished && healthy && hasPreviousYear && daysObserved >= 2 * YearDays
                        && Math.Abs(year - previousYearEnergyK) < SettledYearDifferenceK)
                    { ReferenceEnergyK = year; EnergyReferenceEstablished = true; }
                    previousYearEnergyK = year; hasPreviousYear = true;
                }
            }
            double energyError = EnergyReferenceEstablished && HasAnnualEnergy ? AnnualEnergyK - ReferenceEnergyK : 0;
            WarmDays = EnergyReferenceEstablished && energyError > 2 ? WarmDays + 1 : energyError < 1.5 ? 0 : WarmDays;
            ColdDays = EnergyReferenceEstablished && energyError < -2 ? ColdDays + 1 : energyError > -1.5 ? 0 : ColdDays;
            RequestedThermalKPerDay = healthy && EnergyReferenceEstablished && Mode != AutodriveMode.Fixed
                ? WarmDays >= 2 ? -Math.Min(0.1, 0.025 * Math.Max(0, energyError - 2))
                : ColdDays >= 2 ? Math.Min(0.1, 0.025 * Math.Max(0, -2 - energyError)) : 0 : 0;

            RequestedDragMultiplier = healthy && Mode != AutodriveMode.Fixed
                ? Math.Exp(Math.Min(Math.Log(1.25), Math.Max(0, FilteredKeRatio - 2) * 0.1)) : 1;
            double request = Mode == AutodriveMode.BoundedThermal ? RequestedThermalKPerDay : 0;
            double delta = (1 - Math.Exp(-1.0 / 4)) * (request - ThermalKPerDay);
            ThermalKPerDay = Math.Max(-0.1, Math.Min(0.1, ThermalKPerDay + Math.Max(-0.025, Math.Min(0.025, delta))));
            if (!healthy) ThermalKPerDay = 0;
            LimitDays = Math.Abs(RequestedThermalKPerDay) >= 0.09999 ? LimitDays + 1 : 0;
            Reason = !healthy ? "numerical warning; adaptive source suspended"
                : LimitDays > 3 ? "trial envelope exhausted; no authority increase"
                : Mode == AutodriveMode.Shadow ? "shadow proposals only; calibration required"
                : Mode == AutodriveMode.Fixed ? "fixed sources only"
                : !EnergyReferenceEstablished ? "annual-mean energy reference waiting for two settled model years"
                : "bounded whole-atmosphere energy feedback; drag remains fixed";
        }

        public void ResetForThermalProfileMigration()
        {
            FilteredTemperature = 0; FilteredKeRatio = 1;
            FilteredEnergyK = ReferenceEnergyK = 0; EnergyReferenceEstablished = false;
            RequestedThermalKPerDay = ThermalKPerDay = 0; RequestedDragMultiplier = 1;
            WarmDays = ColdDays = LimitDays = 0; healthyDay = true;
            Reason = "thermal profile migrated; controller memory reset";
        }

        public void RestartAnnualEnergyReference()
        {
            ReferenceEnergyK = 0; EnergyReferenceEstablished = false; RequestedThermalKPerDay = ThermalKPerDay = 0;
            WarmDays = ColdDays = LimitDays = 0; dailyCount = dailyIndex = dayHours = 0; daySum = 0;
            daysObserved = 0; previousYearEnergyK = 0; hasPreviousYear = false;
            Reason = "annual-mean energy reference waiting for two settled model years";
        }

        public void InitializeEnergyFromCheckpoint(double energyK, bool anchor)
        {
            FilteredEnergyK = energyK;
            if (anchor) { ReferenceEnergyK = energyK; EnergyReferenceEstablished = true; }
            Reason = anchor ? "existing weather energy reference established" : "energy reference forming over first model year";
        }

        public void Write(BinaryWriter w)
        {
            w.Write((int)Mode); w.Write(FilteredTemperature); w.Write(FilteredKeRatio);
            w.Write(RequestedThermalKPerDay); w.Write(ThermalKPerDay); w.Write(RequestedDragMultiplier);
            w.Write(WarmDays); w.Write(ColdDays); w.Write(LimitDays); w.Write(Reason); w.Write(healthyDay);
            w.Write(FilteredEnergyK); w.Write(ReferenceEnergyK); w.Write(EnergyReferenceEstablished);
            w.Write(dailyCount); w.Write(dailyIndex); w.Write(dayHours); w.Write(daySum);
            for (int i = 0; i < YearDays; i++) w.Write(dailyEnergy[i]);
            w.Write(daysObserved); w.Write(previousYearEnergyK); w.Write(hasPreviousYear);
        }
        public void Read(BinaryReader r, bool hasEnergyReference, bool hasAnnualEnergy = false, bool hasSettling = false)
        {
            Mode = (AutodriveMode)r.ReadInt32(); FilteredTemperature = r.ReadDouble(); FilteredKeRatio = r.ReadDouble();
            RequestedThermalKPerDay = r.ReadDouble(); ThermalKPerDay = r.ReadDouble(); RequestedDragMultiplier = r.ReadDouble();
            WarmDays = r.ReadInt32(); ColdDays = r.ReadInt32(); LimitDays = r.ReadInt32(); Reason = r.ReadString(); healthyDay = r.ReadBoolean();
            if (hasEnergyReference)
            { FilteredEnergyK = r.ReadDouble(); ReferenceEnergyK = r.ReadDouble(); EnergyReferenceEstablished = r.ReadBoolean(); }
            if (hasAnnualEnergy)
            {
                dailyCount = r.ReadInt32(); dailyIndex = r.ReadInt32(); dayHours = r.ReadInt32(); daySum = r.ReadDouble();
                for (int i = 0; i < YearDays; i++) dailyEnergy[i] = r.ReadDouble();
                if (dailyCount < 0 || dailyCount > YearDays || dailyIndex < 0 || dailyIndex >= YearDays || dayHours < 0 || dayHours > 24
                    || !AutodriveMath.Finite(daySum)) throw new InvalidDataException("Invalid checkpoint annual energy.");
            }
            daysObserved = 0; previousYearEnergyK = 0; hasPreviousYear = false;
            if (hasSettling)
            {
                daysObserved = r.ReadInt32(); previousYearEnergyK = r.ReadDouble(); hasPreviousYear = r.ReadBoolean();
                if (daysObserved < 0 || !AutodriveMath.Finite(previousYearEnergyK)) throw new InvalidDataException("Invalid checkpoint energy settling.");
            }
            if (!Enum.IsDefined(typeof(AutodriveMode), Mode) || !AutodriveMath.Finite(FilteredTemperature)
                || !AutodriveMath.Finite(FilteredKeRatio) || !AutodriveMath.Finite(ThermalKPerDay)
                || !AutodriveMath.Finite(RequestedThermalKPerDay) || Math.Abs(RequestedThermalKPerDay) > 0.1
                || !AutodriveMath.Finite(RequestedDragMultiplier) || RequestedDragMultiplier < 1 || RequestedDragMultiplier > 1.25
                || Math.Abs(ThermalKPerDay) > 0.1 || WarmDays < 0 || ColdDays < 0 || LimitDays < 0
                || !AutodriveMath.Finite(FilteredEnergyK) || !AutodriveMath.Finite(ReferenceEnergyK))
                throw new InvalidDataException("Invalid checkpoint supervisor.");
        }
    }

    internal static class AutodriveMath
    {
        public static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        public static double Relax(double value, double target, double rate, double seconds)
            => target + (value - target) * Math.Exp(-rate * seconds);
    }

    internal struct AutodriveWork
    {
        public double Heating, Cooling, Drag, Adaptive, AdaptiveAbsolute, External;
        public double AdaptiveMeanK;
        public double Total => Heating + Cooling + Drag + Adaptive + External;
        public void Add(AutodriveWork w)
        { Heating += w.Heating; Cooling += w.Cooling; Drag += w.Drag; Adaptive += w.Adaptive; AdaptiveAbsolute += w.AdaptiveAbsolute; External += w.External; AdaptiveMeanK += w.AdaptiveMeanK; }
        public void Write(BinaryWriter w)
        { w.Write(Heating); w.Write(Cooling); w.Write(Drag); w.Write(Adaptive); w.Write(AdaptiveAbsolute); w.Write(External); }
        public void Read(BinaryReader r, bool hasExternal)
        {
            Heating = r.ReadDouble(); Cooling = r.ReadDouble(); Drag = r.ReadDouble(); Adaptive = r.ReadDouble(); AdaptiveAbsolute = r.ReadDouble();
            External = hasExternal ? r.ReadDouble() : 0;
            if (!AutodriveMath.Finite(Total) || !AutodriveMath.Finite(AdaptiveAbsolute) || Heating < 0 || Cooling > 0 || Drag > 0 || AdaptiveAbsolute < 0)
                throw new InvalidDataException("Invalid checkpoint source ledger.");
        }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal bool AutodriveCandidateChecks;
        private double[] autodriveDivergence;
        private double[] autodriveColumnMaximum;
        private double[] sourceCapacity, sourceMass, sourcePi, sourceBaselineWork;
        private double[] sourceAdaptiveWork, sourceAdaptiveAbsolute, sourceAdaptiveMean, sourceDragWork;
        private double[] sourceExternalWork, externalAtmosphericHeatWatts, externalSurfaceHeatWatts;
        private float[] externalSunlightTransmission;
        private long externalInputVersion;

        internal PassiveTracerPhysics PassiveTracers { get; private set; }

        internal void ConfigureExternalInputs(AutodriveExternalInputs input)
        {
            EnsureExternalInputs();
            foreach (double value in input.AtmosphericHeatWatts) if (!AutodriveMath.Finite(value)) throw new ArgumentException("Invalid atmospheric heat input.");
            foreach (double value in input.SurfaceHeatWatts) if (!AutodriveMath.Finite(value)) throw new ArgumentException("Invalid surface heat input.");
            foreach (float value in input.SunlightTransmission) if (float.IsNaN(value) || float.IsInfinity(value) || value < 0 || value > 1) throw new ArgumentException("Invalid sunlight input.");
            externalInputVersion = input.Version;
            Array.Copy(input.AtmosphericHeatWatts, externalAtmosphericHeatWatts, Mesh.CellCount);
            Array.Copy(input.SurfaceHeatWatts, externalSurfaceHeatWatts, Mesh.CellCount);
            Array.Copy(input.SunlightTransmission, externalSunlightTransmission, Mesh.CellCount);
            PassiveTracers.Configure(input);
        }

        internal void InitializeAutodriveTarget()
        {

        }

        internal double AutodriveTargetPotentialTemperature(int layer, int column, double surfacePressurePascals)
        {
            double pressure = VerticalCoordinate.LayerCenterPressurePascals(layer, (float)surfacePressurePascals);
            return AutodriveThermalProfile.PotentialTemperature(pressure, Mesh.CellCenterY[column]);
        }

        internal double TropicalRelaxationBoost = 1;

        internal double FreeRelaxationDays = 40;

        internal double FreeSeasonalShare = 0;

        internal AutodriveWork ApplyAutodriveSources(double seconds, double adaptiveKPerDay)
        {
            int n = Mesh.CellCount; var coord = VerticalCoordinate;
            double rd = GlobalAtmosphereV2Constants.GasConstantDryAir, cp = GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            double g = GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared;
            var result = new AutodriveWork();
            ApplySurfaceFlux(seconds, ref result);
            ApplyDryConvectiveAdjustment();
            int size = 8 * n;
            if (sourceBaselineWork == null)
            {
                sourceBaselineWork = new double[size]; sourceAdaptiveWork = new double[size];
                sourceAdaptiveAbsolute = new double[size]; sourceAdaptiveMean = new double[size];
                sourceExternalWork = new double[n];
                sourceDragWork = new double[8 * Mesh.EdgeCount];
            }

            var thermo = Thermo;
            sourceMass = thermo.Mass; sourcePi = thermo.Exner; sourceCapacity = thermo.Capacity;
            V2Parallel.For(n, c => thermo.Ensure(State, c));

            double adaptiveDelta = Math.Max(-0.1, Math.Min(0.1, adaptiveKPerDay)) * seconds / ClimateSupervisor.Day;
            double capacityTotal = 0;
            if (adaptiveDelta != 0)
            {
                for (int c = 0; c < n; c++) for (int l = 0; l < 8; l++) capacityTotal += sourceCapacity[l * n + c];
                double limit = 0.5 * ClimateSupervisor.GrossThroughputJPerDay * seconds / ClimateSupervisor.Day / capacityTotal;
                adaptiveDelta = Math.Max(-limit, Math.Min(limit, adaptiveDelta));
            }
            double acceptedAdaptiveDelta = adaptiveDelta;
            V2Parallel.For(n, c =>
            {
                double ps = State.SurfacePressurePascals[c];
                sourceExternalWork[c] = 0;
                double cos2 = 1 - Mesh.CellCenterY[c] * Mesh.CellCenterY[c];
                for (int l = 0; l < 8; l++)
                {
                    int i = l * n + c;
                    double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps, pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                    double pc = (pu + pl) * 0.5, pi = sourcePi[i], capacity = sourceCapacity[i], mass = sourceMass[i];
                    double mask = Math.Max(0, (pc / ps - 0.7) / 0.3);
                    double free = 1.0 / FreeRelaxationDays;
                    double rate = RelaxationScale * (free + TropicalRelaxationBoost * (1.0 / 4 - free) * mask * cos2 * cos2) / ClimateSupervisor.Day;
                    float before = State.PotentialTemperatureKelvin[i];
                    double targetTheta = AutodriveTargetPotentialTemperature(l, c, ps);

                    if (SeasonalSurface) targetTheta += (mask + (1 - mask) * FreeSeasonalShare) * SurfaceSeasonalAnomaly(c) / pi;
                    float baseline = (float)AutodriveMath.Relax(before, targetTheta, rate, seconds);
                    sourceBaselineWork[i] = capacity * pi * ((double)baseline - before);
                    float after = (float)(baseline + acceptedAdaptiveDelta / pi);

                    double extra = capacity * pi * ((double)after - baseline);
                if (Math.Abs((double)after - baseline) * pi > Math.Abs(acceptedAdaptiveDelta))
                {
                    int bits = BitConverter.SingleToInt32Bits(after);
                    after = BitConverter.Int32BitsToSingle(bits + (acceptedAdaptiveDelta > 0 ? -1 : 1));
                    extra = capacity * pi * ((double)after - baseline);
                }
                    sourceAdaptiveWork[i] = extra; sourceAdaptiveAbsolute[i] = Math.Abs(extra);
                    sourceAdaptiveMean[i] = mass * pi * ((double)after - baseline);
                    if (l == 7 && externalAtmosphericHeatWatts != null && externalAtmosphericHeatWatts[c] != 0)
                    {
                        float heated = (float)(after + externalAtmosphericHeatWatts[c] * seconds / (capacity * pi));
                        sourceExternalWork[c] += capacity * pi * ((double)heated - after); after = heated;
                    }
                    State.PotentialTemperatureKelvin[i] = after;
                }
            });
            double totalMass = 0;
            for (int c = 0; c < n; c++) for (int l = 0; l < 8; l++)
            {
                int i = l * n + c; double work = sourceBaselineWork[i];
                totalMass += sourceMass[i]; result.Heating += Math.Max(0, work); result.Cooling += Math.Min(0, work);
                result.Adaptive += sourceAdaptiveWork[i]; result.AdaptiveAbsolute += sourceAdaptiveAbsolute[i];
                result.AdaptiveMeanK += sourceAdaptiveMean[i];
            }
            int edgeCount = Mesh.EdgeCount;
            V2Parallel.For(8 * edgeCount, i =>
            {
                int l = i / edgeCount, e = i % edgeCount;
                double ps = 0.5 * ((double)State.SurfacePressurePascals[Mesh.EdgeCellA[e]] + State.SurfacePressurePascals[Mesh.EdgeCellB[e]]);
                double pc = coord.LayerCenterPressurePascals(l, (float)ps);
                double rate = 0.51 * Math.Max(0, (pc / ps - 0.7) / 0.3) / ClimateSupervisor.Day * SurfaceDragMultiplier(e);
                double before = State.EdgeNormalWindMetersPerSecond[i];
                float after = (float)(before * Math.Exp(-rate * seconds));
                sourceDragWork[i] = 0.5 * EdgeMass(State, l, e) * ((double)after * after - before * before);
                State.EdgeNormalWindMetersPerSecond[i] = after;
            });
            for (int i = 0; i < sourceDragWork.Length; i++) result.Drag += sourceDragWork[i];
            if (sourceExternalWork != null) for (int c = 0; c < n; c++) result.External += sourceExternalWork[c];

            if (Cyclones != null && Cyclones.Storms.Count > 0) result.External += Cyclones.Apply(seconds);
            PassiveTracers?.Apply(seconds);
            ReconstructHydrostaticState();
            result.AdaptiveMeanK /= totalMass;
            return result;
        }

        internal double ValidateAutodriveState(GlobalAtmosphereV2State state, double dt)
        {
            int n = Mesh.CellCount;
            if (autodriveDivergence == null) { autodriveDivergence = new double[8 * n]; autodriveColumnMaximum = new double[n]; }
            double maximum = 0;
            var thermo = Thermo;
            int edgeCount = Mesh.EdgeCount;
            V2Parallel.For(n, c =>
            {
                double ps = state.SurfacePressurePascals[c];
                if (!AutodriveMath.Finite(ps) || ps <= 5001) throw new InvalidOperationException("Autodrive pressure positivity failed.");
                thermo.Ensure(state, c);
                double localMaximum = 0;
                for (int l = 0; l < 8; l++)
                {
                    double t = state.PotentialTemperatureKelvin[l * n + c] * thermo.Exner[l * n + c];
                    if (!AutodriveMath.Finite(t) || t < 120 || t > 400) throw new InvalidOperationException("Autodrive temperature domain failed.");
                    double divergence = 0;
                    for (int slot = Mesh.CellEdgeOffsets[c]; slot < Mesh.CellEdgeOffsets[c + 1]; slot++)
                    {
                        int edge = Mesh.CellEdgeIds[slot], a = Mesh.EdgeCellA[edge], b = Mesh.EdgeCellB[edge];
                        double u = state.EdgeNormalWindMetersPerSecond[l * edgeCount + edge];
                        if (!AutodriveMath.Finite(u)) throw new InvalidOperationException("Autodrive non-finite wind.");
                        localMaximum = Math.Max(localMaximum, Math.Abs(u) * dt / Mesh.PrimalEdgeDistanceMeters[edge]);
                        double flux = u * Mesh.DualEdgeLengthMeters[edge] * VerticalCoordinate.LayerDeltaB[l]
                            * (0.5 * ((double)state.SurfacePressurePascals[a] + state.SurfacePressurePascals[b]) - 5000);
                        divergence += (a == c ? 1 : -1) * flux / Mesh.CellAreaSquareMeters[c];
                    }
                    autodriveDivergence[l * n + c] = divergence;
                }
                double column = 0, upper = 0;
                for (int l = 0; l < 8; l++) column += autodriveDivergence[l * n + c];
                for (int l = 0; l < 8; l++)
                {
                    double lower = l == 7 ? 0 : upper + VerticalCoordinate.LayerDeltaB[l] * column - autodriveDivergence[l * n + c];
                    localMaximum = Math.Max(localMaximum, Math.Max(Math.Abs(upper), Math.Abs(lower)) * dt
                        / (VerticalCoordinate.LayerDeltaB[l] * (state.SurfacePressurePascals[c] - 5000)));
                    upper = lower;
                }
                autodriveColumnMaximum[c] = localMaximum;
            });
            for (int c = 0; c < n; c++) maximum = Math.Max(maximum, autodriveColumnMaximum[c]);
            if (!AutodriveMath.Finite(maximum) || maximum > 0.9) throw new InvalidOperationException("Autodrive candidate transport CFL=" + maximum);
            return maximum;
        }

        internal void ValidateAutodriveTemperature(GlobalAtmosphereV2State state)
        {
            int n = Mesh.CellCount;
            V2Parallel.For(n, c =>
            {
                double ps = state.SurfacePressurePascals[c];
                if (!AutodriveMath.Finite(ps) || ps <= 5001)
                    throw new InvalidOperationException("Autodrive pressure positivity failed.");
                for (int l = 0; l < 8; l++)
                {
                    double t = state.PotentialTemperatureKelvin[l * n + c] * Math.Pow(
                        VerticalCoordinate.LayerCenterPressurePascals(l, (float)ps) / 100000.0,
                        GlobalAtmosphereV2Constants.GasConstantDryAir / GlobalAtmosphereV2Constants.SpecificHeatDryAir);
                    if (!AutodriveMath.Finite(t) || t < 120 || t > 400)
                        throw new InvalidOperationException("Autodrive temperature domain failed.");
                }
            });
        }

        internal void AutodriveInventory(out double meanTemperature, out double kinetic, out double mass)
        {
            int n = Mesh.CellCount; double weighted = 0; mass = kinetic = 0;
            for (int l = 0; l < 8; l++) for (int c = 0; c < n; c++)
            {
                double m = Moisture.Mass(State, l, c);
                mass += m; weighted += m * LayerTemperatureKelvin[l * n + c];
            }
            for (int l = 0; l < 8; l++) for (int e = 0; e < Mesh.EdgeCount; e++)
            { double u = State.EdgeNormalWindMetersPerSecond[l * Mesh.EdgeCount + e]; kinetic += 0.5 * EdgeMass(State, l, e) * u * u; }
            meanTemperature = weighted / mass;
        }
    }
}
