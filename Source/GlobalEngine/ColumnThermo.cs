using System;

namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed class ColumnThermoTable
    {
        private readonly GlobalAtmosphereV2DryCore core;
        private readonly int n;
        internal readonly double[] Mass, Exner, Capacity;
        private readonly float[] cachedPs;
        private static readonly double Rd = GlobalAtmosphereV2Constants.GasConstantDryAir;
        private static readonly double Cp = GlobalAtmosphereV2Constants.SpecificHeatDryAir;
        private static readonly double Gravity = GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared;

        internal ColumnThermoTable(GlobalAtmosphereV2DryCore core)
        {
            this.core = core; n = core.Mesh.CellCount;
            Mass = new double[8 * n]; Exner = new double[8 * n]; Capacity = new double[8 * n];
            cachedPs = new float[n];
            for (int c = 0; c < n; c++) cachedPs[c] = float.NaN;
        }

                internal void Ensure(GlobalAtmosphereV2State state, int c)
        {
            float psFloat = state.SurfacePressurePascals[c];
            if (cachedPs[c] == psFloat) return;
            var coord = core.VerticalCoordinate;
            double ps = psFloat, above = 0;
            var areas = core.Mesh.CellAreaSquareMeters;
            for (int l = 0; l < 8; l++)
            {
                int i = l * n + c;
                double pu = coord.InterfaceA[l] + coord.InterfaceB[l] * ps;
                double pl = coord.InterfaceA[l + 1] + coord.InterfaceB[l + 1] * ps;
                double pc = (pu + pl) * 0.5;
                double mass = areas[c] * coord.LayerDeltaB[l] * (ps - 5000) / Gravity;
                Mass[i] = mass; Exner[i] = Math.Pow(pc / 100000, Rd / Cp);
                Capacity[i] = mass * (Cp - Rd) + Rd * (mass * Math.Log(pl / pc) + above * Math.Log(pl / pu));
                above += mass;
            }
            cachedPs[c] = psFloat;
        }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        private ColumnThermoTable columnThermo;
                internal ColumnThermoTable Thermo => columnThermo ??= new ColumnThermoTable(this);
    }
}
