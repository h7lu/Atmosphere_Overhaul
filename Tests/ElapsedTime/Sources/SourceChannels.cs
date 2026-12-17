using System;
using System.Linq;

// Recovery cuts carry source oxygen, queued velocity impulses and
// source target wind. Compare each cut with the bounded launch for the same
// producer history, then round-trip the pending and open-tail codecs.
partial class Cases
{
    static readonly AtmosphereSourceRates CoolerRates = new AtmosphereSourceRates
    {
        TemperaturePerTick = -.25f, MaintainTargetWind = true,
        TargetWind = new Vector2 { x = 4, y = -2 }, TargetWindBlendPerTick = .1f
    };

    static Cases ChannelStart(bool recovering)
    {
        Find.TickManager.Paused = false;
        Find.TickManager.TicksGame = 900;
        var c = new Cases(width: 11, height: 5) { committedTick = 900,
            incomingTemperatureDeltas = new float[55], incomingMoistureDeltas = new float[55] };
        if (recovering) c.recovery = new NormalRecovery();
        c.engine.VelocityX.Read[28] = 1f;
        c.engine.VelocityZ.Read[28] = -.5f;
        Thing At(int id, int cell) => new Thing { Map = c.map, thingIDNumber = id, Position = (cell % 11, cell / 11) };
        Check(c.RegisterContinuousSource(At(31, 28), "cold", 28, CoolerRates) == 1);
        Check(c.RegisterContinuousSource(At(32, 29), "burn", 29,
            new AtmosphereSourceRates { TemperaturePerTick = .15f, OxygenPercentPerTick = -.0875f }) == 2);
        // Idle cooler or radiator: blend without a command is inactive everywhere.
        Check(c.RegisterContinuousSource(At(33, 30), "idle", 30,
            new AtmosphereSourceRates { TemperaturePerTick = .09f, TargetWindBlendPerTick = .1f }) == 3);
        // A second oxygen producer on the same cell keeps registry order.
        Check(c.RegisterContinuousSource(At(34, 29), "burn2", 29,
            new AtmosphereSourceRates { OxygenPercentPerTick = .03125f }) == 4);
        return c;
    }

    // A rate edit flushes the elapsed command into queued velocity.
    void ChannelInputs(int end)
    {
        Find.TickManager.TicksGame = end - 3;
        var rates = CoolerRates;
        rates.TargetWind = end == 906 ? new Vector2 { x = 3, y = -1 } : new Vector2 { x = 4, y = -2 };
        Check(UpdateContinuousSource(continuousSources[1].Owner, 1, null, rates));
        Find.TickManager.TicksGame = end;
    }

    int[] ChannelResult() => new[] { pendingTemperatureDeltas, pendingMoistureDeltas, engine.VelocityX.Read,
            engine.VelocityZ.Read }.SelectMany(a => a.Select(Bits))
        .Concat(Enumerable.Range(0, 55).SelectMany(i => new[] { (int)engine.Oxygen.Read[i],
            Bits(engine.PausedOxygenResidual(i)) })).ToArray();

