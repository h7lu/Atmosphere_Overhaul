using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AtmosphereOverhaul.Simulation;

partial class Cases
{
    NormalRecovery recovery;
    RecoveryVentHistory ventHistory;
    Exception ordinaryCycleFailure;
    readonly object engineLock = new object();
    Task simulationTask;
    bool lockExpectedForRelease;

    void SubmitPointVolume(int cell, float volumes)
    {
        Check(Monitor.IsEntered(engineLock) == lockExpectedForRelease);
        pendingPointVolumes.Add(cell, volumes);
    }

    static void CheckReleaseOwnership()
    {
        var c = new Cases { recovery = new NormalRecovery(), simulationTask = Task.CompletedTask };
        c.engine.OnConnectivityRead = () => Check(Monitor.IsEntered(c.engineLock) == c.lockExpectedForRelease);
        c.SubmitVolumeAtTemperature(0, .5f, 20f, 15f);
        Check(c.pendingPointVolumes[0] == .5f && c.incomingOxygenOperations.Count == 1 &&
            c.incomingOxygenOperations[0].Value == 20f && c.incomingMixHeat[0] == 7.5f);

        // A completed task still owns its handle until collection.
        c.lockExpectedForRelease = true;
        c.SubmitVolumeAtTemperature(1, 3f, 80f, 12f);
        Check(c.pendingPointVolumes[1] == 3f && c.incomingOxygenOperations.Count == 2 &&
            c.incomingOxygenOperations[1].Value == 80f && c.incomingMixHeat[1] == 12f);

        c.lockExpectedForRelease = false;
        c.simulationTask = null;
        c.pendingPointVolumes.Clear();
        c.SubmitVolumeAtTemperature(1, 3f, 80f, 12f);
        Check(c.pendingPointVolumes[1] == 3f && c.incomingOxygenOperations.Count == 3);
        Console.WriteLine("PASS large recovery release queues oxygen operations with point volumes");
    }

    static void CheckDoorOfferAdmission()
    {
        var c = new Cases { recovery = new NormalRecovery(), ventHistory = new RecoveryVentHistory() };
        c.engine.ObstacleMask[0] = 0;
        c.ventHistory.Record(2, 0, 1, 0, false, 1f, doorBefore: false);
        Check(!c.CanAcceptRecoveryOffer(0) && c.CanAcceptRecoveryOffer(1));
        c.EnqueueTemperatureExternalDelta(1, 1f);
        Find.TickManager.TicksGame = 6;
        Check(c.ReserveInputs());
        c.ApplyOffers(c.reserved.Peek(), 0, 0);
        Check(c.pendingTemperatureDeltas[0] == 0f && c.pendingTemperatureDeltas[1] == 1f);

        c.ventHistory.Changes.Clear();
        c.engine.ObstacleMask[0] = 1;
        Check(c.CanAcceptRecoveryOffer(0));
        c.ventHistory.Record(7, 6, 1, 0, false, 0f, doorBefore: true);
        Check(!c.CanAcceptRecoveryOffer(0) && c.CanAcceptRecoveryOffer(1));
        c.ordinaryCycleFailure = new InvalidOperationException();
        Check(!c.CanAcceptRecoveryOffer(1));
        c.recovery = null;
        Check(c.CanAcceptRecoveryOffer(0));
        Console.WriteLine("PASS recovery offers refuse unserved door targets and accept unaffected cells");
    }

    // Exercise the real producer and drain code. The detached field receiver
    // accumulates temperature without the game engine's final clamp.
    static Cases OfferStart()
    {
        Find.TickManager.Paused = false;
        Find.TickManager.TicksGame = 900;
        var c = new Cases(width: 11, height: 5) { committedTick = 900 };
        c.engine.Mist = new Engine.Field(55);
        c.engine.heat[28] = 18;
        c.incomingMistDeltas = new float[55];
        c.incomingMixWeight = new float[55];
        c.incomingMixHeat = new float[55];
        var owner = new Thing { Map = c.map, thingIDNumber = 417 };
        Check(c.RegisterContinuousSource(owner, "trial", 28, WindowRates(.03125f, .015625f)) == 1);
        return c;
    }

