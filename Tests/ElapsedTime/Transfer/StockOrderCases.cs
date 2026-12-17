using System;
using System.IO;
using System.Threading.Tasks;
using AtmosphereOverhaul.Simulation;
using Verse;

partial class BoundaryTransfer
{
    // The packed word stands in for RW1.7's gasDensityDeflate. Its position
    // before the AO map component matches the real save. The drain and both
    // the packed-channel write and original-cell ledger use linked AO code.
    static void CheckStockSaveOrder()
    {
        OrdinaryQueueOwner.CheckSaveRefusals();
        var inside = new Receiver().SaveStockOrder(collectInComponent: true);
        var before = new Receiver().SaveStockOrder(collectInComponent: false);
        Need(inside.Word == 0xa0b0c0fau && inside.Due == .5d,
            "collecting in the AO component preserves the pre-drain packed word with the post-drain debt");
        Need(before.Word == 0xa0b0c0fbu && before.Due == inside.Due &&
            (before.Word & 0xffffff00u) == (inside.Word & 0xffffff00u),
            "collection before serialization persists the accepted unit, residual debt and sibling channels");
        Console.WriteLine("PASS stock save ordering preserves the packed bridge payment and original-cell residue");

        new Receiver().CheckLegacySaveOrder();
    }

    // Link the map's settlement methods. Only the task handles, scheduled
    // gas callback and map surroundings are supplied here. The successful
    // local callback uses the actual AO duct drain on the queued batch.
    sealed partial class OrdinaryQueueOwner
    {
        DuctNetwork ductNetwork, boundedMapGraph;
        BoundedDuctCycle boundedDuctCycle;
        bool OrdinaryScheduler => true;
        bool PartialPauseMoversAbsent() => true;
        bool BoundedReceiversIntact() => ductNetwork == boundedMapGraph;
        bool ductTopologyDirty = false, masksDirty = false;
        Action drain;
        sealed partial class GasWorker
        {
            public DuctNetwork Ducts;
            public bool HasPendingDuctGas => Ducts.PendingGas.Count != 0;
            public Action onGas;
            public void CompleteScheduledBatchIfReady(bool reject, bool allowDuctDrain)
            {
                Need(reject && !allowDuctDrain && HasPendingDuctGas, "gas must preserve duct ownership");
                PendingGasTask = null;
                onGas?.Invoke();
            }
        }
        void CompleteFinishedSimulation()
        {
            Need(gasManager.PendingGasTask == null, "gas worker still owns the receiver");
            boundedDuctCycle?.RequireQueued(ductNetwork, gasManager.Ducts, true);
            drain();
            boundedDuctCycle?.Complete(ductNetwork, gasManager.Ducts);
            simulationTask = null;
            boundedDuctCycle = null;
        }
        void CompleteFinishedPatchSimulation()
        {
            Need(patchSimulationTask == null, "no patch worker in Legacy bridge fixture");
        }
        static OrdinaryQueueOwner Prepare(DuctNetwork graph, BoundedDuctCycle cycle, Action drain)
        {
            Find.TickManager = new Clock { Paused = true };
            var owner = new OrdinaryQueueOwner { ductNetwork = graph, boundedMapGraph = graph,
                boundedDuctCycle = cycle, drain = drain, simulationTask = Task.CompletedTask };
            owner.gasManager.Ducts = graph;
            owner.gasManager.PendingGasTask = Task.CompletedTask;
            return owner;
        }
        internal static void Save(DuctNetwork graph, BoundedDuctCycle cycle, Action drain, Action write)
        {
            var owner = Prepare(graph, cycle, drain);
            owner.SettleBoundedSaveWorkers();
            owner.RequireBoundedSaveSettled();
            write();
            owner.RequireBoundedSaveSettled();
        }

        internal static void SettleLegacyForSave(DuctNetwork graph, Action drain)
        {
            var owner = Prepare(graph, null, drain);
            owner.SettleOrdinaryWorkersForSave();
            owner.SettleOrdinaryWorkersForSave();
        }

        internal static void CheckSaveRefusals()
        {
            foreach (string fault in new[] { "busy", "gas", "local", "late", "receiver", "after", "foreign", "null", "altered" })
            {
                var (graph, cycle, step) = QueueTrial();
                cycle.Enqueue(graph, step);
                int drains = 0;
                var owner = Prepare(graph, cycle, () =>
                {
                    drains++;
                    DrainQueue(graph, step);
                    if (fault == "after") throw new InvalidOperationException("after payment");
                });
                if (fault == "foreign") graph.PendingGas[0] = SnapshotGasStep(graph);
                if (fault == "null") graph.PendingGas[0] = null;
                if (fault == "altered") step.PortAbs[0] += 1;
                var failed = new InvalidOperationException(fault);
                if (fault == "busy") owner.simulationTask = new TaskCompletionSource<bool>().Task;
                if (fault == "gas") owner.gasManager.PendingGasTask = Task.FromException(failed);
                if (fault == "local") owner.simulationTask = Task.FromException(failed);
                if (fault == "late") owner.gasManager.onGas = () => owner.simulationException = failed;
                if (fault == "receiver") owner.gasManager.onGas = () => owner.gasManager.Ducts = Line();
                bool refused = false;
                try { owner.SettleBoundedSaveWorkers(); }
                catch (InvalidOperationException) { refused = true; }
                Need(refused && drains == (fault == "after" ? 1 : 0) &&
                    graph.PendingGas.Count == 1 - drains, "unsafe save entered writer " + fault);
                if (fault == "foreign" || fault == "null" || fault == "altered")
                    Need(owner.gasManager.PendingGasTask != null, "published scheduled gas despite bad queue");
                RejectQueueAction(owner.RequireBoundedSaveSettled, "unsettled writer " + fault, graph);
                if (fault != "busy")
                    RejectQueueAction(() => owner.SettleBoundedSaveWorkers(), "quarantined retry " + fault, graph);
            }
        }
    }

