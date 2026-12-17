using System;
using System.Linq;

partial class Cases
{
    int CommitDetectedSourcesUnsafe(int coarseInterval)
    {
        Check(System.Threading.Monitor.IsEntered(continuousSourcesLock) &&
            !System.Threading.Monitor.IsEntered(incomingDeltasLock) && coarseInterval == 6);
        ApplyContinuousSourcesUnsafe();
        return CurrentGameTick;
    }

    float[][] IncomingBuffers() => new[]
    {
        incomingTemperatureDeltas, incomingMoistureDeltas, incomingVelocityXDeltas, incomingVelocityZDeltas,
        incomingPressureDeltas, incomingMistDeltas, incomingOxygenDeltas, incomingExplosionVelocityX,
        incomingExplosionVelocityZ, incomingExplosionPressureResidue, incomingMixWeight, incomingMixHeat,
        incomingGroundTemperatureDeltas, pendingTemperatureDeltas, pendingMoistureDeltas,
        engine.VelocityX.Read, engine.VelocityZ.Read
    };

    (int id, int last, int patch, int elapsed)[] RateCursors() => continuousSources.Values
        .Select(s => (s.Id, s.LastAppliedTick, s.PatchLastAppliedTick, s.LastApplicationDeltaTicks)).ToArray();

    void RefuseIncoming(string reason)
    {
        var buffers = IncomingBuffers();
        var bits = buffers.Select(a => a?.Select(Bits).ToArray()).ToArray();
        var cursors = RateCursors();
        var wind = boundedWindInputs;
        try
        {
            DrainBoundedIncoming(6);
        }
        catch (InvalidOperationException)
        {
            var after = IncomingBuffers();
            for (int i = 0; i < bits.Length; i++)
                if (!ReferenceEquals(buffers[i], after[i]) ||
                    (bits[i] != null && !bits[i].SequenceEqual(after[i].Select(Bits))))
                    throw new Exception("Rejected input mutated a buffer: " + reason);
            Check(ReferenceEquals(wind, boundedWindInputs) && cursors.SequenceEqual(RateCursors()));
            return;
        }
        throw new Exception("Bounded incoming guard accepted invalid state: " + reason);
    }

    void CheckChannel(ref float[] channel, string name)
    {
        var saved = channel;
        channel = new[] { .25f, -.5f };
        RefuseIncoming(name + " partially blocked");
        channel = new[] { .25f };
        RefuseIncoming(name + " short");
        channel = new[] { .25f, 0f, 0f };
        RefuseIncoming(name + " long");
        channel = new[] { float.NaN, 0f };
        RefuseIncoming(name + " NaN");
        channel = new[] { float.PositiveInfinity, 0f };
        RefuseIncoming(name + " infinity");
        channel = new[] { float.NegativeInfinity, 0f };
        RefuseIncoming(name + " negative infinity");
        channel = saved;
    }

    void CheckIncomingMix()
    {
        incomingMixWeight = new[] { .25f, .5f };
        incomingMixHeat = new[] { 10f, -10f };
        RefuseIncoming("mix partially blocked");
        incomingMixHeat = new[] { 10f, 0f };
        RefuseIncoming("weight alone on blocked target");
        incomingMixWeight = new[] { -.25f, 0f };
        RefuseIncoming("negative mix weight");
        incomingMixWeight = new[] { 0f, 0f };
        RefuseIncoming("weighted heat without weight");
        incomingMixWeight = null;
        RefuseIncoming("mix without weight array");
        incomingMixWeight = new[] { .25f, 0f };
        incomingMixHeat = null;
        RefuseIncoming("mix without heat array");
        incomingMixHeat = new[] { 10f };
        RefuseIncoming("short mix heat");
        incomingMixHeat = new[] { 10f, 0f };
        incomingMixWeight = new[] { .25f, 0f, 0f };
        RefuseIncoming("long mix weight");
        incomingMixWeight = new[] { float.NaN, 0f };
        RefuseIncoming("nonfinite mix weight");
        incomingMixWeight = new[] { .25f, 0f };
        incomingMixHeat = new[] { float.NegativeInfinity, 0f };
        RefuseIncoming("nonfinite weighted heat");
    }

