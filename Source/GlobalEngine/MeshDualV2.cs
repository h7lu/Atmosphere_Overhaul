using System.Runtime.CompilerServices;

namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed class MeshDualV2
    {
        private static readonly ConditionalWeakTable<IcosahedralAtmosphereMeshV2, MeshDualV2> Cache =
            new ConditionalWeakTable<IcosahedralAtmosphereMeshV2, MeshDualV2>();

        internal readonly IcosahedralAtmosphereMeshV2 Mesh;
        internal readonly int VertexCount;
        internal readonly int[] VertexCells;
        internal readonly int[] VertexEdges;
        internal readonly sbyte[] VertexEdgeSigns;
        internal readonly double[] VertexX, VertexY, VertexZ;
        internal readonly double[] VertexArea;
        internal readonly double[] KiteArea;
        internal readonly int[] EdgeVertexLeft;
        internal readonly int[] EdgeVertexRight;
        internal readonly int[] PentagonCells;
        internal readonly double MeanCellSpacingMeters;

        internal static MeshDualV2 For(IcosahedralAtmosphereMeshV2 mesh) => Cache.GetValue(mesh, m => new MeshDualV2(m));

        private MeshDualV2(IcosahedralAtmosphereMeshV2 mesh)
        {
            Mesh = mesh;
            int n = mesh.CellCount, e = mesh.EdgeCount;
            double radius = mesh.RadiusMeters;

            var edgeOf = new Dictionary<long, int>(e, MixedKey.Instance);
            var neighbors = new List<int>[n];
            for (int c = 0; c < n; c++) neighbors[c] = new List<int>(6);
            for (int j = 0; j < e; j++)
            {
                int a = mesh.EdgeCellA[j], b = mesh.EdgeCellB[j];
                edgeOf[Key(a, b)] = j;
                neighbors[a].Add(b); neighbors[b].Add(a);
            }
            var triangles = new List<(int, int, int)>(2 * n);
            var seen = new HashSet<(int, int, int)>();
            for (int j = 0; j < e; j++)
            {
                int a = mesh.EdgeCellA[j], b = mesh.EdgeCellB[j];
                foreach (int c in neighbors[a])
                {
                    if (c == b || !neighbors[b].Contains(c)) continue;
                    var s = Sort(a, b, c);
                    if (seen.Add(s)) triangles.Add(s);
                }
            }
            VertexCount = triangles.Count;
            int v3 = 3 * VertexCount;
            VertexCells = new int[v3]; VertexEdges = new int[v3]; VertexEdgeSigns = new sbyte[v3]; KiteArea = new double[v3];
            VertexX = new double[VertexCount]; VertexY = new double[VertexCount]; VertexZ = new double[VertexCount];
            VertexArea = new double[VertexCount];
            var edgeTriangles = new int[2 * e];
            var edgeTriangleCount = new int[e];
            for (int v = 0; v < VertexCount; v++)
            {
                var (a, b, c) = triangles[v];
                double[] pa = P(mesh, a), pb = P(mesh, b), pc = P(mesh, c);
                double[] normal = Cross(Sub(pb, pa), Sub(pc, pa));
                if (Dot(normal, Add(Add(pa, pb), pc)) < 0) { (b, c) = (c, b); (pb, pc) = (pc, pb); normal = Scale(normal, -1); }
                double[] centre = Normalize(normal);
                VertexX[v] = centre[0]; VertexY[v] = centre[1]; VertexZ[v] = centre[2];
                VertexArea[v] = SignedArea(pa, pb, pc) * radius * radius;
                int[] loop = { a, b, c };
                for (int k = 0; k < 3; k++)
                {
                    int p = loop[k], q = loop[(k + 1) % 3];
                    int edge = edgeOf[Key(p, q)];
                    VertexCells[3 * v + k] = p;
                    VertexEdges[3 * v + k] = edge;
                    VertexEdgeSigns[3 * v + k] = (sbyte)(mesh.EdgeCellA[edge] == p ? 1 : -1);
                    if (edgeTriangleCount[edge] >= 2) throw new InvalidOperationException("Mesh dual: edge shared by more than two triangles.");
                    edgeTriangles[2 * edge + edgeTriangleCount[edge]++] = v;
                }

                for (int k = 0; k < 3; k++)
                {
                    double[] x = P(mesh, loop[k]);
                    double[] toNext = Normalize(Add(x, P(mesh, loop[(k + 1) % 3])));
                    double[] toPrevious = Normalize(Add(x, P(mesh, loop[(k + 2) % 3])));
                    KiteArea[3 * v + k] = (SignedArea(x, toNext, centre) + SignedArea(x, centre, toPrevious)) * radius * radius;
                }
            }
            EdgeVertexLeft = new int[e]; EdgeVertexRight = new int[e];
            for (int j = 0; j < e; j++)
            {
                if (edgeTriangleCount[j] != 2) throw new InvalidOperationException("Mesh dual: edge " + j + " has " + edgeTriangleCount[j] + " triangles.");
                double[] mid = Normalize(Add(P(mesh, mesh.EdgeCellA[j]), P(mesh, mesh.EdgeCellB[j])));
                double[] tangent = Cross(mid, new double[] { mesh.EdgeNormalX[j], mesh.EdgeNormalY[j], mesh.EdgeNormalZ[j] });
                int first = edgeTriangles[2 * j], second = edgeTriangles[2 * j + 1];
                double side = (VertexX[first] - mid[0]) * tangent[0] + (VertexY[first] - mid[1]) * tangent[1] + (VertexZ[first] - mid[2]) * tangent[2];
                EdgeVertexLeft[j] = side > 0 ? first : second;
                EdgeVertexRight[j] = side > 0 ? second : first;
            }
            var pentagons = new List<int>();
            for (int c = 0; c < n; c++) if (mesh.CellEdgeOffsets[c + 1] - mesh.CellEdgeOffsets[c] == 5) pentagons.Add(c);
            PentagonCells = pentagons.ToArray();
            MeanCellSpacingMeters = Math.Sqrt(4 * Math.PI * radius * radius / n);
        }

        private sealed class MixedKey : IEqualityComparer<long>
        {
            internal static readonly MixedKey Instance = new MixedKey();
            public bool Equals(long x, long y) => x == y;
            public int GetHashCode(long x) => (int)((ulong)(x * -7046029254386353131L) >> 32);
        }
        private static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        private static (int, int, int) Sort(int a, int b, int c)
        {
            if (a > b) (a, b) = (b, a);
            if (b > c) (b, c) = (c, b);
            if (a > b) (a, b) = (b, a);
            return (a, b, c);
        }
        private static double[] P(IcosahedralAtmosphereMeshV2 mesh, int c)
            => Normalize(new double[] { mesh.CellCenterX[c], mesh.CellCenterY[c], mesh.CellCenterZ[c] });
        private static double[] Add(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };
        private static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        private static double[] Scale(double[] a, double s) => new[] { a[0] * s, a[1] * s, a[2] * s };
        private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        private static double[] Cross(double[] a, double[] b)
            => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        private static double[] Normalize(double[] a) { double l = Math.Sqrt(Dot(a, a)); return Scale(a, 1 / l); }

        private static double SignedArea(double[] a, double[] b, double[] c)
            => 2 * Math.Atan2(Dot(a, Cross(b, c)), 1 + Dot(a, b) + Dot(b, c) + Dot(c, a));
    }
}
