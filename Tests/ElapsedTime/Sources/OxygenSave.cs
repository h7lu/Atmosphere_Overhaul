using System;
using System.Linq;

partial class Cases
{
    static void CheckOxygenSave()
    {
        CheckPendingEnvironment(orderedOxygen: true);
        CheckOxygenOwnershipBoundary();
        CheckMixedVersionOxygenCuts();
        const int cell = 26;
        Cases Fresh() => new Cases(width: 11, height: 5) {
            recovery = new NormalRecovery(), incomingTemperatureDeltas = new float[55],
            incomingMoistureDeltas = new float[55], committedTick = 906
        };
        var live = Fresh();
        live.committedTick = 900;
        Find.TickManager.Paused = false;
        Find.TickManager.TicksGame = 906;
        live.MixReleasedGasCore(cell, .5f, 100, 20);
        Check(live.ReserveInputs());
        var packed = live.PackPendingOffers(live.reserved, Capacity, 900, 906, 0);
        var cut = live.reserved.Dequeue();
        Check(BitConverter.ToInt32(packed) == PendingOxygenOperationsMagic);
        live.ApplyOffers(cut, 900, 0);
        live.committedTick = 906;
        Check(live.engine.Oxygen.Read[cell] == 60 && live.engine.PausedOxygenResidual(cell) == .5f);

        // Reload after the first delivery, with both an addition and a
        // replacement still unsealed. Only the byte grid is external.
        Find.TickManager.Paused = true;
        Find.TickManager.TicksGame = 907;
        live.QueueOxygenDeltaLocked(cell, 10, 55);
        live.MixReleasedGasCore(cell, .5f, 100, 20);
        var raw = live.CapturePartialWindow(907, true, true);
        var wrapped = live.CapturePartialWindow(907, true, true, true);
        Check(BitConverter.ToInt32(raw) == OxygenOperationsPartialMagic);
        var cold = Fresh();
        live.engine.Oxygen.Read.CopyTo(cold.engine.Oxygen.Read, 0);
        Check(cold.RestorePartialWindow(wrapped, 907, true) && !cold.RestorePartialWindow(wrapped, 907, true));
        Check(cold.CapturePartialWindow(907, true, true, true).SequenceEqual(wrapped));
        Find.TickManager.TicksGame = 912;
        Find.TickManager.Paused = false;
        foreach (var owner in new[] { live, cold })
        {
            Check(owner.ReserveInputs() && owner.incomingOxygenOperations == null);
            var next = owner.reserved.Dequeue();
            owner.ApplyOffers(next, 906, 0);
            try { owner.ApplyOffers(next, 906, 0); throw new Exception("Oxygen cut replayed"); }
            catch (InvalidOperationException) { }
            Check(owner.engine.Oxygen.Read[cell] == 85 && owner.engine.PausedOxygenResidual(cell) == .25f);
        }

        // Recompute digests to exercise structural checks independently of the checksum.
        Find.TickManager.Paused = true;
        Find.TickManager.TicksGame = 907;
        var target = Fresh();
        byte[] Alter(byte[] source, int fromEnd, int bits)
        {
            var body = source.Take(source.Length - DigestBytes).ToArray();
            BitConverter.GetBytes(bits).CopyTo(body, body.Length - fromEnd);
            return SealPayload(body);
        }
        foreach (var (offset, bits) in new[] { (4, Bits(float.NaN)), (4, Bits(1.5f)), (4, Bits(-.5f)),
            (8, Bits(-1f)), (8, Bits(101f)), (12, 55), (12, -1) })
        {
            Check(!target.RestorePartialWindow(Alter(raw, offset, bits), 907, true));
            Check(target.ReadPendingOffers(Alter(packed, offset, bits), Capacity, 900, 906, 0) == null);
        }
        Check(!target.RestorePartialWindow(Alter(raw, 28, int.MaxValue), 907, true));
        Check(target.ReadPendingOffers(Alter(packed, 16, int.MaxValue), Capacity, 900, 906, 0) == null);
        Check(!target.partialRestored && target.incomingOxygenOperations == null && target.engine.Oxygen.Read[cell] == 21);

        // An old additive delta survives, including when followed by a new replacement.
        target.incomingOxygenDeltas = new float[55];
        target.incomingOxygenDeltas[cell] = 10;
        var historical = target.CapturePartialWindow(907, true, true);
        var old = Fresh();
        Check(BitConverter.ToInt32(historical) == OxygenPartialMagic && old.RestorePartialWindow(historical, 907, true));
        old.MixReleasedGasCore(cell, .5f, 100, 20);
        Find.TickManager.Paused = false;
        Find.TickManager.TicksGame = 912;
        Check(old.ReserveInputs());
        old.ApplyOffers(old.reserved.Dequeue(), 906, 0);
        Check(old.engine.Oxygen.Read[cell] == 66 && old.engine.PausedOxygenResidual(cell) == -.5f);

        var full = Fresh();
        Find.TickManager.Paused = true;
        Find.TickManager.TicksGame = 907;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int n = 0; n < 1024; n++) full.QueueOxygenDeltaLocked(cell, .125f, 55);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(full.CapturePartialWindow(907, true, true) == null && full.incomingOxygenOperations.Count == 1024);
        Find.TickManager.TicksGame = 912;
        for (int n = 0; n < 1024; n++) full.QueueOxygenDeltaLocked(cell, -.125f, 55);
        Check(full.ReserveInputs() && full.PackPendingOffers(full.reserved, 1, 906, 912, 0) == null &&
            full.reserved.Peek().OxygenOperations.Count == 2048 && !full.reserved.Peek().Claimed);
        full.ApplyOffers(full.reserved.Dequeue(), 906, 0);
        Check(full.engine.Oxygen.Read[cell] == 0 && full.engine.PausedOxygenResidual(cell) == 0);
        Console.WriteLine($"PASS ordered oxygen reload, prefix, malformed and oversized refusal; 1024 appends allocated {allocated} bytes");
        Find.TickManager.Paused = false;
    }

    // A candidate build can run the ordinary scheduler before opt-in.
    // Its shadow of the previous cut must never be replayed on admission.
    static void CheckOxygenOwnershipBoundary()
    {
        const int cell = 26;
        var owner = new Cases(width: 11, height: 5) { committedTick = 900 };
        owner.engine.Oxygen.Read[cell] = owner.engine.Oxygen.Snapshot[cell] = 50;
        Find.TickManager.Paused = false;
        Find.TickManager.TicksGame = 900;
        owner.EnqueueOxygenExternalDelta(cell, 80);
        owner.EnqueueOxygenExternalDelta(cell, -80);
        Check(owner.firstCutOxygen.Count == 2 && owner.incomingOxygenDeltas[cell] == 0);
        owner.DrainExternalIncomingDeltasUnsafe();
        Check(owner.engine.Oxygen.Read[cell] == 50 && owner.firstCutOxygen.Count == 0);
        Find.TickManager.TicksGame = 906;
        owner.MixReleasedGasCore(cell, .5f, 100, 20);
        owner.RequireFirstRecoveryInputs(900, 906);
        owner.ActivateRecoveryOxygen();
        owner.recovery = new NormalRecovery();
        Check(owner.ReserveInputs() && owner.incomingOxygenOperations == null);
        var cut = owner.reserved.Dequeue();
        Check(cut.OxygenOperations.Count == 1);
        owner.ApplyOffers(cut, 900, 0);
        Check(owner.engine.Oxygen.Read[cell] == 75 && owner.engine.PausedOxygenResidual(cell) == 0);
        Console.WriteLine("PASS ordinary oxygen drain then first Recovery cut; no shadow replay");
    }

    // New pending envelopes may contain old additive-only cuts followed by
    // ordered cuts. Exercise the zero operation count on an older cut,
    // cross-cell interleaving and bit-preserving reload before either applies.
    static void CheckMixedVersionOxygenCuts()
    {
        const int a = 26, b = 28;
        Cases Fresh() => new Cases(width: 11, height: 5) {
            committedTick = 900, recovery = new NormalRecovery(),
            incomingTemperatureDeltas = new float[55], incomingMoistureDeltas = new float[55]
        };
        var live = Fresh();
        live.engine.Oxygen.Read[a] = 20;
        live.engine.Oxygen.Read[b] = 40;
        live.incomingOxygenDeltas = new float[55];
        live.incomingOxygenDeltas[a] = 10;
        live.incomingOxygenDeltas[b] = -5;
        Find.TickManager.Paused = false;
        Find.TickManager.TicksGame = 906;
        Check(live.ReserveInputs());
        var oldPayload = live.PackPendingOffers(live.reserved, Capacity, 900, 906, 0);
        Check(oldPayload != null && BitConverter.ToInt32(oldPayload) == PendingMagic);
        var oldCut = live.ReadPendingOffers(oldPayload, Capacity, 900, 906, 0);
        Check(oldCut != null && oldCut.Peek().OxygenOperations == null);
        live.reserved.Clear();
        live.reserved.Enqueue(oldCut.Dequeue());
        live.MixReleasedGasCore(a, .5f, 100, 20);
        live.MixReleasedGasCore(b, .5f, 0, 20);
        live.EnqueueOxygenExternalDelta(a, 10);
        live.MixReleasedGasCore(a, .5f, 100, 20);
        live.EnqueueOxygenExternalDelta(b, 2);
        live.MixReleasedGasCore(b, .5f, 60, 20);
        Find.TickManager.TicksGame = 912;
        Check(live.ReserveInputs());
        var packed = live.PackPendingOffers(live.reserved, Capacity, 900, 912, 0);
        Check(packed != null && BitConverter.ToInt32(packed) == PendingOxygenOperationsMagic);
        var cold = Fresh();
        live.engine.Oxygen.Read.CopyTo(cold.engine.Oxygen.Read, 0);
        var restored = cold.ReadPendingOffers(packed, Capacity, 900, 912, 0);
        Check(restored != null && restored.Count == 2 && restored.Peek().OxygenOperations == null &&
            restored.Last().OxygenOperations.Count == 6 &&
            cold.PackPendingOffers(restored, Capacity, 900, 912, 0).SequenceEqual(packed));
        foreach (var cut in restored) cold.reserved.Enqueue(cut);
        foreach (var owner in new[] { live, cold })
        {
            var first = owner.reserved.Dequeue();
            owner.ApplyOffers(first, 900, 0);
            Check(owner.engine.Oxygen.Read[a] == 30 && owner.engine.Oxygen.Read[b] == 35);
            var second = owner.reserved.Dequeue();
            owner.ApplyOffers(second, 906, 0);
            Check(owner.engine.Oxygen.Read[a] == 88 && owner.engine.PausedOxygenResidual(a) == -.5f &&
                owner.engine.Oxygen.Read[b] == 40 && owner.engine.PausedOxygenResidual(b) == -.25f &&
                owner.engine.Oxygen.Read[27] == 21 && owner.engine.PausedOxygenResidual(27) == 0);
            try { owner.ApplyOffers(second, 906, 0); throw new Exception("Mixed-version oxygen cut replayed"); }
            catch (InvalidOperationException) { }
        }
        Console.WriteLine("PASS historical additive cut and ordered mixed-cell cut share canonical pending envelope");
    }

}
