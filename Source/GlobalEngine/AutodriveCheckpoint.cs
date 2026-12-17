using System.IO.Compression;
using System.Security.Cryptography;

namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal static class AutodriveCheckpoint
    {
        public static void WriteArray(BinaryWriter writer, Array values)
        {
            int length = Buffer.ByteLength(values); writer.Write(length);
            var bytes = new byte[length]; Buffer.BlockCopy(values, 0, bytes, 0, length); writer.Write(bytes);
        }
        public static void ReadArray(BinaryReader reader, Array target)
        {
            int length = reader.ReadInt32();
            if (length != Buffer.ByteLength(target)) throw new InvalidDataException("Checkpoint dimensions differ.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException("Truncated checkpoint.");
            Buffer.BlockCopy(bytes, 0, target, 0, length);
        }
        public static byte[] Pack(Action<BinaryWriter> write)
        {
            using var payload = new MemoryStream();
            using (var zip = new GZipStream(payload, CompressionLevel.Fastest, true))
            using (var writer = new BinaryWriter(zip)) write(writer);
            byte[] compressed = payload.ToArray();
            using var hash = SHA256.Create(); byte[] digest = hash.ComputeHash(compressed);
            using var result = new MemoryStream();
            using (var writer = new BinaryWriter(result, System.Text.Encoding.UTF8, true))
            { writer.Write(0x414F4131); writer.Write(compressed.Length); writer.Write(digest); writer.Write(compressed); }
            return result.ToArray();
        }
        public static void Unpack(byte[] data, Action<BinaryReader> read)
        {
            if (data == null || data.Length < 40 || data.Length > 64 * 1024 * 1024) throw new InvalidDataException("Checkpoint size invalid.");
            using var input = new MemoryStream(data, false); using var header = new BinaryReader(input);
            if (header.ReadInt32() != 0x414F4131 || header.ReadInt32() != data.Length - 40) throw new InvalidDataException("Checkpoint header invalid.");
            byte[] expected = header.ReadBytes(32), compressed = header.ReadBytes(data.Length - 40);
            using var hash = SHA256.Create(); byte[] actual = hash.ComputeHash(compressed);
            for (int i = 0; i < actual.Length; i++) if (actual[i] != expected[i]) throw new InvalidDataException("Checkpoint checksum failed.");
            using var source = new MemoryStream(compressed, false);
            using var zip = new GZipStream(source, CompressionMode.Decompress);
            using var reader = new BinaryReader(zip);
            read(reader);
            if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("Unexpected checkpoint tail.");
        }
    }

    internal sealed partial class MoistPhysics
    {
        internal sealed class Snapshot
        {
            internal readonly double[] Vapor, Cloud, Rain, Surface, SurfaceDeep, SurfaceLand, SurfaceSea, SurfaceSeaDeep, SurfaceIce, Scalars = new double[10];
            internal bool Sources;
            internal Snapshot(int n)
            { Vapor = new double[8 * n]; Cloud = new double[8 * n]; Rain = new double[n]; Surface = new double[n]; SurfaceDeep = new double[n];
              SurfaceLand = new double[n]; SurfaceSea = new double[n]; SurfaceSeaDeep = new double[n]; SurfaceIce = new double[n]; }
        }
        internal void Capture(Snapshot saved)
        {
            Array.Copy(Vapor, saved.Vapor, size); Array.Copy(Cloud, saved.Cloud, size);
            Array.Copy(RainKg, saved.Rain, n); Array.Copy(SurfaceTemperature, saved.Surface, n);
            Array.Copy(SurfaceDeepTemperature, saved.SurfaceDeep, n); Array.Copy(SurfaceLandTemperature, saved.SurfaceLand, n);
            Array.Copy(SurfaceSeaTemperature, saved.SurfaceSea, n); Array.Copy(SurfaceSeaDeepTemperature, saved.SurfaceSeaDeep, n);
            Array.Copy(SurfaceIceTemperature, saved.SurfaceIce, n);
            saved.Scalars[0] = InitialWater; saved.Scalars[1] = Evaporated; saved.Scalars[2] = Precipitated;
            saved.Scalars[3] = Condensed; saved.Scalars[4] = Reevaporated; saved.Scalars[5] = LatentDryWorkJ;
            saved.Scalars[6] = PhaseResidualJ; saved.Scalars[7] = MaxCarrierMismatch; saved.Scalars[8] = MaxTransportCycles;
            saved.Sources = SourcesEnabled;
        }
        internal void Restore(Snapshot saved)
        {
            Array.Copy(saved.Vapor, Vapor, size); Array.Copy(saved.Cloud, Cloud, size);
            Array.Copy(saved.Rain, RainKg, n); Array.Copy(saved.Surface, SurfaceTemperature, n);
            Array.Copy(saved.SurfaceDeep, SurfaceDeepTemperature, n); Array.Copy(saved.SurfaceLand, SurfaceLandTemperature, n);
            Array.Copy(saved.SurfaceSea, SurfaceSeaTemperature, n); Array.Copy(saved.SurfaceSeaDeep, SurfaceSeaDeepTemperature, n);
            Array.Copy(saved.SurfaceIce, SurfaceIceTemperature, n);
            InitialWater = saved.Scalars[0]; Evaporated = saved.Scalars[1]; Precipitated = saved.Scalars[2];
            Condensed = saved.Scalars[3]; Reevaporated = saved.Scalars[4]; LatentDryWorkJ = saved.Scalars[5];
            PhaseResidualJ = saved.Scalars[6]; MaxCarrierMismatch = saved.Scalars[7]; MaxTransportCycles = (int)saved.Scalars[8];
            SourcesEnabled = saved.Sources;
        }
        internal void WriteCheckpoint(BinaryWriter w, Snapshot scratch)
        {
            Capture(scratch); AutodriveCheckpoint.WriteArray(w, scratch.Vapor); AutodriveCheckpoint.WriteArray(w, scratch.Cloud);
            AutodriveCheckpoint.WriteArray(w, scratch.Rain); AutodriveCheckpoint.WriteArray(w, scratch.Surface);
            AutodriveCheckpoint.WriteArray(w, scratch.Scalars); w.Write(scratch.Sources);
        }
        internal void ReadCheckpoint(BinaryReader r, Snapshot scratch)
        {
            AutodriveCheckpoint.ReadArray(r, scratch.Vapor); AutodriveCheckpoint.ReadArray(r, scratch.Cloud);
            AutodriveCheckpoint.ReadArray(r, scratch.Rain); AutodriveCheckpoint.ReadArray(r, scratch.Surface);
            AutodriveCheckpoint.ReadArray(r, scratch.Scalars); scratch.Sources = r.ReadBoolean();
            foreach (double[] field in new[] { scratch.Vapor, scratch.Cloud, scratch.Rain, scratch.Surface })
                foreach (double x in field) if (!AutodriveMath.Finite(x) || x < 0) throw new InvalidDataException("Invalid checkpoint moisture.");
            foreach (double x in scratch.Scalars) if (!AutodriveMath.Finite(x)) throw new InvalidDataException("Invalid moisture ledger.");
            if (scratch.Scalars[0] <= 0) throw new InvalidDataException("Invalid initial water inventory.");

            foreach (double[] field in new[] { scratch.SurfaceDeep, scratch.SurfaceLand, scratch.SurfaceSea, scratch.SurfaceSeaDeep, scratch.SurfaceIce })
                Array.Copy(scratch.Surface, field, n);
            Restore(scratch);
        }
    }

    internal sealed class AutodriveRollback
    {
        private readonly GlobalAtmosphereV2State dry;
        internal readonly MoistPhysics.Snapshot Moist;
        private double[] tracers;
        internal AutodriveRollback(GlobalAtmosphereV2DryCore core)
        { dry = new GlobalAtmosphereV2State(core.Mesh.CellCount, core.Mesh.EdgeCount); Moist = new MoistPhysics.Snapshot(core.Mesh.CellCount); }
        internal void Capture(GlobalAtmosphereV2DryCore core)
        { Copy(core.State, dry); core.Moisture.Capture(Moist); tracers = core.PassiveTracers?.Capture(); }
        internal void Restore(GlobalAtmosphereV2DryCore core)
        { Copy(dry, core.State); core.Moisture.Restore(Moist); if (tracers != null) core.PassiveTracers.Restore(tracers); core.ReconstructHydrostaticState(); }
        private static void Copy(GlobalAtmosphereV2State source, GlobalAtmosphereV2State target)
        {
            Array.Copy(source.SurfacePressurePascals, target.SurfacePressurePascals, source.SurfacePressurePascals.Length);
            Array.Copy(source.PotentialTemperatureKelvin, target.PotentialTemperatureKelvin, source.PotentialTemperatureKelvin.Length);
            Array.Copy(source.EdgeNormalWindMetersPerSecond, target.EdgeNormalWindMetersPerSecond, source.EdgeNormalWindMetersPerSecond.Length);
            target.ElapsedSeconds = source.ElapsedSeconds; target.FrameTick = source.FrameTick;
        }
    }
}
