namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal bool AtmosphericRadiation;

        internal double RadiationDryDepth = 1.0, RadiationVaporOpacity = 0.1, RadiationOzoneShare = 0.005, RadiationVaporAbsorptionScale = 1;

        internal double RadiationCloudEmissivity = 1;

        internal double RadiationUpperDepth = 0.2;

        internal double RadiationLayerFloor;

        internal double RadiationOpaqueFraction, RadiationOpaqueDryDepth = 2, RadiationOpaqueVaporOpacity = 0.1;

        internal double RadiationContinuumOpacity;

        internal double RelaxationScale = 1;
        private float[] radiationDown, radiationVaporAbsorption;
        private double[] radiationLayerW, radiationWork, radiationColumnOlr, radiationColumnAtmLw, radiationColumnSolar;
        internal double LastOutgoingLongwaveW, LastSurfaceDownLongwaveW, LastAtmosphereLongwaveW, LastAtmosphereSolarW;
        private const double Sigma = 5.670374419e-8, RadiationDiffusivity = 1.66;

        internal static double VaporAbsorptance(double waterKgPerM2)
        {
            double u = Math.Max(0, waterKgPerM2) / 10 * RadiationDiffusivity;
            return 2.9 * u / (Math.Pow(1 + 141.5 * u, 0.635) + 5.925 * u);
        }

        internal void PrepareRadiation()
        {
            int n = Mesh.CellCount; var coord = VerticalCoordinate;
            radiationDown ??= new float[n]; radiationVaporAbsorption ??= new float[n];
            radiationLayerW ??= new double[8 * n]; radiationWork ??= new double[n];
            radiationColumnOlr ??= new double[n]; radiationColumnAtmLw ??= new double[n]; radiationColumnSolar ??= new double[n];
            V2Parallel.For(n, c =>
            {
                double ps = State.SurfacePressurePascals[c], area = Mesh.CellAreaSquareMeters[c], water = 0;
                Span<double> emit = stackalloc double[8], tr = stackalloc double[8], vapor = stackalloc double[8], share = stackalloc double[8];
                Span<double> cloudPass = stackalloc double[8], upBelow = stackalloc double[8], continuum = stackalloc double[8];
                for (int l = 0; l < 8; l++)
                {
                    int i = l * n + c;
                    double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps, pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                    vapor[l] = Math.Max(0, Moisture.Vapor[i]) / area; water += vapor[l];
                    share[l] = (pl - pu) / ps;
                    continuum[l] = RadiationContinuumOpacity * vapor[l] * (vapor[l] / ((pl - pu) / GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared)) / 0.01;
                    cloudPass[l] = 1 - RadiationCloudEmissivity * MoistPhysics.CloudCoverage(Moisture.Cloud[i] / area);
                    double t = LayerTemperatureKelvin[i];
                    emit[l] = Sigma * t * t * t * t;
                    radiationLayerW[i] = 0;
                }
                double land = LandFraction(c), sea = 1 - land, ice = IceShareAt(c);
                double tl = Moisture.SurfaceLandTemperature[c], tw = Moisture.SurfaceSeaTemperature[c], ti = Moisture.SurfaceIceTemperature[c];
                double surfaceEmit = Sigma * (land * 0.94 * tl * tl * tl * tl + sea * (1 - ice) * 0.94 * tw * tw * tw * tw + sea * ice * 0.98 * ti * ti * ti * ti);
                double olr = 0, downTotal = 0, atm = 0;
                int bands = RadiationOpaqueFraction > 0 ? 2 : 1;
                for (int k = 0; k < bands; k++)
                {
                    double weight = k == 0 ? 1 - RadiationOpaqueFraction : RadiationOpaqueFraction;
                    double dry = k == 0 ? RadiationDryDepth : RadiationOpaqueDryDepth, kv = k == 0 ? RadiationVaporOpacity : RadiationOpaqueVaporOpacity;
                    for (int l = 0; l < 8; l++)
                        tr[l] = cloudPass[l] * Math.Exp(-RadiationDiffusivity * (dry * share[l] + kv * vapor[l] + (l < 2 ? RadiationUpperDepth : 0) + RadiationLayerFloor
                            + (k == 0 ? continuum[l] : 0)));
                    double upFlux = weight * surfaceEmit;
                    for (int l = 7; l >= 0; l--) { upBelow[l] = upFlux; upFlux = upFlux * tr[l] + (1 - tr[l]) * weight * emit[l]; }
                    double downFlux = 0;
                    for (int l = 0; l < 8; l++)
                    {
                        double w = (1 - tr[l]) * (upBelow[l] + downFlux - 2 * weight * emit[l]);
                        radiationLayerW[l * n + c] += w; atm += w;
                        downFlux = downFlux * tr[l] + (1 - tr[l]) * weight * emit[l];
                    }
                    olr += upFlux; downTotal += downFlux;
                }
                double down = downTotal, up = olr;
                radiationDown[c] = (float)down;
                radiationColumnOlr[c] = up; radiationColumnAtmLw[c] = atm;
                radiationVaporAbsorption[c] = (float)(RadiationVaporAbsorptionScale * VaporAbsorptance(water));
            });
        }

        internal void ApplyRadiationPreset(bool on)
        {
            AtmosphericRadiation = on;
            if (on)
            {
                RadiationCloudEmissivity = 0.4; RadiationUpperDepth = 0.05; RadiationOzoneShare = 0.005;
                RadiationDryDepth = 0.05; RadiationVaporOpacity = 0.01; RadiationLayerFloor = 0;
                RadiationOpaqueFraction = 0.6; RadiationOpaqueDryDepth = 1; RadiationOpaqueVaporOpacity = 0.1; RadiationContinuumOpacity = 0.06;
                RelaxationScale = 0;
                Moisture.SetLatentHeatingFraction(1.0);
                SnowCover = true;

                OceanDiffusivityTaper = 0;
            }
            else { RelaxationScale = 1; SnowCover = false; OceanDiffusivityTaper = 4; }
            oceanEdgeFactor = null;
        }

        private double RadiationAirAbsorption(int c) => radiationVaporAbsorption[c] + RadiationOzoneShare;

        private void ApplyAtmosphericRadiation(double seconds, ref AutodriveWork result)
        {
            int n = Mesh.CellCount; var coord = VerticalCoordinate;
            double clock = SurfaceClockSeconds, days = clock / 86400.0, years = clock / (60 * 86400.0);
            double dayP = days - Math.Floor(days), yearP = years - Math.Floor(years);
            double declination = 23.5 * Math.PI / 180 * Math.Sin(2 * Math.PI * yearP), sinD = Math.Sin(declination), cosD = Math.Cos(declination);
            double rd = GlobalAtmosphereV2Constants.GasConstantDryAir, cp = GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            V2Parallel.For(n, c =>
            {
                double latY = Mesh.CellCenterY[c], cosLat = Math.Sqrt(Math.Max(0, 1 - latY * latY));
                double sinE = Math.Max(0, Math.Min(1, latY * sinD + cosLat * cosD * Math.Cos(2 * Math.PI * dayP + SurfaceLongitudeRadians(c) - Math.PI)));
                double shade = externalSunlightTransmission == null ? 1 : externalSunlightTransmission[c];
                double area = Mesh.CellAreaSquareMeters[c], toa = 1361 * SolarScale * sinE * shade;
                double vaporSolar = toa * radiationVaporAbsorption[c], ozoneSolar = toa * RadiationOzoneShare;
                double ps = State.SurfacePressurePascals[c], above = 0, work = 0, vapor = 0, topMass = 0;
                for (int l = 0; l < 8; l++) vapor += Math.Max(0, Moisture.Vapor[l * n + c]);
                for (int l = 0; l < 2; l++) topMass += Moisture.Mass(State, l, c);
                for (int l = 0; l < 8; l++)
                {
                    int i = l * n + c; double mass = Moisture.Mass(State, l, c);
                    double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps, pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                    double pc = 0.5 * (pu + pl), pi = Math.Pow(pc / 100000, rd / cp);
                    double capacity = mass * (cp - rd) + rd * (mass * Math.Log(pl / pc) + above * Math.Log(pl / pu));
                    above += mass;
                    double watts = radiationLayerW[i]
                        + (vapor > 0 ? vaporSolar * Math.Max(0, Moisture.Vapor[i]) / vapor : 0)
                        + (l < 2 && topMass > 0 ? ozoneSolar * mass / topMass : 0);
                    double temperature = State.PotentialTemperatureKelvin[i] * pi;
                    float theta = (float)((temperature + watts * area * seconds / capacity) / pi);
                    work += capacity * (theta * pi - temperature);
                    State.PotentialTemperatureKelvin[i] = theta;
                }
                radiationWork[c] = work;
                radiationColumnSolar[c] = vaporSolar + ozoneSolar;
            });
            double olr = 0, dn = 0, atm = 0, sol = 0, total = 0;
            for (int c = 0; c < n; c++)
            {
                double w = radiationWork[c]; if (w > 0) result.Heating += w; else result.Cooling += w;
                double a = Mesh.CellAreaSquareMeters[c]; total += a;
                olr += a * radiationColumnOlr[c]; dn += a * radiationDown[c]; atm += a * radiationColumnAtmLw[c]; sol += a * radiationColumnSolar[c];
            }
            LastOutgoingLongwaveW = olr / total; LastSurfaceDownLongwaveW = dn / total; LastAtmosphereLongwaveW = atm / total; LastAtmosphereSolarW = sol / total;
        }
    }
}
