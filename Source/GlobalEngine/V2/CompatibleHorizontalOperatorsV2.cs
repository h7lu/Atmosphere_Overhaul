namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal static class CompatibleHorizontalOperatorsV2
    {

        public static void ComputeEdgeGradient(
            IcosahedralAtmosphereMeshV2 mesh,
            float[] cellScalar,
            float[] edgeGradient)
        {
            Validate(mesh, cellScalar, edgeGradient);
            V2Parallel.For(mesh.EdgeCount, edge =>
            {
                int a = mesh.EdgeCellA[edge];
                int b = mesh.EdgeCellB[edge];
                edgeGradient[edge] = (cellScalar[b] - cellScalar[a])
                    / Math.Max(1f, mesh.PrimalEdgeDistanceMeters[edge]);
            });
        }

        public static void ComputeDivergence(
            IcosahedralAtmosphereMeshV2 mesh,
            float[] edgeNormalFlux,
            float[] cellDivergence)
        {
            if (mesh == null || edgeNormalFlux == null || edgeNormalFlux.Length != mesh.EdgeCount
                || cellDivergence == null || cellDivergence.Length != mesh.CellCount)
            {
                throw new ArgumentException("V2 divergence dimensions do not match the mesh.");
            }

            Array.Clear(cellDivergence, 0, cellDivergence.Length);
            V2Parallel.For(mesh.CellCount, cell =>
            {
                double fluxSum = 0.0;
                int start = mesh.CellEdgeOffsets[cell];
                int end = mesh.CellEdgeOffsets[cell + 1];
                for (int slot = start; slot < end; slot++)
                {
                    int edge = mesh.CellEdgeIds[slot];
                    fluxSum += mesh.CellEdgeSigns[slot]
                        * mesh.DualEdgeLengthMeters[edge]
                        * edgeNormalFlux[edge];
                }

                cellDivergence[cell] = (float)(fluxSum / Math.Max(1.0, mesh.CellAreaSquareMeters[cell]));
            });
        }

        private static void Validate(
            IcosahedralAtmosphereMeshV2 mesh,
            float[] cellScalar,
            float[] edgeValues)
        {
            if (mesh == null || cellScalar == null || cellScalar.Length != mesh.CellCount
                || edgeValues == null || edgeValues.Length != mesh.EdgeCount)
            {
                throw new ArgumentException("V2 horizontal operator dimensions do not match the mesh.");
            }
        }
    }
}