    void Offer(int end)
    {
        Find.TickManager.TicksGame = end;
        bool first = end == 906;
        var oxygen = new float[55];
        var heat = new float[55];
        var water = new float[55];
        oxygen[26] = first ? .375f : .25f;
        heat[28] = first ? -.5859375f : .0625f;
        water[28] = first ? .234375f : -.25f;
        EnqueuePlantFluxBatch(new List<int> { 26, 28 }, oxygen, water, heat);
        incomingMistDeltas[28] = first ? -2 : .75f;
        incomingMixWeight[28] = first ? 1.25f : .125f;
        incomingMixHeat[28] = first ? 50 : 2;
        pendingPointVolumes.Add(30, first ? .02f : .04f);
        pendingPointVolumes.Add(24, -.03f);
    }

    int[] OfferResult() => new[] { engine.heat, engine.water, engine.Mist.Read,
            pendingTemperatureDeltas, pendingMoistureDeltas, preparedPointVolumes }
        .SelectMany(a => a.Select(Bits)).Concat(preparedPointCells)
        .Concat(new[] { (int)engine.Oxygen.Read[26], Bits(engine.PausedOxygenResidual(26)) }).ToArray();

    static void CheckOffers()
    {
        CheckDoorOfferAdmission();
        CheckReleaseOwnership();
        foreach (bool heatOnly in new[] { false, true })
        {
            var cold = new Cases();
            if (heatOnly) cold.EnqueueTemperatureExternalDelta(1, .5f);
            Find.TickManager.TicksGame = 6;
            var heatBefore = cold.incomingTemperatureDeltas;
            var waterBefore = cold.incomingMoistureDeltas;
            Check(cold.ReserveOffers(cold.reserved, Capacity, 0, 0, previewOnly: true));
            Check(cold.reserved.Count == 0 && heatBefore == cold.incomingTemperatureDeltas &&
                waterBefore == cold.incomingMoistureDeltas);
            Check(cold.ReserveInputs());
            cold.ApplyOffers(cold.reserved.Peek(), 0, 0);
            Check(cold.pendingTemperatureDeltas[1] == (heatOnly ? .5f : 0f) && cold.pendingMoistureDeltas[1] == 0);
        }
        var timely = OfferStart();
        var states = new List<int[]>();
        foreach (int end in new[] { 906, 912 })
        {
            timely.Offer(end);
            Array.Clear(timely.pendingTemperatureDeltas);
            Array.Clear(timely.pendingMoistureDeltas);
            timely.LaunchWind(end).Apply(timely.engine.VelocityX.Read, timely.engine.VelocityZ.Read);
            timely.PreparePointVolumes();
            timely.sealedTick = end;
            timely.Deliver();
            states.Add(timely.OfferResult());
        }
        Check(timely.engine.Mist.Read[28] == .75f && timely.engine.Oxygen.Read[26] == 22 &&
              timely.engine.PausedOxygenResidual(26) == -.375f);
        var late = OfferStart();
        late.Offer(906);
        var cursors = late.RateCursors().ToArray();
        Check(late.ReserveOffers(late.reserved, Capacity, 900, 0, previewOnly: true));
        Check(late.reserved.Count == 0 && late.RateCursors().SequenceEqual(cursors) &&
            late.pendingPointVolumes.Count == 2 && late.incomingTemperatureDeltas[28] == -.5859375f);
        Check(late.ReserveInputs());
        late.Offer(912);
        Check(late.ReserveInputs() && late.engine.heat[28] == 18 && late.engine.Oxygen.Read[26] == 21 &&
            late.RateCursors().SequenceEqual(timely.RateCursors()));
        // The next producer batch is already live during both drains.
        Find.TickManager.TicksGame = 913;
        Check(late.TryPair(28, 7, 8));
        late.pendingPointVolumes.Add(26, 9);
        foreach (var expected in states)
        {
            var cut = late.reserved.Peek();
            Check(late.StageOldest(0));
            bool rejected = false;
            try { late.ApplyOffers(cut, late.committedTick, late.generation); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected);
            late.Deliver();
            Check(late.OfferResult().SequenceEqual(expected) && late.pendingPointVolumes.Single().Value == 9 &&
                late.incomingTemperatureDeltas[28] == 7 && late.incomingMoistureDeltas[28] == 8);
        }
        // Saturation must not advance the rate cursor, consume the next
        // producer batch or replace any outstanding interval.
        var full = OfferStart();
        int anchor = 900;
        for (int i = 0; i < NormalRecovery.Limit; i++)
        {
            full.Offer(anchor + 6);
            Check(full.ReserveOffers(full.reserved, NormalRecovery.Limit, anchor, 0));
            anchor += 6;
        }
        var queued = full.reserved.ToArray();
        var before = full.RateCursors().ToArray();
        full.Offer(anchor + 6);
        Check(!full.ReserveOffers(full.reserved, NormalRecovery.Limit, anchor, 0) &&
            full.reserved.SequenceEqual(queued) && !queued.Any(q => q.Claimed) &&
            full.RateCursors().SequenceEqual(before) && full.pendingPointVolumes.Count == 2 &&
            full.incomingTemperatureDeltas[28] == .0625f && full.incomingOxygenDeltas[26] == .25f);
        Console.WriteLine("PASS full recovery queue preserves prior cuts, rate cursor and pending input");

        var bad = OfferStart();
        bad.Offer(906);
        var cursor = bad.RateCursors();
        bad.incomingMixWeight[28] = 0;
        Check(!bad.ReserveInputs() && bad.reserved.Count == 0 && bad.pendingPointVolumes.Count == 2 &&
            bad.incomingOxygenDeltas[26] == .375f && bad.RateCursors().SequenceEqual(cursor));
        bad.incomingMixWeight[28] = 1.25f;
        Check(bad.ReserveInputs());
        var refused = bad.reserved.Peek();
        bad.engine.Mist = null;
        bool missing = false;
        try { bad.ApplyOffers(refused, 900, bad.generation); }
        catch (InvalidOperationException) { missing = true; }
        Check(missing && !refused.Claimed && bad.engine.heat[28] == 18 && bad.engine.Oxygen.Read[26] == 21);
        Console.WriteLine("PASS delayed plant batch, oxygen residual, ordered rate, mix, mist, point order, " +
            "next offers, duplicate and missing receiver");
    }

