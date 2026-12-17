using System;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public static class AtmosphereScribeUtility
    {
                public static byte[] EncodeInt16(float[] source, float minVal, float maxVal)
        {
            if (source == null || source.Length == 0)
            {
                return new byte[0];
            }

            float invRange = 1f / (maxVal - minVal);
            byte[] bytes = new byte[source.Length * 2];

            for (int i = 0; i < source.Length; i++)
            {
                float t = (source[i] - minVal) * invRange;
                if (t < 0f) t = 0f;
                else if (t > 1f) t = 1f;

                int q = (int)(t * 65535f) - 32768;
                short s = q < -32768 ? (short)-32768 : q > 32767 ? (short)32767 : (short)q;

                int bi = i * 2;
                bytes[bi]     = (byte)s;
                bytes[bi + 1] = (byte)((ushort)s >> 8);
            }

            return bytes;
        }

                public static void DecodeInt16(byte[] bytes, float[] target, float minVal, float maxVal)
        {
            if (bytes == null || target == null)
            {
                return;
            }

            float range = maxVal - minVal;
            int count = Math.Min(target.Length, bytes.Length / 2);

            for (int i = 0; i < count; i++)
            {
                int bi = i * 2;
                short s = (short)(bytes[bi] | (bytes[bi + 1] << 8));
                target[i] = ((float)(s + 32768) / 65535f) * range + minVal;
            }
        }

                public static void LookFieldInt16(ref byte[] bytes, float[] field,
                                          string label, float minVal, float maxVal)
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                bytes = field != null ? EncodeInt16(field, minVal, maxVal) : null;
            }

            DataExposeUtility.LookByteArray(ref bytes, label);
        }

        public static void LookFieldByte(ref byte[] bytes, byte[] field, string label)
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                if (field == null) bytes = null;
                else
                {
                    bytes = new byte[field.Length];
                    Array.Copy(field, bytes, field.Length);
                }
            }
            DataExposeUtility.LookByteArray(ref bytes, label);
        }
    }
}
