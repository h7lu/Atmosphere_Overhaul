namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class GlobalAtmosphereV2DryCore
    {

        internal bool OceanCirculation = true;
        internal double OceanMomentumDepthMeters = 500;
        internal double OceanTransportDepthMeters = 300;
        internal double OceanBoundaryLayerKm = 150;
        internal string OceanCirculationReport = "";

        internal bool OceanEkmanCells = true;
        internal double EkmanReturnTemperatureK = 291.15, EkmanLatitudeDeg = 35, EkmanSmoothingDeg = 10;
        private double[] ekmanEdgeVolume;
        internal double LastAdvectiveTransport20NW, LastAdvectiveTransport20SW, LastAdvectiveTransport50NW, LastAdvectiveTransport50SW;
        private double[] oceanEdgeVelocity;
        private double[] oceanPsi;

        private double[] advectHeatJ;
        private const double SeawaterVolumetricHeat = 4.1e6, SeawaterDensity = 1025, EarthOmega = 7.292e-5;

        private static readonly double[] StressLat = { 0, 10, 15, 20, 30, 40, 47, 55, 65, 75, 90 };
        private static readonly double[] StressVal = { -0.040, -0.070, -0.075, -0.060, 0.0, 0.090, 0.130, 0.100, 0.0, -0.030, 0.0 };
        private static double[] stressTable;

        private static double WindStress(double latDeg)
        {
            if (stressTable == null)
            {
                var raw = new double[181];
                for (int i = 0; i <= 180; i++)
                {
                    double a = i * 0.5; int k = 1; while (k < StressLat.Length - 1 && StressLat[k] < a) k++;
                    double t = (a - StressLat[k - 1]) / (StressLat[k] - StressLat[k - 1]);
                    raw[i] = StressVal[k - 1] + t * (StressVal[k] - StressVal[k - 1]);
                }
                var smooth = new double[181];
                for (int i = 0; i <= 180; i++)
                {
                    double s = 0, w = 0;
                    for (int j = -12; j <= 12; j++)
                    {
                        int k = Math.Abs(i + j); if (k > 180) k = 360 - k;
                        double g = Math.Exp(-0.5 * (j * 0.5 / 3.0) * (j * 0.5 / 3.0)); s += g * raw[k]; w += g;
                    }
                    smooth[i] = s / w;
                }
                stressTable = smooth;
            }
            double x = Math.Min(90, Math.Abs(latDeg)) * 2; int i0 = Math.Min(179, (int)x);
            return stressTable[i0] + (x - i0) * (stressTable[i0 + 1] - stressTable[i0]);
        }

        private static void GeoBasis(double x, double y, double z, out double ex, out double ey, out double ez, out double nx, out double ny, out double nz)
        {
            double lat = Math.Asin(Math.Max(-1, Math.Min(1, y))), lon = Math.Atan2(z, x);
            ex = -Math.Sin(lon); ey = 0; ez = Math.Cos(lon);
            nx = -Math.Sin(lat) * Math.Cos(lon); ny = Math.Cos(lat); nz = -Math.Sin(lat) * Math.Sin(lon);
        }

        private void BuildOceanCirculation()
        {
            int n = Mesh.CellCount, edges = Mesh.EdgeCount; double radius = Mesh.RadiusMeters;
            var dual = MeshDualV2.For(Mesh); int vCount = dual.VertexCount;
            var wet = new bool[n]; for (int c = 0; c < n; c++) wet[c] = surfaceOcean[c] >= 0.5f;

            var index = new int[vCount]; int m = 0;
            for (int v = 0; v < vCount; v++)
            {
                bool interior = wet[dual.VertexCells[3 * v]] && wet[dual.VertexCells[3 * v + 1]] && wet[dual.VertexCells[3 * v + 2]];
                index[v] = interior ? m++ : -1;
            }

            var diag = new double[m]; var off = new double[3 * m]; var col = new int[3 * m]; var rhs = new double[m];
            double r = 2 * EarthOmega * Math.Cos(Math.PI / 6) / radius * OceanBoundaryLayerKm * 1000;
            for (int v = 0; v < vCount; v++)
            {
                int row = index[v]; if (row < 0) continue;
                double px = dual.VertexX[v], py = dual.VertexY[v], pz = dual.VertexZ[v];
                GeoBasis(px, py, pz, out double ex, out double ey, out double ez, out double nx, out double ny, out double nz);
                double lat = Math.Asin(Math.Max(-1, Math.Min(1, py))), beta = 2 * EarthOmega * Math.Cos(lat) / radius;

                var de = new double[3]; var dn = new double[3]; var other = new int[3]; var lapW = new double[3];
                double mxx = 0, mxy = 0, myy = 0;
                for (int k = 0; k < 3; k++)
                {
                    int e = dual.VertexEdges[3 * v + k];
                    other[k] = dual.EdgeVertexLeft[e] == v ? dual.EdgeVertexRight[e] : dual.EdgeVertexLeft[e];
                    double dx = dual.VertexX[other[k]] - px, dy = dual.VertexY[other[k]] - py, dz = dual.VertexZ[other[k]] - pz;
                    de[k] = (dx * ex + dy * ey + dz * ez) * radius; dn[k] = (dx * nx + dy * ny + dz * nz) * radius;
                    mxx += de[k] * de[k]; mxy += de[k] * dn[k]; myy += dn[k] * dn[k];
                    lapW[k] = Mesh.PrimalEdgeDistanceMeters[e] / Mesh.DualEdgeLengthMeters[e] / dual.VertexArea[v];
                }
                double det = mxx * myy - mxy * mxy;
                double d = 0;
                for (int k = 0; k < 3; k++)
                {
                    double ax = (myy * de[k] - mxy * dn[k]) / det;
                    double coef = r * lapW[k] + beta * ax;
                    d -= coef;
                    off[3 * row + k] = coef; col[3 * row + k] = index[other[k]];
                }
                diag[row] = d;
                double lat1 = lat * 180 / Math.PI, h = 0.25;
                double curl = -(WindStress(lat1 + h) - WindStress(lat1 - h)) / (2 * h * Math.PI / 180 * radius);
                rhs[row] = curl / (SeawaterDensity * OceanMomentumDepthMeters);
            }
            var psi = new double[m];
            int iterations = SolveBiCgStab(diag, off, col, rhs, psi, 1e-9, 20000, out double residual);
            oceanPsi = new double[vCount];
            for (int v = 0; v < vCount; v++) oceanPsi[v] = index[v] >= 0 ? psi[index[v]] : 0;

            oceanEdgeVelocity = new double[edges];
            double maxDiv = 0;
            for (int e = 0; e < edges; e++)
            {
                int a = Mesh.EdgeCellA[e], b = Mesh.EdgeCellB[e];
                if (!wet[a] || !wet[b]) continue;
                int L = dual.EdgeVertexLeft[e], R = dual.EdgeVertexRight[e];
                double mx = 0.5 * (Mesh.CellCenterX[a] + Mesh.CellCenterX[b]), my = 0.5 * (Mesh.CellCenterY[a] + Mesh.CellCenterY[b]), mz = 0.5 * (Mesh.CellCenterZ[a] + Mesh.CellCenterZ[b]);
                GeoBasis(mx, my, mz, out double ex, out double ey, out double ez, out double nx, out double ny, out double nz);

                double abx = Mesh.CellCenterX[b] - Mesh.CellCenterX[a], aby = Mesh.CellCenterY[b] - Mesh.CellCenterY[a], abz = Mesh.CellCenterZ[b] - Mesh.CellCenterZ[a];
                double ne = abx * ex + aby * ey + abz * ez, nn = abx * nx + aby * ny + abz * nz;
                double tx = dual.VertexX[R] - dual.VertexX[L], ty = dual.VertexY[R] - dual.VertexY[L], tz = dual.VertexZ[R] - dual.VertexZ[L];
                double te = tx * ex + ty * ey + tz * ez, tn = tx * nx + ty * ny + tz * nz;

                double sign = Math.Sign(te * nn - tn * ne);
                oceanEdgeVelocity[e] = sign * (oceanPsi[R] - oceanPsi[L]) / Mesh.DualEdgeLengthMeters[e];
            }
            for (int c = 0; c < n; c++)
            {
                if (!wet[c]) continue; double div = 0, scale = 0;
                for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
                {
                    int e = Mesh.CellEdgeIds[s]; double out_ = (Mesh.EdgeCellA[e] == c ? 1 : -1) * oceanEdgeVelocity[e] * Mesh.DualEdgeLengthMeters[e];
                    div += out_; scale += Math.Abs(out_);
                }
                if (scale > 0) maxDiv = Math.Max(maxDiv, Math.Abs(div) / scale);
            }
            if (OceanEkmanCells)
            {
                ekmanEdgeVolume = new double[edges]; double f0 = 2 * EarthOmega * Math.Sin(EkmanSmoothingDeg * Math.PI / 180);

                var hops = new int[n]; for (int c = 0; c < n; c++) hops[c] = wet[c] ? 3 : 0;
                for (int ring = 1; ring <= 2; ring++)
                    for (int c = 0; c < n; c++)
                    {
                        if (hops[c] < 3) continue;
                        for (int sl = Mesh.CellEdgeOffsets[c]; sl < Mesh.CellEdgeOffsets[c + 1]; sl++)
                        {
                            int e2 = Mesh.CellEdgeIds[sl]; int o = Mesh.EdgeCellA[e2] == c ? Mesh.EdgeCellB[e2] : Mesh.EdgeCellA[e2];
                            if (hops[o] == ring - 1) { hops[c] = ring; break; }
                        }
                    }
                for (int e = 0; e < edges; e++)
                {
                    int a = Mesh.EdgeCellA[e], b = Mesh.EdgeCellB[e];
                    if (!wet[a] || !wet[b]) continue;
                    double mx = 0.5 * (Mesh.CellCenterX[a] + Mesh.CellCenterX[b]), my = 0.5 * (Mesh.CellCenterY[a] + Mesh.CellCenterY[b]), mz = 0.5 * (Mesh.CellCenterZ[a] + Mesh.CellCenterZ[b]);
                    double norm = Math.Sqrt(mx * mx + my * my + mz * mz);
                    double lat = Math.Asin(Math.Max(-1, Math.Min(1, my / norm))) * 180 / Math.PI, abs = Math.Abs(lat);
                    double fade = abs <= EkmanLatitudeDeg ? 1 : abs >= EkmanLatitudeDeg + 10 ? 0 : Math.Pow(Math.Cos(0.5 * Math.PI * (abs - EkmanLatitudeDeg) / 10), 2);
                    if (fade <= 0) continue;
                    double f = 2 * EarthOmega * Math.Sin(lat * Math.PI / 180);
                    double coast = Math.Min(hops[a], hops[b]) <= 1 ? 0 : Math.Min(hops[a], hops[b]) == 2 ? 0.5 : 1;
                    if (coast <= 0) continue;
                    double northward = -WindStress(lat) * f / (SeawaterDensity * (f * f + f0 * f0)) * fade * coast;
                    GeoBasis(mx / norm, my / norm, mz / norm, out double ex, out double ey, out double ez, out double nx, out double ny, out double nz);
                    double abx = Mesh.CellCenterX[b] - Mesh.CellCenterX[a], aby = Mesh.CellCenterY[b] - Mesh.CellCenterY[a], abz = Mesh.CellCenterZ[b] - Mesh.CellCenterZ[a];
                    double ne = abx * ex + aby * ey + abz * ez, nn = abx * nx + aby * ny + abz * nz, len = Math.Sqrt(ne * ne + nn * nn);
                    if (len <= 0) continue;
                    ekmanEdgeVolume[e] = northward * (nn / len) * Mesh.DualEdgeLengthMeters[e];
                }
            }
            OceanCirculationReport = $"ocean circulation: {m} interior vertices, BiCGStab {iterations} iterations, residual {residual:E2}, " +
                $"Stommel r {r:E2} 1/s, momentum depth {OceanMomentumDepthMeters} m, max relative cell divergence {maxDiv:E2}";
        }

        private static int SolveBiCgStab(double[] diag, double[] off, int[] col, double[] b, double[] x, double tol, int maxIter, out double residual)
        {
            int m = diag.Length;
            void Mul(double[] p, double[] y)
            {
                for (int i = 0; i < m; i++)
                {
                    double s = diag[i] * p[i];
                    for (int k = 0; k < 3; k++) { int j = col[3 * i + k]; if (j >= 0) s += off[3 * i + k] * p[j]; }
                    y[i] = s;
                }
            }
            double Dot(double[] a, double[] c) { double s = 0; for (int i = 0; i < m; i++) s += a[i] * c[i]; return s; }
            var rr = new double[m]; var r0 = new double[m]; var p = new double[m]; var v = new double[m];
            var s_ = new double[m]; var t = new double[m]; var ph = new double[m]; var sh = new double[m];
            Mul(x, rr); for (int i = 0; i < m; i++) { rr[i] = b[i] - rr[i]; r0[i] = rr[i]; }
            double bnorm = Math.Sqrt(Dot(b, b)); if (bnorm == 0) bnorm = 1;
            double rho = 1, alpha = 1, omega = 1; residual = Math.Sqrt(Dot(rr, rr)) / bnorm;
            int it = 0;
            for (; it < maxIter && residual > tol; it++)
            {
                double rhoNew = Dot(r0, rr); double betaK = rhoNew / rho * (alpha / omega); rho = rhoNew;
                for (int i = 0; i < m; i++) p[i] = rr[i] + betaK * (p[i] - omega * v[i]);
                for (int i = 0; i < m; i++) ph[i] = p[i] / diag[i];
                Mul(ph, v); alpha = rho / Dot(r0, v);
                for (int i = 0; i < m; i++) s_[i] = rr[i] - alpha * v[i];
                for (int i = 0; i < m; i++) sh[i] = s_[i] / diag[i];
                Mul(sh, t); omega = Dot(t, s_) / Dot(t, t);
                for (int i = 0; i < m; i++) { x[i] += alpha * ph[i] + omega * sh[i]; rr[i] = s_[i] - omega * t[i]; }
                residual = Math.Sqrt(Dot(rr, rr)) / bnorm;
            }
            return it;
        }

        internal void OceanCurrentAt(int c, out double east, out double north)
        {
            east = north = 0; if (oceanEdgeVelocity == null) return;
            GeoBasis(Mesh.CellCenterX[c], Mesh.CellCenterY[c], Mesh.CellCenterZ[c], out double ex, out double ey, out double ez, out double nx, out double ny, out double nz);
            double mxx = 0, mxy = 0, myy = 0, bx = 0, by = 0;
            for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
            {
                int e = Mesh.CellEdgeIds[s]; int a = Mesh.EdgeCellA[e], b = Mesh.EdgeCellB[e];
                double abx = Mesh.CellCenterX[b] - Mesh.CellCenterX[a], aby = Mesh.CellCenterY[b] - Mesh.CellCenterY[a], abz = Mesh.CellCenterZ[b] - Mesh.CellCenterZ[a];
                double ne = abx * ex + aby * ey + abz * ez, nn = abx * nx + aby * ny + abz * nz, len = Math.Sqrt(ne * ne + nn * nn);
                if (len <= 0) continue; ne /= len; nn /= len;
                double u = oceanEdgeVelocity[e];
                mxx += ne * ne; mxy += ne * nn; myy += nn * nn; bx += ne * u; by += nn * u;
            }
            double det = mxx * myy - mxy * mxy; if (Math.Abs(det) < 1e-12) return;
            east = (myy * bx - mxy * by) / det; north = (mxx * by - mxy * bx) / det;
        }

        internal void AdvectOceanHeat(double seconds)
        {
            if (oceanEdgeVelocity == null || !SurfaceMosaicEnabled) return;
            int n = Mesh.CellCount, edges = Mesh.EdgeCount;

            advectHeatJ ??= new double[n]; oceanTemperature ??= new float[n];
            var capacity = new double[n]; var outflow = new double[n];
            double carry = SeawaterVolumetricHeat * OceanTransportDepthMeters;

            for (int c = 0; c < n; c++) capacity[c] = seaSkinC[c] * Mesh.CellAreaSquareMeters[c] * surfaceOcean[c];
            for (int e = 0; e < edges; e++)
            {
                double u = oceanEdgeVelocity[e]; if (u == 0) continue;
                double f = carry * Math.Abs(u) * Mesh.DualEdgeLengthMeters[e];
                outflow[u > 0 ? Mesh.EdgeCellA[e] : Mesh.EdgeCellB[e]] += f;
            }
            if (ekmanEdgeVolume != null)
                for (int e = 0; e < edges; e++)
                {
                    double v = ekmanEdgeVolume[e]; if (v == 0) continue;
                    outflow[v > 0 ? Mesh.EdgeCellA[e] : Mesh.EdgeCellB[e]] += SeawaterVolumetricHeat * Math.Abs(v);
                }
            double worst = 0; for (int c = 0; c < n; c++) if (capacity[c] > 0) worst = Math.Max(worst, outflow[c] / capacity[c]);
            int substeps = Math.Max(1, (int)Math.Ceiling(worst * seconds / 0.5));
            double dt = seconds / substeps, limit20 = Math.Sin(20 * Math.PI / 180), limit50 = Math.Sin(50 * Math.PI / 180);
            double n20 = 0, s20 = 0, n50 = 0, s50 = 0;
            for (int step = 0; step < substeps; step++)
            {
                for (int c = 0; c < n; c++)
                {
                    advectHeatJ[c] = 0;
                    double share = seaIceShare[c];
                    oceanTemperature[c] = (float)((1 - share) * Moisture.SurfaceSeaTemperature[c] + share * Moisture.SurfaceSeaDeepTemperature[c]);
                }
                for (int e = 0; e < edges; e++)
                {
                    double u = oceanEdgeVelocity[e]; if (u == 0) continue;
                    int a = Mesh.EdgeCellA[e], b = Mesh.EdgeCellB[e];
                    double volume = carry * u * Mesh.DualEdgeLengthMeters[e];
                    double heat = volume * (u > 0 ? oceanTemperature[a] : oceanTemperature[b]) * dt;
                    advectHeatJ[a] -= heat; advectHeatJ[b] += heat;
                    double ya = Mesh.CellCenterY[a], yb = Mesh.CellCenterY[b];

                    if (ya < limit20 && yb >= limit20) n20 += heat; else if (yb < limit20 && ya >= limit20) n20 -= heat;
                    if (ya < limit50 && yb >= limit50) n50 += heat; else if (yb < limit50 && ya >= limit50) n50 -= heat;
                    if (ya > -limit20 && yb <= -limit20) s20 += heat; else if (yb > -limit20 && ya <= -limit20) s20 -= heat;
                    if (ya > -limit50 && yb <= -limit50) s50 += heat; else if (yb > -limit50 && ya <= -limit50) s50 -= heat;
                }
                if (ekmanEdgeVolume != null)
                    for (int e = 0; e < edges; e++)
                    {
                        double v = ekmanEdgeVolume[e]; if (v == 0) continue;
                        int a = Mesh.EdgeCellA[e], b = Mesh.EdgeCellB[e];
                        double heat = SeawaterVolumetricHeat * v * ((v > 0 ? oceanTemperature[a] : oceanTemperature[b]) - EkmanReturnTemperatureK) * dt;
                        advectHeatJ[a] -= heat; advectHeatJ[b] += heat;
                        double ya = Mesh.CellCenterY[a], yb = Mesh.CellCenterY[b];
                        if (ya < limit20 && yb >= limit20) n20 += heat; else if (yb < limit20 && ya >= limit20) n20 -= heat;
                        if (ya > -limit20 && yb <= -limit20) s20 += heat; else if (yb > -limit20 && ya <= -limit20) s20 -= heat;
                    }
                for (int c = 0; c < n; c++)
                {
                    if (advectHeatJ[c] == 0 || capacity[c] <= 0) continue;
                    double rise = advectHeatJ[c] / capacity[c];
                    Moisture.SurfaceSeaTemperature[c] += rise; Moisture.SurfaceSeaDeepTemperature[c] += rise;
                    MixSurfaceTemperature(c);
                }
            }
            LastAdvectiveTransport20NW = n20 / seconds; LastAdvectiveTransport20SW = s20 / seconds;
            LastAdvectiveTransport50NW = n50 / seconds; LastAdvectiveTransport50SW = s50 / seconds;
        }
    }
}