    sealed partial class Receiver
    {
        internal void CheckLegacySaveOrder()
        {
            var net = Ducts = SmokeGraph();
            gases.RemoveRange(0, Smoke);
            net.PendingGas.Add(SmokeStep(net, -.625d, 0d));
            const int donor = 24;
            packed[donor] = 0xa0b0c064u;
            int drains = 0;
            uint word = 0;
            double concentration = 0;
            string file = Path.GetFullPath(Guid.NewGuid().ToString("N") + ".xml");
            void Fields()
            {
                if (Scribe.mode == LoadSaveMode.Saving)
                {
                    OrdinaryQueueOwner.SettleLegacyForSave(net, () => { drains++; ApplyPendingDuctGas(); });
                    word = packed[donor];
                    concentration = net.GasConc[SmokeSpecies][net.KeyNode[net.GrilleKey[0]]];
                }
                Scribe.EnterNode("gasGrid");
                Scribe_Values.Look(ref word, "packedWord");
                Scribe.ExitNode();
                Scribe.EnterNode("components");
                Scribe_Values.Look(ref concentration, "ductConcentration");
                Scribe.ExitNode();
            }

            try
            {
                Scribe.saver.InitSaving(file, "savegame");
                Fields();
                Scribe.saver.FinalizeSaving();
                word = 0;
                concentration = 0;
                Scribe.loader.InitLoading(file);
                Fields();
                Need(drains == 1 && net.PendingGas.Count == 0 && word == 0xa0b0c062u && concentration > 0d,
                    $"Legacy save wrote {word:x8}, concentration {concentration}, drains {drains} and {net.PendingGas.Count} queued steps");
                Console.WriteLine("PASS ordinary Legacy save settles the bridge donor and duct before writing either store.");
            }
            finally
            {
                Scribe.ForceStop();
                File.Delete(file);
            }
        }

        internal (uint Word, double Due) SaveStockOrder(bool collectInComponent)
        {
            var net = Ducts = SmokeGraph();
            var step = SmokeStep(net, -.625d, 0d);
            var cycle = new BoundedDuctCycle(net);
            net.Recorded = true;
            net.LastDt = step.Dt;
            net.FPerQ = 2;
            for (int i = 0; i < net.GrilleQ.Length; i++)
            {
                net.GrilleQ[i] = step.GrilleQ[i];
                net.FRecorded[i] = step.GrilleQ[i] * net.FPerQ;
            }
            step.Amount = (double[])net.NodeAmount.Clone();
            cycle.Enqueue(net, step);
            net.GasGiveCarry[SmokeSpecies] = new[] { 0d, 0d, 1.5d };
            packed[Cell] = FreeSmokeWord;
            var mask = new float[NumGridCells];
            foreach (var grille in net.Grilles) mask[grille.Port] = 1f;

            void Collect()
            {
                Need(net.PendingGas.Count == 1 && ReferenceEquals(net.PendingGas[0], step),
                    "stock save collection consumes exactly the queued step");
                ApplyBoundedDuctGas(net, mask);
                Need(net.PendingGas.Count == 0 && ReferenceEquals(net.GasAmountRef, step.Amount) &&
                    packed[Cell] == 0xa0b0c0fbu && net.GasGiveCarry[SmokeSpecies][2] == .5d,
                    "settled bridge payment and unaccepted remainder");
            }

            string file = Path.GetFullPath(Guid.NewGuid().ToString("N") + ".xml");
            uint word = 0;
            string payload = null;
            void Fields()
            {
                bool writing = Scribe.mode == LoadSaveMode.Saving;
                Scribe.EnterNode("game");
                Scribe.EnterNode("maps");
                Scribe.EnterNode("li");
                Scribe.EnterNode("gasGrid");
                if (writing) word = packed[Cell];
                Scribe_Values.Look(ref word, "packedWord");
                Scribe.ExitNode();

                Scribe.EnterNode("components");
                Scribe.EnterNode("li");
                if (writing)
                {
                    Scribe.saver.WriteAttribute("Class", "AtmosphereOverhaul.RimWorld.AtmosphereMapComponent");
                    if (collectInComponent)
                    {
                        cycle.RequireQueued(net, net, true);
                        Collect();
                        cycle.Complete(net, net);
                    }
                    payload = ledger.PreviewCollection(uniqueID, net, true);
                    Need(payload != null, "settled original-cell snapshot");
                }
                Scribe_Values.Look(ref payload, "aoDuctDelivery");
                Scribe.ExitNode();
                Scribe.ExitNode();
                Scribe.ExitNode();
                Scribe.ExitNode();
                Scribe.ExitNode();
            }

            void Write() => SafeSaver.Save(file, "savegame", Fields);

            try
            {
                if (collectInComponent) Write();
                else OrdinaryQueueOwner.Save(net, cycle, Collect, Write);

                Need(net.GasGiveCarry[SmokeSpecies][2] == .5d && ledger.Due(Cell, SmokeSpecies) == 0d,
                    "snapshot leaves graph debt owned by the same live graph");
                word = 0;
                payload = null;
                Scribe.loader.InitLoading(file);
                Fields();
                Need(payload != null, "stock-shaped save contains the AO component payload");
                return (word, DuctDeliveries.Restore(
                    uniqueID, Size.x, Size.z, payload).Due(Cell, SmokeSpecies));
            }
            finally
            {
                Scribe.ForceStop();
                File.Delete(file);
            }
        }
    }
}