    static void CheckBoundedRates()
    {
        var c = new Cases();
        var owner = new Thing { Map = c.map };
        Find.TickManager.TicksGame = 0;
        var rate = new AtmosphereSourceRates { TemperaturePerTick = .5f, MoisturePerTick = .25f };
        int id = c.RegisterContinuousSource(owner, "rates", 0, rate);
        var src = c.continuousSources[id];
        c.EnqueueTemperatureExternalDelta(0, 2);
        c.EnqueueMoistureExternalDelta(0, 1);
        Find.TickManager.TicksGame = 2;
        owner.Position = (1, 0);
        c.RefuseIncoming("owner moved before elapsed rates were flushed");
        owner.Position = (0, 0);
        owner.Spawned = false;
        c.RefuseIncoming("expired owner with accepted rates");
        owner.Spawned = true;
        src.LastAppliedTick = 3;
        c.RefuseIncoming("future rate cursor");
        src.LastAppliedTick = 0;
        Check(c.UpdateContinuousSource(owner, id, 1, rate));
        Check(src.LastAppliedTick == 2 && src.CellIndex == 1);
        Find.TickManager.TicksGame = 6;
        c.engine.ObstacleMask[1] = 0;
        c.RefuseIncoming("blocked continuous rate after explicit move");
        Check(src.LastAppliedTick == 2 && src.CellIndex == 1);
        c.engine.ObstacleMask[1] = 1;
        c.LaunchWind(6);
        Check(src.LastAppliedTick == 6);
        c.Consume(3, 1.5f, 2, 1);
        Array.Clear(c.pendingTemperatureDeltas);
        Array.Clear(c.pendingMoistureDeltas);
        c.LaunchWind(6);
        c.Consume(3, 1.5f, 2, 1);
        Find.TickManager.TicksGame = 7;
        c.engine.ObstacleMask[1] = 0;
        src.RatesPerTick = new AtmosphereSourceRates { GroundTemperaturePerTick = .125f };
        c.RequireBoundedRateTargets(7);
        src.RatesPerTick = default;
        c.RequireBoundedRateTargets(7);
        Console.WriteLine("PASS continuous targets, rate cursor, explicit move, blocked elapsed interval and reopen");
    }

