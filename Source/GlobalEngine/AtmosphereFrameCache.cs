using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace AtmosphereOverhaul.Simulation.Global.V2
{

    public sealed class AtmosphereFrameCache
    {
        public const string Extension = ".aofc";
        public const int FormatVersion = 1;
        private const int Layers = 8;
        private const float PsBase = 40000f, ThetaBase = 150f, ThetaStep = 0.01f, WindStep = 0.005f;

        public readonly Dictionary<string, string> Manifest = new Dictionary<string, string>();
        public float[] Terrain, SurfacePressure, Theta, Wind, Vapor, Cloud;

        public string Get(string key) => Manifest.TryGetValue(key, out string v) ? v : "";
        public double GetNumber(string key, double fallback)
            => double.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        public static void Features(AutodriveSurfaceTiles tiles, out double landFraction, out double landTemperatureC, out double landMoisture)
        {
            double land = 0, temperature = 0, moisture = 0;
            for (int t = 0; t < tiles.Count; t++)
            {
                if (tiles.Ocean[t]) continue;
                land++; temperature += tiles.BaseTemperatureCelsius[t] + tiles.OceanCurrentHeatCelsius[t]; moisture += tiles.MoistureAvailability[t];
            }
            landFraction = tiles.Count > 0 ? land / tiles.Count : 0;
            landTemperatureC = land > 0 ? temperature / land : 0;
            landMoisture = land > 0 ? moisture / land : 0;
        }

                public static AtmosphereFrameCache FromSession(AutodriveSession session, AutodriveSurfaceTiles sourceWorld, string name)
        {
            var core = session.Core; int n = session.ColumnCount, e = core.Mesh.EdgeCount;
            var cache = new AtmosphereFrameCache
            {
                Terrain = new float[n], SurfacePressure = (float[])core.State.SurfacePressurePascals.Clone(),
                Theta = (float[])core.State.PotentialTemperatureKelvin.Clone(), Wind = (float[])core.State.EdgeNormalWindMetersPerSecond.Clone(),
                Vapor = new float[Layers * n], Cloud = new float[Layers * n]
            };
            for (int c = 0; c < n; c++) cache.Terrain[c] = (float)session.ColumnElevationMeters(c);
            for (int l = 0; l < Layers; l++)
                for (int c = 0; c < n; c++)
                {
                    int i = l * n + c; double mass = core.Moisture.Mass(core.State, l, c);
                    cache.Vapor[i] = (float)(core.Moisture.Vapor[i] / mass); cache.Cloud[i] = (float)(core.Moisture.Cloud[i] / mass);
                }
            Features(sourceWorld, out double landFraction, out double landTemperature, out double landMoisture);
            var m = cache.Manifest;
            m["format"] = FormatVersion.ToString(CultureInfo.InvariantCulture);
            m["name"] = name ?? "";
            m["createdUtc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            m["physics"] = session.PhysicsProfileId; m["thermal"] = session.ThermalProfileId;
            m["frequency"] = session.Frequency.ToString(CultureInfo.InvariantCulture);
            m["layers"] = Layers.ToString(CultureInfo.InvariantCulture);
            m["columns"] = n.ToString(CultureInfo.InvariantCulture); m["edges"] = e.ToString(CultureInfo.InvariantCulture);
            m["modelDays"] = (session.SimulationSeconds / 86400).ToString("0.###", CultureInfo.InvariantCulture);
            m["calendarDay"] = ((session.SimulationSeconds + session.CalendarOffsetSeconds) / 86400 % 60).ToString("0.###", CultureInfo.InvariantCulture);
            m["landFraction"] = landFraction.ToString("0.####", CultureInfo.InvariantCulture);
            m["landTemperatureC"] = landTemperature.ToString("0.##", CultureInfo.InvariantCulture);
            m["landMoisture"] = landMoisture.ToString("0.####", CultureInfo.InvariantCulture);
            return cache;
        }

                public static AtmosphereFrameCache Load(string path, bool manifestOnly = false)
        {
            using var file = File.OpenRead(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var cache = new AtmosphereFrameCache();
            using (var reader = new StreamReader(Open(zip, "manifest.txt"), Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int eq = line.IndexOf('='); if (eq <= 0) continue;
                    cache.Manifest[line.Substring(0, eq)] = line.Substring(eq + 1);
                }
            }
            if (cache.GetNumber("format", 0) != FormatVersion) throw new InvalidDataException("Unknown .aofc format " + cache.Get("format") + ".");
            if (manifestOnly) return cache;
            int n = (int)cache.GetNumber("columns", 0), e = (int)cache.GetNumber("edges", 0);
            if (n <= 0 || e <= 0) throw new InvalidDataException("The .aofc manifest has no mesh size.");
            cache.Terrain = ReadFloats(zip, "terrain.f32", n, r => r.ReadSingle());
            cache.SurfacePressure = ReadFloats(zip, "ps.u16", n, r => r.ReadUInt16() + PsBase);
            cache.Theta = ReadFloats(zip, "theta.u16", Layers * n, r => r.ReadUInt16() * ThetaStep + ThetaBase);
            cache.Wind = ReadFloats(zip, "wind.i16", Layers * e, r => r.ReadInt16() * WindStep);
            cache.Vapor = ReadFloats(zip, "vapor.f16", Layers * n, r => HalfToFloat(r.ReadUInt16()));
            cache.Cloud = ReadFloats(zip, "cloud.f16", Layers * n, r => HalfToFloat(r.ReadUInt16()));
            return cache;
        }

        public byte[] InjectInto(AutodriveSurfaceTiles newWorld, int targetFrameTick, int ticksPerHour, int spinUpHours,
            Func<int, double> calendarSecondsAtTick, double latentHeatingFactor = 0.6553, float surfaceDragFactor = 0.45f, bool zonal = false)
        {
            if (SurfacePressure == null) throw new InvalidOperationException("Load the full .aofc before injecting it.");
            if (spinUpHours < 0 || spinUpHours > 24 * 30) throw new ArgumentOutOfRangeException(nameof(spinUpHours));
            using var session = new AutodriveSession(81, null, AutodriveMode.BoundedThermal, checkpoint: null,
                latentHeatingFactor: latentHeatingFactor, surfaceDragFactor: surfaceDragFactor);
            var core = session.Core; int n = session.ColumnCount, e = core.Mesh.EdgeCount;
            if (Terrain.Length != n || Wind.Length != Layers * e) throw new InvalidDataException("The .aofc was made on another mesh.");
            var newSurface = session.AggregateSurface(newWorld);
            int origin = targetFrameTick - (spinUpHours + 1) * ticksPerHour;
            session.RebaseClockForInjection(origin, calendarSecondsAtTick(origin));
            float[] ps = SurfacePressure, theta = Theta, wind = Wind, vapor = Vapor, cloud = Cloud;
            if (zonal) ZonalMeans(core.Mesh, out ps, out theta, out wind, out vapor, out cloud);
            Array.Copy(ps, core.State.SurfacePressurePascals, n);
            Array.Copy(theta, core.State.PotentialTemperatureKelvin, Layers * n);
            Array.Copy(wind, core.State.EdgeNormalWindMetersPerSecond, Layers * e);
            for (int l = 0; l < Layers; l++)
                for (int c = 0; c < n; c++)
                {
                    int i = l * n + c; double mass = core.Moisture.Mass(core.State, l, c);
                    core.Moisture.Vapor[i] = Math.Max(0, vapor[i]) * mass; core.Moisture.Cloud[i] = Math.Max(0, cloud[i]) * mass;
                }
            core.ReconstructHydrostaticState();
            session.AdaptToWorld(Terrain, newSurface);
            return session.CreateCheckpoint();
        }

        private void ZonalMeans(IcosahedralAtmosphereMeshV2 mesh, out float[] ps, out float[] theta, out float[] wind, out float[] vapor, out float[] cloud)
        {
            const int Bands = 90;
            int n = mesh.CellCount, e = mesh.EdgeCount;
            double g = GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared, rd = GlobalAtmosphereV2Constants.GasConstantDryAir;
            double kappa = rd / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            int Band(double y) => Math.Max(0, Math.Min(Bands - 1, (int)((Math.Asin(Math.Max(-1, Math.Min(1, y))) * 180 / Math.PI + 90) / 2)));
            var cellBand = new int[n]; var lowT = new double[n];
            for (int c = 0; c < n; c++)
            {
                cellBand[c] = Band(mesh.CellCenterY[c]);
                double p = Math.Max(30000, SurfacePressure[c] * 0.97);
                lowT[c] = Math.Max(200, Math.Min(320, Theta[7 * n + c] * Math.Pow(p / 100000.0, kappa)));
            }

            var slpSum = new double[Bands]; var count = new double[Bands];
            var layerSum = new double[3, Layers, Bands];
            for (int c = 0; c < n; c++)
            {
                int b = cellBand[c]; count[b]++;
                slpSum[b] += SurfacePressure[c] * Math.Exp(g * Terrain[c] / (rd * lowT[c]));
                for (int l = 0; l < Layers; l++)
                {
                    int i = l * n + c;
                    layerSum[0, l, b] += Theta[i]; layerSum[1, l, b] += Vapor[i]; layerSum[2, l, b] += Cloud[i];
                }
            }
            ps = new float[n]; theta = new float[Layers * n]; vapor = new float[Layers * n]; cloud = new float[Layers * n];
            for (int c = 0; c < n; c++)
            {
                int b = cellBand[c]; double k = Math.Max(1, count[b]);
                ps[c] = (float)(slpSum[b] / k * Math.Exp(-g * Terrain[c] / (rd * lowT[c])));
                for (int l = 0; l < Layers; l++)
                {
                    int i = l * n + c;
                    theta[i] = (float)(layerSum[0, l, b] / k); vapor[i] = (float)(layerSum[1, l, b] / k); cloud[i] = (float)(layerSum[2, l, b] / k);
                }
            }

            var edgeBand = new int[e]; var a = new double[e]; var bn = new double[e];
            for (int f = 0; f < e; f++)
            {
                int ca = mesh.EdgeCellA[f], cb = mesh.EdgeCellB[f];
                double x = mesh.CellCenterX[ca] + mesh.CellCenterX[cb], y = mesh.CellCenterY[ca] + mesh.CellCenterY[cb], z = mesh.CellCenterZ[ca] + mesh.CellCenterZ[cb];
                double len = Math.Sqrt(x * x + y * y + z * z); x /= len; y /= len; z /= len;
                double ex = -z, ez = x, el = Math.Sqrt(ex * ex + ez * ez); if (el < 1e-9) { ex = 1; ez = 0; el = 1; }
                ex /= el; ez /= el;
                double nx = -ez * y, ny = ez * x - ex * z, nz = ex * y;
                a[f] = ex * mesh.EdgeNormalX[f] + ez * mesh.EdgeNormalZ[f];
                bn[f] = nx * mesh.EdgeNormalX[f] + ny * mesh.EdgeNormalY[f] + nz * mesh.EdgeNormalZ[f];
                edgeBand[f] = Band(y);
            }
            wind = new float[Layers * e];
            for (int l = 0; l < Layers; l++)
            {
                var saa = new double[Bands]; var sab = new double[Bands]; var sbb = new double[Bands]; var sau = new double[Bands]; var sbu = new double[Bands];
                for (int f = 0; f < e; f++)
                {
                    int b = edgeBand[f]; double u = Wind[l * e + f];
                    saa[b] += a[f] * a[f]; sab[b] += a[f] * bn[f]; sbb[b] += bn[f] * bn[f]; sau[b] += a[f] * u; sbu[b] += bn[f] * u;
                }
                var U = new double[Bands]; var V = new double[Bands];
                for (int b = 0; b < Bands; b++)
                {
                    double det = saa[b] * sbb[b] - sab[b] * sab[b];
                    if (Math.Abs(det) < 1e-9) continue;
                    U[b] = (sbb[b] * sau[b] - sab[b] * sbu[b]) / det; V[b] = (saa[b] * sbu[b] - sab[b] * sau[b]) / det;
                }
                for (int f = 0; f < e; f++) wind[l * e + f] = (float)(U[edgeBand[f]] * a[f] + V[edgeBand[f]] * bn[f]);
            }
        }

                public double Distance(double landFraction, double landTemperatureC, double landMoisture, double calendarDay)
        {
            double dt = (GetNumber("landTemperatureC", landTemperatureC) - landTemperatureC) / 5.0;
            double dl = (GetNumber("landFraction", landFraction) - landFraction) / 0.1;
            double dm = (GetNumber("landMoisture", landMoisture) - landMoisture) / 0.1;
            double day = Math.Abs(GetNumber("calendarDay", calendarDay) - calendarDay) % 60; day = Math.Min(day, 60 - day);
            double dd = 0.1 * day / 30.0;
            return Math.Sqrt(dt * dt + dl * dl + 0.25 * dm * dm + dd * dd);
        }

        private static Stream Open(ZipArchive zip, string name)
            => (zip.GetEntry(name) ?? throw new InvalidDataException("The .aofc has no " + name + ".")).Open();

        private static float[] ReadFloats(ZipArchive zip, string name, int count, Func<BinaryReader, float> read)
        {
            using var stream = Open(zip, name);
            using var r = new BinaryReader(stream);
            var result = new float[count];
            for (int i = 0; i < count; i++) result[i] = read(r);
            return result;
        }

        private static float HalfToFloat(ushort half)
        {
            int sign = (half >> 15) & 1, exponent = (half >> 10) & 0x1F, mantissa = half & 0x3FF;
            float value = exponent == 0 ? mantissa * (1f / 16777216f) : exponent == 31 ? float.MaxValue : (1f + mantissa / 1024f) * (float)Math.Pow(2, exponent - 15);
            return sign == 1 ? -value : value;
        }
    }
}
