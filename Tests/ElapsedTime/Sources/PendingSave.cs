using System;
using System.Linq;

partial class Cases
{
    static void CheckPendingSave()
    {
        var live = OfferStart();
        live.Offer(906);
        Check(live.ReserveInputs());
        Find.TickManager.TicksGame = 908;
        Check(live.UnregisterContinuousSource(live.continuousSources[1].Owner, 1));
        live.Offer(912);
        Check(live.ReserveInputs() && live.reserved.First().Rates.Count == 1 &&
            live.reserved.Last().Rates.Count == 0);
        Find.TickManager.TicksGame = 913;
        Check(live.TryPair(28, 7, 8));
        live.pendingPointVolumes.Add(26, 9);
        Find.TickManager.Paused = true;

        var bytes = live.PackPendingOffers(live.reserved, Capacity, 900, 912, 0);
        Check(bytes != null && live.reserved.Count == 2 && !live.reserved.First().Claimed);
        Check(live.PackPendingOffers(live.reserved, 1, 900, 912, 0) == null);
        var data = bytes.Take(bytes.Length - DigestBytes).ToArray();
        int first = 32 + live.PartialMaskByteCount;
        void Refuse(int offset, int value)
        {
            var bad = (byte[])data.Clone();
            BitConverter.GetBytes(value).CopyTo(bad, offset);
            Check(live.ReadPendingOffers(SealPayload(bad), Capacity, 900, 912, 0) == null);
        }
        Refuse(4, 88);
        Refuse(28, -1);
        Refuse(first, 901);
        Refuse(first + 4, 912);
        Refuse(first + 8, int.MaxValue);
        Refuse(first + 12, -1);
        Refuse(first + 16, int.MaxValue);
        Refuse(first + 20, 55);
        Refuse(first + 24, Bits(float.NaN));
        Refuse(first + 48, BitConverter.ToInt32(data, first + 20));
        int point = first + 20 + 28 * live.reserved.First().Cells.Count + 12;
        Refuse(point + 8, BitConverter.ToInt32(data, point));
        Check(live.ReadPendingOffers(SealPayload(data.Take(data.Length - 1).ToArray()), Capacity, 900, 912, 0) == null);
        Check(live.ReadPendingOffers(SealPayload(data.Concat(new byte[] { 0 }).ToArray()), Capacity, 900, 912, 0) == null);
        Check(live.ReadPendingOffers(bytes, Capacity, 900, 912, 1) == null);
        var corrupt = (byte[])bytes.Clone();
        corrupt[17] ^= 1;
        Check(live.ReadPendingOffers(corrupt, Capacity, 900, 912, 0) == null);
        Check(live.PackPendingOffers(live.reserved, Capacity, 900, 912, 0).SequenceEqual(bytes));

        // Only the detached tail owner uses the last observed boundary as
        // its anchor. Do not advance live committed time or claim the queue.
        var tail = new Cases(width: 11, height: 5) {
            committedTick = 912, incomingTemperatureDeltas = (float[])live.incomingTemperatureDeltas.Clone(),
            incomingMoistureDeltas = (float[])live.incomingMoistureDeltas.Clone()
        };
        tail.engine.Mist = new Engine.Field(55);
        foreach (var pair in live.pendingPointVolumes) tail.pendingPointVolumes.Add(pair.Key, pair.Value);
        var open = tail.CapturePartialWindow(913, true, true, true);
        Check(open != null && live.committedTick == 900 && live.pendingPointVolumes[26] == 9);
        var copy = new Cases(width: 11, height: 5) {
            committedTick = 912, incomingTemperatureDeltas = new float[55], incomingMoistureDeltas = new float[55]
        };
        copy.engine.Mist = new Engine.Field(55);
        copy.engine.heat[28] = 18;
        copy.engine.ObstacleMask[2] = 0;
        Check(copy.ReadPendingOffers(bytes, Capacity, 900, 912, 0) == null);
        copy.engine.ObstacleMask[2] = 1;
        var pending = copy.ReadPendingOffers(bytes, Capacity, 900, 912, 0);
        Check(pending != null && copy.PackPendingOffers(pending, Capacity, 900, 912, 0).SequenceEqual(bytes));
#if RW17_SCRIBE
        CheckPendingScribe(copy, bytes, open);
#endif
        Check(copy.RestorePartialWindow(open, 913, true) && !copy.RestorePartialWindow(open, 913, true));
        // Install into the test receiver only after both sections validate.
        copy.committedTick = 900;
        foreach (var cut in pending) copy.reserved.Enqueue(cut);
        Find.TickManager.Paused = false;
        foreach (var end in new[] { 906, 912, 918 })
        {
            if (end == 918)
            {
                Find.TickManager.TicksGame = 918;
                Check(live.ReserveInputs() && copy.ReserveInputs());
            }
            var head = copy.reserved.First();
            Check(live.StageOldest(0) && copy.StageOldest(0));
            Check(!copy.ValidPendingCut(head, end - 6, 0));
            live.Deliver(); copy.Deliver();
            Check(!copy.TryDeliver() && copy.committedTick == end &&
                copy.OfferResult().SequenceEqual(live.OfferResult()) &&
                copy.pendingPointVolumes.SequenceEqual(live.pendingPointVolumes));
        }
        Check(copy.reserved.Count == 0 && copy.pendingPointVolumes.Count == 0);
        Console.WriteLine("PASS two pending cuts, removed producer, point order, open tail and exact gas replay");
    }
}
