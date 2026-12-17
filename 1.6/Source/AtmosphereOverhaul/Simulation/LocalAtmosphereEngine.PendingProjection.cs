#if RW17
using System;
using System.IO;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        // Wall exchange runs after pressure storage. The next projection
        // consumes both numerators, but only expansion is subtracted from
        // the adiabatic mass change. Keep their original cells and units.
        internal bool WritePendingProjection(BinaryWriter writer)
        {
            if ((wallLeakVolume != null && wallLeakVolume.Length != Size) ||
                (thermalExpansion != null && thermalExpansion.Length != Size) ||
                (wallLeakAny && wallLeakVolume == null) || (thermalExpansionAny && thermalExpansion == null))
                return false;
            long start = writer.BaseStream.Position;
            int count = 0;
            writer.Write(count);
            for (int i = 0; i < Size; i++)
            {
                float wall = wallLeakVolume?[i] ?? 0f, heat = thermalExpansion?[i] ?? 0f;
                if (wall == 0f && heat == 0f) continue;
                if (!float.IsFinite(wall) || !float.IsFinite(heat) ||
                    (wall != 0f && !wallLeakAny) || (heat != 0f && !thermalExpansionAny)) return false;
                writer.Write(i);
                writer.Write(wall);
                writer.Write(heat);
                count++;
            }
            long end = writer.BaseStream.Position;
            writer.BaseStream.Position = start;
            writer.Write(count);
            writer.BaseStream.Position = end;
            return true;
        }

        internal (float[] wall, float[] heat) ReadPendingProjection(BinaryReader reader)
        {
            int count = reader.ReadInt32(), previous = -1;
            if ((uint)count > Size || 12L * count > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException();
            float[] walls = null, expansion = null;
            for (int n = 0; n < count; n++)
            {
                int cell = reader.ReadInt32();
                float wall = reader.ReadSingle(), heat = reader.ReadSingle();
                if (cell <= previous || cell >= Size || (wall == 0f && heat == 0f) ||
                    !float.IsFinite(wall) || !float.IsFinite(heat)) throw new InvalidDataException();
                if (wall != 0f)
                {
                    if (walls == null) walls = new float[Size];
                    walls[cell] = wall;
                }
                if (heat != 0f)
                {
                    if (expansion == null) expansion = new float[Size];
                    expansion[cell] = heat;
                }
                previous = cell;
            }
            return (walls, expansion);
        }

        internal bool CanReceiveProjection() => !wallLeakAny && !thermalExpansionAny &&
            (wallLeakVolume == null || Array.TrueForAll(wallLeakVolume, v => v == 0f)) &&
            (thermalExpansion == null || Array.TrueForAll(thermalExpansion, v => v == 0f));

        // The paused owner checks the receiver before committing any input.
        internal void InstallPendingProjection((float[] wall, float[] heat) pending)
        {
            wallLeakVolume = pending.wall;
            thermalExpansion = pending.heat;
            wallLeakAny = wallLeakVolume != null;
            thermalExpansionAny = thermalExpansion != null;
        }
    }
}
#endif
