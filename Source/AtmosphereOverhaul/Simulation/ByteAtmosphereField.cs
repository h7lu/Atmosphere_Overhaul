using System;

namespace AtmosphereOverhaul.Simulation
{
        public sealed class ByteAtmosphereField
    {
        public ByteAtmosphereField(int length, byte initialValue)
        {
            if (length <= 0) throw new ArgumentOutOfRangeException("length");
            Length = length;
            Read = new byte[length];
            Write = new byte[length];
            Snapshot = new byte[length];
            Fill(initialValue);
        }

        public int Length { get; private set; }
        public byte[] Read { get; private set; }
        public byte[] Write { get; private set; }
        public byte[] Snapshot { get; private set; }

        public void SwapReadWrite()
        {
            byte[] oldRead = Read;
            Read = Write;
            Write = oldRead;
        }

        public void Fill(byte value)
        {
            for (int i = 0; i < Length; i++)
            {
                Read[i] = value;
                Write[i] = value;
                Snapshot[i] = value;
            }
        }

        public void PublishSnapshot()
        {
            Array.Copy(Read, Snapshot, Length);
        }
    }
}
