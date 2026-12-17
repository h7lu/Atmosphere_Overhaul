namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal static class HydrostaticReconstructionV2
    {
        public static void Compute(
            GlobalAtmosphereV2State state,
            HybridPressureCoordinateV2 coordinate,
            float[] surfaceElevationMeters,
            float[] layerCenterPressurePascals,
            float[] layerTemperatureKelvin,
            float[] interfaceGeopotentialSquareMetersPerSecondSquared,
            float[] layerGeopotentialSquareMetersPerSecondSquared)
        {
            if (state == null || coordinate == null || layerCenterPressurePascals == null
                || layerTemperatureKelvin == null || interfaceGeopotentialSquareMetersPerSecondSquared == null
                || layerGeopotentialSquareMetersPerSecondSquared == null)
            {
                throw new ArgumentNullException();
            }

            int columnCount = state.SurfacePressurePascals.Length;
            int layerCellCount = columnCount * GlobalAtmosphereV2Constants.LayerCount;
            if (layerCenterPressurePascals.Length != layerCellCount
                || layerTemperatureKelvin.Length != layerCellCount
                || layerGeopotentialSquareMetersPerSecondSquared.Length != layerCellCount
                || interfaceGeopotentialSquareMetersPerSecondSquared.Length
                    != columnCount * GlobalAtmosphereV2Constants.InterfaceCount
                || (surfaceElevationMeters != null && surfaceElevationMeters.Length != columnCount))
            {
                throw new ArgumentException("V2 hydrostatic array dimensions do not match the state.");
            }

            float kappa = GlobalAtmosphereV2Constants.GasConstantDryAir
                / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            V2Parallel.For(columnCount, column =>
            {
                float surfacePressure = state.SurfacePressurePascals[column];
                if (surfacePressure <= GlobalAtmosphereV2Constants.ModelTopPressurePascals)
                {
                    throw new InvalidOperationException("V2 surface pressure fell below the fixed model top.");
                }

                int surfaceInterfaceIndex = GlobalAtmosphereV2Constants.LayerCount * columnCount + column;
                float geopotentialAtLowerInterface = GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared
                    * (surfaceElevationMeters == null ? 0f : surfaceElevationMeters[column]);
                interfaceGeopotentialSquareMetersPerSecondSquared[surfaceInterfaceIndex] = geopotentialAtLowerInterface;
                for (int layer = GlobalAtmosphereV2Constants.LayerCount - 1; layer >= 0; layer--)
                {
                    int index = state.LayerCellIndex(column, layer);
                    float upperPressure = coordinate.InterfacePressurePascals(layer, surfacePressure);
                    float lowerPressure = coordinate.InterfacePressurePascals(layer + 1, surfacePressure);
                    float centerPressure = coordinate.LayerCenterPressurePascals(layer, surfacePressure);
                    float temperatureKelvin = state.PotentialTemperatureKelvin[index]
                        * (float)Math.Pow(centerPressure / GlobalAtmosphereV2Constants.StandardPressurePascals, kappa);
                    if (!IsFinite(temperatureKelvin) || temperatureKelvin <= 0f)
                    {
                        throw new InvalidOperationException("V2 potential temperature produced a nonphysical temperature.");
                    }

                    layerCenterPressurePascals[index] = centerPressure;
                    layerTemperatureKelvin[index] = temperatureKelvin;
                    layerGeopotentialSquareMetersPerSecondSquared[index] = geopotentialAtLowerInterface
                        + GlobalAtmosphereV2Constants.GasConstantDryAir * temperatureKelvin
                        * (float)Math.Log(lowerPressure / centerPressure);
                    geopotentialAtLowerInterface += GlobalAtmosphereV2Constants.GasConstantDryAir
                        * temperatureKelvin * (float)Math.Log(lowerPressure / upperPressure);
                    interfaceGeopotentialSquareMetersPerSecondSquared[layer * columnCount + column] =
                        geopotentialAtLowerInterface;
                }
            });
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
