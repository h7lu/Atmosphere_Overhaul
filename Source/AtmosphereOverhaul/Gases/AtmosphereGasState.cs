using System.Collections.Generic;

namespace AtmosphereOverhaul.Gases
{
    public sealed class AtmosphereGasState
    {
        public readonly AtmosphereGasDef Def;
        public readonly float[] Density;
        public readonly List<AtmosphereGasWorker> Workers;

        internal float[] SourceDensityBuffer;
        internal float[] ScratchBuffer;
        internal float[] AlternateBuffer;
        internal uint[] SnapshotPackedBuffer;
        internal ulong[] ActiveBuckets;
        internal ulong[] WorkBuckets;
        internal ulong[] DirtyBuckets;

        public AtmosphereGasState(AtmosphereGasDef def, int size)
        {
            Def = def;
            Density = new float[size];
            Workers = new List<AtmosphereGasWorker>();
        }

        internal void EnsureBuffers(int size, int bucketCount)
        {
            if (SourceDensityBuffer == null || SourceDensityBuffer.Length != size)
            {
                SourceDensityBuffer = new float[size];
                ScratchBuffer = new float[size];
                AlternateBuffer = new float[size];
                SnapshotPackedBuffer = new uint[size];
            }

            if (ActiveBuckets == null || ActiveBuckets.Length != bucketCount)
            {
                ActiveBuckets = new ulong[bucketCount];
                WorkBuckets = new ulong[bucketCount];
                DirtyBuckets = new ulong[bucketCount];
            }
        }
    }
}
