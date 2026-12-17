using System;
using System.Linq;
using System.Threading.Tasks;
using AtmosphereOverhaul.Simulation;

partial class BoundaryTransfer
{
    static DuctGasStep SnapshotGasStep(DuctNetwork graph)
    {
        return new DuctGasStep {
            Amount = (double[])graph.NodeAmount.Clone(),
            ChainQ = (double[])graph.ChainQ.Clone(),
            GrilleQ = (double[])graph.GrilleQ.Clone(),
            PortAbs = Enumerable.Repeat(101325d, graph.Grilles.Length).ToArray(),
            Dt = graph.LastDt,
            Substeps = 2,
        };
    }

    static (DuctNetwork graph, BoundedDuctCycle cycle, DuctGasStep step) QueueTrial()
    {
        var graph = Line();
        var cycle = new BoundedDuctCycle(graph);
        graph.Recorded = true;
        graph.LastDt = .2;
        graph.FPerQ = 2;
        for (int i = 0; i < graph.NodeAmount.Length; i++) graph.NodeAmount[i] = .5 + i;
        for (int i = 0; i < graph.ChainQ.Length; i++) graph.ChainQ[i] = .25 + i;
        for (int i = 0; i < graph.GrilleQ.Length; i++)
        {
            graph.GrilleQ[i] = i % 2 == 0 ? .5 : -.5;
            graph.FRecorded[i] = graph.GrilleQ[i] * graph.FPerQ;
        }
        graph.GasAmountRef = (double[])graph.NodeAmount.Clone();
        return (graph, cycle, SnapshotGasStep(graph));
    }

    static InvalidOperationException RejectQueueAction(Action action, string label, params DuctNetwork[] graphs)
    {
        var queues = graphs.Select(graph => graph.PendingGas.ToArray()).ToArray();
        var amounts = graphs.Select(graph => graph.GasAmountRef).ToArray();
        InvalidOperationException rejected = null;
        try { action(); }
        catch (InvalidOperationException error) { rejected = error; }
        Need(rejected != null, label + " accepted");
        for (int i = 0; i < graphs.Length; i++)
        {
            Need(graphs[i].PendingGas.SequenceEqual(queues[i]), label + " changed pending queue");
            Need(ReferenceEquals(graphs[i].GasAmountRef, amounts[i]), label + " changed gas amount reference");
        }
        return rejected;
    }

    // Apply only the queue consumption and amount-reference write done by the gas mover.
    static void DrainQueue(DuctNetwork graph, DuctGasStep step)
    {
        graph.PendingGas.Clear();
        graph.GasAmountRef = step.Amount;
    }

    static void CheckBoundedQueue()
    {
        var (graph, cycle, step) = QueueTrial();
        var before = graph.GasAmountRef;
        cycle.Enqueue(graph, step);
        Need(ReferenceEquals(graph.PendingGas.Single(), step) && ReferenceEquals(graph.GasAmountRef, before),
             "single bounded publication kept the receiver amount reference");
        cycle.RequireQueued(graph, graph, true);
        Need(ReferenceEquals(graph.PendingGas.Single(), step), "authorization consumed the queue");
        DrainQueue(graph, step);
        cycle.Complete(graph, graph);
        Need(graph.PendingGas.Count == 0 && ReferenceEquals(graph.GasAmountRef, step.Amount), "bounded queue completed");
        RejectQueueAction(() => cycle.Enqueue(graph, SnapshotGasStep(graph)), "publication after completion", graph);

        CheckQueuePublicationRejections();
        CheckQueueAuthorizationRejections();
        CheckQueueCompletionRejections();
        OrdinaryQueueOwner.CheckFaultBoundaries();
        Console.WriteLine("PASS bounded queue publication, exact owner and amount references, and single completion");
    }

    // run.py links the ordinary map's worker, quarantine, and save-entry guards.
    // The harness supplies task handles, a clock, and the queue receiver boundary.
    sealed partial class OrdinaryQueueOwner
    {
        Task simulationTask, patchSimulationTask = null;
        Exception simulationException = null, patchSimulationException = null, ordinaryCycleFailure;
        readonly GasWorker gasManager = new GasWorker();

        sealed partial class GasWorker { public Task PendingGasTask { get; set; } }
        sealed class Clock
        {
            internal bool Paused;
            public void Pause() { Paused = true; }
        }
        static class Find { public static Clock TickManager; }
        static class Log { public static void Error(string message) { } }

