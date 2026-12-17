namespace AtmosphereOverhaul.Simulation.Global.V2
{
    public sealed class AutodriveView
    {
        public readonly float[] SurfacePressurePa, LowerTemperatureK, LowerHumidity, LowerMixingRatio, LowerEast, LowerNorth;
        public readonly float[] UpperTemperatureK, UpperHumidity, UpperMixingRatio, UpperEast, UpperNorth, Height500Meters;
        public readonly float[] CloudCoverage, LowerCloudMm, UpperCloudMm, RainMmPerHour;
        public readonly float[] SurfaceTemperatureK;

        public readonly float[] SurfaceLandTemperatureK, SurfaceSeaTemperatureK;

        public readonly float[] SeaIceCover, SeaIceThicknessMeters;
        public readonly float[] LayerTemperatureK, LayerHumidity, LayerPressurePa, LayerEast, LayerNorth, LayerCloudMm;

        public readonly float[] TenMeterTemperatureK, TenMeterPressurePa, TenMeterEast, TenMeterNorth, TenMeterMixingRatio, TenMeterHumidity;
        public readonly float[] TenMeterSeaTemperatureK, TenMeterSeaMixingRatio, TenMeterSeaHumidity;

        public readonly float[][] Gas;
        internal AutodriveView(int n)
        {
            Gas = new float[GasTracers.Count][];
            for (int k = 0; k < GasTracers.Count; k++) Gas[k] = new float[n];
            TenMeterTemperatureK = new float[n]; TenMeterPressurePa = new float[n]; TenMeterEast = new float[n];
            TenMeterNorth = new float[n]; TenMeterMixingRatio = new float[n]; TenMeterHumidity = new float[n];
            TenMeterSeaTemperatureK = new float[n]; TenMeterSeaMixingRatio = new float[n]; TenMeterSeaHumidity = new float[n];
            SurfaceLandTemperatureK = new float[n]; SurfaceSeaTemperatureK = new float[n];
            SurfacePressurePa = new float[n]; LowerTemperatureK = new float[n]; LowerHumidity = new float[n];
            SurfaceTemperatureK = new float[n];
            SeaIceCover = new float[n]; SeaIceThicknessMeters = new float[n];
            LowerMixingRatio = new float[n]; LowerEast = new float[n]; LowerNorth = new float[n];
            UpperTemperatureK = new float[n]; UpperHumidity = new float[n]; UpperMixingRatio = new float[n];
            UpperEast = new float[n]; UpperNorth = new float[n]; Height500Meters = new float[n];
            CloudCoverage = new float[n]; LowerCloudMm = new float[n]; UpperCloudMm = new float[n]; RainMmPerHour = new float[n];
            int layers = 8 * n;
            LayerTemperatureK = new float[layers]; LayerHumidity = new float[layers]; LayerPressurePa = new float[layers];
            LayerEast = new float[layers]; LayerNorth = new float[layers]; LayerCloudMm = new float[layers];
        }
    }

    public sealed partial class AutodriveSession
    {

        public int NearestOceanColumn(double latitudeRadians, double longitudeRadians, int column, float minimumOceanFraction = 0.5f)
        {
            var mesh = Core.Mesh;
            if (Core.SurfaceOceanFraction(column) >= minimumOceanFraction) return column;
            double x = Math.Cos(latitudeRadians) * Math.Cos(longitudeRadians), y = Math.Sin(latitudeRadians),
                z = Math.Cos(latitudeRadians) * Math.Sin(longitudeRadians);
            int best = column; double bestScore = double.NegativeInfinity;

            int stamp = BeginRingWalk(column);
            int ringStart = 0, ringEnd = 1;
            for (int depth = 0; depth < 2; depth++)
            {
                for (int k = ringStart; k < ringEnd; k++)
                {
                    int c = ringCells[k];
                    for (int s = mesh.CellEdgeOffsets[c]; s < mesh.CellEdgeOffsets[c + 1]; s++)
                    {
                        int e = mesh.CellEdgeIds[s], neighbor = mesh.EdgeCellA[e] == c ? mesh.EdgeCellB[e] : mesh.EdgeCellA[e];
                        if (ringMark[neighbor] == stamp) continue;
                        ringMark[neighbor] = stamp; AppendRingCell(neighbor);
                        if (Core.SurfaceOceanFraction(neighbor) < minimumOceanFraction) continue;
                        double score = x * mesh.CellCenterX[neighbor] + y * mesh.CellCenterY[neighbor] + z * mesh.CellCenterZ[neighbor];
                        if (score > bestScore) { bestScore = score; best = neighbor; }
                    }
                }
                if (best != column) return best;
                ringStart = ringEnd; ringEnd = ringCount;
            }
            return best;
        }

        private int[] ringMark, ringCells;
        private int ringStamp, ringCount;

        private int BeginRingWalk(int centre)
        {
            int n = Core.Mesh.CellCount;
            if (ringMark == null || ringMark.Length != n) { ringMark = new int[n]; ringStamp = 0; }
            ringCells ??= new int[64];
            if (++ringStamp == int.MaxValue) { Array.Clear(ringMark, 0, n); ringStamp = 1; }
            ringMark[centre] = ringStamp; ringCells[0] = centre; ringCount = 1;
            return ringStamp;
        }

        private void AppendRingCell(int cell)
        {
            if (ringCount == ringCells.Length) Array.Resize(ref ringCells, ringCells.Length * 2);
            ringCells[ringCount++] = cell;
        }

        public int FindNearestColumn(double latitudeRadians, double longitudeRadians, int seed = 0)
        {
            var mesh = Core.Mesh;
            double x = Math.Cos(latitudeRadians) * Math.Cos(longitudeRadians), y = Math.Sin(latitudeRadians),
                z = Math.Cos(latitudeRadians) * Math.Sin(longitudeRadians);
            double Dot(int c) => x * mesh.CellCenterX[c] + y * mesh.CellCenterY[c] + z * mesh.CellCenterZ[c];
            int current = Math.Max(0, Math.Min(mesh.CellCount - 1, seed));

            for (int count = 0; count < mesh.CellCount; count++)
            {
                int best = current; double score = Dot(current);
                for (int s = mesh.CellEdgeOffsets[current]; s < mesh.CellEdgeOffsets[current + 1]; s++)
                {
                    int e = mesh.CellEdgeIds[s], neighbor = mesh.EdgeCellA[e] == current ? mesh.EdgeCellB[e] : mesh.EdgeCellA[e];
                    double candidate = Dot(neighbor);
                    if (candidate > score) { score = candidate; best = neighbor; }
                }
                if (best == current) return current;
                current = best;
            }
            throw new InvalidOperationException("Atmosphere column lookup did not converge.");
        }

        private AutodriveView cachedView;
        private double cachedViewSeconds = -1;

        public AutodriveView CreateView()
        {
            if (targetHour != 0) throw new InvalidOperationException("Cannot expose an incomplete model hour.");
            if (cachedView != null && cachedViewSeconds == SimulationSeconds) return cachedView;
            cachedView = BuildView(); cachedViewSeconds = SimulationSeconds;
            return cachedView;
        }

        private AutodriveView BuildView()
        {
            int n = Core.Mesh.CellCount; var output = new AutodriveView(n);
            var east = new double[8 * n]; var north = new double[8 * n];
            var u = new double[n]; var v = new double[n]; var theta = new double[n]; var mass = new double[n];
            for (int l = 0; l < 8; l++)
            { Core.ReadLayerDiagnosticFields(l, u, v, theta, mass); Array.Copy(u, 0, east, l * n, n); Array.Copy(v, 0, north, l * n, n); }
            for (int c = 0; c < n; c++)
                for (int k = 0; k < GasTracers.Count; k++) output.Gas[k][c] = Core.Gas.Q[c * GasTracers.Count + k];
            double kappa = (double)GlobalAtmosphereV2Constants.GasConstantDryAir / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            for (int c = 0; c < n; c++)
            {
                int bottom = 7 * n + c; double ps = Core.State.SurfacePressurePascals[c];
                output.SurfacePressurePa[c] = (float)ps;
                output.SurfaceTemperatureK[c] = (float)Core.Moisture.SurfaceTemperature[c];
                output.SurfaceLandTemperatureK[c] = (float)Core.Moisture.SurfaceLandTemperature[c];
                output.SurfaceSeaTemperatureK[c] = (float)Core.SeaSurfaceMeanTemperature(c);
                output.SeaIceCover[c] = Core.SeaIceCover(c);
                output.SeaIceThicknessMeters[c] = Core.SeaIceThickness == null ? 0f : Core.SeaIceThickness[c];
                for (int l = 0; l < 8; l++)
                {
                    int i = l * n + c; double pressure = Core.LayerCenterPressurePascals[i];
                    double temperatureAtLayer = Core.LayerTemperatureKelvin[i];
                    double mixing = Core.Moisture.Vapor[i] / Core.Moisture.Mass(Core.State, l, c);
                    output.LayerTemperatureK[i] = (float)temperatureAtLayer;
                    output.LayerPressurePa[i] = (float)pressure;
                    output.LayerHumidity[i] = (float)Math.Max(0, Math.Min(1, mixing / MoistPhysics.Saturation(temperatureAtLayer, pressure)));
                    output.LayerEast[i] = (float)east[i]; output.LayerNorth[i] = (float)north[i];
                    output.LayerCloudMm[i] = (float)(Core.Moisture.Cloud[i] / Core.Mesh.CellAreaSquareMeters[c]);
                }

                double lowerT = Core.State.PotentialTemperatureKelvin[bottom] * Math.Pow(ps / 100000, kappa);
                double lowerQ = Core.Moisture.Vapor[bottom] / Core.Moisture.Mass(Core.State, 7, c);
                output.LowerTemperatureK[c] = (float)lowerT; output.LowerMixingRatio[c] = (float)lowerQ;
                output.LowerHumidity[c] = (float)(lowerQ / MoistPhysics.Saturation(lowerT, ps));
                output.LowerEast[c] = (float)east[bottom]; output.LowerNorth[c] = (float)north[bottom];
                {
                    double ground = Core.Moisture.SurfaceLandTemperature[c], sea = Core.SeaSurfaceMeanTemperature(c);
                    double ocean = Core.SurfaceOceanFraction(c), theta7 = Core.State.PotentialTemperatureKelvin[bottom];
                    double t10 = TenMeterDiagnostics.TemperatureK(theta7, ps, ground);
                    double p10 = TenMeterDiagnostics.PressurePascals(ps, t10);
                    double t10Sea = TenMeterDiagnostics.TemperatureK(theta7, ps, sea), q10Sea = TenMeterDiagnostics.MixingRatio(lowerQ, 1, sea, ps);
                    output.TenMeterSeaTemperatureK[c] = (float)t10Sea; output.TenMeterSeaMixingRatio[c] = (float)q10Sea;
                    output.TenMeterSeaHumidity[c] = (float)TenMeterDiagnostics.RelativeHumidity(q10Sea, t10Sea, p10);
                    double z7 = TenMeterDiagnostics.LayerHeightMeters(Core.LayerTemperatureKelvin[bottom], ps, Core.LayerCenterPressurePascals[bottom]);
                    TenMeterDiagnostics.Wind(east[bottom], north[bottom], z7, TenMeterDiagnostics.RoughnessLengthMeters(Core.SurfaceRoughness(c), ocean),
                        ocean, Core.Mesh.CellCenterY[c], out double e10, out double n10);
                    double q10 = lowerQ;
                    output.TenMeterTemperatureK[c] = (float)t10; output.TenMeterPressurePa[c] = (float)p10;
                    output.TenMeterEast[c] = (float)e10; output.TenMeterNorth[c] = (float)n10;
                    output.TenMeterMixingRatio[c] = (float)q10;
                    output.TenMeterHumidity[c] = (float)TenMeterDiagnostics.RelativeHumidity(q10, t10, p10);
                }
                if (ps <= 50000)
                {
                    output.UpperTemperatureK[c] = output.LayerTemperatureK[bottom];
                    output.UpperMixingRatio[c] = output.LowerMixingRatio[c];
                    output.UpperHumidity[c] = output.LowerHumidity[c];
                    output.UpperEast[c] = output.LowerEast[c]; output.UpperNorth[c] = output.LowerNorth[c];
                    double columnCloud = 0;
                    for (int l = 0; l < 8; l++) columnCloud += Core.Moisture.Cloud[l * n + c] / Core.Mesh.CellAreaSquareMeters[c];
                    output.Height500Meters[c] = Core.SurfaceElevationMeters[c];
                    output.LowerCloudMm[c] = 0; output.UpperCloudMm[c] = (float)columnCloud;
                    output.CloudCoverage[c] = (float)MoistPhysics.CloudCoverage(columnCloud);
                    output.RainMmPerHour[c] = (float)((Core.Moisture.RainKg[c] - previousRain[c]) / Core.Mesh.CellAreaSquareMeters[c]);
                    continue;
                }
                int a = 0;
                while (a < 6 && Core.LayerCenterPressurePascals[(a + 1) * n + c] < 50000) a++;
                int ia = a * n + c, ib = (a + 1) * n + c;
                double pa = Core.LayerCenterPressurePascals[ia], pb = Core.LayerCenterPressurePascals[ib];
                double firstTemperature = Core.LayerTemperatureKelvin[ia];
                double firstQ = Core.Moisture.Vapor[ia] / Core.Moisture.Mass(Core.State, a, c);
                double firstEast = east[ia], firstNorth = north[ia];
                double secondTemperature = Core.LayerTemperatureKelvin[ib];
                double secondQ = Core.Moisture.Vapor[ib] / Core.Moisture.Mass(Core.State, a + 1, c);
                double secondEast = east[ib], secondNorth = north[ib];

                if (pb < 50000 && ps >= 50000)
                {

                    ia = bottom; pa = Core.LayerCenterPressurePascals[bottom]; pb = ps;
                    firstTemperature = Core.LayerTemperatureKelvin[bottom]; firstQ = lowerQ;
                    firstEast = east[bottom]; firstNorth = north[bottom];
                    secondTemperature = lowerT; secondQ = lowerQ;
                    secondEast = east[bottom]; secondNorth = north[bottom];
                }

                double fraction;
                if (pa <= 50000 && pb >= 50000 && pb > pa)
                    fraction = PressureFraction(pa, pb, 50000);
                else
                    fraction = Math.Abs(50000 - pa) <= Math.Abs(50000 - pb) ? 0 : 1;
                double Mix(double first, double second) => first + fraction * (second - first);
                double temperature = Mix(firstTemperature, secondTemperature);
                double q = Mix(firstQ, secondQ);
                output.UpperTemperatureK[c] = (float)temperature; output.UpperMixingRatio[c] = (float)q;
                output.UpperHumidity[c] = (float)(q / MoistPhysics.Saturation(temperature, 50000));
                output.UpperEast[c] = (float)Mix(firstEast, secondEast); output.UpperNorth[c] = (float)Mix(firstNorth, secondNorth);
                double phi = 0, lowerCloud = 0, upperCloud = 0;
                for (int l = 7; l >= 0; l--)
                {
                    double pu = Core.VerticalCoordinate.InterfacePressurePascals(l, (float)ps);
                    double pl = Core.VerticalCoordinate.InterfacePressurePascals(l + 1, (float)ps);
                    if (pl > 50000) phi += GlobalAtmosphereV2Constants.GasConstantDryAir * Core.LayerTemperatureKelvin[l * n + c]
                        * Math.Log(pl / Math.Max(50000, pu));
                    double cloud = Core.Moisture.Cloud[l * n + c] / Core.Mesh.CellAreaSquareMeters[c];
                    double lowerFraction = Math.Max(0, Math.Min(1, (pl - Math.Max(50000, pu)) / (pl - pu)));
                    lowerCloud += cloud * lowerFraction; upperCloud += cloud * (1 - lowerFraction);
                }
                output.Height500Meters[c] = Core.SurfaceElevationMeters[c]
                    + (float)(phi / GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared);
                output.LowerCloudMm[c] = (float)lowerCloud; output.UpperCloudMm[c] = (float)upperCloud;
                output.CloudCoverage[c] = (float)MoistPhysics.CloudCoverage(lowerCloud + upperCloud);
                output.RainMmPerHour[c] = (float)((Core.Moisture.RainKg[c] - previousRain[c]) / Core.Mesh.CellAreaSquareMeters[c]);
            }
            return output;
        }
        internal static double PressureFraction(double upperPa, double lowerPa, double targetPa)
        {
            if (upperPa <= 0 || lowerPa <= upperPa || targetPa < upperPa || targetPa > lowerPa)
                throw new InvalidOperationException("Pressure surface is not bracketed.");
            return Math.Log(targetPa / upperPa) / Math.Log(lowerPa / upperPa);
        }
    }
}
