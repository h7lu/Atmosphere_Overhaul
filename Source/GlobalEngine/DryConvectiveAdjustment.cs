namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal bool DryConvectiveAdjustment = true;

        internal int LastConvectiveColumns;
        private int[] convectiveFlags;

        private void ApplyDryConvectiveAdjustment()
        {
            if (!DryConvectiveAdjustment) { LastConvectiveColumns = 0; return; }
            int n = Mesh.CellCount; var coord = VerticalCoordinate;
            double rd = GlobalAtmosphereV2Constants.GasConstantDryAir, cp = GlobalAtmosphereV2Constants.SpecificHeatDryAir, kappa = rd / cp;
            convectiveFlags ??= new int[n];
            float[] theta = State.PotentialTemperatureKelvin; double[] vapor = Moisture.Vapor;
            V2Parallel.For(n, c =>
            {
                convectiveFlags[c] = 0;
                if (theta[7 * n + c] <= theta[6 * n + c]) return;
                double ps = State.SurfacePressurePascals[c], above = 0;
                Span<double> weight = stackalloc double[8], mass = stackalloc double[8];
                for (int l = 0; l < 8; l++)
                {
                    double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps, pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                    double pc = 0.5 * (pu + pl), m = Moisture.Mass(State, l, c);
                    double capacity = m * (cp - rd) + rd * (m * Math.Log(pl / pc) + above * Math.Log(pl / pu));
                    above += m; mass[l] = m; weight[l] = capacity * Math.Pow(pc / 100000, kappa);
                }
                int top = 7; double sumWeight = weight[7], sumEnergy = weight[7] * theta[7 * n + c];
                while (top > 0 && sumEnergy / sumWeight > theta[(top - 1) * n + c])
                {
                    top--; sumWeight += weight[top]; sumEnergy += weight[top] * theta[top * n + c];
                }
                float mixed = (float)(sumEnergy / sumWeight);
                double totalVapor = 0, totalMass = 0;
                for (int l = top; l < 8; l++) { theta[l * n + c] = mixed; totalVapor += vapor[l * n + c]; totalMass += mass[l]; }
                for (int l = top; l < 8; l++) vapor[l * n + c] = mass[l] * totalVapor / totalMass;
                convectiveFlags[c] = 1;
            });
            int count = 0; for (int c = 0; c < n; c++) count += convectiveFlags[c];
            LastConvectiveColumns = count;
        }
    }
}
