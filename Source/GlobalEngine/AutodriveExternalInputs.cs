namespace AtmosphereOverhaul.Simulation.Global.V2
{
    public sealed class AutodriveExternalInputs
    {
        public long Version;
        public readonly double[] AtmosphericHeatWatts, SurfaceHeatWatts;
        public readonly float[] SunlightTransmission;
        public readonly double[] TracerEmissionKilogramsPerSecond;
        public readonly float[] TracerExtinctionSquareMetersPerKilogram;
        public int TracerCount => TracerExtinctionSquareMetersPerKilogram.Length;
        public int ColumnCount => SunlightTransmission.Length;

        public AutodriveExternalInputs(int columns, int tracerCount = 4)
        {
            if (columns <= 0 || tracerCount < 0 || tracerCount > 4) throw new ArgumentOutOfRangeException();
            AtmosphericHeatWatts = new double[columns]; SurfaceHeatWatts = new double[columns];
            SunlightTransmission = new float[columns]; Array.Fill(SunlightTransmission, 1f);
            TracerEmissionKilogramsPerSecond = new double[tracerCount * columns];
            TracerExtinctionSquareMetersPerKilogram = new float[tracerCount];
        }
    }

    internal sealed class PassiveTracerPhysics
    {
        private readonly GlobalAtmosphereV2DryCore core;
        private readonly int n, e, species;
        private double[] burden, candidate, emission, edgeFlux, change;
        private float[] extinction;

        internal PassiveTracerPhysics(GlobalAtmosphereV2DryCore core, int species = 4)
        {
            this.core = core; n = core.Mesh.CellCount; e = core.Mesh.EdgeCount; this.species = species;
            burden = new double[species * n]; candidate = new double[species * n]; emission = new double[species * n];
            edgeFlux = new double[e]; change = new double[n]; extinction = new float[species];
        }

        internal double[] Burden => burden;
        internal void Configure(AutodriveExternalInputs input)
        {
            Array.Clear(emission, 0, emission.Length); Array.Clear(extinction, 0, extinction.Length);
            if (input == null) return;
            int count = Math.Min(species, input.TracerCount);
            Array.Copy(input.TracerEmissionKilogramsPerSecond, emission, count * n);
            Array.Copy(input.TracerExtinctionSquareMetersPerKilogram, extinction, count);
        }

        internal void Apply(double seconds)
        {
            if (seconds <= 0) return;
            var mesh = core.Mesh; int bottom = 7;
            for (int s = 0; s < species; s++)
            {
                int offset = s * n; bool active = extinction[s] != 0;
                for (int c = 0; c < n && !active; c++) active = burden[offset + c] != 0 || emission[offset + c] != 0;
                if (!active) continue;
                V2Parallel.For(n, c => candidate[offset + c] = burden[offset + c] + emission[offset + c] * seconds);
                double maximumOutgoingFraction = 0;
                Array.Clear(change, 0, change.Length);
                for (int edge = 0; edge < e; edge++)
                {
                    double volume = core.State.EdgeNormalWindMetersPerSecond[bottom * e + edge]
                        * mesh.DualEdgeLengthMeters[edge] * seconds;
                    int donor = volume >= 0 ? mesh.EdgeCellA[edge] : mesh.EdgeCellB[edge];
                    change[donor] += Math.Abs(volume);
                }
                for (int c = 0; c < n; c++) maximumOutgoingFraction = Math.Max(maximumOutgoingFraction,
                    change[c] / mesh.CellAreaSquareMeters[c]);
                int cycles = Math.Max(1, (int)Math.Ceiling(maximumOutgoingFraction / 0.75));
                for (int cycle = 0; cycle < cycles; cycle++)
                {
                    V2Parallel.For(e, edge =>
                    {
                        int a = mesh.EdgeCellA[edge], b = mesh.EdgeCellB[edge];
                        double volume = core.State.EdgeNormalWindMetersPerSecond[bottom * e + edge]
                            * mesh.DualEdgeLengthMeters[edge] * seconds / cycles;
                        int donor = volume >= 0 ? a : b;
                        edgeFlux[edge] = volume * candidate[offset + donor] / mesh.CellAreaSquareMeters[donor];
                    });
                    V2Parallel.For(n, c =>
                    {
                        double delta = 0;
                        for (int slot = mesh.CellEdgeOffsets[c]; slot < mesh.CellEdgeOffsets[c + 1]; slot++)
                        {
                            int edge = mesh.CellEdgeIds[slot];
                            delta += mesh.EdgeCellA[edge] == c ? -edgeFlux[edge] : edgeFlux[edge];
                        }
                        change[c] = delta;
                    });
                    V2Parallel.For(n, c => candidate[offset + c] += change[c]);
                }
                V2Parallel.For(n, c =>
                {
                    double value = candidate[offset + c];
                    if (value < 0 || double.IsNaN(value) || double.IsInfinity(value))
                        throw new InvalidOperationException("Passive tracer transport produced an invalid burden.");
                    burden[offset + c] = value;
                });
            }
        }

        internal float OpticalTransmission(int column)
        {
            double tau = 0;
            for (int s = 0; s < species; s++) tau += extinction[s] * burden[s * n + column] / core.Mesh.CellAreaSquareMeters[column];
            return (float)Math.Exp(-Math.Max(0, tau));
        }

        internal void Write(BinaryWriter writer)
        { AutodriveCheckpoint.WriteArray(writer, burden); AutodriveCheckpoint.WriteArray(writer, emission); AutodriveCheckpoint.WriteArray(writer, extinction); }
        internal void Read(BinaryReader reader)
        {
            AutodriveCheckpoint.ReadArray(reader, burden); AutodriveCheckpoint.ReadArray(reader, emission); AutodriveCheckpoint.ReadArray(reader, extinction);
            foreach (double value in burden) if (value < 0 || double.IsNaN(value) || double.IsInfinity(value)) throw new InvalidDataException("Invalid passive tracer burden.");
        }
        internal double[] Capture() => (double[])burden.Clone();
        internal void Restore(double[] saved) => Array.Copy(saved, burden, burden.Length);
    }

    public sealed partial class AutodriveSession
    {
        public void ConfigureExternalInputs(AutodriveExternalInputs input)
        {
            if (disposed || targetHour != 0) throw new InvalidOperationException("External inputs may change only at a completed-hour boundary.");
            if (input == null || input.ColumnCount != ColumnCount) throw new ArgumentException("External input dimensions differ.");
            Core.ConfigureExternalInputs(input);
        }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal void EnsureExternalInputs()
        {
            if (externalAtmosphericHeatWatts != null) return;
            externalAtmosphericHeatWatts = new double[Mesh.CellCount]; externalSurfaceHeatWatts = new double[Mesh.CellCount];
            externalSunlightTransmission = new float[Mesh.CellCount]; Array.Fill(externalSunlightTransmission, 1f);
            PassiveTracers = new PassiveTracerPhysics(this);
        }

        internal void WriteExternalInputs(BinaryWriter writer)
        {
            EnsureExternalInputs(); writer.Write(externalInputVersion);
            AutodriveCheckpoint.WriteArray(writer, externalAtmosphericHeatWatts);
            AutodriveCheckpoint.WriteArray(writer, externalSurfaceHeatWatts);
            AutodriveCheckpoint.WriteArray(writer, externalSunlightTransmission);
            PassiveTracers.Write(writer);
        }

        internal void ReadExternalInputs(BinaryReader reader)
        {
            EnsureExternalInputs(); externalInputVersion = reader.ReadInt64();
            AutodriveCheckpoint.ReadArray(reader, externalAtmosphericHeatWatts);
            AutodriveCheckpoint.ReadArray(reader, externalSurfaceHeatWatts);
            AutodriveCheckpoint.ReadArray(reader, externalSunlightTransmission);
            PassiveTracers.Read(reader);
        }
    }
}