        internal static void CheckFaultBoundaries()
        {
            foreach (bool drained in new[] { false, true })
            {
                string boundary = drained ? "after drain" : "after queue";
                var failure = new InvalidOperationException(boundary);
                var (graph, cycle, step) = QueueTrial();
                var initialAmount = graph.GasAmountRef;
                cycle.Enqueue(graph, step);
                var owner = new OrdinaryQueueOwner {
                    simulationTask = drained ? Task.CompletedTask : Task.FromException(failure)
                };
                Find.TickManager = new Clock();

                void Collect()
                {
                    owner.RequireOrdinaryWorkersHealthy();
                    cycle.RequireQueued(graph, graph, true);
                    DrainQueue(graph, step);
                    cycle.Complete(graph, graph);
                }

                if (drained) Collect();
                else Need(ReferenceEquals(RejectQueueAction(Collect, boundary, graph), failure),
                          "worker failure blocked collection before touching the queue");

                owner.LatchOrdinaryCycleFailure(failure);
                // An absent worker cannot bypass quarantine or replace its cause.
                owner.simulationTask = null;
                owner.LatchOrdinaryCycleFailure(new InvalidOperationException("later failure"));
                Need(Find.TickManager.Paused && ReferenceEquals(
                    RejectQueueAction(Collect, boundary + " retry", graph).InnerException, failure)
                    && ReferenceEquals(RejectQueueAction(owner.RequireOrdinarySaveEntry, boundary + " save", graph)
                        .InnerException, failure), "ordinary fault retained and paused " + boundary);
                Need(drained ? graph.PendingGas.Count == 0 && ReferenceEquals(graph.GasAmountRef, step.Amount)
                    : ReferenceEquals(graph.PendingGas.Single(), step) && ReferenceEquals(graph.GasAmountRef, initialAmount),
                    "exact queue and amount disposition " + boundary);
            }
            Console.WriteLine("PASS ordinary fault guards retain a queued batch and preserve a single completed drain");
        }
    }

    static void CheckQueuePublicationRejections()
    {
        RejectQueueAction(() => new BoundedDuctCycle(null), "missing cycle owner");
        var (graph, cycle, step) = QueueTrial();
        graph.PendingGas.Add(step);
        RejectQueueAction(() => new BoundedDuctCycle(graph), "occupied initial queue", graph);
        RejectQueueAction(() => cycle.Enqueue(graph, step), "occupied publication queue", graph);

        (graph, cycle, step) = QueueTrial();
        var rebuilt = Line();
        RejectQueueAction(() => cycle.Enqueue(rebuilt, step), "rebuilt owner publication", graph, rebuilt);

        (graph, cycle, step) = QueueTrial();
        cycle.Enqueue(graph, step);
        RejectQueueAction(() => cycle.Enqueue(graph, step), "duplicate publication", graph);

        var invalid = new (string label, Action<DuctNetwork,DuctGasStep> edit)[] {
            ("unrecorded graph", (g, s) => g.Recorded = false),
            ("unfinished graph", (g, s) => g.Prepared = true),
            ("missing substeps", (g, s) => s.Substeps = 0),
            ("wrong dt", (g, s) => s.Dt *= 2),
            ("matching nonpositive dt", (g, s) => s.Dt = g.LastDt = 0),
            ("nonfinite dt", (g, s) => s.Dt = double.NaN),
            ("amount alias", (g, s) => s.Amount = g.NodeAmount),
            ("chain flow alias", (g, s) => s.ChainQ = g.ChainQ),
            ("grille flow alias", (g, s) => s.GrilleQ = g.GrilleQ),
            ("amount length", (g, s) => s.Amount = new double[0]),
            ("different amount", (g, s) => s.Amount[0] += 1),
            ("different chain flow", (g, s) => s.ChainQ[0] += 1),
            ("different grille flow", (g, s) => s.GrilleQ[0] += 1),
            ("grille differs from Record", (g, s) => g.FRecorded[0] += 1),
            ("nonfinite pressure", (g, s) => s.PortAbs[0] = double.PositiveInfinity),
        };
        foreach (var (label, edit) in invalid)
        {
            (graph, cycle, step) = QueueTrial();
            edit(graph, step);
            RejectQueueAction(() => cycle.Enqueue(graph, step), label, graph);
        }
    }