    static void CheckSourceChannels()
    {
        var bounded = ChannelStart(false);
        var cut = ChannelStart(true);
        foreach (int end in new[] { 906, 912 })
        {
            bounded.ChannelInputs(end);
            cut.ChannelInputs(end);
            Array.Clear(bounded.pendingTemperatureDeltas);
            Array.Clear(cut.pendingTemperatureDeltas);
            bounded.LaunchWind(end).Apply(bounded.engine.VelocityX.Read, bounded.engine.VelocityZ.Read);

            Check(cut.ReserveInputs());
            var offer = cut.reserved.Dequeue();
            Check(offer.RateOxygen.Count == 2 && offer.RateOxygen[0] == (29, -.0875f * 6) &&
                offer.RateOxygen[1].cell == 29 && offer.Velocity.Single().cell == 28 &&
                offer.Wind.Single().cell == 28 && cut.continuousSources[1].LastApplicationDeltaTicks == 0 &&
                cut.incomingVelocityXDeltas[28] == 0 && cut.incomingVelocityZDeltas[28] == 0);
            cut.ApplyOffers(offer, cut.committedTick, 0);
            new BoundedWindInputs(55, offer.Wind).Apply(cut.engine.VelocityX.Read, cut.engine.VelocityZ.Read);
            cut.committedTick = end;
            Check(cut.ChannelResult().SequenceEqual(bounded.ChannelResult()));
        }
        Check(cut.engine.Oxygen.Read[29] < 21 && cut.engine.VelocityX.Read[28] != 1f);
        Console.WriteLine("PASS source oxygen, flushed velocity and target wind cuts equal the bounded launch over two intervals");

        // The idle blend alone is inactive: no command, no oxygen, first cut admitted.
        var idle = ChannelStart(false);
        idle.continuousSources.Remove(1);
        idle.continuousSources.Remove(2);
        idle.continuousSources.Remove(4);
        Find.TickManager.TicksGame = 906;
        idle.RequireFirstRecoveryInputs(900, 906);
        Check(idle.ReserveInputs());
        var quiet = idle.reserved.Peek();
        Check(quiet.Wind == null && quiet.RateOxygen == null && quiet.Velocity == null && !quiet.HasSourceChannels);

        // Channels still outside the cut keep refusing without moving anything.
        foreach (var (rates, name) in new[] {
            (new AtmosphereSourceRates { MistPerTick = .5f }, "mist=0.5"),
            (new AtmosphereSourceRates { PressurePerTick = .5f }, "pressure=0.5"),
            (new AtmosphereSourceRates { GroundTemperaturePerTick = .5f }, "ground=0.5"),
            (new AtmosphereSourceRates { WindPerTick = new Vector2 { y = .5f } }, "wind=(0,0.5)") })
        {
            var refused = ChannelStart(false);
            refused.continuousSources[3].RatesPerTick = rates;
            Find.TickManager.TicksGame = 906;
            var cursors = refused.RateCursors();
            try { refused.RequireFirstRecoveryInputs(900, 906); throw new Exception("Unsupported source admitted: " + name); }
            catch (InvalidOperationException e) when (e.Message.Contains("source identity or channels 3") &&
                e.Message.Contains(name) && e.Message.Contains("1 unsupported source(s): Thing=1")) { }
            Check(!refused.ReserveInputs() && refused.reserved.Count == 0 && cursors.SequenceEqual(refused.RateCursors()));
        }
        var pressure = ChannelStart(false);
        pressure.incomingPressureDeltas = new float[55];
        pressure.incomingPressureDeltas[28] = 1;
        Find.TickManager.TicksGame = 906;
        try { pressure.RequireFirstRecoveryInputs(900, 906); throw new Exception("Pressure impulse admitted"); }
        catch (InvalidOperationException e) when (e.Message.StartsWith("Unsupported first recovery inputs: pressure count=1 first=28")) { }
        var closed = ChannelStart(true);
        closed.ChannelInputs(906);
        closed.engine.ObstacleMask[28] = 0;
        Check(!closed.ReserveInputs() && closed.incomingVelocityXDeltas[28] != 0);
        Console.WriteLine("PASS idle blend is inert; mist, pressure, ground and direct wind sources, pressure impulses " +
            "and closed velocity targets still refuse");

        CheckSourceChannelCodecs();
    }

