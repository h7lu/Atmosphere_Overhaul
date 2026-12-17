using System;
using System.Collections.Generic;
using System.Linq;
using AtmosphereOverhaul.Simulation;

// Detached six-tick trial. Only the coordinator changes masks, commands
// and ownership. There is no patch, StepPreparing listener or live clock.
partial class Cases
{
    const int Capacity = 2;
    int generation;
    readonly Queue<IntervalOffers> reserved = new Queue<IntervalOffers>(Capacity);
    BoundedDuctCycle gas;
    int[] preparedPointCells;
    float[] preparedPointVolumes;

    bool ReserveInputs() => ReserveOffers(reserved, Capacity,
        reserved.Count == 0 ? sealedTick ?? committedTick : reserved.Last().End, generation);

    bool StageOldest(float ambient)
    {
        if (reserved.Count == 0 || sealedTick.HasValue || gas != null) return false;
        var cut = reserved.Peek();
        if (cut.End - committedTick != PartialInterval || cut.Generation != generation ||
            cut.Cells.Any(c => engine.ObstacleMask[c.cell] <= 0)) return false;
        Array.Clear(pendingTemperatureDeltas);
        Array.Clear(pendingMoistureDeltas);
        pendingTemperatureDeltas[24] = pendingMoistureDeltas[24] = pendingTemperatureDeltas[30] = ambient;
        ApplyOffers(cut, committedTick, generation);
        sealedTick = cut.End;
        reserved.Dequeue();
        return true;
    }

    const float HalfUlp = 1f / 16777216;
    static Cases FirstStep()
    {
        var c = new Cases(width: 11, height: 5) {
            incomingTemperatureDeltas = new float[55], incomingMoistureDeltas = new float[55]
        };
        Find.TickManager.TicksGame = 0;
        Find.TickManager.Paused = false;
        var owner = new Thing { Map = c.map, thingIDNumber = 101 };
        Check(c.RegisterContinuousSource(owner, "moving", 26, WindowRates(.13f, .07f)) == 1);
        Check(c.RegisterContinuousSource(owner, "steady", 26, WindowRates(-.017f, .021f)) == 2);
        Check(c.TryPair(26, .42f, -.16f) && c.Seal(6, interval: PartialInterval));
        return c;
    }

    void ProduceInputs(int end)
    {
        Find.TickManager.TicksGame = end - 4;
        EditInputs(end);
        Find.TickManager.TicksGame = end;
    }

    void EditInputs(int end)
    {
        Check(CurrentGameTick == end - 4);
        var owner = continuousSources[1].Owner;
        if (end == 12)
        {
            Check(UpdateContinuousSource(owner, 1, 28, WindowRates(-.27f, .031f)));
            Check(RegisterContinuousSource(owner, "rounding", 24, WindowRates(HalfUlp / 4, HalfUlp / 4)) == 3);
            Check(TryPair(24, HalfUlp, HalfUlp));
            Check(RegisterContinuousSource(owner, "first", 30, WindowRates(HalfUlp / 4, 0)) == 4);
            Check(RegisterContinuousSource(owner, "second", 30, WindowRates(-.25f, 0)) == 5);
        }
        else Check(UnregisterContinuousSource(owner, 1));
        Check(TryPair(26, -.19f, .017f) && TryPair(28, .231f, -.37f));
    }

    void TimelyStep(int end)
    {
        ProduceInputs(end);
        Array.Clear(pendingTemperatureDeltas);
        Array.Clear(pendingMoistureDeltas);
        pendingTemperatureDeltas[24] = pendingMoistureDeltas[24] = pendingTemperatureDeltas[30] = 1;
        LaunchWind(end).Apply(engine.VelocityX.Read, engine.VelocityZ.Read);
        sealedTick = end;
        Deliver();
    }

    static void CheckReceiptAndRefusals()
    {
        // Isolate the gas-only guard with no outstanding source worker.
        var c = FirstStep();
        c.Deliver();
        var (graph, cycle, step) = QueueTrial();
        cycle.Enqueue(graph, step);
        Check(c.SaveReadyOrClose(6));
        Find.TickManager.TicksGame = 7;
        Find.TickManager.Paused = true;
        Check(c.CapturePartialWindow(7, true) != null);
        c.gas = cycle;
        Check(!c.SaveReadyOrClose(6) && c.CapturePartialWindow(7, true) == null);
        Find.TickManager.Paused = false;
        c.ProduceInputs(12);
        Check(c.ReserveInputs() && !c.StageOldest(1));
        cycle.RequireQueued(graph, graph, true);
        DrainQueue(graph, step);
        Check(!c.StageOldest(1) && c.committedTick == 6);
        cycle.Complete(graph, graph);
        c.gas = null;
        Check(c.StageOldest(1) && c.TryDeliver() && !c.TryDeliver());

        var overflow = FirstStep();
        overflow.Deliver();
        Find.TickManager.TicksGame = 12;
        // At the tie, rounding to nearest-even overflows in either direction.
        float tie = MathF.ScaleB(1f, 103);
        Check(!CanReserveTerm(tie) && !CanReserveTerm(-tie) && CanReserveTerm(MathF.BitDecrement(tie)) &&
            CanReserveTerm(-MathF.BitDecrement(tie)));
        Check(overflow.TryPair(24, float.MaxValue, 0));
        var prior = overflow.RateCursors();
        Check(!overflow.ReserveInputs() && overflow.reserved.Count == 0 &&
            overflow.committedTick == 6 && !overflow.sealedTick.HasValue &&
            prior.SequenceEqual(overflow.RateCursors()) &&
            overflow.incomingTemperatureDeltas[24] == float.MaxValue);

        // Finite contributions can still exceed the representable sum.
        // The timely path can check against the actual ambient base, while
        // a speculative producer does not yet have that base.
        var sum = FirstStep();
        sum.Deliver();
        var owner = sum.continuousSources[1].Owner;
        Check(sum.RegisterContinuousSource(owner, "large A", 30, WindowRates(float.MaxValue / 8, 0)) > 0);
        Check(sum.RegisterContinuousSource(owner, "large B", 30, WindowRates(float.MaxValue / 8, 0)) > 0);
        Find.TickManager.TicksGame = 12;
        sum.RefuseIncoming("two large rates before reservation");
        Check(!sum.ReserveInputs() && sum.reserved.Count == 0 &&
              sum.committedTick == 6 && sum.continuousSources[3].LastAppliedTick == 6);
        Check(!sum.SaveReadyOrClose(12));

        var invalid = FirstStep();
        invalid.ProduceInputs(12);
        var cursors = invalid.RateCursors();
        var source = invalid.continuousSources[1];
        var heat = invalid.incomingTemperatureDeltas.Select(Bits).ToArray();
        var water = invalid.incomingMoistureDeltas.Select(Bits).ToArray();
        // Source target wind and oxygen are carried; mist,
        // pressure, ground and direct wind rates remain outside the cut.
        foreach (var unsupported in new[] { new AtmosphereSourceRates { MistPerTick = 1 },
            new AtmosphereSourceRates { WindPerTick = new Vector2 { x = 1 } }, WindowRates(float.MaxValue, 0) })
        {
            source.RatesPerTick = unsupported;
            Check(!invalid.ReserveInputs() && invalid.reserved.Count == 0 &&
                cursors.SequenceEqual(invalid.RateCursors()) &&
                heat.SequenceEqual(invalid.incomingTemperatureDeltas.Select(Bits)) &&
                water.SequenceEqual(invalid.incomingMoistureDeltas.Select(Bits)));
        }
    }