    static void CheckQueueAuthorizationRejections()
    {
        var (graph, cycle, step) = QueueTrial();
        RejectQueueAction(() => cycle.RequireQueued(graph, graph, true), "authorization before publication", graph);

        (graph, cycle, step) = QueueTrial();
        cycle.Enqueue(graph, step);
        RejectQueueAction(() => cycle.RequireQueued(graph, graph, false), "receiver not ready", graph);
        RejectQueueAction(() => cycle.RequireQueued(graph, graph, true), "receiver retry after refusal", graph);

        foreach (bool replaceGraph in new[] { true, false })
        {
            (graph, cycle, step) = QueueTrial();
            cycle.Enqueue(graph, step);
            var rebuilt = Line();
            RejectQueueAction(() => cycle.RequireQueued(replaceGraph ? rebuilt : graph, replaceGraph ? graph : rebuilt, true),
                              "stale graph or receiver at authorization", graph, rebuilt);
        }

        var invalid = new (string label, Action<DuctNetwork> edit)[] {
            ("missing published step", g => g.PendingGas.Clear()),
            ("same-value replacement step", g => g.PendingGas[0] = SnapshotGasStep(g)),
            ("extra step", g => g.PendingGas.Add(SnapshotGasStep(g))),
            ("reordered steps", g => { g.PendingGas.Add(SnapshotGasStep(g)); g.PendingGas.Reverse(); }),
            ("replaced amount on published step", g => g.PendingGas[0].Amount = (double[])g.NodeAmount.Clone()),
            ("edited flow on published step", g => g.PendingGas[0].ChainQ[0] += 1),
            ("edited positive port pressure on published step", g => g.PendingGas[0].PortAbs[0] += 1),
            ("edited positive substeps on published step", g => g.PendingGas[0].Substeps += 1),
            ("receiver already used the amount", g => g.GasAmountRef = g.PendingGas[0].Amount),
        };
        foreach (var (label, edit) in invalid)
        {
            (graph, cycle, step) = QueueTrial();
            cycle.Enqueue(graph, step);
            edit(graph);
            RejectQueueAction(() => cycle.RequireQueued(graph, graph, true), label, graph);
        }

        (graph, cycle, step) = QueueTrial();
        cycle.Enqueue(graph, step);
        cycle.RequireQueued(graph, graph, true);
        RejectQueueAction(() => cycle.RequireQueued(graph, graph, true), "duplicate drain authorization", graph);
    }

    static void CheckQueueCompletionRejections()
    {
        var (graph, cycle, step) = QueueTrial();
        cycle.Enqueue(graph, step);
        DrainQueue(graph, step);
        RejectQueueAction(() => cycle.Complete(graph, graph), "completion without drain authorization", graph);

        (graph, cycle, step) = QueueTrial();
        cycle.Enqueue(graph, step);
        cycle.RequireQueued(graph, graph, true);
        graph.GasAmountRef = step.Amount;
        RejectQueueAction(() => cycle.Complete(graph, graph), "completion with undrained queue", graph);

        (graph, cycle, step) = QueueTrial();
        cycle.Enqueue(graph, step);
        cycle.RequireQueued(graph, graph, true);
        graph.PendingGas.Clear();
        graph.GasAmountRef = (double[])step.Amount.Clone();
        RejectQueueAction(() => cycle.Complete(graph, graph), "completion with same-value amount copy", graph);

        foreach (bool replaceGraph in new[] { true, false })
        {
            (graph, cycle, step) = QueueTrial();
            cycle.Enqueue(graph, step);
            cycle.RequireQueued(graph, graph, true);
            DrainQueue(graph, step);
            var rebuilt = Line();
            RejectQueueAction(() => cycle.Complete(replaceGraph ? rebuilt : graph, replaceGraph ? graph : rebuilt),
                              "stale graph or receiver at completion", graph, rebuilt);
        }

        (graph, cycle, step) = QueueTrial();
        cycle.Enqueue(graph, step);
        cycle.RequireQueued(graph, graph, true);
        DrainQueue(graph, step);
        cycle.Complete(graph, graph);
        RejectQueueAction(() => cycle.Complete(graph, graph), "duplicate completion", graph);
    }
}
