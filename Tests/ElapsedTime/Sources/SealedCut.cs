using System;
using System.Threading;
using System.Threading.Tasks;

// Candidate protocol only. One coordinator owns the clock, owner lifetime and mask.
// A paired producer must hold the incoming lock across both Legacy enqueue calls.
partial class Cases
{
    int committedTick;
    int? sealedTick;

    bool Ready(int tick, bool requireSettled, int closingCell = -1)
    {
        if (!PartialOwnerReady() || incomingTemperatureDeltas?.Length != engine.Size ||
            incomingMoistureDeltas?.Length != engine.Size) return false;
        for (int i = 0; i < engine.Size; i++)
        {
            float t = incomingTemperatureDeltas[i], m = incomingMoistureDeltas[i];
            if (!IsFinite(t) || !IsFinite(m)) return false;
            if ((t != 0 || m != 0) && (requireSettled || engine.ObstacleMask[i] <= 0)) return false;
        }
        foreach (var source in continuousSources.Values)
        {
            var owner = source.Owner;
            if (owner == null || owner.Destroyed || !owner.Spawned || owner.Map != map ||
                !AreSourceRatesFinite(source.RatesPerTick) || source.LastAppliedTick < committedTick ||
                source.LastAppliedTick > tick || (requireSettled && source.LastAppliedTick != tick))
                return false;
            int i = source.CellIndex;
            if ((uint)i >= engine.Size || i == closingCell || engine.ObstacleMask[i] <= 0 ||
                owner.Position.x + source.OwnerOffsetX != i % engine.Width ||
                owner.Position.z + source.OwnerOffsetZ != i / engine.Width) return false;
        }
        return true;
    }

    bool SaveReadyOrClose(int tick, int closingCell = -1)
    {
        lock (continuousSourcesLock)
        lock (incomingDeltasLock)
        {
            if (tick != committedTick || !Ready(tick, true, closingCell)) return false;
            // Only a save preflight. A live save must keep producers excluded through capture.
            if (closingCell >= 0) engine.ObstacleMask[closingCell] = 0;
            return true;
        }
    }

    bool Seal(int tick, Action betweenDrains = null, int interval = 12)
    {
        lock (continuousSourcesLock)
        lock (incomingDeltasLock)
        {
            if (tick != committedTick + interval || !Ready(tick, false)) return false;
            sealedTick = tick;
            Find.TickManager.TicksGame = tick;
            Array.Clear(pendingTemperatureDeltas);
            Array.Clear(pendingMoistureDeltas);
            DrainIncomingTemperatureDeltasUnsafe();
            betweenDrains?.Invoke();
            DrainMoisture();
            ApplyContinuousSourcesUnsafe();
            return true;
        }
    }

    void Deliver() => Check(TryDeliver());

    bool TryDeliver()
    {
        if (!sealedTick.HasValue || gas != null) return false;
        engine.ApplyTemperatureDeltas(pendingTemperatureDeltas, 1);
        engine.ApplyMoistureDeltas(pendingMoistureDeltas, 1);
        committedTick = sealedTick.Value;
        sealedTick = null;
        return true;
    }

    bool TryPair(int i, float t, float m)
    {
        lock (incomingDeltasLock)
        {
            if (engine.ObstacleMask[i] <= 0) return false;
            EnqueueTemperatureExternalDelta(i, t);
            EnqueueMoistureExternalDelta(i, m);
            return true;
        }
    }

    static void ExpectBusy(object gate)
    {
        if (!Monitor.TryEnter(gate)) return;
        Monitor.Exit(gate);
        throw new Exception("Producer entered during cut");
    }

    void CheckSealedCut()
    {
        Find.TickManager.TicksGame = 0;
        var owner = new Thing { Map = map };
        var source = new ContinuousSource { Id = 1, SourceKey = "sealed", Owner = owner,
            RatesPerTick = new AtmosphereSourceRates { TemperaturePerTick = .25f, MoisturePerTick = .5f } };
        continuousSources.Add(1, source);
        Check(TryPair(0, 2, 3));
        Check(!SaveReadyOrClose(0));
        var saved = incomingMoistureDeltas;
        incomingMoistureDeltas = null;
        Check(!Seal(12) && !SaveReadyOrClose(0));
        incomingMoistureDeltas = saved;
        owner.Position = (1, 0);
        Check(!Seal(12));
        owner.Position = (0, 0);
        owner.Destroyed = true;
        Check(!Seal(12));
        owner.Destroyed = false;
        Check(source.LastAppliedTick == 0 && incomingTemperatureDeltas[0] == 2 && saved[0] == 3);

        Task producer = null;
        using (var probed = new ManualResetEventSlim())
        {
            Check(Seal(12, () =>
            {
                producer = Task.Run(() =>
                {
                    try
                    {
                        ExpectBusy(incomingDeltasLock);
                        ExpectBusy(continuousSourcesLock);
                    }
                    finally { probed.Set(); }
                    Check(TryPair(0, 5, 7));
                });
                Check(probed.Wait(TimeSpan.FromSeconds(5)));
            }));
            Check(producer.Wait(TimeSpan.FromSeconds(5)));
        }
        Check(!SaveReadyOrClose(12) && !SaveReadyOrClose(12, 0) && !Seal(24));
        Deliver();
        Check(engine.heat[0] == 5 && engine.water[0] == 9);
        Check(!SaveReadyOrClose(12) && !SaveReadyOrClose(12, 0));
        Check(Seal(24));
        Check(!SaveReadyOrClose(24));
        Deliver();
        Check(engine.heat[0] == 13 && engine.water[0] == 22);
        Check(SaveReadyOrClose(24) && !SaveReadyOrClose(24, 0));

        // Flush while the owner is still valid. Never infer the end of a lost interval.
        Find.TickManager.TicksGame = 28;
        Check(UnregisterContinuousSource(owner, 1));
        owner.Destroyed = true;
        Check(!SaveReadyOrClose(28, 0) && Seal(36));
        Check(!SaveReadyOrClose(36, 0));
        Deliver();
        Check(SaveReadyOrClose(36, 0) && engine.heat[0] == 14 && engine.water[0] == 24);
        Check(engine.ObstacleMask[0] == 0 && !TryPair(0, 2, 3));
        Check(Seal(48));
        Deliver();
        Check(engine.heat[0] == 14 && engine.water[0] == 24 && SaveReadyOrClose(48));
        // Bypass the guarded producer to verify containment at the consumer too.
        EnqueueTemperatureExternalDelta(0, 2);
        EnqueueMoistureExternalDelta(0, 3);
        Check(!Seal(60) && !SaveReadyOrClose(48) &&
            incomingTemperatureDeltas[0] == 2 && incomingMoistureDeltas[0] == 3);
        Console.WriteLine("PASS sealed 12-tick source cut, both locks, delivered (5,9) -> (13,22) -> (14,24); " +
            "save/closure, missing buffer, movement, expiry and blocked target refusals");
    }
}