    static void CheckOrderedInputs()
    {
        CheckReceiptAndRefusals();
        var timely = FirstStep();
        timely.Deliver();
        timely.TimelyStep(12);
        Check(timely.pendingTemperatureDeltas[24] == 1 && timely.pendingMoistureDeltas[24] == 1 &&
            1 + (HalfUlp + HalfUlp) != 1);
        Check(timely.pendingTemperatureDeltas[30] == 0 && (1f - 1f) + HalfUlp != 0);

        var late = FirstStep();
        var pending = late.pendingTemperatureDeltas.Select(Bits).ToArray();
        var moisture = late.pendingMoistureDeltas.Select(Bits).ToArray();
        late.ProduceInputs(12);
        Check(late.ReserveInputs() && !late.StageOldest(1));
        Check(late.RateCursors().SequenceEqual(timely.RateCursors()));
        late.ProduceInputs(18);
        Check(late.ReserveInputs() && !late.StageOldest(1));
        Check(late.committedTick == 0 && late.sealedTick == 6 &&
              pending.SequenceEqual(late.pendingTemperatureDeltas.Select(Bits)) &&
              moisture.SequenceEqual(late.pendingMoistureDeltas.Select(Bits)));

        // A finished local task and a dequeued gas step still do not prove
        // successful gas collection. Keep the source owner until the receipt.
        var (graph, cycle, step) = QueueTrial();
        late.gas = cycle;
        cycle.Enqueue(graph, step);
        Check(!late.StageOldest(1) && !late.SaveReadyOrClose(18, 28));
        cycle.RequireQueued(graph, graph, true);
        DrainQueue(graph, step);
        Check(!late.TryDeliver() && graph.PendingGas.Count == 0 && late.committedTick == 0 &&
            late.sealedTick == 6 && late.engine.heat.All(h => h == 0) && late.engine.water.All(w => w == 0));
        cycle.Complete(graph, graph);
        late.gas = null;
        late.Deliver();
        Check(!late.SaveReadyOrClose(6, 28));
        late.engine.ObstacleMask[28] = 0;
        Check(!late.StageOldest(1) && late.reserved.Count == 2 && late.committedTick == 6);
        late.engine.ObstacleMask[28] = 1;
        Check(late.StageOldest(1) && !late.StageOldest(1));
        late.Deliver();
        Check(late.pendingTemperatureDeltas.Select(Bits).SequenceEqual(timely.pendingTemperatureDeltas.Select(Bits)) &&
              late.pendingMoistureDeltas.Select(Bits).SequenceEqual(timely.pendingMoistureDeltas.Select(Bits)));
        timely.TimelyStep(18);
        Check(late.StageOldest(1));
        late.Deliver();
        SameCommittedFields(timely, late);
        Check(!late.StageOldest(1) && late.SaveReadyOrClose(18));

        var full = FirstStep();
        full.ProduceInputs(12);
        Check(full.ReserveInputs());
        full.ProduceInputs(18);
        Check(full.ReserveInputs() && full.TryPair(26, 2, 3));
        Find.TickManager.TicksGame = 24;
        var cursors = full.RateCursors();
        Check(!full.ReserveInputs() && cursors.SequenceEqual(full.RateCursors()) &&
              full.incomingTemperatureDeltas[26] == 2 && full.incomingMoistureDeltas[26] == 3);
        Find.TickManager.TicksGame = 25;
        Check(full.TryPair(26, 5, 7));
        full.Deliver();
        Check(full.StageOldest(1));
        full.Deliver();
        Check(!full.ReserveInputs() && full.incomingTemperatureDeltas[26] == 7 &&
              full.incomingMoistureDeltas[26] == 10 && cursors.SequenceEqual(full.RateCursors()));
        Console.WriteLine("PASS two ordered additive cuts behind a busy worker, delayed gas receipt, " +
            "rate edit/removal, ambient rounding, closure and save refusals, no backdated cut after overflow");
    }
}
