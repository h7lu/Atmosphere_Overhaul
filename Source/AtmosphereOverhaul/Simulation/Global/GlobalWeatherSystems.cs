using System;
using System.IO;

namespace AtmosphereOverhaul.Simulation.Global
{

    public sealed class GlobalWeatherSystems
    {
        public const byte MarkerThunderstorm = 10;
        public const byte MarkerTornado = 11;
        public const int GasCount = 4;
        private const int FormatVersion = 4;

        public const float GasMin = 0.02f, GasMax = 20f;
        private static readonly float GasLogRange = (float)Math.Log(GasMax / GasMin);

        public int LineCount;
        public int[] LineStart = { 0 };
        public float[] LatitudeRadians = Array.Empty<float>(), LongitudeRadians = Array.Empty<float>();
        public float[] WarmEast = Array.Empty<float>(), WarmNorth = Array.Empty<float>();
        public sbyte[] Kind = Array.Empty<sbyte>();

        public int MarkerCount;
        public float[] MarkerLatitudeRadians = Array.Empty<float>(), MarkerLongitudeRadians = Array.Empty<float>();
        public byte[] MarkerKind = Array.Empty<byte>();

        public readonly int[][] GasTiles = new int[GasCount][];
        public readonly byte[][] GasValues = new byte[GasCount][];

        public int TrackCount;
        public int[] TrackId = Array.Empty<int>();
        public int[] TrackStart = { 0 };
        public float[] TrackLatitudeRadians = Array.Empty<float>(), TrackLongitudeRadians = Array.Empty<float>();
        public byte[] TrackCategory = Array.Empty<byte>();
        public float[] TrackWindKm = Array.Empty<float>(), TrackEyeKm = Array.Empty<float>();

        public static byte EncodeGas(float q)
        {
            if (!(q >= GasMin)) return 0;
            float t = (float)Math.Log(q / GasMin) / GasLogRange;
            return (byte)Math.Max(1, Math.Min(255, 1 + (int)Math.Round(t * 254)));
        }

        public static float DecodeGas(byte b) => b == 0 ? 0f : GasMin * (float)Math.Exp((b - 1) / 254f * GasLogRange);

                public float GasAt(int k, int tileId)
        {
            int[] tiles = GasTiles[k];
            if (tiles == null || tiles.Length == 0) return 0f;
            int i = Array.BinarySearch(tiles, tileId);
            return i >= 0 ? DecodeGas(GasValues[k][i]) : 0f;
        }

        public byte[] Serialize()
        {
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(FormatVersion);
                w.Write(LineCount);
                for (int i = 0; i <= LineCount; i++) w.Write(LineStart[i]);
                int points = LineStart[LineCount];
                for (int i = 0; i < points; i++)
                {
                    w.Write(LatitudeRadians[i]); w.Write(LongitudeRadians[i]); w.Write(WarmEast[i]); w.Write(WarmNorth[i]); w.Write(Kind[i]);
                }
                w.Write(MarkerCount);
                for (int i = 0; i < MarkerCount; i++)
                {
                    w.Write(MarkerLatitudeRadians[i]); w.Write(MarkerLongitudeRadians[i]); w.Write(MarkerKind[i]);
                }
                w.Write(GasCount);
                for (int k = 0; k < GasCount; k++)
                {
                    int count = GasTiles[k]?.Length ?? 0;
                    w.Write(count);
                    for (int i = 0; i < count; i++) w.Write(GasTiles[k][i]);
                    if (count > 0) w.Write(GasValues[k], 0, count);
                }
                w.Write(TrackCount);
                for (int i = 0; i < TrackCount; i++) w.Write(TrackId[i]);
                for (int i = 0; i <= TrackCount; i++) w.Write(TrackStart[i]);
                int trackPoints = TrackStart[TrackCount];
                for (int i = 0; i < trackPoints; i++)
                {
                    w.Write(TrackLatitudeRadians[i]); w.Write(TrackLongitudeRadians[i]); w.Write(TrackCategory[i]);
                }
                for (int i = 0; i < TrackCount; i++)
                {
                    w.Write(i < TrackWindKm.Length ? TrackWindKm[i] : 0f); w.Write(i < TrackEyeKm.Length ? TrackEyeKm[i] : 0f);
                }
                w.Flush();
                return stream.ToArray();
            }
        }

