namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed class IcosahedralAtmosphereMeshV2
    {
        public readonly int Frequency;
        public readonly float RadiusMeters;
        public readonly float[] CellCenterX;
        public readonly float[] CellCenterY;
        public readonly float[] CellCenterZ;
        public readonly float[] CellAreaSquareMeters;
        public readonly int[] EdgeCellA;
        public readonly int[] EdgeCellB;
        public readonly float[] PrimalEdgeDistanceMeters;
        public readonly float[] DualEdgeLengthMeters;
        public readonly float[] EdgeNormalX;
        public readonly float[] EdgeNormalY;
        public readonly float[] EdgeNormalZ;
        public readonly int[] CellEdgeOffsets;
        public readonly int[] CellEdgeIds;
        public readonly sbyte[] CellEdgeSigns;

        private IcosahedralAtmosphereMeshV2(
            int frequency,
            float radiusMeters,
            List<Vec3d> centers,
            float[] cellAreas,
            List<EdgeBuild> edges)
        {
            Frequency = frequency;
            RadiusMeters = radiusMeters;
            int cellCount = centers.Count;
            int edgeCount = edges.Count;
            CellCenterX = new float[cellCount];
            CellCenterY = new float[cellCount];
            CellCenterZ = new float[cellCount];
            CellAreaSquareMeters = cellAreas;
            EdgeCellA = new int[edgeCount];
            EdgeCellB = new int[edgeCount];
            PrimalEdgeDistanceMeters = new float[edgeCount];
            DualEdgeLengthMeters = new float[edgeCount];
            EdgeNormalX = new float[edgeCount];
            EdgeNormalY = new float[edgeCount];
            EdgeNormalZ = new float[edgeCount];

            for (int cell = 0; cell < cellCount; cell++)
            {
                CellCenterX[cell] = (float)centers[cell].X;
                CellCenterY[cell] = (float)centers[cell].Y;
                CellCenterZ[cell] = (float)centers[cell].Z;
            }

            int[] degree = new int[cellCount];
            for (int edge = 0; edge < edgeCount; edge++)
            {
                EdgeBuild source = edges[edge];
                if (!source.HasSecondTriangle)
                {
                    throw new InvalidOperationException("V2 atmosphere mesh contains an open primal edge.");
                }

                EdgeCellA[edge] = source.CellA;
                EdgeCellB[edge] = source.CellB;
                degree[source.CellA]++;
                degree[source.CellB]++;
                Vec3d a = centers[source.CellA];
                Vec3d b = centers[source.CellB];
                PrimalEdgeDistanceMeters[edge] = GreatCircleDistance(a, b, radiusMeters);
                DualEdgeLengthMeters[edge] = GreatCircleDistance(
                    source.FirstTriangleCenter,
                    source.SecondTriangleCenter,
                    radiusMeters);

                Vec3d midpoint = (a + b).Normalized;
                Vec3d normal = b - a;
                normal = (normal - Vec3d.Dot(normal, midpoint) * midpoint).Normalized;
                EdgeNormalX[edge] = (float)normal.X;
                EdgeNormalY[edge] = (float)normal.Y;
                EdgeNormalZ[edge] = (float)normal.Z;
            }

            CellEdgeOffsets = new int[cellCount + 1];
            for (int cell = 0; cell < cellCount; cell++)
            {
                CellEdgeOffsets[cell + 1] = CellEdgeOffsets[cell] + degree[cell];
            }

            CellEdgeIds = new int[CellEdgeOffsets[cellCount]];
            CellEdgeSigns = new sbyte[CellEdgeIds.Length];
            int[] cursor = (int[])CellEdgeOffsets.Clone();
            for (int edge = 0; edge < edgeCount; edge++)
            {
                int aSlot = cursor[EdgeCellA[edge]]++;
                int bSlot = cursor[EdgeCellB[edge]]++;
                CellEdgeIds[aSlot] = edge;
                CellEdgeSigns[aSlot] = 1;
                CellEdgeIds[bSlot] = edge;
                CellEdgeSigns[bSlot] = -1;
            }

            Validate();
        }

        public int CellCount
        {
            get { return CellCenterX.Length; }
        }

        public int EdgeCount
        {
            get { return EdgeCellA.Length; }
        }

        internal static IcosahedralAtmosphereMeshV2 Build(int frequency, float radiusMeters)
        {
            if (frequency < 1 || radiusMeters <= 0f)
            {
                throw new ArgumentOutOfRangeException();
            }

            Vec3d[] baseVertices = CreateBaseVertices();
            int[,] faces = CreateBaseFaces();
            int expectedCells = 10 * frequency * frequency + 2;
            int expectedEdges = 30 * frequency * frequency;
            List<Vec3d> centers = new List<Vec3d>(expectedCells);
            List<List<Vec3d>> incidentTriangleCenters = new List<List<Vec3d>>(expectedCells);
            Dictionary<QuantizedVertexKey, int> vertexIds = new Dictionary<QuantizedVertexKey, int>(expectedCells);
            Dictionary<EdgeKey, int> edgeIds = new Dictionary<EdgeKey, int>(expectedEdges);
            List<EdgeBuild> edges = new List<EdgeBuild>(expectedEdges);

            for (int face = 0; face < faces.GetLength(0); face++)
            {
                Vec3d a = baseVertices[faces[face, 0]];
                Vec3d b = baseVertices[faces[face, 1]];
                Vec3d c = baseVertices[faces[face, 2]];
                int rowLength = (frequency + 1) * (frequency + 2) / 2;
                int[] local = new int[rowLength];
                for (int i = 0; i <= frequency; i++)
                {
                    for (int j = 0; j <= frequency - i; j++)
                    {
                        int k = frequency - i - j;
                        Vec3d point = (a * k + b * i + c * j).Normalized;
                        local[LocalIndex(frequency, i, j)] = GetOrAddVertex(point, centers, incidentTriangleCenters, vertexIds);
                    }
                }

                for (int i = 0; i < frequency; i++)
                {
                    for (int j = 0; j < frequency - i; j++)
                    {
                        int p00 = local[LocalIndex(frequency, i, j)];
                        int p10 = local[LocalIndex(frequency, i + 1, j)];
                        int p01 = local[LocalIndex(frequency, i, j + 1)];
                        AddTriangle(p00, p10, p01, centers, incidentTriangleCenters, edgeIds, edges);
                        if (i + j < frequency - 1)
                        {
                            int p11 = local[LocalIndex(frequency, i + 1, j + 1)];
                            AddTriangle(p10, p11, p01, centers, incidentTriangleCenters, edgeIds, edges);
                        }
                    }
                }
            }

            float[] cellAreas = ComputeVoronoiCellAreas(centers, incidentTriangleCenters, radiusMeters);
            return new IcosahedralAtmosphereMeshV2(frequency, radiusMeters, centers, cellAreas, edges);
        }

        private void Validate()
        {
            int expectedCells = 10 * Frequency * Frequency + 2;
            int expectedEdges = 30 * Frequency * Frequency;
            if (CellCount != expectedCells || EdgeCount != expectedEdges)
            {
                throw new InvalidOperationException(
                    "V2 atmosphere mesh topology mismatch: cells=" + CellCount + "/" + expectedCells
                    + ", edges=" + EdgeCount + "/" + expectedEdges + ".");
            }

            int pentagons = 0;
            double area = 0.0;
            for (int cell = 0; cell < CellCount; cell++)
            {
                int degree = CellEdgeOffsets[cell + 1] - CellEdgeOffsets[cell];
                if (degree == 5)
                {
                    pentagons++;
                }
                else if (degree != 6)
                {
                    throw new InvalidOperationException("V2 atmosphere cell has invalid degree " + degree + ".");
                }

                area += CellAreaSquareMeters[cell];
            }

            double sphereArea = 4.0 * Math.PI * RadiusMeters * RadiusMeters;
            if (pentagons != 12 || Math.Abs(area - sphereArea) / sphereArea > 0.0001)
            {
                throw new InvalidOperationException("V2 atmosphere mesh failed pentagon or area validation.");
            }
        }

        private static int GetOrAddVertex(
            Vec3d point,
            List<Vec3d> centers,
            List<List<Vec3d>> incidentTriangleCenters,
            Dictionary<QuantizedVertexKey, int> ids)
        {
            QuantizedVertexKey key = new QuantizedVertexKey(point);
            int id;
            if (ids.TryGetValue(key, out id))
            {
                return id;
            }

            id = centers.Count;
            ids.Add(key, id);
            centers.Add(point);
            incidentTriangleCenters.Add(new List<Vec3d>(6));
            return id;
        }

        private static void AddTriangle(
            int a,
            int b,
            int c,
            List<Vec3d> centers,
            List<List<Vec3d>> incidentTriangleCenters,
            Dictionary<EdgeKey, int> edgeIds,
            List<EdgeBuild> edges)
        {

            Vec3d va = centers[a];
            Vec3d vb = centers[b];
            Vec3d vc = centers[c];
            Vec3d circumcenter = Vec3d.Cross(vb - va, vc - va).Normalized;
            if (Vec3d.Dot(circumcenter, va + vb + vc) < 0.0)
            {
                circumcenter = -circumcenter;
            }

            incidentTriangleCenters[a].Add(circumcenter);
            incidentTriangleCenters[b].Add(circumcenter);
            incidentTriangleCenters[c].Add(circumcenter);

            AddTriangleEdge(a, b, circumcenter, edgeIds, edges);
            AddTriangleEdge(b, c, circumcenter, edgeIds, edges);
            AddTriangleEdge(c, a, circumcenter, edgeIds, edges);
        }

        private static void AddTriangleEdge(
            int first,
            int second,
            Vec3d triangleCenter,
            Dictionary<EdgeKey, int> edgeIds,
            List<EdgeBuild> edges)
        {
            EdgeKey key = new EdgeKey(first, second);
            int edgeId;
            if (edgeIds.TryGetValue(key, out edgeId))
            {
                EdgeBuild edge = edges[edgeId];
                if (edge.HasSecondTriangle)
                {
                    throw new InvalidOperationException("V2 atmosphere mesh contains a non-manifold edge.");
                }

                edge.SecondTriangleCenter = triangleCenter;
                edge.HasSecondTriangle = true;
                return;
            }

            edgeId = edges.Count;
            edgeIds.Add(key, edgeId);
            edges.Add(new EdgeBuild(key.A, key.B, triangleCenter));
        }

        private static float[] ComputeVoronoiCellAreas(
            List<Vec3d> centers,
            List<List<Vec3d>> incidentTriangleCenters,
            float radiusMeters)
        {
            float[] areas = new float[centers.Count];
            for (int cell = 0; cell < centers.Count; cell++)
            {
                Vec3d center = centers[cell];
                Vec3d tangentX;
                Vec3d tangentY;
                TangentBasis(center, out tangentX, out tangentY);
                List<Vec3d> polygon = incidentTriangleCenters[cell];
                for (int i = 1; i < polygon.Count; i++)
                {
                    Vec3d value = polygon[i];
                    double angle = TangentAngle(value, tangentX, tangentY);
                    int j = i - 1;
                    while (j >= 0 && TangentAngle(polygon[j], tangentX, tangentY) > angle)
                    {
                        polygon[j + 1] = polygon[j];
                        j--;
                    }

                    polygon[j + 1] = value;
                }

                double area = 0.0;
                for (int vertex = 0; vertex < polygon.Count; vertex++)
                {
                    Vec3d first = polygon[vertex];
                    Vec3d second = polygon[(vertex + 1) % polygon.Count];
                    area += SphericalTriangleArea(center, first, second, radiusMeters);
                }

                areas[cell] = (float)area;
            }

            return areas;
        }

        private static double TangentAngle(Vec3d point, Vec3d tangentX, Vec3d tangentY)
        {
            return Math.Atan2(Vec3d.Dot(point, tangentY), Vec3d.Dot(point, tangentX));
        }

        private static void TangentBasis(Vec3d normal, out Vec3d tangentX, out Vec3d tangentY)
        {
            Vec3d reference = Math.Abs(normal.Y) < 0.9 ? new Vec3d(0.0, 1.0, 0.0) : new Vec3d(1.0, 0.0, 0.0);
            tangentX = Vec3d.Cross(reference, normal).Normalized;
            tangentY = Vec3d.Cross(normal, tangentX).Normalized;
        }

        private static int LocalIndex(int frequency, int i, int j)
        {
            return i * (frequency + 1) - i * (i - 1) / 2 + j;
        }

        private static float GreatCircleDistance(Vec3d a, Vec3d b, float radiusMeters)
        {
            return (float)(Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b)) * radiusMeters);
        }

        private static double SphericalTriangleArea(Vec3d a, Vec3d b, Vec3d c, float radiusMeters)
        {
            double numerator = Math.Abs(Vec3d.Dot(a, Vec3d.Cross(b, c)));
            double denominator = 1.0 + Vec3d.Dot(a, b) + Vec3d.Dot(b, c) + Vec3d.Dot(c, a);
            double excess = 2.0 * Math.Atan2(numerator, Math.Max(1e-15, denominator));
            return excess * radiusMeters * (double)radiusMeters;
        }

        private static Vec3d[] CreateBaseVertices()
        {
            double t = (1.0 + Math.Sqrt(5.0)) * 0.5;
            Vec3d[] vertices =
            {
                new Vec3d(-1.0, t, 0.0), new Vec3d(1.0, t, 0.0),
                new Vec3d(-1.0, -t, 0.0), new Vec3d(1.0, -t, 0.0),
                new Vec3d(0.0, -1.0, t), new Vec3d(0.0, 1.0, t),
                new Vec3d(0.0, -1.0, -t), new Vec3d(0.0, 1.0, -t),
                new Vec3d(t, 0.0, -1.0), new Vec3d(t, 0.0, 1.0),
                new Vec3d(-t, 0.0, -1.0), new Vec3d(-t, 0.0, 1.0)
            };
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = vertices[i].Normalized;
            }

            return vertices;
        }

        private static int[,] CreateBaseFaces()
        {
            return new[,]
            {
                { 0, 11, 5 }, { 0, 5, 1 }, { 0, 1, 7 }, { 0, 7, 10 }, { 0, 10, 11 },
                { 1, 5, 9 }, { 5, 11, 4 }, { 11, 10, 2 }, { 10, 7, 6 }, { 7, 1, 8 },
                { 3, 9, 4 }, { 3, 4, 2 }, { 3, 2, 6 }, { 3, 6, 8 }, { 3, 8, 9 },
                { 4, 9, 5 }, { 2, 4, 11 }, { 6, 2, 10 }, { 8, 6, 7 }, { 9, 8, 1 }
            };
        }

        private sealed class EdgeBuild
        {
            public readonly int CellA;
            public readonly int CellB;
            public readonly Vec3d FirstTriangleCenter;
            public Vec3d SecondTriangleCenter;
            public bool HasSecondTriangle;

            public EdgeBuild(int cellA, int cellB, Vec3d firstTriangleCenter)
            {
                CellA = cellA;
                CellB = cellB;
                FirstTriangleCenter = firstTriangleCenter;
            }
        }

        private struct EdgeKey : IEquatable<EdgeKey>
        {
            public readonly int A;
            public readonly int B;

            public EdgeKey(int first, int second)
            {
                A = Math.Min(first, second);
                B = Math.Max(first, second);
            }

            public bool Equals(EdgeKey other)
            {
                return A == other.A && B == other.B;
            }

            public override bool Equals(object obj)
            {
                return obj is EdgeKey && Equals((EdgeKey)obj);
            }

            public override int GetHashCode()
            {
                return unchecked(A * 397 ^ B);
            }
        }

        private struct QuantizedVertexKey : IEquatable<QuantizedVertexKey>
        {
            private const double Scale = 1000000.0;
            private readonly int x;
            private readonly int y;
            private readonly int z;

            public QuantizedVertexKey(Vec3d point)
            {
                x = (int)Math.Round(point.X * Scale);
                y = (int)Math.Round(point.Y * Scale);
                z = (int)Math.Round(point.Z * Scale);
            }

            public bool Equals(QuantizedVertexKey other)
            {
                return x == other.x && y == other.y && z == other.z;
            }

            public override bool Equals(object obj)
            {
                return obj is QuantizedVertexKey && Equals((QuantizedVertexKey)obj);
            }

            public override int GetHashCode()
            {
                return unchecked((x * 397 ^ y) * 397 ^ z);
            }
        }

        private readonly struct Vec3d
        {
            public readonly double X;
            public readonly double Y;
            public readonly double Z;

            public Vec3d(double x, double y, double z)
            {
                X = x;
                Y = y;
                Z = z;
            }

            public double Length
            {
                get { return Math.Sqrt(X * X + Y * Y + Z * Z); }
            }

            public Vec3d Normalized
            {
                get
                {
                    double length = Length;
                    return new Vec3d(X / length, Y / length, Z / length);
                }
            }

            public static Vec3d operator +(Vec3d a, Vec3d b) => new Vec3d(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
            public static Vec3d operator -(Vec3d a, Vec3d b) => new Vec3d(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
            public static Vec3d operator -(Vec3d a) => new Vec3d(-a.X, -a.Y, -a.Z);
            public static Vec3d operator *(Vec3d a, double s) => new Vec3d(a.X * s, a.Y * s, a.Z * s);
            public static Vec3d operator *(double s, Vec3d a) => new Vec3d(a.X * s, a.Y * s, a.Z * s);
            public static double Dot(Vec3d a, Vec3d b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

            public static Vec3d Cross(Vec3d a, Vec3d b)
            {
                return new Vec3d(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
            }
        }
    }
}
