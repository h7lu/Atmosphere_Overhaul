namespace AtmosphereOverhaul.Simulation.Global.V2
{

    public sealed class FrontLineSet
    {
        public int LineCount;
        public int[] LineStart = Array.Empty<int>();
        public float[] LatitudeRadians = Array.Empty<float>(), LongitudeRadians = Array.Empty<float>();
        public float[] WarmEast = Array.Empty<float>(), WarmNorth = Array.Empty<float>();
        public sbyte[] Kind = Array.Empty<sbyte>();
        public float[] GradientKPer100Km = Array.Empty<float>();
    }

    public sealed class FrontDetector
    {
        public int Layer = 6;
        public int SmoothingPasses = 4;
        public double MinGradientKPer100Km = 3.5;
        public double MinLengthKm = 1000;
        public double MovingSpeed = 1.5;
        public double MinLatitudeDegrees = 25;
        public double MoistureWeight = 1;

        private readonly IcosahedralAtmosphereMeshV2 mesh;
        private readonly int n;
        private readonly int[] nbOffset, nbCell;
        private readonly double[] nbDx, nbDy;
        private readonly double[] invXX, invXY, invYY;
        private readonly double[] eastX, eastY, eastZ, northX, northY, northZ;
        private readonly int[] triEdges;
        private readonly double[] tau, tmp, gE, gN, grad, tfp, windAcross;
        private readonly int[] edgePoint;

        internal FrontDetector(IcosahedralAtmosphereMeshV2 mesh)
        {
            this.mesh = mesh; n = mesh.CellCount;
            eastX = new double[n]; eastY = new double[n]; eastZ = new double[n];
            northX = new double[n]; northY = new double[n]; northZ = new double[n];
            for (int c = 0; c < n; c++)
            {
                double x = mesh.CellCenterX[c], y = mesh.CellCenterY[c], z = mesh.CellCenterZ[c];
                double ex = -z, ez = x, el = Math.Sqrt(ex * ex + ez * ez);
                if (el < 1e-9) { ex = 1; ez = 0; el = 1; }
                ex /= el; ez /= el;
                eastX[c] = ex; eastY[c] = 0; eastZ[c] = ez;
                northX[c] = -ez * y; northY[c] = ez * x - ex * z; northZ[c] = ex * y;
            }
            nbOffset = new int[n + 1];
            for (int c = 0; c < n; c++) nbOffset[c + 1] = nbOffset[c] + (mesh.CellEdgeOffsets[c + 1] - mesh.CellEdgeOffsets[c]);
            nbCell = new int[nbOffset[n]]; nbDx = new double[nbOffset[n]]; nbDy = new double[nbOffset[n]];
            invXX = new double[n]; invXY = new double[n]; invYY = new double[n];
            var edgeOf = new Dictionary<long, int>(mesh.EdgeCount);
            for (int e = 0; e < mesh.EdgeCount; e++) edgeOf[Key(mesh.EdgeCellA[e], mesh.EdgeCellB[e])] = e;
            var tris = new List<int>(mesh.EdgeCount * 2);
            var angle = new double[8]; var order = new int[8];
            double radius = mesh.RadiusMeters;
            for (int c = 0; c < n; c++)
            {
                int k = 0; double sxx = 0, sxy = 0, syy = 0;
                for (int s = mesh.CellEdgeOffsets[c]; s < mesh.CellEdgeOffsets[c + 1]; s++, k++)
                {
                    int e = mesh.CellEdgeIds[s], nb = mesh.EdgeCellA[e] == c ? mesh.EdgeCellB[e] : mesh.EdgeCellA[e];
                    double dx = mesh.CellCenterX[nb] - mesh.CellCenterX[c], dy = mesh.CellCenterY[nb] - mesh.CellCenterY[c],
                        dz = mesh.CellCenterZ[nb] - mesh.CellCenterZ[c];
                    double de = (dx * eastX[c] + dy * eastY[c] + dz * eastZ[c]) * radius,
                        dn = (dx * northX[c] + dy * northY[c] + dz * northZ[c]) * radius;
                    int i = nbOffset[c] + k; nbCell[i] = nb; nbDx[i] = de; nbDy[i] = dn;
                    sxx += de * de; sxy += de * dn; syy += dn * dn;
                    angle[k] = Math.Atan2(dn, de); order[k] = i;
                }
                double det = sxx * syy - sxy * sxy;
                invXX[c] = syy / det; invXY[c] = -sxy / det; invYY[c] = sxx / det;
                Array.Sort(angle, order, 0, k);
                for (int j = 0; j < k; j++)
                {
                    int a = nbCell[order[j]], b = nbCell[order[(j + 1) % k]];
                    if (a < c || b < c) continue;
                    if (!edgeOf.TryGetValue(Key(a, b), out int ab)) continue;
                    tris.Add(edgeOf[Key(c, a)]); tris.Add(ab); tris.Add(edgeOf[Key(c, b)]);
                }
            }
            triEdges = tris.ToArray();
            tau = new double[n]; tmp = new double[n]; gE = new double[n]; gN = new double[n]; grad = new double[n];
            tfp = new double[n]; windAcross = new double[n]; edgePoint = new int[mesh.EdgeCount];
        }

        private static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

        public FrontLineSet Detect(AutodriveView view)
        {
            int offset = Layer * n;
            const double Kappa = 287.05 / 1004.0, LatentOverCp = 2.501e6 / 1004.0;
            for (int c = 0; c < n; c++)
            {
                double t = view.LayerTemperatureK[offset + c], p = view.LayerPressurePa[offset + c];
                double q = 0;
                if (t > 150 && t < 360 && p > 1000) { try { q = view.LayerHumidity[offset + c] * MoistPhysics.Saturation(t, p); } catch (InvalidOperationException) { q = 0; } }
                tau[c] = t * Math.Pow(100000 / Math.Max(p, 1000), Kappa) * Math.Exp(MoistureWeight * LatentOverCp * q / t);
            }
            for (int pass = 0; pass < SmoothingPasses; pass++)
            {
                for (int c = 0; c < n; c++)
                {
                    double sum = 0; for (int i = nbOffset[c]; i < nbOffset[c + 1]; i++) sum += tau[nbCell[i]];
                    tmp[c] = 0.5 * tau[c] + 0.5 * sum / (nbOffset[c + 1] - nbOffset[c]);
                }
                Array.Copy(tmp, tau, n);
            }
            Gradient(tau, gE, gN);
            for (int c = 0; c < n; c++) grad[c] = Math.Sqrt(gE[c] * gE[c] + gN[c] * gN[c]);
            Gradient(grad, tmp, tfp);
            for (int c = 0; c < n; c++)
            {
                double g = Math.Max(grad[c], 1e-12);
                double ux = gE[c] / g, uy = gN[c] / g;
                tfp[c] = -(tmp[c] * ux + tfp[c] * uy);
                windAcross[c] = view.LayerEast[offset + c] * ux + view.LayerNorth[offset + c] * uy;
            }

            double minG = MinGradientKPer100Km / 1e5, sinMinLat = Math.Sin(MinLatitudeDegrees * Math.PI / 180);
            var px = new List<double>(); var py = new List<double>(); var pz = new List<double>();
            var wx = new List<double>(); var wy = new List<double>(); var wz = new List<double>();
            var pv = new List<double>(); var pg = new List<double>();
            for (int e = 0; e < mesh.EdgeCount; e++)
            {
                edgePoint[e] = -1;
                int a = mesh.EdgeCellA[e], b = mesh.EdgeCellB[e];
                double fa = tfp[a], fb = tfp[b];
                if ((fa < 0) == (fb < 0) || fa == fb) continue;
                double s = fa / (fa - fb);
                double g = grad[a] + s * (grad[b] - grad[a]);
                if (g < minG) continue;
                double x = mesh.CellCenterX[a] + s * (mesh.CellCenterX[b] - mesh.CellCenterX[a]);
                double y = mesh.CellCenterY[a] + s * (mesh.CellCenterY[b] - mesh.CellCenterY[a]);
                double z = mesh.CellCenterZ[a] + s * (mesh.CellCenterZ[b] - mesh.CellCenterZ[a]);
                double len = Math.Sqrt(x * x + y * y + z * z); x /= len; y /= len; z /= len;
                if (Math.Abs(y) < sinMinLat) continue;

                double ga = Math.Max(grad[a], 1e-12), gb = Math.Max(grad[b], 1e-12);
                double ax = (gE[a] * eastX[a] + gN[a] * northX[a]) / ga, ay = (gE[a] * eastY[a] + gN[a] * northY[a]) / ga, az = (gE[a] * eastZ[a] + gN[a] * northZ[a]) / ga;
                double bx = (gE[b] * eastX[b] + gN[b] * northX[b]) / gb, by = (gE[b] * eastY[b] + gN[b] * northY[b]) / gb, bz = (gE[b] * eastZ[b] + gN[b] * northZ[b]) / gb;
                double dx = ax + s * (bx - ax), dy = ay + s * (by - ay), dz = az + s * (bz - az);

                int neg = fa < 0 ? a : b, pos = fa < 0 ? b : a;
                double ox = mesh.CellCenterX[pos] - mesh.CellCenterX[neg], oy = mesh.CellCenterY[pos] - mesh.CellCenterY[neg], oz = mesh.CellCenterZ[pos] - mesh.CellCenterZ[neg];
                if (ox * dx + oy * dy + oz * dz <= 0) continue;
                edgePoint[e] = px.Count;
                px.Add(x); py.Add(y); pz.Add(z); wx.Add(dx); wy.Add(dy); wz.Add(dz);
                pv.Add(windAcross[a] + s * (windAcross[b] - windAcross[a])); pg.Add(g * 1e5);
            }

            int count = px.Count;
            var link0 = new int[count]; var link1 = new int[count];
            for (int i = 0; i < count; i++) link0[i] = link1[i] = -1;
            for (int t = 0; t < triEdges.Length; t += 3)
            {
                int p0 = edgePoint[triEdges[t]], p1 = edgePoint[triEdges[t + 1]], p2 = edgePoint[triEdges[t + 2]];
                int valid = (p0 >= 0 ? 1 : 0) + (p1 >= 0 ? 1 : 0) + (p2 >= 0 ? 1 : 0);
                if (valid < 2) continue;
                if (valid == 3)
                {

                    if (pg[p0] <= pg[p1] && pg[p0] <= pg[p2]) p0 = -1;
                    else if (pg[p1] <= pg[p2]) p1 = -1;
                    else p2 = -1;
                }
                int u = p0 >= 0 ? p0 : p1, v = p0 >= 0 ? (p1 >= 0 ? p1 : p2) : p2;
                Link(link0, link1, u, v); Link(link0, link1, v, u);
            }

            var result = new FrontLineSet();
            var starts = new List<int> { 0 };
            var lat = new List<float>(); var lon = new List<float>(); var we = new List<float>(); var wn = new List<float>();
            var kind = new List<sbyte>(); var strength = new List<float>();
            var visited = new bool[count];
            var chain = new List<int>();
            var cx = new List<double>(); var cy = new List<double>(); var cz = new List<double>();
            for (int phase = 0; phase < 2; phase++)
                for (int start = 0; start < count; start++)
                {
                    if (visited[start]) continue;
                    bool end = link0[start] < 0 || link1[start] < 0;
                    if (phase == 0 && !end) continue;
                    chain.Clear();
                    int previous = -1, current = start;
                    while (current >= 0 && !visited[current])
                    {
                        visited[current] = true; chain.Add(current);
                        int next = link0[current] != previous ? link0[current] : link1[current];
                        if (next == previous) next = -1;
                        previous = current; current = next;
                    }
                    bool closed = current == start && chain.Count > 2;
                    if (closed) chain.Add(start);
                    if (chain.Count < 3) continue;
                    double length = 0;
                    for (int i = 1; i < chain.Count; i++)
                        length += Math.Acos(Math.Max(-1, Math.Min(1, px[chain[i]] * px[chain[i - 1]] + py[chain[i]] * py[chain[i - 1]] + pz[chain[i]] * pz[chain[i - 1]])));
                    if (length * mesh.RadiusMeters / 1000 < MinLengthKm) continue;

                    cx.Clear(); cy.Clear(); cz.Clear();
                    foreach (int i in chain) { cx.Add(px[i]); cy.Add(py[i]); cz.Add(pz[i]); }
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 1; i < cx.Count - 1; i++)
                        {
                            double x = 0.25 * cx[i - 1] + 0.5 * cx[i] + 0.25 * cx[i + 1], y = 0.25 * cy[i - 1] + 0.5 * cy[i] + 0.25 * cy[i + 1],
                                z = 0.25 * cz[i - 1] + 0.5 * cz[i] + 0.25 * cz[i + 1], l = Math.Sqrt(x * x + y * y + z * z);
                            cx[i] = x / l; cy[i] = y / l; cz[i] = z / l;
                        }
                    for (int i = 0; i < chain.Count; i++)
                    {

                        double sum = 0; int m = 0;
                        for (int j = Math.Max(0, i - 3); j <= Math.Min(chain.Count - 1, i + 3); j++) { sum += pv[chain[j]]; m++; }
                        double across = sum / m;
                        double x = cx[i], y = cy[i], z = cz[i];
                        double ex = -z, ez = x, el = Math.Sqrt(ex * ex + ez * ez); if (el < 1e-9) { ex = 1; ez = 0; el = 1; }
                        ex /= el; ez /= el;
                        double nx = -ez * y, ny = ez * x - ex * z, nz = ex * y;
                        int p = chain[i];
                        double de = wx[p] * ex + wz[p] * ez, dn = wx[p] * nx + wy[p] * ny + wz[p] * nz, dl = Math.Sqrt(de * de + dn * dn);
                        if (dl < 1e-9) { de = 0; dn = 1; dl = 1; }
                        lat.Add((float)Math.Asin(Math.Max(-1, Math.Min(1, y)))); lon.Add((float)Math.Atan2(z, x));
                        we.Add((float)(de / dl)); wn.Add((float)(dn / dl));
                        kind.Add((sbyte)(across > MovingSpeed ? 1 : across < -MovingSpeed ? -1 : 0));
                        strength.Add((float)pg[p]);
                    }
                    starts.Add(lat.Count);
                }
            result.LineCount = starts.Count - 1;
            result.LineStart = starts.ToArray();
            result.LatitudeRadians = lat.ToArray(); result.LongitudeRadians = lon.ToArray();
            result.WarmEast = we.ToArray(); result.WarmNorth = wn.ToArray();
            result.Kind = kind.ToArray(); result.GradientKPer100Km = strength.ToArray();
            return result;
        }

        public double ThunderstormMm = 8, ThunderstormSeparationKm = 500, ThunderstormCycloneKm = 700;
        public int MaxThunderstorms = 80;
        private readonly List<int> stormCandidates = new List<int>(), stormAccepted = new List<int>();

        public void DetectThunderstorms(AutodriveView view, AutodriveCyclone[] cyclones, List<float> latitude, List<float> longitude, List<float> rainMm)
        {
            stormCandidates.Clear(); stormAccepted.Clear();
            for (int c = 0; c < n; c++)
            {
                double rain = view.RainMmPerHour[c];
                if (rain < ThunderstormMm || view.LowerTemperatureK[c] <= 273.15) continue;
                bool peak = true;
                for (int i = nbOffset[c]; i < nbOffset[c + 1] && peak; i++)
                {
                    double other = view.RainMmPerHour[nbCell[i]];
                    if (other > rain || (other == rain && nbCell[i] < c)) peak = false;
                }
                if (peak) stormCandidates.Add(c);
            }
            stormCandidates.Sort((a, b) => view.RainMmPerHour[b].CompareTo(view.RainMmPerHour[a]));
            double cosSeparation = Math.Cos(ThunderstormSeparationKm * 1000 / mesh.RadiusMeters),
                cosCyclone = Math.Cos(ThunderstormCycloneKm * 1000 / mesh.RadiusMeters);
            foreach (int c in stormCandidates)
            {
                if (stormAccepted.Count >= MaxThunderstorms) break;
                double x = mesh.CellCenterX[c], y = mesh.CellCenterY[c], z = mesh.CellCenterZ[c];
                bool free = true;
                foreach (int a in stormAccepted)
                    if (x * mesh.CellCenterX[a] + y * mesh.CellCenterY[a] + z * mesh.CellCenterZ[a] > cosSeparation) { free = false; break; }
                if (free && cyclones != null)
                    foreach (var storm in cyclones)
                    {
                        double cl = Math.Cos(storm.DisplayLatitudeRadians);
                        double sx = cl * Math.Cos(storm.DisplayLongitudeRadians), sy = Math.Sin(storm.DisplayLatitudeRadians), sz = cl * Math.Sin(storm.DisplayLongitudeRadians);
                        if (x * sx + y * sy + z * sz > cosCyclone) { free = false; break; }
                    }
                if (!free) continue;
                stormAccepted.Add(c);
                latitude.Add((float)Math.Asin(Math.Max(-1, Math.Min(1, y)))); longitude.Add((float)Math.Atan2(z, x));
                rainMm.Add(view.RainMmPerHour[c]);
            }
        }

        public static int CycloneCategory(double maximumWindMps)
            => maximumWindMps >= 70 ? 5 : maximumWindMps >= 58 ? 4 : maximumWindMps >= 50 ? 3 : maximumWindMps >= 43 ? 2 : 1;

        private static void Link(int[] link0, int[] link1, int from, int to)
        {
            if (link0[from] == to || link1[from] == to) return;
            if (link0[from] < 0) link0[from] = to; else if (link1[from] < 0) link1[from] = to;
        }

        private void Gradient(double[] field, double[] outEast, double[] outNorth)
        {
            for (int c = 0; c < n; c++)
            {
                double bx = 0, by = 0, f = field[c];
                for (int i = nbOffset[c]; i < nbOffset[c + 1]; i++) { double d = field[nbCell[i]] - f; bx += nbDx[i] * d; by += nbDy[i] * d; }
                outEast[c] = invXX[c] * bx + invXY[c] * by; outNorth[c] = invXY[c] * bx + invYY[c] * by;
            }
        }
    }
}

namespace AtmosphereOverhaul.Simulation.Global.V2
{
    public sealed partial class AutodriveSession
    {

        public FrontDetector CreateFrontDetector() => new FrontDetector(Core.Mesh);
    }
}
