using System.Runtime.CompilerServices;

namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed class VectorInvariantOperatorsV2
    {
        private static readonly ConditionalWeakTable<IcosahedralAtmosphereMeshV2, VectorInvariantOperatorsV2> Cache =
            new ConditionalWeakTable<IcosahedralAtmosphereMeshV2, VectorInvariantOperatorsV2>();
        internal const float ClustUpwindFraction = 0.25f;

        internal readonly IcosahedralAtmosphereMeshV2 Mesh;
        internal readonly MeshDualV2 Dual;
        internal readonly int N, E, V, Nnz;
        internal readonly int[] TriskOffsets, TriskEdges;
        internal readonly float[] TriskWeights;
        internal readonly float[] KiteFraction;
        internal readonly float[] VertexInverseArea;
        internal readonly float[] VertexCoriolis;
        internal readonly int[] EdgeLeft, EdgeRight;
        internal readonly int[] EdgeLeftSign, EdgeRightSign;
        internal readonly float[] CentredRightWeight;
        internal readonly float[] KineticWeight;
        internal readonly int[] ClustVertices;
        internal readonly float[] ClustWeights;
        internal readonly int[] CcwEdges;
        internal readonly float[] CcwFraction;
        internal readonly int[] CcwVertex;
        internal readonly float[] VertexKineticWeight;
        internal readonly double GradDivEigenMax, CurlCurlEigenMax;

        internal static VectorInvariantOperatorsV2 For(IcosahedralAtmosphereMeshV2 mesh) => Cache.GetValue(mesh, m => new VectorInvariantOperatorsV2(m));

        private VectorInvariantOperatorsV2(IcosahedralAtmosphereMeshV2 mesh)
        {
            Mesh = mesh; Dual = MeshDualV2.For(mesh);
            N = mesh.CellCount; E = mesh.EdgeCount; V = Dual.VertexCount;
            double radius = mesh.RadiusMeters;

            KiteFraction = new float[3 * V]; VertexInverseArea = new float[V]; VertexCoriolis = new float[V];
            var kiteSum = new double[N];
            for (int v = 0; v < V; v++)
            {
                double area = 0;
                for (int k = 0; k < 3; k++) area += Dual.KiteArea[3 * v + k];
                for (int k = 0; k < 3; k++)
                {
                    KiteFraction[3 * v + k] = (float)(Dual.KiteArea[3 * v + k] / area);
                    kiteSum[Dual.VertexCells[3 * v + k]] += Dual.KiteArea[3 * v + k];
                }
                VertexInverseArea[v] = (float)(1.0 / area);

                VertexCoriolis[v] = (float)(-2.0 * GlobalAtmosphereV2Constants.EarthRotationRadiansPerSecond * Dual.VertexY[v]);
            }

            EdgeLeft = Dual.EdgeVertexLeft; EdgeRight = Dual.EdgeVertexRight;
            EdgeLeftSign = new int[E]; EdgeRightSign = new int[E];
            for (int v = 0; v < V; v++)
                for (int k = 0; k < 3; k++)
                {
                    int e = Dual.VertexEdges[3 * v + k];
                    if (EdgeLeft[e] == v) EdgeLeftSign[e] = Dual.VertexEdgeSigns[3 * v + k];
                    else EdgeRightSign[e] = Dual.VertexEdgeSigns[3 * v + k];
                }

            for (int e = 0; e < E; e++)
                if (EdgeLeftSign[e] != 1 || EdgeRightSign[e] != -1)
                    throw new InvalidOperationException("Vector-invariant: unexpected edge-vertex orientation at edge " + e);
            VertexKineticWeight = new float[3 * V];
            for (int v = 0; v < V; v++)
                for (int k = 0; k < 3; k++)
                {
                    int e = Dual.VertexEdges[3 * v + k];
                    VertexKineticWeight[3 * v + k] = (float)(0.25 * mesh.PrimalEdgeDistanceMeters[e] * mesh.DualEdgeLengthMeters[e] * VertexInverseArea[v]);
                }
            KineticWeight = new float[E];
            for (int e = 0; e < E; e++) KineticWeight[e] = 0.25f * mesh.DualEdgeLengthMeters[e] * mesh.PrimalEdgeDistanceMeters[e];

            var cellVertices = new List<int>[N];
            for (int c = 0; c < N; c++) cellVertices[c] = new List<int>(6);
            for (int v = 0; v < V; v++) for (int k = 0; k < 3; k++) cellVertices[Dual.VertexCells[3 * v + k]].Add(v);
            CcwEdges = new int[2 * E]; CcwFraction = new float[2 * E]; CcwVertex = new int[2 * E];
            var rows = new List<(int edge, double weight)>[E];
            for (int e = 0; e < E; e++) rows[e] = new List<(int, double)>(10);
            for (int c = 0; c < N; c++)
            {
                double[] x = Unit(mesh, c);
                double[] tx = Normalize(Cross(Math.Abs(x[1]) < 0.9 ? new double[] { 0, 1, 0 } : new double[] { 1, 0, 0 }, x));
                double[] ty = Cross(x, tx);
                int start = mesh.CellEdgeOffsets[c], count = mesh.CellEdgeOffsets[c + 1] - start;
                var edges = new int[count]; var angles = new double[count];
                for (int s = 0; s < count; s++)
                {
                    int e = mesh.CellEdgeIds[start + s]; edges[s] = e;
                    double[] m = EdgePoint(mesh, e);
                    angles[s] = Math.Atan2(Dot(m, ty), Dot(m, tx));
                }
                Array.Sort(angles, edges);

                var fraction = new double[count]; var between = new int[count];
                for (int k = 0; k < count; k++)
                {
                    int e1 = edges[k], e2 = edges[(k + 1) % count], found = -1;
                    foreach (int v in cellVertices[c])
                    {
                        bool has1 = false, has2 = false;
                        for (int j = 0; j < 3; j++) { has1 |= Dual.VertexEdges[3 * v + j] == e1; has2 |= Dual.VertexEdges[3 * v + j] == e2; }
                        if (has1 && has2) { found = v; break; }
                    }
                    if (found < 0) throw new InvalidOperationException("TRiSK: no vertex between consecutive edges of cell " + c);
                    between[k] = found;
                    for (int j = 0; j < 3; j++)
                        if (Dual.VertexCells[3 * found + j] == c) fraction[k] = Dual.KiteArea[3 * found + j] / kiteSum[c];
                }
                for (int k = 0; k < count; k++) { CcwEdges[start + k] = edges[k]; CcwFraction[start + k] = (float)fraction[k]; CcwVertex[start + k] = between[k]; }
                for (int j = 0; j < count; j++)
                {
                    int e = edges[j]; double ne = mesh.EdgeCellA[e] == c ? 1 : -1, sum = 0;
                    for (int k = 1; k < count; k++)
                    {
                        sum += fraction[(j + k - 1) % count];
                        int e2 = edges[(j + k) % count]; double ne2 = mesh.EdgeCellA[e2] == c ? 1 : -1;
                        rows[e].Add((e2, ne * ne2 * (0.5 - sum) * mesh.DualEdgeLengthMeters[e2] / mesh.PrimalEdgeDistanceMeters[e]));
                    }
                }
            }
            TriskOffsets = new int[E + 1];
            for (int e = 0; e < E; e++) TriskOffsets[e + 1] = TriskOffsets[e] + rows[e].Count;
            Nnz = TriskOffsets[E]; TriskEdges = new int[Nnz]; TriskWeights = new float[Nnz];
            for (int e = 0; e < E; e++)
                for (int k = 0; k < rows[e].Count; k++)
                { TriskEdges[TriskOffsets[e] + k] = rows[e][k].edge; TriskWeights[TriskOffsets[e] + k] = (float)rows[e][k].weight; }

            CentredRightWeight = new float[E];
            ClustVertices = new int[8 * E]; ClustWeights = new float[8 * E];
            for (int e = 0; e < E; e++)
            {
                double[] xe = EdgePoint(mesh, e), xl = VertexPoint(EdgeLeft[e]), xr = VertexPoint(EdgeRight[e]);
                double toL = Distance(xl, xe), toR = Distance(xr, xe);
                double wRight = toL / (toL + toR);
                CentredRightWeight[e] = (float)wRight;
                for (int dir = 0; dir < 2; dir++)
                {
                    int up = dir == 0 ? EdgeRight[e] : EdgeLeft[e], down = dir == 0 ? EdgeLeft[e] : EdgeRight[e];
                    double wUp = dir == 0 ? wRight : 1 - wRight;
                    double[] xu = VertexPoint(up);
                    double[] g = Normalize(Add(Add(Unit(mesh, Dual.VertexCells[3 * up]), Unit(mesh, Dual.VertexCells[3 * up + 1])), Unit(mesh, Dual.VertexCells[3 * up + 2])));
                    double[] reach = Scale(Sub(xe, xu), radius);
                    double inverseArea = 1.0 / (Dual.VertexArea[up]);
                    int slot = 8 * e + 4 * dir;
                    double selfWeight = ClustUpwindFraction + (1 - ClustUpwindFraction) * wUp;
                    ClustVertices[slot] = up;
                    bool downFound = false;
                    for (int k = 0; k < 3; k++)
                    {
                        int side = Dual.VertexEdges[3 * up + k];
                        int neighbour = EdgeLeft[side] == up ? EdgeRight[side] : EdgeLeft[side];
                        double[] xs = EdgePoint(mesh, side), xw = VertexPoint(neighbour);
                        double toW = Distance(xw, xs), toU = Distance(xu, xs), aU = toW / (toW + toU);
                        double[] normal = { mesh.EdgeNormalX[side], mesh.EdgeNormalY[side], mesh.EdgeNormalZ[side] };
                        double[] tangent = Normalize(Cross(xs, normal));
                        if (Dot(tangent, Sub(xs, g)) < 0) tangent = Scale(tangent, -1);

                        double c = Dot(reach, tangent) * mesh.PrimalEdgeDistanceMeters[side] * inverseArea * (1 - aU);
                        double w = ClustUpwindFraction * c;
                        selfWeight -= ClustUpwindFraction * c;
                        if (neighbour == down) { w += (1 - ClustUpwindFraction) * (1 - wUp); downFound = true; }
                        ClustVertices[slot + 1 + k] = neighbour; ClustWeights[slot + 1 + k] = (float)w;
                    }
                    if (!downFound) throw new InvalidOperationException("CLUST: downwind vertex is not a neighbour of the upwind vertex, edge " + e);
                    ClustWeights[slot] = (float)selfWeight;
                }
            }

            GradDivEigenMax = PowerIteration(true);
            CurlCurlEigenMax = PowerIteration(false);
        }

        private double[] VertexPoint(int v) => new[] { Dual.VertexX[v], Dual.VertexY[v], Dual.VertexZ[v] };

        private double PowerIteration(bool gradDiv)
        {
            var random = new Random(7); var u = new double[E]; var w = new double[E];
            for (int e = 0; e < E; e++) u[e] = random.NextDouble() - 0.5;
            double lambda = 0;
            for (int iteration = 0; iteration < 100; iteration++)
            {
                if (gradDiv) GradDiv(u, w); else CurlCurl(u, w);
                double num = 0, den = 0;
                for (int e = 0; e < E; e++)
                {
                    double weight = (double)Mesh.DualEdgeLengthMeters[e] * Mesh.PrimalEdgeDistanceMeters[e];
                    double value = gradDiv ? -w[e] : w[e];
                    num += weight * u[e] * value; den += weight * u[e] * u[e];
                }
                lambda = num / den;
                double norm = 0; for (int e = 0; e < E; e++) norm = Math.Max(norm, Math.Abs(w[e]));
                for (int e = 0; e < E; e++) u[e] = w[e] / norm;
            }
            return lambda;
        }

        internal void GradDiv(double[] u, double[] output)
        {
            var delta = new double[N];
            for (int c = 0; c < N; c++)
            {
                double sum = 0;
                for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
                    sum += Mesh.CellEdgeSigns[s] * (double)Mesh.DualEdgeLengthMeters[Mesh.CellEdgeIds[s]] * u[Mesh.CellEdgeIds[s]];
                delta[c] = sum / Mesh.CellAreaSquareMeters[c];
            }
            for (int e = 0; e < E; e++) output[e] = (delta[Mesh.EdgeCellB[e]] - delta[Mesh.EdgeCellA[e]]) / Mesh.PrimalEdgeDistanceMeters[e];
        }

        internal void CurlCurl(double[] u, double[] output)
        {
            var zeta = new double[V];
            for (int v = 0; v < V; v++)
            {
                double sum = 0;
                for (int k = 0; k < 3; k++) { int e = Dual.VertexEdges[3 * v + k]; sum += Dual.VertexEdgeSigns[3 * v + k] * (double)Mesh.PrimalEdgeDistanceMeters[e] * u[e]; }
                zeta[v] = sum * VertexInverseArea[v];
            }
            for (int e = 0; e < E; e++)
                output[e] = (EdgeLeftSign[e] * zeta[EdgeLeft[e]] + EdgeRightSign[e] * zeta[EdgeRight[e]]) / Mesh.DualEdgeLengthMeters[e];
        }

        internal double Viscosity(double efoldHours, bool gradDiv)
        {
            if (!(efoldHours > 0)) return 0;
            double lambda = gradDiv ? GradDivEigenMax : CurlCurlEigenMax;
            return 1.0 / (efoldHours * 3600.0 * lambda * lambda);
        }

        internal double[] PackGpu(float nuDiv, float nuRot, float kineticVertexBlend)
        {
            var words = new uint[14 * V + 17 * E + 4];
            void Ints(int offset, int[] values) { for (int i = 0; i < values.Length; i++) words[offset + i] = unchecked((uint)values[i]); }
            void Floats(int offset, float[] values) { for (int i = 0; i < values.Length; i++) words[offset + i] = unchecked((uint)BitConverter.SingleToInt32Bits(values[i])); }
            Ints(0, Dual.VertexCells);
            var signedEdges = new int[3 * V];
            for (int i = 0; i < 3 * V; i++) signedEdges[i] = (Dual.VertexEdges[i] + 1) * Dual.VertexEdgeSigns[i];
            Ints(3 * V, signedEdges);
            Ints(6 * V, EdgeLeft); Ints(6 * V + E, EdgeRight); Ints(6 * V + 2 * E, CcwEdges);
            Floats(6 * V + 4 * E, KiteFraction); Floats(9 * V + 4 * E, VertexInverseArea); Floats(10 * V + 4 * E, VertexCoriolis);
            Floats(11 * V + 4 * E, CentredRightWeight); Floats(11 * V + 5 * E, ClustWeights); Floats(11 * V + 13 * E, CcwFraction);
            Floats(11 * V + 15 * E, new[] { nuDiv, nuRot, 1f / GlobalAtmosphereV2Constants.SpecificHeatDryAir, kineticVertexBlend });
            Ints(11 * V + 15 * E + 4, CcwVertex);
            Floats(11 * V + 17 * E + 4, VertexKineticWeight);
            var packed = new double[11 * E + 9 * N];
            if (words.Length > 2 * packed.Length) throw new InvalidOperationException("Vector-invariant GPU data exceeds the geometry buffer.");
            Buffer.BlockCopy(words, 0, packed, 0, words.Length * 4);
            return packed;
        }

        internal static double[] Unit(IcosahedralAtmosphereMeshV2 mesh, int c)
            => Normalize(new double[] { mesh.CellCenterX[c], mesh.CellCenterY[c], mesh.CellCenterZ[c] });
        internal static double[] EdgePoint(IcosahedralAtmosphereMeshV2 mesh, int e)
            => Normalize(Add(Unit(mesh, mesh.EdgeCellA[e]), Unit(mesh, mesh.EdgeCellB[e])));
        internal static double[] Add(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };
        internal static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        internal static double[] Scale(double[] a, double s) => new[] { a[0] * s, a[1] * s, a[2] * s };
        internal static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        internal static double[] Cross(double[] a, double[] b)
            => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        internal static double[] Normalize(double[] a) => Scale(a, 1 / Math.Sqrt(Dot(a, a)));
        private static double Distance(double[] a, double[] b) { var d = Sub(a, b); return Math.Sqrt(Dot(d, d)); }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {

        internal bool VectorInvariantMomentum = true;

        internal double HyperviscosityDivergentHours = 6, HyperviscosityRotationalHours = 6;

        internal float KineticEnergyVertexBlend = DefaultKineticEnergyVertexBlend;
        internal static float DefaultKineticEnergyVertexBlend = 0f;

        internal bool DiagnosticViPvFlux = true, DiagnosticViKinetic = true, DiagnosticViHyper = true;
        internal VectorInvariantOperatorsV2 VectorInvariant => vectorInvariant ??= VectorInvariantOperatorsV2.For(Mesh);
        internal float HyperviscosityDivergent => (float)VectorInvariant.Viscosity(HyperviscosityDivergentHours, true);
        internal float HyperviscosityRotational => (float)VectorInvariant.Viscosity(HyperviscosityRotationalHours, false);
        private VectorInvariantOperatorsV2 vectorInvariant;
        private float[] viMassFlux, viKinetic, viKineticVertex, viDelta, viDelta2, viZeta, viQ, viZeta2, viQHat, viGrad, viCurl, viPower;

        partial void TryVectorInvariantMomentum(GlobalAtmosphereV2State state, float[] windTendency, ref bool handled)
        {
            if (!VectorInvariantMomentum) return;
            var vi = VectorInvariant; int n = Mesh.CellCount, e = Mesh.EdgeCount, v = vi.V;
            if (viMassFlux == null)
            {
                viMassFlux = new float[e]; viKinetic = new float[n]; viKineticVertex = new float[v]; viDelta = new float[n]; viDelta2 = new float[n];
                viZeta = new float[v]; viQ = new float[v]; viZeta2 = new float[v];
                viQHat = new float[e]; viGrad = new float[e]; viCurl = new float[e]; viPower = new float[8 * e];
            }
            float nuDiv = HyperviscosityDivergent, nuRot = HyperviscosityRotational;
            for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
            {
                int eo = layer * e; float deltaB = VerticalCoordinate.LayerDeltaB[layer];
                float[] wind = state.EdgeNormalWindMetersPerSecond;
                V2Parallel.For(e, edge =>
                {
                    int a = Mesh.EdgeCellA[edge], b = Mesh.EdgeCellB[edge];
                    viMassFlux[edge] = wind[eo + edge] * deltaB * (0.5f * (pressureDepthPascals[a] + pressureDepthPascals[b]));
                });
                V2Parallel.For(n, c =>
                {
                    double ke = 0, div = 0;
                    for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
                    {
                        int edge = Mesh.CellEdgeIds[s]; float u = wind[eo + edge];
                        ke += (double)(vi.KineticWeight[edge] * u * u);
                        div += (double)((float)Mesh.CellEdgeSigns[s] * Mesh.DualEdgeLengthMeters[edge] * u);
                    }
                    double area = Mesh.CellAreaSquareMeters[c];
                    viKinetic[c] = (float)(ke / area); viDelta[c] = (float)(div / area);
                });
                V2Parallel.For(v, vertex =>
                {
                    double circulation = 0, h = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        int edge = vi.Dual.VertexEdges[3 * vertex + k];
                        circulation += (double)((float)vi.Dual.VertexEdgeSigns[3 * vertex + k] * Mesh.PrimalEdgeDistanceMeters[edge] * wind[eo + edge]);
                        h += (double)(vi.KiteFraction[3 * vertex + k] * (deltaB * pressureDepthPascals[vi.Dual.VertexCells[3 * vertex + k]]));
                    }
                    float zeta = (float)circulation * vi.VertexInverseArea[vertex];
                    viZeta[vertex] = zeta; viQ[vertex] = (zeta + vi.VertexCoriolis[vertex]) / Math.Max(1f, (float)h);
                    double kv = 0;
                    for (int k = 0; k < 3; k++) { float u = wind[eo + vi.Dual.VertexEdges[3 * vertex + k]]; kv += (double)(vi.VertexKineticWeight[3 * vertex + k] * u * u); }
                    viKineticVertex[vertex] = (float)kv;
                });
                if (KineticEnergyVertexBlend > 0f)
                {
                    float blend = KineticEnergyVertexBlend;
                    V2Parallel.For(n, c =>
                    {
                        double remap = 0;
                        for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
                            remap += (double)(vi.CcwFraction[s] * viKineticVertex[vi.CcwVertex[s]]);
                        viKinetic[c] = (1f - blend) * viKinetic[c] + blend * (float)remap;
                    });
                }
                V2Parallel.For(e, edge =>
                {
                    double perp = 0;
                    for (int s = vi.TriskOffsets[edge]; s < vi.TriskOffsets[edge + 1]; s++)
                        perp += (double)(vi.TriskWeights[s] * wind[eo + vi.TriskEdges[s]]);
                    float ut = (float)perp, u = wind[eo + edge];
                    int left = vi.EdgeLeft[edge], right = vi.EdgeRight[edge];
                    float centred = vi.CentredRightWeight[edge] * viQ[right] + (1f - vi.CentredRightWeight[edge]) * viQ[left];
                    int slot = 8 * edge + (ut >= 0f ? 0 : 4);
                    float lust = 0f;
                    for (int k = 0; k < 4; k++) lust += vi.ClustWeights[slot + k] * viQ[vi.ClustVertices[slot + k]];
                    float beta = Math.Abs(ut) / (float)Math.Sqrt(u * u + ut * ut + 1e-20f);
                    viQHat[edge] = beta * lust + (1f - beta) * centred;
                    viGrad[edge] = (viDelta[Mesh.EdgeCellB[edge]] - viDelta[Mesh.EdgeCellA[edge]]) / Mesh.PrimalEdgeDistanceMeters[edge];
                    viCurl[edge] = (vi.EdgeLeftSign[edge] * viZeta[left] + vi.EdgeRightSign[edge] * viZeta[right]) / Mesh.DualEdgeLengthMeters[edge];
                });
                V2Parallel.For(n, c =>
                {
                    double div = 0;
                    for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
                    {
                        int edge = Mesh.CellEdgeIds[s];
                        div += (double)((float)Mesh.CellEdgeSigns[s] * Mesh.DualEdgeLengthMeters[edge] * viGrad[edge]);
                    }
                    viDelta2[c] = (float)(div / Mesh.CellAreaSquareMeters[c]);
                });
                V2Parallel.For(v, vertex =>
                {
                    double circulation = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        int edge = vi.Dual.VertexEdges[3 * vertex + k];
                        circulation += (double)((float)vi.Dual.VertexEdgeSigns[3 * vertex + k] * Mesh.PrimalEdgeDistanceMeters[edge] * viCurl[edge]);
                    }
                    viZeta2[vertex] = (float)circulation * vi.VertexInverseArea[vertex];
                });
                V2Parallel.For(e, edge =>
                {
                    int a = Mesh.EdgeCellA[edge], b = Mesh.EdgeCellB[edge];
                    float qe = viQHat[edge]; double pv = 0;
                    for (int s = vi.TriskOffsets[edge]; s < vi.TriskOffsets[edge + 1]; s++)
                    {
                        int other = vi.TriskEdges[s];
                        pv += (double)(vi.TriskWeights[s] * viMassFlux[other] * (0.5f * (qe + viQHat[other])));
                    }
                    float d = Mesh.PrimalEdgeDistanceMeters[edge];
                    float hyper = -nuDiv * (viDelta2[b] - viDelta2[a]) / d
                        - nuRot * (vi.EdgeLeftSign[edge] * viZeta2[vi.EdgeLeft[edge]] + vi.EdgeRightSign[edge] * viZeta2[vi.EdgeRight[edge]])
                        / Mesh.DualEdgeLengthMeters[edge];
                    windTendency[eo + edge] += (DiagnosticViPvFlux ? (float)pv : 0f)
                        - (DiagnosticViKinetic ? (viKinetic[b] - viKinetic[a]) / d : 0f) + (DiagnosticViHyper ? hyper : 0f);

                    viPower[eo + edge] = -Mesh.DualEdgeLengthMeters[edge] * d * viMassFlux[edge] * hyper;
                });
            }
            handled = true;
        }

        partial void AddVectorInvariantHeating(GlobalAtmosphereV2State state, float[] thetaContentTendency)
        {
            if (!VectorInvariantMomentum) return;
            int n = Mesh.CellCount, e = Mesh.EdgeCount;
            float inverseCp = 1f / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            V2Parallel.For(GlobalAtmosphereV2Constants.LayerCount * n, i =>
            {
                int layer = i / n, c = i % n; double sum = 0;
                for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
                    sum += viPower[layer * e + Mesh.CellEdgeIds[s]];
                float exner = LayerTemperatureKelvin[i] / state.PotentialTemperatureKelvin[i];
                thetaContentTendency[i] += (float)(0.5 * sum / Mesh.CellAreaSquareMeters[c]) * inverseCp / exner;
            });
        }
    }
}