    // additive oxygen on a blocked cell is accepted and added there
    // as Legacy does; mixing there and non-finite values stay refused.
    static void CheckBlockedOxygenOperations()
    {
        const int cell = 28;
        var c = new Cases(width: 11, height: 5) { recovery = new NormalRecovery() };
        c.engine.Oxygen.Read[cell] = c.engine.Oxygen.Snapshot[cell] = 20;
        c.engine.ObstacleMask[cell] = 0;
        Check(c.ValidOxygenOperation(new OxygenOperation(cell, -0.0145f, 0f)));
        Check(!c.ValidOxygenOperation(new OxygenOperation(cell, 50f, .5f)));
        Check(!c.ValidOxygenOperation(new OxygenOperation(cell, float.NaN, 0f)));
        Check(!c.ValidOxygenOperation(new OxygenOperation(cell, float.PositiveInfinity, 0f)));
        Check(!c.ValidOxygenOperation(new OxygenOperation(55, -1f, 0f)) && !c.ValidOxygenOperation(new OxygenOperation(-1, -1f, 0f)));
        Find.TickManager.TicksGame = 6;
        c.EnqueueOxygenExternalDelta(cell, -2f);
        Check(c.AdditiveRefusal(0, 6, true) == null || !c.AdditiveRefusal(0, 6, true).Contains("oxygen operations"));
        Check(c.ReserveInputs());
        c.ApplyOffers(c.reserved.Dequeue(), 0, 0);
        Check(c.engine.Oxygen.Read[cell] + c.engine.PausedOxygenResidual(cell) == 18f);
        c.engine.ObstacleMask[cell] = 1;

        // Temperature and moisture queued on an open cell whose door then
        // closes are added to that cell; a velocity impulse there is scaled
        // by the live mask (dropped), all as Legacy.
        var d = new Cases(width: 11, height: 5) { recovery = new NormalRecovery() };
        Find.TickManager.TicksGame = 0;
        d.EnqueueTemperatureExternalDelta(cell, 2f);
        d.EnqueueMoistureExternalDelta(cell, .5f);
        d.EnqueueVelocityExternalDelta(cell, 3f, -4f);
        d.engine.ObstacleMask[cell] = 0;
        Find.TickManager.TicksGame = 6;
        Check(d.ReserveInputs());
        float vx0 = d.engine.VelocityX.Read[cell], vz0 = d.engine.VelocityZ.Read[cell];
        d.ApplyOffers(d.reserved.Dequeue(), 0, 0);
        Check(d.pendingTemperatureDeltas[cell] == 2f && d.pendingMoistureDeltas[cell] == .5f);
        Check(d.engine.VelocityX.Read[cell] == vx0 && d.engine.VelocityZ.Read[cell] == vz0);
        // Non-finite stays refused.
        var e = new Cases(width: 11, height: 5) { recovery = new NormalRecovery() };
        Find.TickManager.TicksGame = 0;
        e.EnqueueTemperatureExternalDelta(cell, float.NaN);
        e.engine.ObstacleMask[cell] = 0;
        Find.TickManager.TicksGame = 6;
        Check(!e.ReserveInputs());
        Console.WriteLine("PASS additive oxygen, temperature, moisture and velocity on a blocked cell follow Legacy; mixing and non-finite refused");
    }