        public static GlobalWeatherSystems Deserialize(byte[] data)
        {
            if (data == null || data.Length < 12) return null;
            try
            {
                using (var r = new BinaryReader(new MemoryStream(data)))
                {
                    int version = r.ReadInt32();
                    if (version < 1 || version > FormatVersion) return null;
                    var result = new GlobalWeatherSystems { LineCount = r.ReadInt32() };
                    if (result.LineCount < 0 || result.LineCount > 100000) return null;
                    result.LineStart = new int[result.LineCount + 1];
                    for (int i = 0; i <= result.LineCount; i++) result.LineStart[i] = r.ReadInt32();
                    int points = result.LineStart[result.LineCount];
                    if (points < 0 || points > 10000000) return null;
                    result.LatitudeRadians = new float[points]; result.LongitudeRadians = new float[points];
                    result.WarmEast = new float[points]; result.WarmNorth = new float[points]; result.Kind = new sbyte[points];
                    for (int i = 0; i < points; i++)
                    {
                        result.LatitudeRadians[i] = r.ReadSingle(); result.LongitudeRadians[i] = r.ReadSingle();
                        result.WarmEast[i] = r.ReadSingle(); result.WarmNorth[i] = r.ReadSingle(); result.Kind[i] = r.ReadSByte();
                    }
                    result.MarkerCount = r.ReadInt32();
                    if (result.MarkerCount < 0 || result.MarkerCount > 100000) return null;
                    result.MarkerLatitudeRadians = new float[result.MarkerCount]; result.MarkerLongitudeRadians = new float[result.MarkerCount];
                    result.MarkerKind = new byte[result.MarkerCount];
                    for (int i = 0; i < result.MarkerCount; i++)
                    {
                        result.MarkerLatitudeRadians[i] = r.ReadSingle(); result.MarkerLongitudeRadians[i] = r.ReadSingle(); result.MarkerKind[i] = r.ReadByte();
                    }
                    if (version >= 2)
                    {
                        int gases = r.ReadInt32();
                        if (gases < 0 || gases > 64) return null;
                        for (int k = 0; k < gases; k++)
                        {
                            int count = r.ReadInt32();
                            if (count < 0 || count > 10000000) return null;
                            var tiles = new int[count];
                            for (int i = 0; i < count; i++) tiles[i] = r.ReadInt32();
                            byte[] values = count > 0 ? r.ReadBytes(count) : Array.Empty<byte>();
                            if (values.Length != count) return null;
                            if (k < GasCount) { result.GasTiles[k] = tiles; result.GasValues[k] = values; }
                        }
                    }
                    if (version >= 3)
                    {
                        int tracks = r.ReadInt32();
                        if (tracks < 0 || tracks > 10000) return null;
                        result.TrackCount = tracks;
                        result.TrackId = new int[tracks];
                        for (int i = 0; i < tracks; i++) result.TrackId[i] = r.ReadInt32();
                        result.TrackStart = new int[tracks + 1];
                        for (int i = 0; i <= tracks; i++) result.TrackStart[i] = r.ReadInt32();
                        int trackPoints = result.TrackStart[tracks];
                        if (trackPoints < 0 || trackPoints > 10000000) return null;
                        result.TrackLatitudeRadians = new float[trackPoints]; result.TrackLongitudeRadians = new float[trackPoints];
                        result.TrackCategory = new byte[trackPoints];
                        for (int i = 0; i < trackPoints; i++)
                        {
                            result.TrackLatitudeRadians[i] = r.ReadSingle(); result.TrackLongitudeRadians[i] = r.ReadSingle();
                            result.TrackCategory[i] = r.ReadByte();
                        }
                        result.TrackWindKm = new float[tracks]; result.TrackEyeKm = new float[tracks];
                        if (version >= 4)
                            for (int i = 0; i < tracks; i++) { result.TrackWindKm[i] = r.ReadSingle(); result.TrackEyeKm[i] = r.ReadSingle(); }
                    }
                    return result;
                }
            }
            catch (EndOfStreamException) { return null; }
        }
    }
}