    static void CheckBoundedIncomingTargets()
    {
        CheckBoundedRates();
        CheckRateOverflow();
        var blocked = new Cases();
        blocked.engine.ObstacleMask[1] = 0;
        blocked.EnqueueTemperatureExternalDelta(0, 2);
        blocked.EnqueueMoistureExternalDelta(0, 3);
        blocked.pendingTemperatureDeltas[0] = 5;
        blocked.pendingMoistureDeltas[0] = 7;
        blocked.CheckChannel(ref blocked.incomingTemperatureDeltas, nameof(incomingTemperatureDeltas));
        blocked.CheckChannel(ref blocked.incomingMoistureDeltas, nameof(incomingMoistureDeltas));
        blocked.CheckChannel(ref blocked.incomingVelocityXDeltas, nameof(incomingVelocityXDeltas));
        blocked.CheckChannel(ref blocked.incomingVelocityZDeltas, nameof(incomingVelocityZDeltas));
        blocked.CheckChannel(ref blocked.incomingPressureDeltas, nameof(incomingPressureDeltas));
        blocked.CheckChannel(ref blocked.incomingMistDeltas, nameof(incomingMistDeltas));
        blocked.CheckChannel(ref blocked.incomingOxygenDeltas, nameof(incomingOxygenDeltas));
        blocked.CheckChannel(ref blocked.incomingExplosionVelocityX, nameof(incomingExplosionVelocityX));
        blocked.CheckChannel(ref blocked.incomingExplosionVelocityZ, nameof(incomingExplosionVelocityZ));
        blocked.CheckChannel(ref blocked.incomingExplosionPressureResidue, nameof(incomingExplosionPressureResidue));
        blocked.CheckIncomingMix();

        var reopened = new Cases();
        reopened.EnqueueTemperatureExternalDelta(0, -2);
        reopened.EnqueueTemperatureExternalDelta(1, 5);
        reopened.EnqueueMoistureExternalDelta(0, 3);
        reopened.EnqueueMoistureExternalDelta(1, 7);
        reopened.engine.ObstacleMask[1] = 0;
        reopened.RefuseIncoming("heat and moisture across open and blocked targets");
        reopened.engine.ObstacleMask[1] = 1;
        reopened.LaunchWind(reopened.CurrentGameTick);
        reopened.Consume(-2, 3, 5, 7);
        Check(reopened.incomingTemperatureDeltas.All(v => v == 0) &&
              reopened.incomingMoistureDeltas.All(v => v == 0));
        Array.Clear(reopened.pendingTemperatureDeltas);
        Array.Clear(reopened.pendingMoistureDeltas);
        reopened.LaunchWind(reopened.CurrentGameTick);
        reopened.Consume(-2, 3, 5, 7);

        var empty = new Cases();
        empty.engine.ObstacleMask[1] = 0;
        empty.LaunchWind(empty.CurrentGameTick);
        empty.incomingTemperatureDeltas = new float[2];
        empty.incomingMoistureDeltas = new float[2];
        empty.incomingMixWeight = new float[2];
        empty.incomingMixHeat = new float[2];
        empty.incomingGroundTemperatureDeltas = new[] { 0f, 8f };
        empty.LaunchWind(empty.CurrentGameTick);
        empty.Consume(0, 0, 0, 0);

        var malformedMask = new Cases();
        malformedMask.EnqueueTemperatureExternalDelta(0, -2);
        malformedMask.engine.ObstacleMask = null;
        malformedMask.RefuseIncoming("missing mask");
        malformedMask.engine.ObstacleMask = new[] { 1f };
        malformedMask.RefuseIncoming("wrong mask size");
        malformedMask.engine.ObstacleMask = new[] { float.PositiveInfinity, 1f };
        malformedMask.RefuseIncoming("nonfinite target mask");

        var mix = new Cases
        {
            incomingMixWeight = new[] { .25f, .5f },
            incomingMixHeat = new[] { -10f, 0f }
        };
        mix.LaunchWind(mix.CurrentGameTick);
        Console.WriteLine("PASS bounded incoming target guard, untouched refusals, mix pairs, empty input and one delivery after reopen");
    }

    static void CheckRateOverflow()
    {
        Find.TickManager.TicksGame = 0;
        var wind = new Cases();
        var windOwner = new Thing { Map = wind.map };
        Check(wind.RegisterContinuousSource(windOwner, "elapsed wind", 0,
            new AtmosphereSourceRates { WindPerTick = new Vector2 { x = float.MaxValue / 2 } }) > 0);
        wind.EnqueueTemperatureExternalDelta(1, 2f);
        wind.EnqueueVelocityExternalDelta(1, 3f, -4f);
        Find.TickManager.TicksGame = 6;
        wind.RefuseIncoming("elapsed wind overflows before drain");

        Find.TickManager.TicksGame = 0;
        var heat = new Cases();
        var heatOwner = new Thing { Map = heat.map };
        var rates = new AtmosphereSourceRates { TemperaturePerTick = .75f * float.MaxValue };
        Check(heat.RegisterContinuousSource(heatOwner, "first heat", 0, rates) > 0);
        Check(heat.RegisterContinuousSource(heatOwner, "second heat", 0, rates) > 0);
        heat.EnqueueTemperatureExternalDelta(1, 2f);
        heat.EnqueueMoistureExternalDelta(0, 3f);
        Find.TickManager.TicksGame = 1;
        heat.RefuseIncoming("two finite heat rates overflow together before drain");
        Console.WriteLine("PASS elapsed wind and accumulated heat overflow refuse before queue or cursor movement");
    }
}
