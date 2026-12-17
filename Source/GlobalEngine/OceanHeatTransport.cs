namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal double OceanDiffusivity = 1.5e5;

        internal double OceanDiffusivityTaper = 4;
        private float[] oceanEdgeFactor;

        internal double LastOceanTransportNorthW, LastOceanTransportSouthW;
        private double[] oceanHeatJ, oceanStability;
        private float[] oceanTemperature;

        internal void TransportOceanHeat(double seconds)
        {
            if (OceanDiffusivity <= 0 || !SurfaceMosaicEnabled) return;
            int n = Mesh.CellCount;
            double water = 2e6 * Math.Exp(5 * WaterInertia) * OceanHeatCapacityScale;
            oceanHeatJ ??= new double[n]; oceanTemperature ??= new float[n];
            if (oceanStability == null)
            {

                oceanStability = new double[n];
                for (int e = 0; e < Mesh.EdgeCount; e++)
                {
                    double g = Mesh.DualEdgeLengthMeters[e] / Mesh.PrimalEdgeDistanceMeters[e];
                    oceanStability[Mesh.EdgeCellA[e]] += g; oceanStability[Mesh.EdgeCellB[e]] += g;
                }
                for (int c = 0; c < n; c++) oceanStability[c] /= Mesh.CellAreaSquareMeters[c];
            }
            if (oceanEdgeFactor == null)
            {
                oceanEdgeFactor = new float[Mesh.EdgeCount];
                for (int e = 0; e < Mesh.EdgeCount; e++)
                {
                    double y = 0.5 * (Mesh.CellCenterY[Mesh.EdgeCellA[e]] + Mesh.CellCenterY[Mesh.EdgeCellB[e]]);
                    oceanEdgeFactor[e] = (float)Math.Pow(Math.Max(0, 1 - y * y), 0.5 * OceanDiffusivityTaper);
                }
            }
            double maxStability = 0; for (int c = 0; c < n; c++) maxStability = Math.Max(maxStability, oceanStability[c]);
            int substeps = Math.Max(1, (int)Math.Ceiling(OceanDiffusivity * seconds * 2 * maxStability / 0.4));
            double dt = seconds / substeps, north = 0, south = 0;
            double limit = Math.Sin(20 * Math.PI / 180);
            for (int step = 0; step < substeps; step++)
            {
                for (int c = 0; c < n; c++)
                {
                    oceanHeatJ[c] = 0;
                    double share = seaIceShare[c];
                    oceanTemperature[c] = (float)((1 - share) * Moisture.SurfaceSeaTemperature[c] + share * Moisture.SurfaceSeaDeepTemperature[c]);
                }
                for (int e = 0; e < Mesh.EdgeCount; e++)
                {
                    int a = Mesh.EdgeCellA[e], b = Mesh.EdgeCellB[e];
                    double wet = Math.Min(surfaceOcean[a], surfaceOcean[b]);
                    if (wet <= 1e-4) continue;
                    double flux = OceanDiffusivity * oceanEdgeFactor[e] * water * (oceanTemperature[a] - oceanTemperature[b])
                        * Mesh.DualEdgeLengthMeters[e] / Mesh.PrimalEdgeDistanceMeters[e] * wet;
                    oceanHeatJ[a] -= flux * dt; oceanHeatJ[b] += flux * dt;
                    double ya = Mesh.CellCenterY[a], yb = Mesh.CellCenterY[b];
                    if (ya < limit && yb >= limit) north += flux * dt; else if (yb < limit && ya >= limit) north -= flux * dt;
                    if (ya > -limit && yb <= -limit) south += flux * dt; else if (yb > -limit && ya <= -limit) south -= flux * dt;
                }
                for (int c = 0; c < n; c++)
                {
                    if (oceanHeatJ[c] == 0) continue;
                    double area = Mesh.CellAreaSquareMeters[c] * surfaceOcean[c];
                    double rise = oceanHeatJ[c] / (seaSkinC[c] * area);
                    Moisture.SurfaceSeaTemperature[c] += rise; Moisture.SurfaceSeaDeepTemperature[c] += rise;
                    MixSurfaceTemperature(c);
                }
            }
            LastOceanTransportNorthW = north / seconds; LastOceanTransportSouthW = south / seconds;
        }
    }
}
