namespace AtmosphereOverhaul.Simulation.Global.V2
{
        internal sealed class MonotoneTransportV2
    {
        private readonly IcosahedralAtmosphereMeshV2 mesh;
        private readonly int[] upstreamOfA;
        private readonly int[] upstreamOfB;

        public MonotoneTransportV2(IcosahedralAtmosphereMeshV2 mesh)
        {
            this.mesh = mesh ?? throw new ArgumentNullException(nameof(mesh));
            upstreamOfA = new int[mesh.EdgeCount];
            upstreamOfB = new int[mesh.EdgeCount];
            for (int edge = 0; edge < mesh.EdgeCount; edge++)
            {
                int a = mesh.EdgeCellA[edge];
                int b = mesh.EdgeCellB[edge];
                upstreamOfA[edge] = FindUpstreamNeighbor(a, b);
                upstreamOfB[edge] = FindUpstreamNeighbor(b, a);
            }
        }

        public float ReconstructAtEdge(float[] values, int offset, int edge, bool donorIsA)
        {
            int donor = donorIsA ? mesh.EdgeCellA[edge] : mesh.EdgeCellB[edge];
            int receiver = donorIsA ? mesh.EdgeCellB[edge] : mesh.EdgeCellA[edge];
            int upstream = donorIsA ? upstreamOfA[edge] : upstreamOfB[edge];
            float donorValue = values[offset + donor];
            float backward = donorValue - values[offset + upstream];
            float forward = values[offset + receiver] - donorValue;
            float centered = 0.5f * (backward + forward);
            return donorValue + 0.5f * MinMod(2f * backward, centered, 2f * forward);
        }

        internal int UpstreamCell(int edge, bool donorIsA) => donorIsA ? upstreamOfA[edge] : upstreamOfB[edge];

        public static float ReconstructVertical(
            float[] values,
            int horizontalIndex,
            int horizontalCount,
            int donorLayer,
            bool towardLargerLayer)
        {
            int lower = Math.Max(0, donorLayer - 1);
            int upper = Math.Min(GlobalAtmosphereV2Constants.LayerCount - 1, donorLayer + 1);
            float donor = values[donorLayer * horizontalCount + horizontalIndex];
            float backward = donor - values[lower * horizontalCount + horizontalIndex];
            float forward = values[upper * horizontalCount + horizontalIndex] - donor;
            float slope = MinMod(2f * backward, 0.5f * (backward + forward), 2f * forward);
            return donor + (towardLargerLayer ? 0.5f : -0.5f) * slope;
        }

        private int FindUpstreamNeighbor(int donor, int receiver)
        {
            float dx = mesh.CellCenterX[receiver] - mesh.CellCenterX[donor];
            float dy = mesh.CellCenterY[receiver] - mesh.CellCenterY[donor];
            float dz = mesh.CellCenterZ[receiver] - mesh.CellCenterZ[donor];
            float radialDot = dx * mesh.CellCenterX[donor]
                + dy * mesh.CellCenterY[donor]
                + dz * mesh.CellCenterZ[donor];
            dx -= radialDot * mesh.CellCenterX[donor];
            dy -= radialDot * mesh.CellCenterY[donor];
            dz -= radialDot * mesh.CellCenterZ[donor];
            float inverseLength = 1f / Math.Max(1e-12f, (float)Math.Sqrt(dx * dx + dy * dy + dz * dz));
            dx *= inverseLength;
            dy *= inverseLength;
            dz *= inverseLength;

            int best = donor;
            float bestAlignment = float.PositiveInfinity;
            int start = mesh.CellEdgeOffsets[donor];
            int end = mesh.CellEdgeOffsets[donor + 1];
            for (int slot = start; slot < end; slot++)
            {
                int edge = mesh.CellEdgeIds[slot];
                int candidate = mesh.EdgeCellA[edge] == donor
                    ? mesh.EdgeCellB[edge]
                    : mesh.EdgeCellA[edge];
                if (candidate == receiver)
                {
                    continue;
                }

                float cx = mesh.CellCenterX[candidate] - mesh.CellCenterX[donor];
                float cy = mesh.CellCenterY[candidate] - mesh.CellCenterY[donor];
                float cz = mesh.CellCenterZ[candidate] - mesh.CellCenterZ[donor];
                float candidateRadialDot = cx * mesh.CellCenterX[donor]
                    + cy * mesh.CellCenterY[donor]
                    + cz * mesh.CellCenterZ[donor];
                cx -= candidateRadialDot * mesh.CellCenterX[donor];
                cy -= candidateRadialDot * mesh.CellCenterY[donor];
                cz -= candidateRadialDot * mesh.CellCenterZ[donor];
                float candidateInverseLength = 1f / Math.Max(
                    1e-12f,
                    (float)Math.Sqrt(cx * cx + cy * cy + cz * cz));
                float alignment = (cx * dx + cy * dy + cz * dz) * candidateInverseLength;
                if (alignment < bestAlignment)
                {
                    bestAlignment = alignment;
                    best = candidate;
                }
            }
            return best;
        }

        private static float MinMod(float first, float second, float third)
        {
            if (first > 0f && second > 0f && third > 0f)
            {
                return Math.Min(first, Math.Min(second, third));
            }
            if (first < 0f && second < 0f && third < 0f)
            {
                return Math.Max(first, Math.Max(second, third));
            }
            return 0f;
        }
    }
}
