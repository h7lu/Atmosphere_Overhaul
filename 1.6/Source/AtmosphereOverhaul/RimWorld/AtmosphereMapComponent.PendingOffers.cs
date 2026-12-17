#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        // Saved input section of a pending cut only. The outer checkpoint owns the physical
        // fields, devices, sampled environment, open tail and publication.
        private const int PendingMagic = 0x31514f41;
        private const int PendingOxygenOperationsMagic = 0x32514f41;
        // The operations layout plus, per cut, source oxygen, queued
        // velocity and source target wind. Written only when some cut has one,
        // so other queues keep their older magic. Older builds reject it.
        private const int PendingSourceChannelsMagic = 0x33514f41;
        private const int PendingHeaderBytes = 8 * sizeof(int), PendingCutHeaderBytes = 5 * sizeof(int);

        // Older layouts keep their exact bound; only the new section adds room.
        private long PendingOffersByteLimit(int limit, bool sourceChannels = true) => PendingHeaderBytes + PartialMaskByteCount + DigestBytes +
            limit * (PendingCutHeaderBytes + 36L * engine.Size + 12L * 1024 +
                (sourceChannels ? 3L * sizeof(int) + 8L * 1024 + 12L * engine.Size + 16L * 1024 : 0));

        private static long SourceChannelBytes(IntervalOffers cut) => 3L * sizeof(int) +
            8L * (cut.RateOxygen?.Count ?? 0) + 12L * (cut.Velocity?.Count ?? 0) + 16L * (cut.Wind?.Count ?? 0);

        private bool ValidPendingCut(IntervalOffers cut, int start, int generation)
        {
            if (cut == null || cut.Claimed || cut.Generation != generation ||
                cut.End <= start || cut.End - start != PartialInterval ||
                cut.Cells.Count > engine.Size || cut.Rates.Count > 1024 ||
                cut.PointCells == null || cut.PointVolumes?.Length != cut.PointCells.Length ||
                cut.PointCells.Length > engine.Size ||
                cut.OxygenOperations?.Any(operation => !ValidOxygenOperation(operation)) == true) return false;
            int previous = -1;
            foreach (var item in cut.Cells)
            {
                if (item.cell <= previous || !ValidAdditiveCell(item.cell, item.oxygen) ||
                    !CanReserveTerm(item.heat) || !CanReserveTerm(item.water) ||
                    !CanReserveTerm(item.mist)) return false;
                if ((Bits(item.mist) | Bits(item.weight) | Bits(item.mix)) != 0)
                {
                    if (!ValidRelease(item.cell, item.mist, item.weight, item.mix)) return false;
                }
                else if ((Bits(item.heat) | Bits(item.water) | Bits(item.oxygen)) == 0) return false;
                previous = item.cell;
            }
            // Multiple producers may have contributed to one cell. Preserve
            // the original sequence and amounts, even after deregistration.
            foreach (var rate in cut.Rates)
                if (!ValidPoint(rate.cell, rate.heat) || !CanReserveTerm(rate.heat) ||
                    !CanReserveTerm(rate.water)) return false;
            var seen = new HashSet<int>();
            for (int i = 0; i < cut.PointCells.Length; i++)
                if (!ValidPoint(cut.PointCells[i], cut.PointVolumes[i]) ||
                    !seen.Add(cut.PointCells[i])) return false;
            if (cut.RateOxygen?.Count > 1024 || cut.Wind?.Count > 1024 || cut.Velocity?.Count > engine.Size) return false;
            if (cut.RateOxygen != null)
                foreach (var rate in cut.RateOxygen)
                    if (!ValidPoint(rate.cell, rate.oxygen) || rate.oxygen == 0 || !CanReserveTerm(rate.oxygen)) return false;
            previous = -1;
            if (cut.Velocity != null)
                foreach (var item in cut.Velocity)
                {
                    if (item.cell <= previous || !ValidAdditiveCell(item.cell, item.vx) || !IsFinite(item.vz) ||
                        (Bits(item.vx) | Bits(item.vz)) == 0 || !CanReserveTerm(item.vx) || !CanReserveTerm(item.vz)) return false;
                    previous = item.cell;
                }
            if (cut.Wind != null)
                foreach (var item in cut.Wind)
                    if (!ValidPoint(item.cell, item.target.x) || !IsFinite(item.target.y) ||
                        !(item.blend > 0f && item.blend <= 1f)) return false;
            return true;
        }

        private byte[] PackPendingOffers(Queue<IntervalOffers> pending, int limit,
            int committed, int observed, int generation)
        {
            if (pending == null || committed < 0 || generation < 0 || pending.Count > limit ||
                observed - (long)committed != (long)pending.Count * PartialInterval) return null;
            bool sourceChannels = pending.Any(cut => cut?.HasSourceChannels == true);
            bool hasOperations = sourceChannels || pending.Any(cut => cut?.OxygenOperations?.Count > 0);
            long byteLimit = PendingOffersByteLimit(limit, sourceChannels);
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream, PartialEncoding))
            {
                int magic = sourceChannels ? PendingSourceChannelsMagic : hasOperations ? PendingOxygenOperationsMagic : PendingMagic;
                foreach (int v in new[] { magic, partialMapId, engine.Width, engine.Height,
                    committed, observed, generation, pending.Count }) w.Write(v);
                for (int i = 0; i < PartialMaskByteCount; i++)
                {
                    int mask = PartialMaskBits(i * 8);
                    if (mask < 0) return null;
                    w.Write((byte)mask);
                }
                int start = committed;
                foreach (var cut in pending)
                {
                    if (!ValidPendingCut(cut, start, generation)) return null;
                    long operationsBytes = (hasOperations ? OxygenOperationsBytes(cut.OxygenOperations) : 0) +
                        (sourceChannels ? SourceChannelBytes(cut) : 0);
                    if (stream.Position + PendingCutHeaderBytes + DigestBytes + 28L * cut.Cells.Count +
                        12L * cut.Rates.Count + 8L * cut.PointCells.Length + operationsBytes > byteLimit) return null;
                    w.Write(start); w.Write(cut.End);
                    w.Write(cut.Cells.Count); w.Write(cut.Rates.Count); w.Write(cut.PointCells.Length);
                    foreach (var c in cut.Cells)
                    {
                        w.Write(c.cell); w.Write(c.heat); w.Write(c.water); w.Write(c.oxygen);
                        w.Write(c.mist); w.Write(c.weight); w.Write(c.mix);
                    }
                    foreach (var rate in cut.Rates)
                    { w.Write(rate.cell); w.Write(rate.heat); w.Write(rate.water); }
                    for (int i = 0; i < cut.PointCells.Length; i++)
                    { w.Write(cut.PointCells[i]); w.Write(cut.PointVolumes[i]); }
                    // In the new version every cut has an operation count, even when empty.
                    if (hasOperations) WriteOxygenOperations(w, cut.OxygenOperations);
                    if (sourceChannels)
                    {
                        w.Write(cut.RateOxygen?.Count ?? 0);
                        if (cut.RateOxygen != null) foreach (var rate in cut.RateOxygen) { w.Write(rate.cell); w.Write(rate.oxygen); }
                        w.Write(cut.Velocity?.Count ?? 0);
                        if (cut.Velocity != null) foreach (var item in cut.Velocity) { w.Write(item.cell); w.Write(item.vx); w.Write(item.vz); }
                        w.Write(cut.Wind?.Count ?? 0);
                        if (cut.Wind != null)
                            foreach (var item in cut.Wind)
                            { w.Write(item.cell); w.Write(item.target.x); w.Write(item.target.y); w.Write(item.blend); }
                    }
                    start = cut.End;
                }
                return SealPayload(stream.ToArray());
            }
        }

        // Parse into a new owner. Never clear the existing queue on a failed load.
        private Queue<IntervalOffers> ReadPendingOffers(byte[] data, int limit,
            int committed, int observed, int generation)
        {
            if (data == null || limit < 0 || committed < 0 || generation < 0 || observed < committed ||
                data.Length < PendingHeaderBytes + PartialMaskByteCount + DigestBytes ||
                data.Length > PendingOffersByteLimit(limit)) return null;
            var bytes = (byte[])data.Clone();
            int size = bytes.Length - DigestBytes;
            if (!SHA256.HashData(bytes.AsSpan(0, size)).AsSpan().SequenceEqual(bytes.AsSpan(size))) return null;
            using (var stream = new MemoryStream(bytes, 0, size, false))
            using (var r = new BinaryReader(stream, PartialEncoding))
            {
                int magic = r.ReadInt32();
                bool sourceChannels = magic == PendingSourceChannelsMagic;
                bool hasOperations = magic == PendingOxygenOperationsMagic || sourceChannels;
                if ((magic != PendingMagic && !hasOperations) ||
                    (!sourceChannels && data.Length > PendingOffersByteLimit(limit, false))) return null;
                foreach (int expected in new[] { partialMapId, engine.Width, engine.Height,
                    committed, observed, generation })
                    if (r.ReadInt32() != expected) return null;
                int count = r.ReadInt32();
                if ((uint)count > limit || observed - committed != (long)count * PartialInterval) return null;
                for (int i = 0; i < PartialMaskByteCount; i++)
                    if (r.ReadByte() != PartialMaskBits(i * 8)) return null;
                var pending = new Queue<IntervalOffers>();
                int start = committed;
                bool foundOperations = false, foundChannels = false;
                int Count(long width, long max)
                {
                    if (size - stream.Position < sizeof(int)) return -1;
                    int n = r.ReadInt32();
                    return n < 0 || n > max || n * width > size - stream.Position ? -1 : n;
                }
                for (int k = 0; k < count; k++)
                {
                    if (size - stream.Position < PendingCutHeaderBytes || r.ReadInt32() != start) return null;
                    var cut = new IntervalOffers { End = r.ReadInt32(), Generation = generation };
                    int cells = r.ReadInt32(), rates = r.ReadInt32(), points = r.ReadInt32();
                    if ((uint)cells > engine.Size || (uint)rates > 1024 || (uint)points > engine.Size ||
                        28L * cells + 12L * rates + 8L * points > size - stream.Position) return null;
                    for (int i = 0; i < cells; i++)
                        cut.Cells.Add((r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
                            r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                    for (int i = 0; i < rates; i++)
                        cut.Rates.Add((r.ReadInt32(), r.ReadSingle(), r.ReadSingle()));
                    cut.PointCells = new int[points];
                    cut.PointVolumes = new float[points];
                    for (int i = 0; i < points; i++)
                    { cut.PointCells[i] = r.ReadInt32(); cut.PointVolumes[i] = r.ReadSingle(); }
                    if (hasOperations)
                    {
                        long available = size - stream.Position - (count - k - 1L) * (PendingCutHeaderBytes + sizeof(int)) -
                            (sourceChannels ? (count - k) * 3L * sizeof(int) : 0);
                        if (!ReadOxygenOperations(r, available, out cut.OxygenOperations)) return null;
                        foundOperations |= cut.OxygenOperations != null;
                    }
                    if (sourceChannels)
                    {
                        int n0 = Count(8, 1024);
                        if (n0 < 0) return null;
                        if (n0 > 0) cut.RateOxygen = new List<(int, float)>(n0);
                        for (int i = 0; i < n0; i++) cut.RateOxygen.Add((r.ReadInt32(), r.ReadSingle()));
                        int n1 = Count(12, engine.Size);
                        if (n1 < 0) return null;
                        if (n1 > 0) cut.Velocity = new List<(int, float, float)>(n1);
                        for (int i = 0; i < n1; i++) cut.Velocity.Add((r.ReadInt32(), r.ReadSingle(), r.ReadSingle()));
                        int n2 = Count(16, 1024);
                        if (n2 < 0) return null;
                        for (int i = 0; i < n2; i++)
                            cut.AddWind(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        foundChannels |= cut.HasSourceChannels;
                    }
                    if (!ValidPendingCut(cut, start, generation)) return null;
                    pending.Enqueue(cut);
                    start = cut.End;
                }
                // Each version is canonical: a newer magic only when its data is present.
                return stream.Position == size && start == observed &&
                    (sourceChannels ? foundChannels : !hasOperations || foundOperations) ? pending : null;
            }
        }
    }
}
#endif
