namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        private float[] surfaceBaseK, surfaceAlbedo, surfaceHeatCapacity, surfaceRoughness;
        private float[] surfaceMoisture, surfaceOcean, surfaceIce, surfaceElevation;
        private float[] surfaceEdgeDrag;
        private float[] surfaceAir, surfaceAirOffset, surfaceAirCapacity, surfaceAirDelta;
        private float[] surfaceExternalHeat, surfaceCloudData;
        private double[] surfaceWork;

        internal bool RefreshCloudOptics = true;

        private float surfaceDragBaseFactor = 0.65f;
        internal bool SurfaceCouplingEnabled => surfaceBaseK != null;
        internal float SurfaceDragBaseFactor => surfaceDragBaseFactor;

        internal float SurfaceRoughness(int column) => surfaceRoughness == null ? 0.04f : surfaceRoughness[column];

        internal void ConfigureSurface(AutodriveSurface source, bool initializeDynamic)
        {
            int n = Mesh.CellCount;
            if (source == null || source.ColumnCount != n) throw new ArgumentException("Surface column count does not match the atmosphere mesh.");
            surfaceBaseK = new float[n]; surfaceAlbedo = new float[n]; surfaceHeatCapacity = new float[n];
            surfaceRoughness = new float[n]; surfaceMoisture = new float[n]; surfaceOcean = new float[n];
            surfaceIce = new float[n]; surfaceElevation = new float[n];
            bool[] set = new bool[n];
            for (int c = 0; c < n; c++)
            {
                float w = source.Weight[c];
                if (w <= 0 || float.IsNaN(w) || float.IsInfinity(w)) continue;
                set[c] = true;
                surfaceBaseK[c] = Clamp(source.BaseTemperatureK[c] / w - (OceanCirculation ? source.CurrentOffsetK[c] / w : 0), 180, 340);
                surfaceAlbedo[c] = Clamp(source.Albedo[c] / w, 0.02f, 0.9f);
                surfaceHeatCapacity[c] = Clamp(source.HeatCapacity[c] / w, 0.1f, 1f);
                surfaceRoughness[c] = Clamp(source.Roughness[c] / w, 0, 1);
                surfaceMoisture[c] = Clamp(source.MoistureAvailability[c] / w, 0, 1);
                surfaceOcean[c] = Clamp(source.OceanFraction[c] / w, 0, 1);
                surfaceIce[c] = Clamp(source.IceFraction[c] / w, 0, 1);
                surfaceElevation[c] = Clamp(source.ElevationMeters[c] / w, 0, 6000);
            }

            for (int pass = 0; pass < 4; pass++)
            {
                bool changed = false;
                for (int c = 0; c < n; c++) if (!set[c])
                {
                    int count = 0;
                    for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
                    {
                        int edge = Mesh.CellEdgeIds[s]; int other = Mesh.EdgeCellA[edge] == c ? Mesh.EdgeCellB[edge] : Mesh.EdgeCellA[edge];
                        if (!set[other]) continue;
                        surfaceBaseK[c] += surfaceBaseK[other]; surfaceAlbedo[c] += surfaceAlbedo[other];
                        surfaceHeatCapacity[c] += surfaceHeatCapacity[other]; surfaceRoughness[c] += surfaceRoughness[other];
                        surfaceMoisture[c] += surfaceMoisture[other]; surfaceOcean[c] += surfaceOcean[other];
                        surfaceIce[c] += surfaceIce[other]; surfaceElevation[c] += surfaceElevation[other]; count++;
                    }
                    if (count == 0) continue;
                    surfaceBaseK[c] /= count; surfaceAlbedo[c] /= count; surfaceHeatCapacity[c] /= count;
                    surfaceRoughness[c] /= count; surfaceMoisture[c] /= count; surfaceOcean[c] /= count;
                    surfaceIce[c] /= count; surfaceElevation[c] /= count; set[c] = true; changed = true;
                }
                if (!changed) break;
            }
            for (int c = 0; c < n; c++) if (!set[c]) throw new InvalidOperationException("Surface aggregation did not cover the f81 mesh.");
            ApplyDynamicalTerrain(initializeDynamic);
            surfaceEdgeDrag = new float[Mesh.EdgeCount];
            for (int e = 0; e < Mesh.EdgeCount; e++)
                surfaceEdgeDrag[e] = surfaceDragBaseFactor + surfaceRoughness[Mesh.EdgeCellA[e]] + surfaceRoughness[Mesh.EdgeCellB[e]];
            Moisture.ConfigureSurface(surfaceMoisture, surfaceOcean, surfaceIce);
            surfaceAir = new float[n]; surfaceAirOffset = new float[n]; surfaceAirCapacity = new float[n]; surfaceAirDelta = new float[n];
            surfaceExternalHeat = new float[n];
            if (initializeDynamic)
                for (int c = 0; c < n; c++)
                    Moisture.SurfaceTemperature[c] = Moisture.SurfaceDeepTemperature[c] = Moisture.SurfaceLandTemperature[c]
                        = Moisture.SurfaceSeaTemperature[c] = Moisture.SurfaceSeaDeepTemperature[c] = Moisture.SurfaceIceTemperature[c] = surfaceBaseK[c];
            DeriveLandProperties();
            InitializeSlowSurface(source, set);
            if (PendingUnderIceRaise) RaiseUnderIceOceanToFreezing();
            if (OceanCirculation) BuildOceanCirculation();
        }

        private void ApplyDynamicalTerrain(bool initializeDynamic)
        {
            int n = Mesh.CellCount;
            var oldPressure = initializeDynamic ? (float[])State.SurfacePressurePascals.Clone() : null;
            Array.Copy(surfaceElevation, SurfaceElevationMeters, n);
            if (initializeDynamic)
            {
                for (int c = 0; c < n; c++)
                {
                    double oldPs = oldPressure[c];
                    double scaleTemperature = Math.Max(230, Math.Min(310, surfaceBaseK[c]));
                    double newPs = GlobalAtmosphereV2Constants.StandardPressurePascals * Math.Exp(
                        -GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared * SurfaceElevationMeters[c]
                        / (GlobalAtmosphereV2Constants.GasConstantDryAir * scaleTemperature));
                    State.SurfacePressurePascals[c] = (float)Math.Max(
                        GlobalAtmosphereV2Constants.ModelTopPressurePascals + 1000, Math.Min(105000, newPs));
                    for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                    {
                        int i = layer * n + c;
                        double beforePressure = VerticalCoordinate.LayerCenterPressurePascals(layer, (float)oldPs);
                        double afterPressure = VerticalCoordinate.LayerCenterPressurePascals(layer, State.SurfacePressurePascals[c]);
                        State.PotentialTemperatureKelvin[i] += (float)(
                            AutodriveThermalProfile.PotentialTemperature(afterPressure, Mesh.CellCenterY[c])
                            - AutodriveThermalProfile.PotentialTemperature(beforePressure, Mesh.CellCenterY[c]));
                    }
                }
                Moisture.RebaseForTerrain(oldPressure);
            }
            ReconstructHydrostaticState();
            if (initializeDynamic)
            {
                InitializeGeostrophicWindFromHydrostaticPressure();
                ProjectAllLayerWindsDivergenceFree(100, 1e-7);
            }
        }

        internal double SurfaceCalendarOffsetSeconds;
        internal double SurfaceClockSeconds => State.ElapsedSeconds + SurfaceCalendarOffsetSeconds;

        internal float SurfaceLongitudeRadians(int column)
            => (float)Math.Atan2(Mesh.CellCenterZ[column], Mesh.CellCenterX[column]);

        private static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(max, value));

        private void ApplySurfaceFlux(double seconds, ref AutodriveWork result)
        {
            if (!SurfaceCouplingEnabled || gpuWaveDevice == null || seconds <= 0) return;
            int n = Mesh.CellCount, l = 7;

            bool refresh = RefreshCloudOptics; RefreshCloudOptics = false;
            if (refresh)
            {
                surfaceCloudData ??= new float[16 * n];
                V2Parallel.For(n, c =>
                {
                    double area = Mesh.CellAreaSquareMeters[c];
                    for (int layer = 0; layer < 8; layer++)
                    {
                        int k = layer * n + c;
                        surfaceCloudData[k] = (float)(Moisture.Cloud[k] / area); surfaceCloudData[8 * n + k] = (float)LayerTemperatureKelvin[k];
                    }
                });
            }
            if (AtmosphericRadiation) PrepareRadiation();
            V2Parallel.For(n, c =>
            {
                int i = l * n + c; surfaceAir[c] = LayerTemperatureKelvin[i];

                surfaceAirOffset[c] = (float)(State.PotentialTemperatureKelvin[i]
                    * Math.Pow(State.SurfacePressurePascals[c] / 100000, GlobalAtmosphereV2Constants.GasConstantDryAir / GlobalAtmosphereV2Constants.SpecificHeatDryAir)
                    - LayerTemperatureKelvin[i]);
                double area = Mesh.CellAreaSquareMeters[c];
                double ps = State.SurfacePressurePascals[c];
                double above = 0;
                for (int upper = 0; upper < l; upper++) above += Moisture.Mass(State, upper, c);
                double pu = VerticalCoordinate.InterfaceA[l] + VerticalCoordinate.InterfaceB[l] * ps;
                double pl = VerticalCoordinate.InterfaceA[l + 1] + VerticalCoordinate.InterfaceB[l + 1] * ps;
                double pc = 0.5 * (pu + pl), mass = Moisture.Mass(State, l, c);
                double thermalCapacity = mass * (GlobalAtmosphereV2Constants.SpecificHeatDryAir - GlobalAtmosphereV2Constants.GasConstantDryAir)
                    + GlobalAtmosphereV2Constants.GasConstantDryAir * (mass * Math.Log(pl / pc) + above * Math.Log(pl / pu));
                surfaceAirCapacity[c] = (float)(thermalCapacity / area);
                surfaceTransmission[c] = (float)((externalSunlightTransmission == null ? 1f : externalSunlightTransmission[c])
                    * (PassiveTracers == null ? 1f : PassiveTracers.OpticalTransmission(c))
                    * (AtmosphericRadiation ? 1 - RadiationAirAbsorption(c) : 1));
                surfaceExternalHeat[c] = externalSurfaceHeatWatts == null ? 0f
                    : (float)(externalSurfaceHeatWatts[c] / area);
            });
            gpuWaveDevice.Surface(Moisture.SurfaceLandTemperature, Moisture.SurfaceDeepTemperature, Moisture.SurfaceSeaTemperature,
                Moisture.SurfaceSeaDeepTemperature, Moisture.SurfaceIceTemperature, surfaceAir, surfaceAirOffset, surfaceTransmission, surfaceAirCapacity,
                surfaceExternalHeat, refresh ? surfaceCloudData : null, CloudOpticalScale, SolarScale, surfaceAirDelta, seconds, SurfaceClockSeconds,
                AtmosphericRadiation ? 2u : 0u, AtmosphericRadiation ? radiationDown : null);
            surfaceWork ??= new double[n];
            V2Parallel.For(n, c =>
            {
                ClampUnderIceOcean(c);
                MixSurfaceTemperature(c);
                int i = l * n + c; float before = State.PotentialTemperatureKelvin[i];
                double ps = State.SurfacePressurePascals[c];
                double pc = VerticalCoordinate.LayerCenterPressurePascals(l, (float)ps);
                double pi = Math.Pow(pc / 100000, GlobalAtmosphereV2Constants.GasConstantDryAir / GlobalAtmosphereV2Constants.SpecificHeatDryAir);
                float after = (float)(before + surfaceAirDelta[c] / pi); State.PotentialTemperatureKelvin[i] = after;
                surfaceWork[c] = surfaceAirCapacity[c] * Mesh.CellAreaSquareMeters[c] * ((double)after - before) * pi;
            });

            for (int c = 0; c < n; c++) { result.Heating += Math.Max(0, surfaceWork[c]); result.Cooling += Math.Min(0, surfaceWork[c]); }
            if (AtmosphericRadiation) ApplyAtmosphericRadiation(seconds, ref result);
        }

        internal float SurfaceDragMultiplier(int edge) => surfaceEdgeDrag == null ? 1f : surfaceEdgeDrag[edge];

        internal void SetSurfaceDragBaseFactor(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f || value > 1.5f)
                throw new ArgumentOutOfRangeException(nameof(value));
            surfaceDragBaseFactor = value;
        }
    }

    internal sealed partial class MoistPhysics
    {
        private float[] surfaceMoisture, surfaceOcean, surfaceIce;
        internal void ConfigureSurface(float[] moisture, float[] ocean, float[] ice)
        { surfaceMoisture = moisture; surfaceOcean = ocean; surfaceIce = ice; }
        internal void RebaseForTerrain(float[] oldSurfacePressure)
        {
            for (int c = 0; c < n; c++)
            {
                double oldDepth = oldSurfacePressure[c] - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
                double newDepth = core.State.SurfacePressurePascals[c] - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
                double ratio = newDepth / oldDepth;
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    int i = layer * n + c;
                    Vapor[i] *= ratio;
                    Cloud[i] *= ratio;
                }
            }
            InitialWater = Sum(Vapor) + Sum(Cloud);
        }
        private double SurfaceEvaporationFactor(int c)
        {
            if (surfaceMoisture == null) return 1;
            return Math.Max(0.01, surfaceOcean[c] * (1 - surfaceIce[c]) + (1 - surfaceOcean[c]) * surfaceMoisture[c]);
        }
    }
}