    static void CheckSourceChannelCodecs()
    {
        var live = ChannelStart(true);
        live.ChannelInputs(906);
        Check(live.ReserveInputs());
        live.ChannelInputs(912);
        Check(live.ReserveInputs() && live.reserved.All(cut => cut.HasSourceChannels));
        // Leave one flushed impulse open in the tail.
        Find.TickManager.TicksGame = 914;
        Check(live.UpdateContinuousSource(live.continuousSources[1].Owner, 1, null, CoolerRates));
        Find.TickManager.Paused = true;

        var bytes = live.PackPendingOffers(live.reserved, Capacity, 900, 912, 0);
        Check(bytes != null && BitConverter.ToInt32(bytes, 0) == PendingSourceChannelsMagic);
        var copy = new Cases(width: 11, height: 5) { committedTick = 912,
            incomingTemperatureDeltas = new float[55], incomingMoistureDeltas = new float[55] };
        var pending = copy.ReadPendingOffers(bytes, Capacity, 900, 912, 0);
        Check(pending != null && copy.PackPendingOffers(pending, Capacity, 900, 912, 0).SequenceEqual(bytes));
        foreach (var (a, b) in live.reserved.Zip(pending, (a, b) => (a, b)))
            Check(a.RateOxygen.SequenceEqual(b.RateOxygen) && a.Velocity.SequenceEqual(b.Velocity) &&
                a.Wind.Select(w => (w.cell, Bits(w.target.x), Bits(w.target.y), Bits(w.blend)))
                    .SequenceEqual(b.Wind.Select(w => (w.cell, Bits(w.target.x), Bits(w.target.y), Bits(w.blend)))));

        // The new version is canonical; a corrupt or truncated section is refused.
        var data = bytes.Take(bytes.Length - DigestBytes).ToArray();
        var empty = live.reserved.Select(cut => new IntervalOffers { End = cut.End, Generation = 0,
            PointCells = new int[0], PointVolumes = new float[0] }).ToArray();
        var old = live.PackPendingOffers(new System.Collections.Generic.Queue<IntervalOffers>(empty), Capacity, 900, 912, 0);
        Check(BitConverter.ToInt32(old, 0) == PendingMagic &&
            copy.ReadPendingOffers(old, Capacity, 900, 912, 0)?.All(cut => !cut.HasSourceChannels) == true);
        var forged = old.Take(old.Length - DigestBytes).ToArray();
        BitConverter.GetBytes(PendingSourceChannelsMagic).CopyTo(forged, 0);
        Check(copy.ReadPendingOffers(SealPayload(forged), Capacity, 900, 912, 0) == null);
        Check(copy.ReadPendingOffers(SealPayload(data.Take(data.Length - 4).ToArray()), Capacity, 900, 912, 0) == null);
        var badWind = (byte[])data.Clone();
        BitConverter.GetBytes(Bits(0f)).CopyTo(badWind, data.Length - 4);
        Check(copy.ReadPendingOffers(SealPayload(badWind), Capacity, 900, 912, 0) == null);

        // Open tail: the queued impulse travels under its own magic and restores once.
        var tail = new Cases(width: 11, height: 5) { committedTick = 912,
            incomingTemperatureDeltas = (float[])live.incomingTemperatureDeltas.Clone(),
            incomingMoistureDeltas = (float[])live.incomingMoistureDeltas.Clone(),
            incomingVelocityXDeltas = (float[])live.incomingVelocityXDeltas.Clone(),
            incomingVelocityZDeltas = (float[])live.incomingVelocityZDeltas.Clone() };
        Check(tail.incomingVelocityXDeltas[28] != 0);
        var open = tail.CapturePartialWindow(914, true, true);
        Check(open != null && BitConverter.ToInt32(open, 0) == VelocityPartialMagic &&
            tail.CapturePartialWindow(914, true) == null);
        var restored = new Cases(width: 11, height: 5) { committedTick = 912,
            incomingTemperatureDeltas = new float[55], incomingMoistureDeltas = new float[55] };
        Check(!restored.RestorePartialWindow(open, 914) && restored.RestorePartialWindow(open, 914, true) &&
            !restored.RestorePartialWindow(open, 914, true));
        Check(restored.incomingVelocityXDeltas.Select(Bits).SequenceEqual(tail.incomingVelocityXDeltas.Select(Bits)) &&
            restored.incomingVelocityZDeltas.Select(Bits).SequenceEqual(tail.incomingVelocityZDeltas.Select(Bits)) &&
            restored.CapturePartialWindow(914, true, true).SequenceEqual(open));
        var busy = new Cases(width: 11, height: 5) { committedTick = 912,
            incomingTemperatureDeltas = new float[55], incomingMoistureDeltas = new float[55],
            incomingVelocityXDeltas = new float[55] };
        busy.incomingVelocityXDeltas[3] = 1;
        Check(!busy.RestorePartialWindow(open, 914, true));
        Find.TickManager.Paused = false;
        Console.WriteLine("PASS versioned pending cuts and open tail round-trip source channels; older layouts keep their magic");
    }
}
