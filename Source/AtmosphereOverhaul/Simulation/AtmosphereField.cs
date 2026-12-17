using System;

namespace AtmosphereOverhaul.Simulation
{
    public sealed class AtmosphereField
    {
        public AtmosphereField(int length)
        {
            if (length <= 0)
            {
                throw new ArgumentOutOfRangeException("length");
            }

            Length = length;
            Read = new float[length];
            Write = new float[length];
            Snapshot = new float[length];
        }

        public int Length { get; private set; }

        public float[] Read { get; private set; }

        public float[] Write { get; private set; }

        public float[] Snapshot { get; private set; }

        public void SwapReadWrite()
        {
            float[] previousRead = Read;
            Read = Write;
            Write = previousRead;
        }

        public void Clear()
        {
            Array.Clear(Read, 0, Length);
            Array.Clear(Write, 0, Length);
            Array.Clear(Snapshot, 0, Length);
        }

        public void PublishSnapshot()
        {
            Array.Copy(Read, Snapshot, Length);
        }
    }
}
