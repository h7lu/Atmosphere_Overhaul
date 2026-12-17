using System;
using System.Collections.Generic;
using System.Linq;
using AtmosphereOverhaul.Simulation;

// Detached worker state. The source fixture checks moisture separately.
// Heat enters the four-cell thermal model before each fixed-duration step.
sealed partial class Trial
{
    internal static Trial StartRecovery() => new Trial();
    internal DuctNetwork Graph => net;

    internal DuctGasStep RunCut(int end, float[] heat)
    {
        Check(end == tick + 6, "skipped or repeated interval");
        foreach (int c in ports) t[c] += heat[c];
        Step(6, 6);
        Check(peak <= 2000 && peakQ <= 40 && maxRecordQ <= 4 &&
            pressureErrorBound < .01 && maxBalance < 1e-10, "recovery control");
        return new DuctGasStep {
            Amount = (double[])net.NodeAmount.Clone(),
            ChainQ = (double[])net.ChainQ.Clone(),
            GrilleQ = (double[])net.GrilleQ.Clone(),
            PortAbs = ports.Select(c => (double)Ambient + p[c]).ToArray(),
            Dt = net.LastDt,
            Substeps = net.Substeps(net.ChainQ, net.GrilleQ, net.NodeAmount, net.LastDt)
        };
    }

    internal long[] ResultBits()
    {
        return new[] { (long)tick, steps }
            .Concat(new[] { p, t, pending }.SelectMany(a => a).Select(v => (long)BitConverter.SingleToInt32Bits(v)))
            .Concat(new[] { volume, gross, accepted, net.ChainQ, net.GrilleQ, net.NodeT, net.GasAmountRef }
                .SelectMany(a => a).Select(BitConverter.DoubleToInt64Bits)).ToArray();
    }
}

partial class Cases
{
    static List<long[]> RunRecovery(bool delayed, bool interruptDrain = false, bool reloadOffers = false)
    {
        var c = FirstStep();
        var worker = Trial.StartRecovery();
        var graph = worker.Graph;
        var history = new List<long[]>();
        var launches = new List<int>();
        var collections = new List<int>();
        int peakDue = 0;
        int finish = -1;
        for (int now = 6; now <= 32; ++now)
        {
            Find.TickManager.TicksGame = now;
            if (now == finish)
            {
                // The late local task is done at 18. The receiver is busy until 19.
                if (delayed && now == 18)
                {
                    Check(c.gas.InspectQueued(graph, graph) != null && !c.TryDeliver());
                    finish++;
                }
                else
                {
                    var step = graph.PendingGas.Single();
                    c.gas.RequireQueued(graph, graph, true);
                    DrainQueue(graph, step);
                    Check(!c.TryDeliver());
                    if (interruptDrain)
                    {
                        // Stop after amount installation, without a completion receipt.
                        Check(c.committedTick == 0 && c.sealedTick == 6 && c.reserved.Count == 2 &&
                              !c.StageOldest(1) && !c.SaveReadyOrClose(now) && history.Count == 0);
                        return history;
                    }
                    c.gas.Complete(graph, graph);
                    c.gas = null;
                    c.Deliver();
                    if (reloadOffers && now == 19)
                    {
                        Check(c.gas == null && c.reserved.Count == 2 && c.committedTick == 6);
                        var saved = c.PackPendingOffers(c.reserved, Capacity, 6, 18, c.generation);
                        var restored = c.ReadPendingOffers(saved, Capacity, 6, 18, c.generation);
                        Check(restored != null && restored.Count == 2);
                        c.reserved.Clear();
                        foreach (var input in restored) c.reserved.Enqueue(input);
                    }
                    collections.Add(now);
                    Check(!c.TryDeliver() && c.committedTick == (history.Count + 1) * 6);
                    history.Add(worker.ResultBits().Concat(new[] { c.pendingTemperatureDeltas,
                        c.pendingMoistureDeltas, c.engine.heat, c.engine.water }
                        .SelectMany(a => a).Select(x => (long)Bits(x))).ToArray());
                }
            }
            if (now == 8 || now == 14) c.EditInputs(now + 4);
            if (now == 22 || now == 28) Check(c.TryPair(28, -.25f, .03125f));
            if (now > 6 && now % 6 == 0)
            {
                if (delayed) Check(c.ReserveInputs());
                else
                {
                    Check(c.sealedTick == null && c.gas == null);
                    Array.Clear(c.pendingTemperatureDeltas);
                    Array.Clear(c.pendingMoistureDeltas);
                    c.pendingTemperatureDeltas[24] = c.pendingMoistureDeltas[24] = c.pendingTemperatureDeltas[30] = 1;
                    c.LaunchWind(now).Apply(c.engine.VelocityX.Read, c.engine.VelocityZ.Read);
                    c.sealedTick = now;
                }
            }
            peakDue = Math.Max(peakDue, now - now % 6 - c.committedTick);
            if (c.gas != null || (!c.sealedTick.HasValue && !c.StageOldest(1))) continue;
            Check(c.sealedTick <= now && c.sealedTick == c.committedTick + 6);
            c.gas = new BoundedDuctCycle(graph);
            c.gas.Enqueue(graph, worker.RunCut(c.sealedTick.Value, c.pendingTemperatureDeltas));
            launches.Add(now);
            finish = delayed && now == 6 ? 18 : now + 2;
        }
        Check(launches.SequenceEqual(delayed ? new[] {6,19,21,24,30} : new[] {6,12,18,24,30}) &&
              collections.SequenceEqual(delayed ? new[] {19,21,23,26,32} : new[] {8,14,20,26,32}) &&
              peakDue == (delayed ? 18 : 6) && history.Count == 5 && c.committedTick == 30 && c.gas == null && !c.sealedTick.HasValue &&
              c.reserved.Count == 0 && graph.PendingGas.Count == 0 && !c.SaveReadyOrClose(32));
        return history;
    }

    static void CheckRecovery()
    {
        var timely = RunRecovery(false);
        var late = RunRecovery(true);
        for (int i = 0; i < timely.Count; ++i) Check(timely[i].SequenceEqual(late[i]));
        var reloaded = RunRecovery(true, reloadOffers: true);
        for (int i = 0; i < timely.Count; ++i) Check(timely[i].SequenceEqual(reloaded[i]));
        CheckPendingSave();
        Check(RunRecovery(true, true).Count == 0);
        var edited = FirstStep();
        edited.ProduceInputs(12);
        Check(edited.ReserveInputs());
        edited.Deliver();
        edited.engine.ObstacleMask[28] = 0;
        edited.generation++;
        edited.engine.ObstacleMask[28] = 1;
        edited.generation++;
        Check(!edited.StageOldest(1) && edited.reserved.Count == 1 && edited.committedTick == 6);
        Console.WriteLine("PASS five bounded 6-tick results match by bits, late launch 6/19/21/24/30, " +
            "busy receiver, incomplete receipt and reopened cell refuse credit");
    }
}
