namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal struct V2CompensatedSum
    {
        public double Value;
        private double correction;
        public void Add(double value)
        {
            double adjusted = value - correction, next = Value + adjusted;
            correction = (next - Value) - adjusted;
            Value = next;
        }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        private double EdgeMass(GlobalAtmosphereV2State state, int layer, int edge)
        {
            double depth = 0.5 * ((double)state.SurfacePressurePascals[Mesh.EdgeCellA[edge]]
                + state.SurfacePressurePascals[Mesh.EdgeCellB[edge]]) - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
            return (double)Mesh.DualEdgeLengthMeters[edge] * Mesh.PrimalEdgeDistanceMeters[edge]
                * VerticalCoordinate.LayerDeltaB[layer] * depth / GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared;
        }

        public double MeasureBudgetEnergy() => MeasureBudgetEnergy(State);

        private double MeasureBudgetEnergy(GlobalAtmosphereV2State state)
        {
            var energy = new V2CompensatedSum();
            energy.Add(ThermalEnergy(state));
            for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                for (int edge = 0; edge < Mesh.EdgeCount; edge++)
                {
                    double wind = state.EdgeNormalWindMetersPerSecond[layer * Mesh.EdgeCount + edge];
                    energy.Add(0.5 * EdgeMass(state, layer, edge) * wind * wind);
                }
            return energy.Value;
        }

        private double ThermalEnergy(GlobalAtmosphereV2State state)
        {
            var energy = new V2CompensatedSum();
            double r = GlobalAtmosphereV2Constants.GasConstantDryAir;
            double cv = GlobalAtmosphereV2Constants.SpecificHeatConstantVolumeDryAir;
            double g = GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared;
            double kappa = GlobalAtmosphereV2Constants.GasConstantDryAir / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            for (int cell = 0; cell < Mesh.CellCount; cell++)
            {
                double ps = state.SurfacePressurePascals[cell];
                double originalDepth = (double)state.SurfacePressurePascals[cell] - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
                double depth = ps - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
                double phi = g * SurfaceElevationMeters[cell];
                for (int layer = GlobalAtmosphereV2Constants.LayerCount - 1; layer >= 0; layer--)
                {
                    int i = layer * Mesh.CellCount + cell;
                    double bu = VerticalCoordinate.InterfaceB[layer], bl = VerticalCoordinate.InterfaceB[layer + 1];
                    double pu = VerticalCoordinate.InterfaceA[layer] + bu * ps;
                    double pl = VerticalCoordinate.InterfaceA[layer + 1] + bl * ps;
                    double pc = 0.5 * (pu + pl), db = VerticalCoordinate.LayerDeltaB[layer];
                    double theta = db * originalDepth * state.PotentialTemperatureKelvin[i] / (db * depth);
                    double exner = Math.Pow(pc / GlobalAtmosphereV2Constants.StandardPressurePascals, kappa);
                    double temperature = theta * exner;
                    double logCenter = Math.Log(pl / pc), logDepth = Math.Log(pl / pu);
                    double centerPhi = phi + r * temperature * logCenter;
                    double mass = Mesh.CellAreaSquareMeters[cell] * db * depth / g;
                    energy.Add(mass * (cv * temperature + centerPhi));
                    phi += r * temperature * logDepth;
                }
            }
            return energy.Value;
        }
    }
}