    static void CheckOxygenMix()
    {
        const int cell = 28;
        Cases Start(bool active, byte initial)
        {
            var c = new Cases(width: 11, height: 5);
            if (active) c.recovery = new NormalRecovery();
            c.engine.Oxygen.Read[cell] = c.engine.Oxygen.Snapshot[cell] = initial;
            Find.TickManager.TicksGame = 6;
            return c;
        }
        void Receive(Cases c)
        {
            if (c.recovery == null)
            {
                c.RequireFirstRecoveryInputs(0, 6);
                c.ActivateRecoveryOxygen();
                c.recovery = new NormalRecovery();
            }
            Check(c.ReserveInputs());
            c.ApplyOffers(c.reserved.Peek(), 0, 0);
        }
        foreach (bool active in new[] { false, true })
        {
            var c = Start(active, 20);
            c.MixReleasedGasCore(cell, .5f, 100, 10);
            c.MixReleasedGasCore(cell, .5f, 100, 10);
            Receive(c);
            Check(c.engine.Oxygen.Read[cell] == 80 && c.engine.PausedOxygenResidual(cell) == 0);

            var ordered = Start(active, 20);
            ordered.MixReleasedGasCore(cell, .5f, 100, 10);
            ordered.EnqueueOxygenExternalDelta(cell, 10);
            ordered.MixReleasedGasCore(cell, .5f, 100, 10);
            Receive(ordered);
            Check(ordered.engine.Oxygen.Read[cell] == 85);

            var clipped = Start(active, 50);
            clipped.EnqueueOxygenExternalDelta(cell, 80);
            clipped.EnqueueOxygenExternalDelta(cell, -80);
            clipped.MixReleasedGasCore(cell, .5f, 100, 10);
            Receive(clipped);
            Check(clipped.engine.Oxygen.Read[cell] == 60);
        }

        var legacy = Start(false, 20);
        legacy.MixReleasedGasCore(cell, .5f, 100, 10);
        legacy.MixReleasedGasCore(cell, .5f, 100, 10);
        legacy.DrainExternalIncomingDeltasUnsafe();
        Check(legacy.engine.Oxygen.Read[cell] == 100 && legacy.firstCutOxygen.Count == 0);

        // Compare independent replacement arithmetic to one cut per event
        // and a single cut containing all events. Keep the snapshot frozen.
        var immediate = Start(true, 20);
        var grouped = Start(true, 20);
        double expected = 20;
        int tick = 0;
        foreach (var (value, fraction) in new[] { (100f, .5f), (20f, .5f), (-80f, 0f),
            (3.125f, 1f), (65.25f, .75f), (90f, 0f), (0f, .5f), (-10f, 0f), (20f, .25f) })
        {
            expected = fraction == 0 ? Math.Clamp(expected + value, 0, 100) :
                expected * (1 - fraction) + value * fraction;
            foreach (var owner in new[] { immediate, grouped })
                if (fraction == 0) owner.EnqueueOxygenExternalDelta(cell, value);
                else owner.MixReleasedGasCore(cell, fraction, value, 10);
            Find.TickManager.TicksGame = tick += 6;
            Check(immediate.ReserveInputs());
            immediate.ApplyOffers(immediate.reserved.Dequeue(), immediate.committedTick, 0);
            immediate.committedTick = tick;
            Check(immediate.engine.Oxygen.Read[cell] + immediate.engine.PausedOxygenResidual(cell) == expected);
        }
        Find.TickManager.TicksGame = 6;
        Receive(grouped);
        Check(grouped.engine.Oxygen.Read[cell] + grouped.engine.PausedOxygenResidual(cell) == expected);
        var refused = Start(false, 20);
        refused.EnqueueOxygenExternalDelta(cell, 10);
        refused.EnqueueOxygenExternalDelta(cell, -10);
        // additive operations on a blocked cell are valid; a mixing
        // operation there still refuses the first cut.
        lock (refused.incomingDeltasLock) refused.QueueOxygenOperationLocked(cell, 50f, .5f);
        refused.engine.ObstacleMask[cell] = 0;
        try { refused.RequireFirstRecoveryInputs(0, 6); throw new Exception("Invalid first cut"); }
        catch (InvalidOperationException) { }
        // Trial diagnostic: every offending continuous source is named with its channels.
        var sourced = Start(false, 21);
        var mister = new Thing { Map = sourced.map, thingIDNumber = 7, Position = (cell % 11, cell / 11) };
        var vent = new Thing { Map = sourced.map, thingIDNumber = 8, Position = (cell % 11, cell / 11) };
        Check(sourced.RegisterContinuousSource(mister, "mist", cell,
            new AtmosphereSourceRates { TemperaturePerTick = .1f, MistPerTick = -.001f }) > 0);
        Check(sourced.RegisterContinuousSource(vent, "vent", cell,
            new AtmosphereSourceRates { PressurePerTick = .1f }) > 0);
        try { sourced.RequireFirstRecoveryInputs(0, 6); throw new Exception("Unsupported source first cut"); }
        catch (InvalidOperationException e) when (
            e.Message.StartsWith("Unsupported first recovery inputs: source identity or channels ") &&
            e.Message.Contains("mist=-0.001") &&
            e.Message.Contains("2 unsupported source(s): Thing=2")) { }
        Check(refused.firstCutOxygen.Count == 3 && refused.incomingOxygenDeltas[cell] == 0 &&
            refused.incomingOxygenOperations == null);
        var spread = Start(true, 20);
        spread.engine.FaceOpenX[cell] = 1f;
        spread.MixReleasedGasCore(cell, 1.5f, 80, 10);
        Receive(spread);
        Check(spread.engine.Oxygen.Read[cell] == 80 && spread.engine.Oxygen.Read[cell + 1] == 50 &&
            spread.engine.PausedOxygenResidual(cell + 1) == .5f && spread.engine.Oxygen.Read[cell - 1] == 21);
        var receipt = Start(true, 20);
        receipt.engine.Mist = new Engine.Field(55);
        receipt.EnqueueExternalDeltas(cell, new AtmosphereDeltas { OxygenPercent = 10 }, .5f);
        var plant = new float[55];
        plant[cell] = -1;
        receipt.EnqueuePlantFluxBatch(new List<int> { cell }, plant, new float[55], new float[55]);
        Check(receipt.ReceivesOffer(cell) && !receipt.ReceivesOffer(cell + 1));
        Check(!receipt.ReserveOffers(receipt.recovery.Inputs, 0, 0, 0) && receipt.incomingOxygenOperations.Count == 2);
        Check(receipt.ReserveOffers(receipt.recovery.Inputs, 2, 0, 0) && receipt.ReceivesOffer(cell));
        var cut = receipt.recovery.Inputs.Dequeue();
        Check(!receipt.ReceivesOffer(cell));
        Check(!cut.Claimed && receipt.engine.Oxygen.Read[cell] == 20);
        lock (receipt.engineLock)
        {
            receipt.ApplyOffers(cut, 0, 0);
            Check(receipt.engine.Oxygen.Read[cell] == 24);
            receipt.MixReleasedGasCore(cell, .5f, 100f, 10f);
            receipt.EnqueueOxygenExternalDelta(cell, 10);
            receipt.MixReleasedGasCore(cell, .5f, 100f, 10f);
            Find.TickManager.TicksGame = 12;
            Check(receipt.ReserveOffers(receipt.reserved, 2, 6, 0));
            cut = receipt.reserved.Dequeue();
            receipt.ApplyOffers(cut, 6, 0);
            Check(receipt.engine.Oxygen.Read[cell] == 86);
        }
        Console.WriteLine("PASS first and active cuts 80/85, Legacy 100, clipping, mixed sources, residuals and neighboring cells");
    }

    static class LocalAtmosphereSettings
    {
        public static class Default { public const float MinimumTemperatureCelsius = -273.15f; }
    }
}

partial class Engine
{
    // This receiver applies the same temperature to all three detached planes.
    public Engine Temperature => this;
    public float[] Read => heat;
    public float[] Write => heat;
    public float[] Snapshot => heat;
}
