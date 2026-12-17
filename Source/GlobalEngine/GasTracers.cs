namespace AtmosphereOverhaul.Simulation.Global.V2
{

    public sealed class GasTracerSettings
    {
        public double LifetimeHours = 48, WashoutPerMm = 0.1;

        public double VentFraction = 0.25;
        public float[] SteadyPerHour;
        public float[] WindWeight;
        public double WindThresholdMps = 8, WindScale = 0.004, DryRainMm = 0.1;
        public int DryHours = 24;
        public int[] EpisodeColumns = Array.Empty<int>();
        public float[] EpisodePerHour = Array.Empty<float>();
        public double EpisodeMeanDays = 30, EpisodeMinDays = 1, EpisodeMaxDays = 5;
        public int Seed;
    }

    public sealed class GasTracers
    {
        public const int Count = 4;
        public const int Layer = 7;
        private const double MaxOutflowPerCycle = 0.75;
        private const float Floor = 1e-6f;

        private readonly GlobalAtmosphereV2DryCore core;
        private readonly int n, e;
        public readonly GasTracerSettings[] Settings = new GasTracerSettings[Count];

        public readonly float[] Q;
        private readonly float[] dryHours;

        private readonly double[] hourHorizontal, hourVertical, startMass;
        private bool hourStarted;

        private readonly double[] tracerMass, nextMass, carrierMass, netMass;
        private readonly double[] windEast, windNorth, theta, layerMass, rainMm;
        public int LastCycles { get; private set; }
        public double LastStepMs { get; private set; }
        public readonly double[] LastVented = new double[Count], LastTotal = new double[Count];
        private readonly double[] ventScratch = new double[Count], ventFractions = new double[Count];
        public bool Active => anySource || anyTracer;
        private bool anySource, anyTracer;

        internal GasTracers(GlobalAtmosphereV2DryCore core)
        {
            this.core = core; n = core.Mesh.CellCount; e = core.Mesh.EdgeCount;
            for (int k = 0; k < Count; k++) Settings[k] = new GasTracerSettings { Seed = 7919 * (k + 1) };
            Q = new float[n * Count]; dryHours = new float[n];
            hourHorizontal = new double[e]; hourVertical = new double[n]; startMass = new double[n];
            tracerMass = new double[n * Count]; nextMass = new double[n * Count]; carrierMass = new double[n]; netMass = new double[n];
            windEast = new double[n]; windNorth = new double[n]; theta = new double[n]; layerMass = new double[n]; rainMm = new double[n];
        }

                public void SettingsChanged()
        {
            anySource = false;
            foreach (var s in Settings)
                if (s.SteadyPerHour != null || s.WindWeight != null || (s.EpisodeColumns != null && s.EpisodeColumns.Length > 0)) anySource = true;
        }

                internal void AccumulateStep(MoistPhysics moisture)
        {
            if (!Active) return;
            moisture.AccumulateLayerFluxes(Layer, hourHorizontal, hourVertical, hourStarted ? null : startMass);
            hourStarted = true;
        }

                internal void StepHour(double hourStartSeconds, double[] rainKg, double[] previousRainKg)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var mesh = core.Mesh;
            for (int c = 0; c < n; c++) rainMm[c] = Math.Max(0, (rainKg[c] - previousRainKg[c]) / mesh.CellAreaSquareMeters[c]);
            if (hourStarted && anyTracer) Transport();
            Array.Clear(hourHorizontal, 0, e); Array.Clear(hourVertical, 0, n); hourStarted = false;
            if (anySource)
            {
                bool wind = false;
                foreach (var s in Settings) if (s.WindWeight != null) wind = true;
                if (wind) core.ReadLayerDiagnosticFields(Layer, windEast, windNorth, theta, layerMass);
            }
            double hour = hourStartSeconds / 3600.0;
            anyTracer = false;
            for (int k = 0; k < Count; k++)
            {
                var s = Settings[k];
                double decay = s.LifetimeHours > 0 ? Math.Exp(-1.0 / s.LifetimeHours) : 1;
                double total = 0;
                for (int c = 0; c < n; c++)
                {
                    int i = c * Count + k;
                    double q = Q[i];
                    if (q > 0) q *= decay * Math.Exp(-s.WashoutPerMm * rainMm[c]);
                    if (s.SteadyPerHour != null) q += s.SteadyPerHour[c];
                    if (s.WindWeight != null && s.WindWeight[c] > 0)
                    {
                        if (rainMm[c] >= s.DryRainMm) dryHours[c] = 0; else if (dryHours[c] < 10000) dryHours[c] += 1;

                        double u10 = 0.65 * Math.Sqrt(windEast[c] * windEast[c] + windNorth[c] * windNorth[c]);
                        double excess = u10 - s.WindThresholdMps;
                        if (excess > 0 && dryHours[c] >= s.DryHours) q += s.WindScale * s.WindWeight[c] * excess * excess * excess;
                    }
                    if (!(q > Floor) || double.IsInfinity(q)) q = 0;
                    Q[i] = (float)q; total += q;
                }
                for (int j = 0; j < s.EpisodeColumns.Length; j++)
                    if (EpisodeActive(s, j, hour))
                    {
                        int i = s.EpisodeColumns[j] * Count + k;
                        Q[i] += s.EpisodePerHour[j]; total += s.EpisodePerHour[j];
                    }
                LastTotal[k] = total;
                if (total > 0) anyTracer = true;
            }
            LastStepMs = timer.Elapsed.TotalMilliseconds;
        }

                public static bool EpisodeActive(GasTracerSettings s, int source, double hour)
        {
            double day = Math.Floor(hour / 24.0);
            int back = (int)Math.Ceiling(s.EpisodeMaxDays);
            for (int d = (int)day - back; d <= (int)day; d++)
            {
                if (Hash01(s.Seed, source, d, 1) >= 1.0 / Math.Max(1e-3, s.EpisodeMeanDays)) continue;
                double length = s.EpisodeMinDays + Hash01(s.Seed, source, d, 2) * (s.EpisodeMaxDays - s.EpisodeMinDays);
                if (hour >= d * 24.0 && hour < (d + length) * 24.0) return true;
            }
            return false;
        }

        private static double Hash01(int seed, int source, int day, int salt)
        {
            ulong x = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)source * 0xBF58476D1CE4E5B9UL
                ^ (ulong)(uint)day * 0x94D049BB133111EBUL ^ (ulong)salt * 0xD6E8FEB86659FD93UL;
            x ^= x >> 30; x *= 0xBF58476D1CE4E5B9UL; x ^= x >> 27; x *= 0x94D049BB133111EBUL; x ^= x >> 31;
            return (x >> 11) * (1.0 / 9007199254740992.0);
        }

        private void Transport()
        {
            var mesh = core.Mesh;

            double maxOut = 0;
            for (int c = 0; c < n; c++)
            {
                double net = hourVertical[c], leaving = Math.Max(0, -hourVertical[c]);
                for (int s = mesh.CellEdgeOffsets[c]; s < mesh.CellEdgeOffsets[c + 1]; s++)
                {
                    int edge = mesh.CellEdgeIds[s]; double flux = hourHorizontal[edge]; bool cellA = mesh.EdgeCellA[edge] == c;
                    net += cellA ? -flux : flux;
                    if ((flux >= 0 && cellA) || (flux < 0 && !cellA)) leaving += Math.Abs(flux);
                }
                netMass[c] = net; carrierMass[c] = startMass[c];
                double low = Math.Min(startMass[c], startMass[c] + net);
                if (low > 0) maxOut = Math.Max(maxOut, leaving / low);
            }
            int cycles = (int)Math.Min(64, Math.Max(1, Math.Ceiling(maxOut / MaxOutflowPerCycle)));
            LastCycles = cycles;
            for (int c = 0; c < n; c++)
                for (int k = 0; k < Count; k++) tracerMass[c * Count + k] = Q[c * Count + k] * startMass[c];
            Array.Clear(LastVented, 0, Count);
            double[] cur = tracerMass, next = nextMass;
            double inv = 1.0 / cycles;
            double[] vented = ventScratch; Array.Clear(vented, 0, Count);
            double[] vent = ventFractions;
            for (int k = 0; k < Count; k++) vent[k] = Math.Max(0, Math.Min(1, Settings[k].VentFraction));
            for (int cycle = 0; cycle < cycles; cycle++)
            {
                double[] src = cur, dst = next;
                V2Parallel.For(n, c =>
                {
                    double d0 = 0, d1 = 0, d2 = 0, d3 = 0;
                    for (int s = mesh.CellEdgeOffsets[c]; s < mesh.CellEdgeOffsets[c + 1]; s++)
                    {
                        int edge = mesh.CellEdgeIds[s]; double amount = hourHorizontal[edge] * inv;
                        int a = mesh.EdgeCellA[edge], b = mesh.EdgeCellB[edge];
                        int donor = amount >= 0 ? a : b;
                        double m = carrierMass[donor]; if (!(m > 0)) continue;
                        double f = (a == c ? -amount : amount) / m;
                        int di = donor * Count;
                        d0 += f * src[di]; d1 += f * src[di + 1]; d2 += f * src[di + 2]; d3 += f * src[di + 3];
                    }
                    int i = c * Count;
                    double top = hourVertical[c] * inv;
                    if (top < 0 && carrierMass[c] > 0)
                    {
                        double f = top / carrierMass[c];
                        d0 += f * vent[0] * src[i]; d1 += f * vent[1] * src[i + 1]; d2 += f * vent[2] * src[i + 2]; d3 += f * vent[3] * src[i + 3];
                    }
                    dst[i] = Math.Max(0, src[i] + d0); dst[i + 1] = Math.Max(0, src[i + 1] + d1);
                    dst[i + 2] = Math.Max(0, src[i + 2] + d2); dst[i + 3] = Math.Max(0, src[i + 3] + d3);
                });
                for (int c = 0; c < n; c++)
                {
                    double top = hourVertical[c] * inv;
                    if (top < 0 && carrierMass[c] > 0)
                        for (int k = 0; k < Count; k++) vented[k] -= top / carrierMass[c] * vent[k] * cur[c * Count + k];
                    carrierMass[c] += netMass[c] * inv;
                }
                var t = cur; cur = next; next = t;
            }
            for (int c = 0; c < n; c++)
            {
                double m = carrierMass[c];
                for (int k = 0; k < Count; k++)
                {
                    int i = c * Count + k;
                    Q[i] = m > 0 ? (float)(cur[i] / m) : 0f;
                }
            }
            Array.Copy(vented, LastVented, Count);
        }

        internal void Write(BinaryWriter w)
        {
            w.Write(1);
            AutodriveCheckpoint.WriteArray(w, Q); AutodriveCheckpoint.WriteArray(w, dryHours);
        }

        internal void Read(BinaryReader r)
        {
            if (r.ReadInt32() != 1) throw new InvalidDataException("Unknown gas tracer checkpoint version.");
            AutodriveCheckpoint.ReadArray(r, Q); AutodriveCheckpoint.ReadArray(r, dryHours);
            anyTracer = false;
            for (int i = 0; i < Q.Length; i++)
            {
                if (!(Q[i] >= 0) || float.IsInfinity(Q[i])) Q[i] = 0;
                if (Q[i] > 0) anyTracer = true;
            }
        }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        private GasTracers gas;
        internal GasTracers Gas => gas ?? (gas = new GasTracers(this));
    }

    public sealed partial class AutodriveSession
    {
                public GasTracerSettings GasSettings(int tracer) => Core.Gas.Settings[tracer];
        public void GasSettingsChanged() => Core.Gas.SettingsChanged();

                public void GetColumnNeighbors(out int[] offsets, out int[] ids)
        {
            var mesh = Core.Mesh; int n = mesh.CellCount;
            offsets = new int[n + 1];
            for (int c = 0; c < n; c++) offsets[c + 1] = offsets[c] + (mesh.CellEdgeOffsets[c + 1] - mesh.CellEdgeOffsets[c]);
            ids = new int[offsets[n]];
            for (int c = 0; c < n; c++)
            {
                int k = offsets[c];
                for (int s = mesh.CellEdgeOffsets[c]; s < mesh.CellEdgeOffsets[c + 1]; s++)
                {
                    int edge = mesh.CellEdgeIds[s];
                    ids[k++] = mesh.EdgeCellA[edge] == c ? mesh.EdgeCellB[edge] : mesh.EdgeCellA[edge];
                }
            }
        }
    }
}
