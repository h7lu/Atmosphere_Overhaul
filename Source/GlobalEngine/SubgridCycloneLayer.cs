namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed class SubgridCyclone
    {
        public int Id;
        public double X, Y, Z;
        public double MotionEast, MotionNorth;
        public double ModelX, ModelY, ModelZ;
        public bool ModelFound;
        public double Vmax;
        public double Potential, Sst, Shear, MidHumidity, Ocean, SteerEast, SteerNorth, LockKm;
        public int AgeHours;
        public bool Removed;
        public string Origin = "spawn";
        public double HourNudgeJ, HourLatentJ, HourRainKg, HourWakeK;
        public double LastHourNudgeJ, LastHourLatentJ, LastHourRainKg, LastHourWakeK;
        public double TotalNudgeJ, TotalLatentJ, TotalRainKg;

        public double RainSupplement = 1;

        public double BalanceFactor = 1, ModelDeficitPa;

        public double TargetDeficitPa, HourSinkKg, LastHourSinkKg;

        internal double CacheHour = double.NaN, CacheVmax, CacheX, CacheY, CacheZ, CacheModelX, CacheModelY, CacheModelZ;
        internal double[] PsiTable, ChiTable;
        internal int[] NearEdges, NearCells;
        internal readonly System.Collections.Generic.List<(int edge, double value)> PatternList = new System.Collections.Generic.List<(int edge, double value)>(),
            RadialList = new System.Collections.Generic.List<(int edge, double value)>();
        public double HourTargetKg, HourCoreDepositKg, LastModelCoreRainKg, LastTargetKg;

        public double InflowMps => 0.08 * Vmax * Weight;

        public const double OnsetHours = 36;
        public double Onset { get { double t = Math.Max(0, Math.Min(1, AgeHours / OnsetHours)); return t * t * (3 - 2 * t); } }
        public double Weight => Math.Max(0, Math.Min(1, (Vmax - 15) / (33 - 15))) * Onset;
        public double Hemisphere => Y >= 0 ? 1 : -1;
        public double LatitudeDegrees => Math.Asin(Math.Max(-1, Math.Min(1, Y))) * 180 / Math.PI;

        public double RadiusMaxKm => Math.Min(80, 30 + 0.8 * Math.Abs(LatitudeDegrees));

        public double OuterScale = 1;

        public double OuterExponent = 0.5;

        public double RotationFraction = 1;

        public double GridCoreKm = SubgridCycloneLayer.GridRadiusKm;

        public double InducedEast, InducedNorth;
        public double RotationOuterKm => RotationFraction >= 1 ? OuterKm : Math.Max(400, RotationFraction * OuterKm);

        public double OuterKm => Math.Min(Math.Min(4400, OuterScale * Math.Min(1100, 550 + 12 * Math.Max(0, Math.Abs(LatitudeDegrees) - 15))),
            Math.Max(800, 2 * Math.Abs(LatitudeDegrees) * 111.2));
    }

    internal sealed class SubgridCycloneLayer
    {
        public const double GridRadiusKm = 160;
        public const double NudgeHours = 3;

        public double NudgeTimeHours = NudgeHours;
        public const double GrowHours = 60;

        public static readonly double[] LayerWeight = { -0.25, 0.15, 0.5, 0.75, 0.9, 1.0, 1.0, 0.85 };

        public bool BroadCirculation = true;

        public bool ConvectiveBoost = true;

        public double MinimumCoreBoost = 1 / 0.6553 - 1;
        private int[] boostCells = new int[0];

        public bool ExplicitBetaDrift = true;

        public double BetaDriftPolewardShare = 0.4;

        public double TranslationScale = 1;
        private double OuterScale => BroadCirculation ? 5 : 1;

        public double OuterWindExponent = 0.5;

        public double RotationFraction = 0.5;

        public int SteeringTopLayer = 6;

        public double GridCoreKm = GridRadiusKm;

        public bool VortexRemovalSteering = true;
        public double RemovalRadiusKm = 1500;
        public bool LowSteering = true;

        public readonly double[] RadialWeight = new double[8];
        private readonly double chiSign;
        private readonly double[] cellChi;
        private readonly int[] cellStamp;
        private int chiStamp;

        public readonly List<SubgridCyclone> Storms = new List<SubgridCyclone>();
        public readonly List<SubgridCyclone> Finished = new List<SubgridCyclone>();
        public bool Genesis;

        public double GenesisPerDay = 0.4;
        public int MaxStorms = 4;

        public bool DetectionGenesis;
        public double DetectionVorticity = 3e-5, DetectionSeparationKm = 1200;
        public int DetectionPersistHours = 12;

        public int LastDetectionHits, LastDetectionTracked, LastDetectionReady, DetectionBirths;
        private struct Disturbance { public double X, Y, Z, Vorticity; public int Hours; public long LastHour; }
        private readonly List<Disturbance> disturbances = new List<Disturbance>();
        private readonly List<(int cell, double vort)> detectionHits = new List<(int cell, double vort)>();
        private static readonly Comparison<(int cell, double vort)> StrongestFirst = (a, b) => b.vort.CompareTo(a.vort) != 0 ? b.vort.CompareTo(a.vort) : a.cell.CompareTo(b.cell);
        private SubgridCyclone detectionProbe;

        public bool SecondaryCirculation = true;

        private double owedMassPaM2;
        public int Births;
        public string LastGenesisNote = "";
        private int nextId = 1;
        private readonly GlobalAtmosphereV2DryCore core;
        private readonly MeshDualV2 dual;
        private readonly IcosahedralAtmosphereMeshV2 mesh;
        private readonly double radius;
        private double hourStartSeconds;
        private readonly double psiSign, cyclonicVorticitySign;
        private readonly double[] vertexPsi;
        private readonly int[] vertexStamp;
        private int stamp;
        public string SelfCheck { get; }

        public SubgridCycloneLayer(GlobalAtmosphereV2DryCore core)
        {
            this.core = core; mesh = core.Mesh; dual = MeshDualV2.For(mesh); radius = mesh.RadiusMeters;
            vertexPsi = new double[dual.VertexCount]; vertexStamp = new int[dual.VertexCount];
            hourStartSeconds = core.State.ElapsedSeconds;

            int agree = 0;
            for (int e = 0; e < mesh.EdgeCount; e++)
            {
                int a = mesh.EdgeCellA[e], b = mesh.EdgeCellB[e];
                double d = mesh.EdgeNormalX[e] * (mesh.CellCenterX[b] - mesh.CellCenterX[a]) + mesh.EdgeNormalY[e] * (mesh.CellCenterY[b] - mesh.CellCenterY[a])
                    + mesh.EdgeNormalZ[e] * (mesh.CellCenterZ[b] - mesh.CellCenterZ[a]);
                if (d > 0) agree++;
            }
            if (agree != mesh.EdgeCount) throw new InvalidOperationException("Edge normals do not point from cell A to cell B.");

            var test = new SubgridCyclone { Vmax = 40 }; SetCentre(test, 15 * Math.PI / 180, 0);
            psiSign = 1;
            var pattern = Pattern(test, test.X, test.Y, test.Z);
            double dot = 0, a2 = 0, b2 = 0;
            foreach (var (edge, p) in pattern)
            {
                double direct = DirectSample(test, edge);
                dot += p * direct; a2 += p * p; b2 += direct * direct;
            }
            double correlation = dot / Math.Sqrt(a2 * b2);
            psiSign = Math.Sign(correlation);
            pattern = Pattern(test, test.X, test.Y, test.Z);
            var u = new Dictionary<int, double>(); foreach (var (edge, p) in pattern) u[edge] = p;
            int centreVertex = NearestVertex(test.X, test.Y, test.Z);
            double circulation = 0;
            for (int k = 0; k < 3; k++)
            {
                int edge = dual.VertexEdges[3 * centreVertex + k];
                circulation += dual.VertexEdgeSigns[3 * centreVertex + k] * (u.TryGetValue(edge, out double value) ? value : 0) * mesh.PrimalEdgeDistanceMeters[edge];
            }
            cyclonicVorticitySign = Math.Sign(circulation);
            double maxDivergence = 0, maxPattern = 0;
            foreach (var (_, p) in pattern) maxPattern = Math.Max(maxPattern, Math.Abs(p));
            var divergence = new Dictionary<int, double>();
            foreach (var (edge, p) in pattern)
            {
                double flux = p * mesh.DualEdgeLengthMeters[edge];
                divergence[mesh.EdgeCellA[edge]] = (divergence.TryGetValue(mesh.EdgeCellA[edge], out double da) ? da : 0) + flux;
                divergence[mesh.EdgeCellB[edge]] = (divergence.TryGetValue(mesh.EdgeCellB[edge], out double db) ? db : 0) - flux;
            }
            foreach (var pair in divergence) maxDivergence = Math.Max(maxDivergence, Math.Abs(pair.Value) / mesh.CellAreaSquareMeters[pair.Key]);

            var dB = core.VerticalCoordinate.LayerDeltaB;
            RadialWeight[7] = -1; RadialWeight[6] = -0.8; RadialWeight[5] = -0.35;
            double inflowMass = 0; for (int l = 5; l < 8; l++) inflowMass += dB[l] * -RadialWeight[l];
            SetOutflowShares(0.35, 0.65, 0);
            cellChi = new double[mesh.CellCount]; cellStamp = new int[mesh.CellCount];
            chiSign = 1;
            var radial = DivergentPattern(test, test.X, test.Y, test.Z);
            double rdot = 0, ra2 = 0, rb2 = 0;
            foreach (var (edge, p) in radial)
            {
                double direct = DirectRadialSample(test, edge);
                rdot += p * direct; ra2 += p * p; rb2 += direct * direct;
            }
            double radialCorrelation = rdot / Math.Sqrt(ra2 * rb2);

            chiSign = double.IsNaN(radialCorrelation) || radialCorrelation == 0 ? 1 : Math.Sign(radialCorrelation);
            radial = DivergentPattern(test, test.X, test.Y, test.Z);
            var ur = new Dictionary<int, double>(); foreach (var (edge, p) in radial) ur[edge] = p;
            double maxCurl = 0;
            for (int v = 0; v < dual.VertexCount; v++)
            {
                double circ = 0; bool any = false;
                for (int k = 0; k < 3; k++)
                {
                    int edge = dual.VertexEdges[3 * v + k];
                    if (ur.TryGetValue(edge, out double value)) { circ += dual.VertexEdgeSigns[3 * v + k] * value * mesh.PrimalEdgeDistanceMeters[edge]; any = true; }
                }
                if (any) maxCurl = Math.Max(maxCurl, Math.Abs(circ) / dual.VertexArea[v]);
            }
            double column = 0; for (int l = 0; l < 8; l++) column += dB[l] * RadialWeight[l];
            SelfCheck = $"pattern-vs-geographic correlation {Math.Abs(correlation):F4} (psi sign {psiSign:+0;-0}); northern cyclone vertex circulation sign {cyclonicVorticitySign:+0;-0}; "
                + $"max pattern wind {maxPattern:F1} m/s; max cell divergence {maxDivergence:E2} 1/s; "
                + $"radial pattern correlation {Math.Abs(radialCorrelation):F4} (chi sign {chiSign:+0;-0}), max vertex curl {maxCurl:E2} 1/s, "
                + $"radial weights top..bottom [{string.Join(", ", Array.ConvertAll(RadialWeight, w => w.ToString("F2")))}], column mass balance {column:E1}";
        }

        public void SetOutflowShares(double top, double second, double third)
        {
            var dB = core.VerticalCoordinate.LayerDeltaB; double inflowMass = 0;
            for (int l = 5; l < 8; l++) inflowMass += dB[l] * -RadialWeight[l];
            RadialWeight[0] = top * inflowMass / dB[0]; RadialWeight[1] = second * inflowMass / dB[1]; RadialWeight[2] = third * inflowMass / dB[2];
        }

        private List<(int edge, double value)> DivergentPattern(SubgridCyclone s, double x, double y, double z)
        {
            chiStamp++;
            EnsureCache(s);
            double outer = s.OuterKm;
            int table = 256; var chiTable = s.ChiTable;
            double Chi(double km)
            {
                double f = Math.Min(table, km / outer * table); int i0 = Math.Min(table - 1, (int)f);
                return chiTable[i0] + (f - i0) * (chiTable[i0 + 1] - chiTable[i0]);
            }
            double cosLimit = Math.Cos((outer * 1000 + 300000) / radius);
            var list = s.RadialList; list.Clear();
            foreach (int e in s.NearEdges)
            {
                int a = mesh.EdgeCellA[e], b = mesh.EdgeCellB[e];
                double ca = mesh.CellCenterX[a] * x + mesh.CellCenterY[a] * y + mesh.CellCenterZ[a] * z;
                double cb = mesh.CellCenterX[b] * x + mesh.CellCenterY[b] * y + mesh.CellCenterZ[b] * z;
                if (ca < cosLimit && cb < cosLimit) continue;
                double xa = CellChi(a, ca, Chi), xb = CellChi(b, cb, Chi);
                if (xa == xb) continue;
                list.Add((e, chiSign * (xb - xa) / mesh.PrimalEdgeDistanceMeters[e]));
            }
            return list;
        }

        private void EnsureCache(SubgridCyclone s)
        {
            if (s.CacheHour == hourStartSeconds && s.CacheVmax == s.Vmax && s.CacheX == s.X && s.CacheY == s.Y && s.CacheZ == s.Z
                && s.CacheModelX == s.ModelX && s.CacheModelY == s.ModelY && s.CacheModelZ == s.ModelZ && s.NearEdges != null) return;
            s.CacheHour = hourStartSeconds; s.CacheVmax = s.Vmax; s.CacheX = s.X; s.CacheY = s.Y; s.CacheZ = s.Z;
            s.CacheModelX = s.ModelX; s.CacheModelY = s.ModelY; s.CacheModelZ = s.ModelZ;

            double taperKm = 0; int table = 256;
            s.PsiTable ??= new double[table + 1];
            for (int i = 0; i <= table; i++) s.PsiTable[i] = ProfilePsi(s, s.OuterKm * i / table, taperKm);

            s.ChiTable ??= new double[table + 1];
            {
                double outer = s.OuterKm; bool broad = s.OuterScale > 1;
                double RadialProfile(double km)
                {
                    if (km >= outer) return 0;
                    double core = s.GridCoreKm;
                    double v = broad ? (km <= core ? km / core : Math.Sqrt(core / km)) : km / core * Math.Exp(1 - km / core);
                    if (km > 0.5 * outer) { double t = (km - 0.5 * outer) / (0.5 * outer); v *= Math.Cos(0.5 * Math.PI * t) * Math.Cos(0.5 * Math.PI * t); }
                    return v;
                }
                double h = outer / table, sum = 0; s.ChiTable[0] = 0;
                for (int i = 0; i < table; i++) { sum += RadialProfile((i + 0.5) * h) * h * 1000; s.ChiTable[i + 1] = sum; }
            }

            double motionKm = Math.Sqrt(s.MotionEast * s.MotionEast + s.MotionNorth * s.MotionNorth) * 3.6 + 150;
            double gapKm = s.ModelFound ? Distance(s.X, s.Y, s.Z, s.ModelX, s.ModelY, s.ModelZ) / 1000 : 0;
            double edgeKm = s.OuterKm + 300 + motionKm, cellKm = Math.Max(700 + gapKm, Math.Max(250, s.OuterKm + 300)) + motionKm;
            double cosEdge = Math.Cos(Math.Min(Math.PI, edgeKm * 1000 / radius)), cosCell = Math.Cos(Math.Min(Math.PI, cellKm * 1000 / radius));
            var edges = new List<int>(); var cells = new List<int>();
            for (int e = 0; e < mesh.EdgeCount; e++)
            {
                int l = dual.EdgeVertexLeft[e], r = dual.EdgeVertexRight[e], a = mesh.EdgeCellA[e], b = mesh.EdgeCellB[e];
                if (dual.VertexX[l] * s.X + dual.VertexY[l] * s.Y + dual.VertexZ[l] * s.Z >= cosEdge
                    || dual.VertexX[r] * s.X + dual.VertexY[r] * s.Y + dual.VertexZ[r] * s.Z >= cosEdge
                    || mesh.CellCenterX[a] * s.X + mesh.CellCenterY[a] * s.Y + mesh.CellCenterZ[a] * s.Z >= cosEdge
                    || mesh.CellCenterX[b] * s.X + mesh.CellCenterY[b] * s.Y + mesh.CellCenterZ[b] * s.Z >= cosEdge) edges.Add(e);
            }
            for (int c = 0; c < mesh.CellCount; c++)
                if (mesh.CellCenterX[c] * s.X + mesh.CellCenterY[c] * s.Y + mesh.CellCenterZ[c] * s.Z >= cosCell) cells.Add(c);
            s.NearEdges = edges.ToArray(); s.NearCells = cells.ToArray();
        }

        private double CellChi(int c, double cosine, Func<double, double> chi)
        {
            if (cellStamp[c] == chiStamp) return cellChi[c];
            cellStamp[c] = chiStamp;
            return cellChi[c] = chi(Math.Acos(Math.Max(-1, Math.Min(1, cosine))) * radius / 1000);
        }

        private double DirectRadialSample(SubgridCyclone s, int e)
        {
            int a = mesh.EdgeCellA[e], b = mesh.EdgeCellB[e];
            double mx = mesh.CellCenterX[a] + mesh.CellCenterX[b], my = mesh.CellCenterY[a] + mesh.CellCenterY[b], mz = mesh.CellCenterZ[a] + mesh.CellCenterZ[b];
            double norm = Math.Sqrt(mx * mx + my * my + mz * mz); mx /= norm; my /= norm; mz /= norm;
            double km = Distance(s.X, s.Y, s.Z, mx, my, mz) / 1000;
            if (km < 1 || km >= s.OuterKm) return 0;
            double dot = mx * s.X + my * s.Y + mz * s.Z;
            double rx = mx * dot - s.X, ry = my * dot - s.Y, rz = mz * dot - s.Z;
            double rn = Math.Sqrt(rx * rx + ry * ry + rz * rz); rx /= rn; ry /= rn; rz /= rn;
            double v = km / GridRadiusKm * Math.Exp(1 - km / GridRadiusKm);
            return v * (rx * mesh.EdgeNormalX[e] + ry * mesh.EdgeNormalY[e] + rz * mesh.EdgeNormalZ[e]);
        }

        public SubgridCyclone Spawn(double latitudeRadians, double longitudeRadians, double vmax, string origin)
        {

            var storm = new SubgridCyclone { Id = nextId++, Vmax = vmax, Origin = origin, BalanceFactor = 1, OuterScale = OuterScale, OuterExponent = OuterWindExponent, RotationFraction = RotationFraction, GridCoreKm = GridCoreKm };
            SetCentre(storm, latitudeRadians, longitudeRadians);
            Storms.Add(storm);
            return storm;
        }

        private static void SetCentre(SubgridCyclone s, double lat, double lon)
        { s.X = Math.Cos(lat) * Math.Cos(lon); s.Y = Math.Sin(lat); s.Z = Math.Cos(lat) * Math.Sin(lon); }

        internal double Apply(double seconds)
        {
            double work = 0;
            double sinceHour = Math.Max(0, core.State.ElapsedSeconds - hourStartSeconds);
            foreach (var storm in Storms)
            {
                Position(storm, sinceHour, out double x, out double y, out double z);
                double w = storm.Weight;
                if (w > 0)
                {
                    double nudge = Nudge(storm, x, y, z, seconds, w);
                    storm.HourNudgeJ += nudge; work += nudge;
                }
                Wake(storm, x, y, z, seconds, w);
            }
            if (ConvectiveBoost) SetLatentBoost(sinceHour);
            return work;
        }

        private void Position(SubgridCyclone s, double seconds, out double x, out double y, out double z)
        {
            Move(s.X, s.Y, s.Z, s.MotionEast, s.MotionNorth, seconds, out x, out y, out z);
        }

        private void Move(double x0, double y0, double z0, double east, double north, double seconds, out double x, out double y, out double z)
        {
            double speed = Math.Sqrt(east * east + north * north);
            if (speed * seconds < 1) { x = x0; y = y0; z = z0; return; }
            Basis(x0, y0, z0, out double ex, out double ey, out double ez, out double nx, out double ny, out double nz);
            double dx = (east * ex + north * nx) / speed, dy = (east * ey + north * ny) / speed, dz = (east * ez + north * nz) / speed;
            double angle = speed * seconds / radius;
            x = Math.Cos(angle) * x0 + Math.Sin(angle) * dx; y = Math.Cos(angle) * y0 + Math.Sin(angle) * dy; z = Math.Cos(angle) * z0 + Math.Sin(angle) * dz;
            double norm = Math.Sqrt(x * x + y * y + z * z); x /= norm; y /= norm; z /= norm;
        }

        private static void Basis(double x, double y, double z, out double ex, out double ey, out double ez, out double nx, out double ny, out double nz)
        {
            double lat = Math.Asin(Math.Max(-1, Math.Min(1, y))), lon = Math.Atan2(z, x);
            ex = -Math.Sin(lon); ey = 0; ez = Math.Cos(lon);
            nx = -Math.Sin(lat) * Math.Cos(lon); ny = Math.Cos(lat); nz = -Math.Sin(lat) * Math.Sin(lon);
        }

        private double Distance(double x0, double y0, double z0, double x1, double y1, double z1)
            => Math.Acos(Math.Max(-1, Math.Min(1, x0 * x1 + y0 * y1 + z0 * z1))) * radius;

        internal static double ProfileWind(SubgridCyclone s, double km) => Profile(s.Vmax, s.RadiusMaxKm, s.RotationOuterKm, s.GridCoreKm, km, s.OuterExponent);

        internal static double Profile(double vmax, double radiusMaxKm, double outerKm, double coreKm, double km, double exponent = 0.5)
        {
            double vc = vmax * Math.Pow(radiusMaxKm / coreKm, exponent);
            double v = km <= coreKm ? vc * km / coreKm : vc * Math.Pow(coreKm / km, exponent);
            if (km >= outerKm) return 0;
            if (km > 0.5 * outerKm) { double t = (km - 0.5 * outerKm) / (0.5 * outerKm); v *= Math.Cos(0.5 * Math.PI * t) * Math.Cos(0.5 * Math.PI * t); }
            return v;
        }

        internal void SyncClock() => hourStartSeconds = core.State.ElapsedSeconds;

        internal void Write(System.IO.BinaryWriter w)
        {
            w.Write(6); w.Write(nextId); w.Write(Genesis); w.Write(Births); w.Write(owedMassPaM2); w.Write(Storms.Count);
            foreach (var s in Storms)
            {
                w.Write(s.Id); w.Write(s.X); w.Write(s.Y); w.Write(s.Z); w.Write(s.MotionEast); w.Write(s.MotionNorth); w.Write(s.Vmax);
                w.Write(s.Potential); w.Write(s.Sst); w.Write(s.Shear); w.Write(s.MidHumidity); w.Write(s.Ocean); w.Write(s.SteerEast); w.Write(s.SteerNorth);
                w.Write(s.AgeHours); w.Write(s.Origin ?? ""); w.Write(s.TotalNudgeJ); w.Write(s.TotalLatentJ); w.Write(s.TotalRainKg);
                w.Write(s.RainSupplement); w.Write(s.HourTargetKg); w.Write(s.HourCoreDepositKg);
                w.Write(s.BalanceFactor); w.Write(s.ModelDeficitPa); w.Write(s.TargetDeficitPa);

                w.Write(s.ModelFound); w.Write(s.ModelX); w.Write(s.ModelY); w.Write(s.ModelZ);
            }

            w.Write(DetectionBirths); w.Write(disturbances.Count);
            foreach (var d in disturbances) { w.Write(d.X); w.Write(d.Y); w.Write(d.Z); w.Write(d.Vorticity); w.Write(d.Hours); w.Write(d.LastHour); }
        }

        internal void Read(System.IO.BinaryReader r)
        {
            int version = r.ReadInt32();
            if (version < 1 || version > 6) throw new System.IO.InvalidDataException("Unknown cyclone layer version.");
            nextId = r.ReadInt32(); Genesis = r.ReadBoolean(); Births = r.ReadInt32();
            owedMassPaM2 = version >= 4 ? r.ReadDouble() : 0;
            int count = r.ReadInt32();
            if (count < 0 || count > 64 || nextId < 1) throw new System.IO.InvalidDataException("Invalid cyclone layer.");
            Storms.Clear(); Finished.Clear();
            for (int i = 0; i < count; i++)
            {
                var s = new SubgridCyclone
                {
                    Id = r.ReadInt32(), X = r.ReadDouble(), Y = r.ReadDouble(), Z = r.ReadDouble(), MotionEast = r.ReadDouble(), MotionNorth = r.ReadDouble(),
                    Vmax = r.ReadDouble(), Potential = r.ReadDouble(), Sst = r.ReadDouble(), Shear = r.ReadDouble(), MidHumidity = r.ReadDouble(),
                    Ocean = r.ReadDouble(), SteerEast = r.ReadDouble(), SteerNorth = r.ReadDouble(), AgeHours = r.ReadInt32(), Origin = r.ReadString(),
                    TotalNudgeJ = r.ReadDouble(), TotalLatentJ = r.ReadDouble(), TotalRainKg = r.ReadDouble()
                };
                if (version >= 2) { s.RainSupplement = r.ReadDouble(); s.HourTargetKg = r.ReadDouble(); s.HourCoreDepositKg = r.ReadDouble(); }
                if (version >= 3) { s.BalanceFactor = r.ReadDouble(); s.ModelDeficitPa = r.ReadDouble(); }
                if (version >= 4) s.TargetDeficitPa = r.ReadDouble();
                if (version >= 5) { s.ModelFound = r.ReadBoolean(); s.ModelX = r.ReadDouble(); s.ModelY = r.ReadDouble(); s.ModelZ = r.ReadDouble(); }
                double norm = Math.Sqrt(s.X * s.X + s.Y * s.Y + s.Z * s.Z);
                if (!(norm > 0.99 && norm < 1.01) || !(s.Vmax >= 0 && s.Vmax < 120) || double.IsNaN(s.MotionEast + s.MotionNorth))
                    throw new System.IO.InvalidDataException("Invalid cyclone in checkpoint.");
                s.OuterScale = OuterScale; s.OuterExponent = OuterWindExponent; s.RotationFraction = RotationFraction; s.GridCoreKm = GridCoreKm;
                Storms.Add(s);
            }
            disturbances.Clear(); DetectionBirths = 0;
            if (version >= 6)
            {
                DetectionBirths = r.ReadInt32(); int tracked = r.ReadInt32();
                if (tracked < 0 || tracked > 4096) throw new System.IO.InvalidDataException("Invalid cyclone detection state.");
                for (int i = 0; i < tracked; i++)
                    disturbances.Add(new Disturbance { X = r.ReadDouble(), Y = r.ReadDouble(), Z = r.ReadDouble(), Vorticity = r.ReadDouble(), Hours = r.ReadInt32(), LastHour = r.ReadInt64() });
            }
            SyncClock();
        }

        private static double ProfilePsi(SubgridCyclone s, double km, double taperKm)
        {
            double r = Math.Min(km, s.OuterKm); const int steps = 64;
            double h = r / steps, sum = 0;
            for (int i = 0; i < steps; i++) { double rr = (i + 0.5) * h; sum += ProfileWind(s, rr) * Taper(rr, taperKm); }
            return sum * h * 1000;
        }

        private static double Taper(double km, double radiusKm)
        {
            if (radiusKm <= 0 || km <= 0.5 * radiusKm) return 1;
            if (km >= radiusKm) return 0;
            double t = (km - 0.5 * radiusKm) / (0.5 * radiusKm), c = Math.Cos(0.5 * Math.PI * t);
            return c * c;
        }

        private List<(int edge, double value)> Pattern(SubgridCyclone s, double x, double y, double z)
        {
            stamp++;
            double outer = s.OuterKm * 1000, cosLimit = Math.Cos((outer + 300000) / radius);

            EnsureCache(s);
            int table = 256; var psiTable = s.PsiTable;
            double Psi(double km)
            {
                double f = Math.Min(table, km / s.OuterKm * table); int i0 = Math.Min(table - 1, (int)f);
                return psiTable[i0] + (f - i0) * (psiTable[i0 + 1] - psiTable[i0]);
            }
            double sign = psiSign * (y >= 0 ? 1 : -1);
            var list = s.PatternList; list.Clear();
            foreach (int e in s.NearEdges)
            {
                int left = dual.EdgeVertexLeft[e], right = dual.EdgeVertexRight[e];
                double cl = dual.VertexX[left] * x + dual.VertexY[left] * y + dual.VertexZ[left] * z;
                double cr = dual.VertexX[right] * x + dual.VertexY[right] * y + dual.VertexZ[right] * z;
                if (cl < cosLimit && cr < cosLimit) continue;
                double pl = VertexPsi(left, cl, Psi), pr = VertexPsi(right, cr, Psi);
                if (pl == pr) continue;
                list.Add((e, sign * (pl - pr) / mesh.DualEdgeLengthMeters[e]));
            }
            return list;
        }

        private double VertexPsi(int v, double cosine, Func<double, double> psi)
        {
            if (vertexStamp[v] == stamp) return vertexPsi[v];
            vertexStamp[v] = stamp;
            return vertexPsi[v] = psi(Math.Acos(Math.Max(-1, Math.Min(1, cosine))) * radius / 1000);
        }

        private double DirectSample(SubgridCyclone s, int e)
        {
            int a = mesh.EdgeCellA[e], b = mesh.EdgeCellB[e];
            double mx = mesh.CellCenterX[a] + mesh.CellCenterX[b], my = mesh.CellCenterY[a] + mesh.CellCenterY[b], mz = mesh.CellCenterZ[a] + mesh.CellCenterZ[b];
            double norm = Math.Sqrt(mx * mx + my * my + mz * mz); mx /= norm; my /= norm; mz /= norm;
            double km = Distance(s.X, s.Y, s.Z, mx, my, mz) / 1000;
            if (km < 1) return 0;

            double dot = mx * s.X + my * s.Y + mz * s.Z;
            double rx = mx * dot - s.X, ry = my * dot - s.Y, rz = mz * dot - s.Z;
            double rn = Math.Sqrt(rx * rx + ry * ry + rz * rz); rx /= rn; ry /= rn; rz /= rn;
            Basis(mx, my, mz, out double ex, out double ey, out double ez, out double nx, out double ny, out double nz);
            double ra = rx * ex + ry * ey + rz * ez, rb = rx * nx + ry * ny + rz * nz;
            double h = s.Y >= 0 ? 1 : -1;

            double tx = h * (-rb * ex + ra * nx), ty = h * (-rb * ey + ra * ny), tz = h * (-rb * ez + ra * nz);
            double v = ProfileWind(s, km);
            return v * (tx * mesh.EdgeNormalX[e] + ty * mesh.EdgeNormalY[e] + tz * mesh.EdgeNormalZ[e]);
        }

        private int NearestVertex(double x, double y, double z)
        {
            int best = 0; double bestDot = -2;
            for (int v = 0; v < dual.VertexCount; v++)
            {
                double d = dual.VertexX[v] * x + dual.VertexY[v] * y + dual.VertexZ[v] * z;
                if (d > bestDot) { bestDot = d; best = v; }
            }
            return best;
        }

        private double Nudge(SubgridCyclone s, double x, double y, double z, double seconds, double weight)
        {
            double alpha = weight * (1 - Math.Exp(-seconds / (NudgeTimeHours * 3600)));
            double work = 0;

            var pattern = Pattern(s, x, y, z);
            double balance = 1;
            for (int l = 0; l < 8; l++) work += RelaxLayer(pattern, l, LayerWeight[l] * balance, alpha);

            double inflow = SecondaryCirculation ? s.InflowMps : 0;
            if (inflow > 0)
            {
                var radial = DivergentPattern(s, x, y, z);
                for (int l = 0; l < 8; l++) if (RadialWeight[l] != 0) work += RelaxLayer(radial, l, inflow * RadialWeight[l], alpha);
            }
            return work;
        }

        public bool BoostAtModelCentre = true;
        private void SetLatentBoost(double sinceHour)
        {
            var moist = core.Moisture;
            if (moist.LatentBoost == null) moist.LatentBoost = new float[mesh.CellCount];
            foreach (int c in boostCells) moist.LatentBoost[c] = 0;
            var touched = boostTouched; touched.Clear();
            double full = Math.Max(MinimumCoreBoost, 1 / Math.Max(0.05, moist.LatentHeatingFraction) - 1), cosLimit = Math.Cos(700000 / radius);
            foreach (var s in Storms)
            {
                double w = s.Weight; if (w <= 0) continue;

                double x, y, z;
                if (s.ModelFound && BoostAtModelCentre) Move(s.ModelX, s.ModelY, s.ModelZ, s.MotionEast, s.MotionNorth, sinceHour, out x, out y, out z);
                else Position(s, sinceHour, out x, out y, out z);
                EnsureCache(s);
                foreach (int c in s.NearCells)
                {
                    double d = mesh.CellCenterX[c] * x + mesh.CellCenterY[c] * y + mesh.CellCenterZ[c] * z;
                    if (d < cosLimit) continue;
                    double km = Math.Acos(Math.Min(1, d)) * radius / 1000;
                    float value = (float)(full * w * Math.Exp(-(km * km) / (300.0 * 300.0)));
                    if (value > moist.LatentBoost[c]) { if (moist.LatentBoost[c] == 0) touched.Add(c); moist.LatentBoost[c] = value; }
                }
            }
            if (boostCells.Length != touched.Count) boostCells = new int[touched.Count];
            touched.CopyTo(boostCells);
        }
        private readonly List<int> boostTouched = new List<int>();

        private double RelaxLayer(List<(int edge, double value)> pattern, int l, double target, double alpha)
        {
            if (pattern.Count == 0) return 0;
            var state = core.State; int edgeCount = mesh.EdgeCount;
            double numerator = 0, denominator = 0;
            foreach (var (e, p) in pattern)
            {
                double m = core.EdgeMassForCyclones(l, e);
                numerator += m * state.EdgeNormalWindMetersPerSecond[l * edgeCount + e] * p; denominator += m * p * p;
            }
            if (denominator <= 0) return 0;
            double delta = alpha * (target - numerator / denominator), work = 0;
            foreach (var (e, p) in pattern)
            {
                int i = l * edgeCount + e;
                double before = state.EdgeNormalWindMetersPerSecond[i];
                float after = (float)(before + delta * p);
                work += 0.5 * core.EdgeMassForCyclones(l, e) * ((double)after * after - before * before);
                state.EdgeNormalWindMetersPerSecond[i] = after;
            }
            return work;
        }

        private void Wake(SubgridCyclone s, double x, double y, double z, double seconds, double weight)
        {
            if (weight <= 0) return;
            var moist = core.Moisture; double cosLimit = Math.Cos(250000 / radius);
            double rate = weight * (s.Vmax / 50) * (s.Vmax / 50) * 2.0 / 86400;
            double centre = 0;
            EnsureCache(s);
            foreach (int c in s.NearCells)
            {
                double d = mesh.CellCenterX[c] * x + mesh.CellCenterY[c] * y + mesh.CellCenterZ[c] * z;
                if (d < cosLimit) continue;
                double km = Math.Acos(Math.Min(1, d)) * radius / 1000;
                double ocean = core.SurfaceOceanFraction(c) * (1 - core.SeaIceCover(c));
                double cooling = rate * ocean * Math.Exp(-(km * km) / (120.0 * 120.0)) * seconds;
                moist.SurfaceSeaTemperature[c] -= cooling; core.MixSurfaceTemperature(c);
                centre = Math.Max(centre, cooling);
            }
            s.HourWakeK += centre;
        }

        internal void UpdateHour(AutodriveView view)
        {
            Finished.Clear();
            foreach (var s in Storms) { s.OuterScale = OuterScale; s.OuterExponent = OuterWindExponent; s.RotationFraction = RotationFraction; s.GridCoreKm = GridCoreKm; }
            double sinceHour = Math.Max(0, core.State.ElapsedSeconds - hourStartSeconds);
            foreach (var s in Storms)
            {
                Position(s, sinceHour, out double x, out double y, out double z);
                s.X = x; s.Y = y; s.Z = z;
                s.TotalNudgeJ += s.HourNudgeJ; s.TotalLatentJ += s.HourLatentJ; s.TotalRainKg += s.HourRainKg;
                Environment(view, s);
                double vpot = s.Potential;
                if (s.Vmax < vpot) s.Vmax += (vpot - s.Vmax) * (1 - Math.Exp(-1.0 / GrowHours));
                else
                {
                    double decayHours = 24 * s.Ocean + 10 * (1 - s.Ocean);
                    s.Vmax = vpot + (s.Vmax - vpot) * Math.Exp(-1.0 / decayHours);
                }

                double coreRain = 0, cosCore = Math.Cos(300000 / radius);
                for (int c = 0; c < mesh.CellCount; c++)
                {
                    double d = mesh.CellCenterX[c] * s.X + mesh.CellCenterY[c] * s.Y + mesh.CellCenterZ[c] * s.Z;
                    if (d >= cosCore) coreRain += view.RainMmPerHour[c] * mesh.CellAreaSquareMeters[c];
                }
                s.LastModelCoreRainKg = Math.Max(0, coreRain - s.HourCoreDepositKg); s.LastTargetKg = s.HourTargetKg;
                if (s.HourTargetKg > 0) s.RainSupplement = Math.Max(0, Math.Min(1, 1 - s.LastModelCoreRainKg / s.HourTargetKg));
                s.HourTargetKg = s.HourCoreDepositKg = 0;
                UpdateBalance(view, s);

                double h = s.Hemisphere, beta = ExplicitBetaDrift ? Math.Min(3.5, 1 + 0.03 * s.Vmax) : 0;
                double east = TranslationScale * s.SteerEast - 0.6 * beta, north = TranslationScale * s.SteerNorth + BetaDriftPolewardShare * beta * h;
                Move(s.X, s.Y, s.Z, east, north, 3600, out double px, out double py, out double pz);

                Centroid(px, py, pz, h, 350, out double cx, out double cy, out double cz, out bool found);
                if (found) Centroid(cx, cy, cz, h, 200, out cx, out cy, out cz, out found);
                double nx = px, ny = py, nz = pz;
                s.LockKm = found ? Distance(px, py, pz, cx, cy, cz) / 1000 : -1;
                if (found && s.LockKm < 350)
                {
                    double t = Math.Max(0, Math.Min(1, (s.LockKm - 100) / 200)), k = 0.2 + 0.4 * t * t * (3 - 2 * t);
                    nx = (1 - k) * px + k * cx; ny = (1 - k) * py + k * cy; nz = (1 - k) * pz + k * cz;
                    double norm = Math.Sqrt(nx * nx + ny * ny + nz * nz); nx /= norm; ny /= norm; nz /= norm;
                }

                s.ModelFound = found; s.ModelX = cx; s.ModelY = cy; s.ModelZ = cz;

                Basis(s.X, s.Y, s.Z, out double ex, out double ey, out double ez, out double nnx, out double nny, out double nnz);
                double dx = nx - s.X, dy = ny - s.Y, dz = nz - s.Z;
                s.MotionEast = (dx * ex + dy * ey + dz * ez) * radius / 3600; s.MotionNorth = (dx * nnx + dy * nny + dz * nnz) * radius / 3600;
                s.AgeHours++;
                s.LastHourNudgeJ = s.HourNudgeJ; s.LastHourLatentJ = s.HourLatentJ; s.LastHourRainKg = s.HourRainKg; s.LastHourWakeK = s.HourWakeK;
                s.HourNudgeJ = s.HourLatentJ = s.HourRainKg = s.HourWakeK = 0;
                s.LastHourSinkKg = s.HourSinkKg; s.HourSinkKg = 0;
                if (s.Vmax < 15 || s.AgeHours > 20 * 24) s.Removed = true;
            }
            foreach (var s in Storms) if (s.Removed) Finished.Add(s);
            Storms.RemoveAll(s => s.Removed);
            hourStartSeconds = core.State.ElapsedSeconds;
            if (Genesis && DetectionGenesis) DetectionHour(view);
            else if (Genesis && GenesisPerDay > 0) GenesisHour(view);
        }

        private void UpdateBalance(AutodriveView view, SubgridCyclone s)
        {
            double coreSum = 0, ringSum = 0; int coreCount = 0, ringCount = 0;
            for (int c = 0; c < mesh.CellCount; c++)
            {
                double d = mesh.CellCenterX[c] * s.X + mesh.CellCenterY[c] * s.Y + mesh.CellCenterZ[c] * s.Z;
                if (d < Math.Cos(1000000 / radius)) continue;
                double km = Math.Acos(Math.Min(1, d)) * radius / 1000;
                if (core.SurfaceOceanFraction(c) < 0.5f) continue;
                if (km <= 100) { coreSum += view.SurfacePressurePa[c]; coreCount++; }
                else if (km >= 600) { ringSum += view.SurfacePressurePa[c]; ringCount++; }
            }
            s.ModelDeficitPa = coreCount > 0 && ringCount > 0 ? Math.Max(0, ringSum / ringCount - coreSum / coreCount) : 0;
            const double rho = 1.15, w = 0.85;
            double f = 2 * GlobalAtmosphereV2Constants.EarthRotationRadiansPerSecond * Math.Abs(s.Y), a = 0, b = 0, dr = 5;
            for (double km = 0.5 * dr; km < s.OuterKm; km += dr)
            {
                double v = w * ProfileWind(s, km);
                a += v * v / (km * 1000) * dr * 1000; b += f * v * dr * 1000;
            }
            s.TargetDeficitPa = rho * (a + b);
            double share = a > 0 ? (-b + Math.Sqrt(b * b + 4 * a * s.ModelDeficitPa / rho)) / (2 * a) : 1;
            s.BalanceFactor = Math.Max(0.3, Math.Min(1, 1.1 * share));
        }

        internal void Environment(AutodriveView view, SubgridCyclone s, bool steering = true)
        {
            int n = mesh.CellCount;
            double steerE = 0, steerN = 0, steerW = 0, upE = 0, upN = 0, loE = 0, loN = 0, shearW = 0;
            double rh = 0, rhW = 0, sst = 0, sstW = 0, ocean = 0, oceanW = 0;
            var coord = core.VerticalCoordinate;
            var annulus = VortexRemovalSteering && steering ? new List<int>() : null;
            for (int c = 0; c < n; c++)
            {
                double d = mesh.CellCenterX[c] * s.X + mesh.CellCenterY[c] * s.Y + mesh.CellCenterZ[c] * s.Z;
                if (d < Math.Cos(800000 / radius)) continue;
                double km = Math.Acos(Math.Min(1, d)) * radius / 1000;
                if (km >= 250 && km <= 700 && annulus != null) annulus.Add(c);
                if (km >= 250 && km <= 700)
                    for (int l = LowSteering ? SteeringTopLayer : 1; l <= (LowSteering ? 7 : 6); l++)
                    { double wl = coord.LayerDeltaB[l]; steerE += wl * view.LayerEast[l * n + c]; steerN += wl * view.LayerNorth[l * n + c]; steerW += wl; }
                if (km >= 200)
                {
                    upE += view.LayerEast[1 * n + c]; upN += view.LayerNorth[1 * n + c];
                    loE += view.LayerEast[6 * n + c]; loN += view.LayerNorth[6 * n + c]; shearW++;
                }
                if (km >= 150 && km <= 500) { rh += 0.5 * (view.LayerHumidity[3 * n + c] + view.LayerHumidity[4 * n + c]); rhW++; }
                if (km <= 150) { double o = core.SurfaceOceanFraction(c) * (1 - core.SeaIceCover(c)); ocean += o; oceanW++; if (o > 0.5) { sst += o * view.SurfaceSeaTemperatureK[c]; sstW += o; } }
            }
            s.SteerEast = steerW > 0 ? steerE / steerW : 0; s.SteerNorth = steerW > 0 ? steerN / steerW : 0;
            s.InducedEast = s.InducedNorth = 0;
            if (annulus != null && annulus.Count > 0)
            {
                InducedSteering(s, annulus, LowSteering ? SteeringTopLayer : 1, LowSteering ? 7 : 6, out double ie, out double inn);
                s.InducedEast = ie; s.InducedNorth = inn; s.SteerEast -= ie; s.SteerNorth -= inn;
            }
            s.Shear = shearW > 0 ? Math.Sqrt(Math.Pow((upE - loE) / shearW, 2) + Math.Pow((upN - loN) / shearW, 2)) : 0;
            s.MidHumidity = rhW > 0 ? rh / rhW : 0;
            s.Ocean = oceanW > 0 ? ocean / oceanW : 0;
            s.Sst = sstW > 0 ? sst / sstW : 0;
            s.Potential = PotentialIntensity(s.Sst, s.Shear, s.MidHumidity, s.Ocean);
        }

        private void InducedSteering(SubgridCyclone s, List<int> annulus, int lo, int hi, out double inducedEast, out double inducedNorth)
        {
            Basis(s.X, s.Y, s.Z, out double ex, out double ey, out double ez, out double nx, out double ny, out double nz);
            double removalKm = Math.Min(2500, Math.Max(RemovalRadiusKm, s.RotationOuterKm)), cosLimit = Math.Cos(removalKm * 1000 / radius);
            var verts = new List<int>();
            for (int v = 0; v < dual.VertexCount; v++)
                if (dual.VertexX[v] * s.X + dual.VertexY[v] * s.Y + dual.VertexZ[v] * s.Z >= cosLimit) verts.Add(v);
            int m = verts.Count; var vx = new double[m]; var vy = new double[m]; var area = new double[m];
            for (int k = 0; k < m; k++)
            {
                int v = verts[k]; double dx = dual.VertexX[v] - s.X, dy = dual.VertexY[v] - s.Y, dz = dual.VertexZ[v] - s.Z;
                vx[k] = (dx * ex + dy * ey + dz * ez) * radius; vy[k] = (dx * nx + dy * ny + dz * nz) * radius; area[k] = dual.VertexArea[v];
            }
            int a = annulus.Count; var px = new double[a]; var py = new double[a];
            for (int k = 0; k < a; k++)
            {
                int c = annulus[k]; double dx = mesh.CellCenterX[c] - s.X, dy = mesh.CellCenterY[c] - s.Y, dz = mesh.CellCenterZ[c] - s.Z;
                px[k] = (dx * ex + dy * ey + dz * ez) * radius; py[k] = (dx * nx + dy * ny + dz * nz) * radius;
            }
            var coord = core.VerticalCoordinate; double sumE = 0, sumN = 0, weight = 0; var gamma = new double[m];
            for (int l = lo; l <= hi; l++)
            {
                double zetaArea = 0, areaSum = 0;
                for (int k = 0; k < m; k++) { gamma[k] = CyclonicVorticity(l, verts[k], 1); zetaArea += gamma[k] * area[k]; areaSum += area[k]; }
                double mean = zetaArea / areaSum;
                for (int k = 0; k < m; k++) gamma[k] = (gamma[k] - mean) * area[k];
                double le = 0, ln = 0;
                for (int j = 0; j < a; j++)
                    for (int k = 0; k < m; k++)
                    {
                        double dx = px[j] - vx[k], dy = py[j] - vy[k], r2 = dx * dx + dy * dy;
                        if (r2 < 4e8) continue;
                        double q = gamma[k] / (2 * Math.PI * r2);
                        le -= q * dy; ln += q * dx;
                    }
                double wl = coord.LayerDeltaB[l];
                sumE += wl * le / a; sumN += wl * ln / a; weight += wl;
            }
            inducedEast = weight > 0 ? sumE / weight : 0; inducedNorth = weight > 0 ? sumN / weight : 0;
        }

        internal static double PotentialIntensity(double sstK, double shear, double midHumidity, double ocean)
        {
            if (sstK <= 0) return 0;
            double sst = sstK - 273.15;
            double mpi = Math.Min(80, 28.2 + 55.8 * Math.Exp(0.1813 * (sst - 30)));
            double fSst = Math.Max(0, Math.Min(1, (sst - 25.5) / 1.5));
            double fShear = Math.Max(0, Math.Min(1, 1 - Math.Max(0, shear - 6) / 18));
            double fHumidity = Math.Max(0.25, Math.Min(1, (midHumidity - 0.2) / 0.4));
            double fOcean = Math.Max(0, Math.Min(1, (ocean - 0.3) / 0.6));
            return mpi * fSst * fShear * fHumidity * fOcean;
        }

        internal double CyclonicVorticity(int layer, int v, double h)
        {
            int edgeCount = mesh.EdgeCount; double circulation = 0;
            for (int k = 0; k < 3; k++)
            {
                int edge = dual.VertexEdges[3 * v + k];
                circulation += dual.VertexEdgeSigns[3 * v + k] * core.State.EdgeNormalWindMetersPerSecond[layer * edgeCount + edge] * mesh.PrimalEdgeDistanceMeters[edge];
            }
            return h * cyclonicVorticitySign * circulation / dual.VertexArea[v];
        }

        private void Centroid(double x, double y, double z, double h, double searchKm, out double cx, out double cy, out double cz, out bool found)
        {
            double cosLimit = Math.Cos(searchKm * 1000 / radius), sx = 0, sy = 0, sz = 0, sw = 0;
            for (int v = 0; v < dual.VertexCount; v++)
            {
                double d = dual.VertexX[v] * x + dual.VertexY[v] * y + dual.VertexZ[v] * z;
                if (d < cosLimit) continue;
                double zeta = CyclonicVorticity(6, v, h);
                if (zeta <= 0) continue;
                double w = zeta * zeta * dual.VertexArea[v];
                sx += w * dual.VertexX[v]; sy += w * dual.VertexY[v]; sz += w * dual.VertexZ[v]; sw += w;
            }
            found = sw > 0;
            if (!found) { cx = x; cy = y; cz = z; return; }
            double norm = Math.Sqrt(sx * sx + sy * sy + sz * sz); cx = sx / norm; cy = sy / norm; cz = sz / norm;
        }

        private static double Hash(long a, long b)
        {
            ulong z = unchecked((ulong)a * 0x9E3779B97F4A7C15UL ^ (ulong)b * 0xC2B2AE3D27D4EB4FUL) + 0x165667B19E3779F9UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL; z ^= z >> 31;
            return (z >> 11) * (1.0 / (1UL << 53));
        }

        private void GenesisHour(AutodriveView view)
        {
            long hour = (long)Math.Round(core.State.ElapsedSeconds / 3600);
            double probability = 1 - Math.Exp(-GenesisPerDay / 24), draw = Hash(hour, -7);
            if (draw >= probability) return;
            if (Storms.Count >= MaxStorms) { LastGenesisNote = $"hour {hour}: event dropped ({Storms.Count} storms active)"; return; }
            int n = mesh.CellCount; var probe = new SubgridCyclone();
            var sites = new List<(int cell, double score)>(); double total = 0;
            for (int c = 0; c < n; c++)
            {
                double lat = Math.Asin(Math.Max(-1, Math.Min(1, mesh.CellCenterY[c]))) * 180 / Math.PI;
                if (Math.Abs(lat) < 6 || Math.Abs(lat) > 24) continue;
                if (core.SurfaceOceanFraction(c) < 0.9f || core.SeaIceCover(c) > 0 || view.SurfaceSeaTemperatureK[c] < 300.15) continue;
                double rhCell = 0.5 * (view.LayerHumidity[3 * n + c] + view.LayerHumidity[4 * n + c]);
                if (rhCell < 0.45) continue;
                bool far = true;
                foreach (var s in Storms) if (Distance(s.X, s.Y, s.Z, mesh.CellCenterX[c], mesh.CellCenterY[c], mesh.CellCenterZ[c]) < 2000000) { far = false; break; }
                if (!far) continue;
                double norm = Math.Sqrt(mesh.CellCenterX[c] * mesh.CellCenterX[c] + mesh.CellCenterY[c] * mesh.CellCenterY[c] + mesh.CellCenterZ[c] * mesh.CellCenterZ[c]);
                probe.X = mesh.CellCenterX[c] / norm; probe.Y = mesh.CellCenterY[c] / norm; probe.Z = mesh.CellCenterZ[c] / norm;

                double vort = CellVorticity(c, probe.Hemisphere);
                if (vort <= 0) continue;
                double score = vort * vort * Math.Min(1, (view.SurfaceSeaTemperatureK[c] - 300.15) / 3 + 0.25);
                sites.Add((c, score)); total += score;
            }
            int best = -1, tries = 0;
            for (; tries < 20 && sites.Count > 0 && total > 0; tries++)
            {
                double pick = Hash(hour, -11 - tries) * total; int index = sites.Count - 1;
                for (int i = 0; i < sites.Count; i++) { pick -= sites[i].score; if (pick <= 0) { index = i; break; } }
                int c = sites[index].cell;
                double norm = Math.Sqrt(mesh.CellCenterX[c] * mesh.CellCenterX[c] + mesh.CellCenterY[c] * mesh.CellCenterY[c] + mesh.CellCenterZ[c] * mesh.CellCenterZ[c]);
                probe.X = mesh.CellCenterX[c] / norm; probe.Y = mesh.CellCenterY[c] / norm; probe.Z = mesh.CellCenterZ[c] / norm;
                Environment(view, probe, false);
                if (probe.Shear <= 12 && probe.MidHumidity >= 0.45 && probe.Potential >= 35) { best = c; break; }
                total -= sites[index].score; sites.RemoveAt(index);
            }
            if (best < 0) { LastGenesisNote = $"hour {hour}: event dropped (no site passed in {tries} draws)"; return; }
            double latR = Math.Asin(Math.Max(-1, Math.Min(1, mesh.CellCenterY[best]))), lonR = Math.Atan2(mesh.CellCenterZ[best], mesh.CellCenterX[best]);
            Environment(view, Spawn(latR, lonR, 18, "genesis-h" + hour)); Births++;
            LastGenesisNote = $"hour {hour}: born at ({latR * 180 / Math.PI:F1}, {lonR * 180 / Math.PI:F1}) from {sites.Count + tries} candidate cells, draw {tries + 1}";
        }

        private void DetectionHour(AutodriveView view)
        {
            long hour = (long)Math.Round(core.State.ElapsedSeconds / 3600);
            int n = mesh.CellCount; var ps = core.State.SurfacePressurePascals;
            detectionHits.Clear();
            for (int c = 0; c < n; c++)
            {
                double y = mesh.CellCenterY[c];
                double lat = Math.Asin(Math.Max(-1, Math.Min(1, y))) * 180 / Math.PI;
                if (Math.Abs(lat) < 5 || Math.Abs(lat) > 25) continue;
                if (core.SurfaceOceanFraction(c) < 0.9f || core.SeaIceCover(c) > 0 || view.SurfaceSeaTemperatureK[c] < 299.65) continue;
                bool minimum = true;
                for (int slot = mesh.CellEdgeOffsets[c]; slot < mesh.CellEdgeOffsets[c + 1] && minimum; slot++)
                {
                    int e = mesh.CellEdgeIds[slot], other = mesh.EdgeCellA[e] == c ? mesh.EdgeCellB[e] : mesh.EdgeCellA[e];
                    if (ps[other] < ps[c]) minimum = false;
                }
                if (!minimum) continue;
                double h = y >= 0 ? 1 : -1, sum = 0, area = 0;
                for (int slot = mesh.CellEdgeOffsets[c]; slot < mesh.CellEdgeOffsets[c + 1]; slot++)
                {
                    int e = mesh.CellEdgeIds[slot];
                    int v1 = dual.EdgeVertexLeft[e], v2 = dual.EdgeVertexRight[e];
                    sum += CyclonicVorticity(6, v1, h) * dual.VertexArea[v1] + CyclonicVorticity(6, v2, h) * dual.VertexArea[v2];
                    area += dual.VertexArea[v1] + dual.VertexArea[v2];
                }
                double vort = area > 0 ? sum / area : 0;
                if (vort >= DetectionVorticity) detectionHits.Add((c, vort));
            }
            detectionHits.Sort(StrongestFirst);
            double match = 400000;
            foreach (var (cell, vort) in detectionHits)
            {
                double norm = Math.Sqrt(mesh.CellCenterX[cell] * mesh.CellCenterX[cell] + mesh.CellCenterY[cell] * mesh.CellCenterY[cell] + mesh.CellCenterZ[cell] * mesh.CellCenterZ[cell]);
                double x = mesh.CellCenterX[cell] / norm, y = mesh.CellCenterY[cell] / norm, z = mesh.CellCenterZ[cell] / norm;
                int nearest = -1; double best = match; bool merged = false;
                for (int i = 0; i < disturbances.Count; i++)
                {
                    var d = disturbances[i]; double dist = Distance(d.X, d.Y, d.Z, x, y, z);
                    if (dist >= match) continue;
                    if (d.LastHour == hour) { merged = true; break; }
                    if (dist < best) { best = dist; nearest = i; }
                }
                if (merged) continue;
                if (nearest >= 0)
                {
                    var d = disturbances[nearest];
                    d.X = x; d.Y = y; d.Z = z; d.Vorticity = vort; d.Hours++; d.LastHour = hour; disturbances[nearest] = d;
                }
                else disturbances.Add(new Disturbance { X = x, Y = y, Z = z, Vorticity = vort, Hours = 1, LastHour = hour });
            }
            disturbances.RemoveAll(d => d.LastHour < hour - 3);
            int ready = 0;
            detectionProbe ??= new SubgridCyclone();
            for (int i = 0; i < disturbances.Count; i++)
            {
                var d = disturbances[i];
                if (d.LastHour != hour || d.Hours < DetectionPersistHours) continue;
                bool far = true;
                foreach (var s in Storms) if (Distance(s.X, s.Y, s.Z, d.X, d.Y, d.Z) < DetectionSeparationKm * 1000) { far = false; break; }
                if (!far) continue;
                detectionProbe.X = d.X; detectionProbe.Y = d.Y; detectionProbe.Z = d.Z;
                Environment(view, detectionProbe, false);
                if (!(detectionProbe.Shear <= 12 && detectionProbe.MidHumidity >= 0.45 && detectionProbe.Potential >= 35)) continue;
                ready++;
                if (Storms.Count >= MaxStorms) continue;
                double latR = Math.Asin(Math.Max(-1, Math.Min(1, d.Y))), lonR = Math.Atan2(d.Z, d.X);
                Environment(view, Spawn(latR, lonR, 18, "detected-h" + hour)); Births++; DetectionBirths++;
                LastGenesisNote = $"hour {hour}: detected disturbance born at ({latR * 180 / Math.PI:F1}, {lonR * 180 / Math.PI:F1}) after {d.Hours} h, vorticity {d.Vorticity:E2}";
                disturbances.RemoveAt(i); i--;
            }
            LastDetectionHits = detectionHits.Count; LastDetectionTracked = disturbances.Count; LastDetectionReady = ready;
        }

        private double CellVorticity(int c, double h)
        {
            double x = mesh.CellCenterX[c], y = mesh.CellCenterY[c], z = mesh.CellCenterZ[c];
            double norm = Math.Sqrt(x * x + y * y + z * z); x /= norm; y /= norm; z /= norm;
            double cosLimit = Math.Cos(150000 / radius), sum = 0, area = 0;

            var seen = new HashSet<int>();
            for (int slot = mesh.CellEdgeOffsets[c]; slot < mesh.CellEdgeOffsets[c + 1]; slot++)
            {
                int e = mesh.CellEdgeIds[slot];
                foreach (int cell in new[] { mesh.EdgeCellA[e], mesh.EdgeCellB[e] })
                    for (int s2 = mesh.CellEdgeOffsets[cell]; s2 < mesh.CellEdgeOffsets[cell + 1]; s2++)
                    {
                        int e2 = mesh.CellEdgeIds[s2];
                        foreach (int v in new[] { dual.EdgeVertexLeft[e2], dual.EdgeVertexRight[e2] })
                        {
                            if (!seen.Add(v)) continue;
                            double d = dual.VertexX[v] * x + dual.VertexY[v] * y + dual.VertexZ[v] * z;
                            if (d < cosLimit) continue;
                            sum += CyclonicVorticity(6, v, h) * dual.VertexArea[v]; area += dual.VertexArea[v];
                        }
                    }
            }
            return area > 0 ? sum / area : 0;
        }
    }

    public struct AutodriveCyclone
    {
        public int Id, AgeHours;
        public double LatitudeRadians, LongitudeRadians, MaximumWindMps, PotentialMps, Weight, RadiusMaxKm, OuterKm;

        public double DisplayLatitudeRadians, DisplayLongitudeRadians;
        public double MotionEastMps, MotionNorthMps, SeaSurfaceK, ShearMps, MidHumidity, Ocean;
        public double HourRainKg, HourLatentJ, HourNudgeJ;
        public string Origin;
        public bool Northern => LatitudeRadians >= 0;
        public const double GridRadiusKm = SubgridCycloneLayer.GridRadiusKm;

        public double OuterExponent;

        public double GridWindMps(double km) => SubgridCycloneLayer.Profile(MaximumWindMps, RadiusMaxKm, OuterKm, SubgridCycloneLayer.GridRadiusKm, km, OuterExponent);

        public const double DisplayRadiusMaxKm = 80;
        public double DisplayRmwKm => Math.Max(RadiusMaxKm, DisplayRadiusMaxKm);
        public double DisplayWindMps(double km) => SubgridCycloneLayer.Profile(MaximumWindMps, DisplayRmwKm, OuterKm, DisplayRmwKm, km, OuterExponent);

        public static double LayerWeight(int layer) => SubgridCycloneLayer.LayerWeight[layer];

        public static double PotentialIntensityMps(double sstK, double shearMps, double midHumidity, double ocean)
            => SubgridCycloneLayer.PotentialIntensity(sstK, shearMps, midHumidity, ocean);
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {

        internal SubgridCycloneLayer Cyclones;
        internal double EdgeMassForCyclones(int layer, int edge) => EdgeMass(State, layer, edge);
    }
}
