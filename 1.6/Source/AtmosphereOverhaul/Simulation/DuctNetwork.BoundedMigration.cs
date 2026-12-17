#if RW17
using System;
using System.Collections.Generic;
using System.Linq;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class DuctNetwork
    {
        // Copies on a staged split are never consumed directly. Under the map's
        // exclusive edit lock exactly one graph may consume these balances.
        private DuctNetwork boundedPredecessor;
        private bool boundedRetired;
        private bool boundedReceiverReplaced, boundedGeneralDeviceEdit;
        private int boundedReplacementPort = -1, boundedReplacementOldId, boundedReplacementNewId;
        private double boundedReplacementOldQ, boundedReplacementOldQPrev, boundedReplacementOldThrottle;
        private float boundedReplacementOldOpening, boundedReplacementNewOpening;
        private Dictionary<string, double> boundedReplacementOldTake;
        internal bool BoundedOwnsTransport => boundedPredecessor == null && !boundedRetired;
        internal bool BoundedTransportRetired => boundedRetired;
        internal bool BoundedReceiverReplaced => boundedReceiverReplaced;

        // A removed receiver ends this transport owner. Keep non-delivery
        // state on the old graph until a separate survivor decision.
        internal void RetireBoundedReceiver(int id,int cell,bool settled)
        {
            lock (GasLock)
            {
                RequireBoundedMigration(settled && BoundedOwnsTransport && !Prepared && PendingGas.Count==0 &&
                    GasGiveCarry.Count==0 && Grilles.Count(g=>g.Id==id)==1 &&
                    Grilles.Count(g=>g.Port==cell)==1 && Grilles.Any(g=>g.Id==id && g.Port==cell),
                    "unsettled or ambiguous removed receiver");
                boundedRetired=true;
            }
        }

        private static bool SameCarries(Dictionary<string, double[]> source, Dictionary<string, double[]> candidate)
        {
            if (source.Count != candidate.Count) return false;
            foreach (var pair in source)
                if (!candidate.TryGetValue(pair.Key, out var values) || values == null || pair.Value == null ||
                    ReferenceEquals(values, pair.Value) || !values.SequenceEqual(pair.Value)) return false;
            return true;
        }

        // Called after the post-edit registry check, immediately before the
        // no-throw map reference swap. A failed check leaves the old owner live.
        internal void AcceptBoundedMigrationFrom(DuctNetwork current, bool settled, bool previewOnly = false)
        {
            RequireBoundedMigration(!boundedGeneralDeviceEdit && settled && current != null && ReferenceEquals(current, boundedPredecessor)
                && current.BoundedOwnsTransport && !boundedRetired && !current.Prepared && !Prepared && !Recorded,
                "stale or unsettled migration");
            lock (current.GasLock)
            lock (GasLock)
            {
                bool unchanged = current.PendingGas.Count == 0 && PendingGas.Count == 0;
                if (boundedReceiverReplaced)
                    unchanged = unchanged && current.BoundedReplacementStillMatches(this);
                else
                    unchanged = unchanged && current.Grilles.SequenceEqual(Grilles) && current.Fans.SequenceEqual(Fans)
                        && SameCarries(current.GasTakeCarry, GasTakeCarry)
                        && SameCarries(current.GasGiveCarry, GasGiveCarry);
                RequireBoundedMigration(unchanged, "changed devices, queue, history or carry");
                if (previewOnly) return;
                current.boundedRetired = true;
                current.GasTakeCarry.Clear();
                current.GasGiveCarry.Clear();
                boundedPredecessor = null;
            }
        }

        internal sealed class BoundedResetNode
        {
            internal readonly int Cell;
            internal readonly byte Layer;
            internal readonly double Temperature, Vapor, Mist, Oxygen, PressureAbs, Amount, AmountReference;
            internal readonly IReadOnlyDictionary<string, double> SpeciesMass;

            internal BoundedResetNode(DuctNetwork network, int node)
            {
                Cell = network.NodeCell[node]; Layer = network.NodeLayer[node];
                Temperature = network.NodeT[node]; Vapor = network.NodeVapor[node]; Mist = network.NodeMist[node];
                Oxygen = network.NodeOxygen[node]; PressureAbs = network.NodePressureAbs[node];
                Amount = network.NodeAmount[node]; AmountReference = network.GasAmountRef?[node] ?? Amount;
                SpeciesMass = network.GasConc.ToDictionary(gas => gas.Key, gas => gas.Value[node] * AmountReference);
            }
        }

        internal sealed class BoundedMigrationReceipt
        {
            internal readonly BoundedResetNode Removed, Added;
            internal readonly int SurvivingNodes, SurvivingChains;

            internal BoundedMigrationReceipt(BoundedResetNode removed, BoundedResetNode added, int nodes, int chains)
            {
                Removed = removed; Added = added; SurvivingNodes = nodes; SurvivingChains = chains;
            }
        }

        // Compare against the actual registry before the graph constructor
        // can coalesce duplicate cells. Keep the old order for every survivor.
        internal DuctNetwork StageStoppedConnection(IList<int> cells, IList<byte> layers,
            Func<int, (double Temperature, double Vapor, double Oxygen)?> initialize, HashSet<int> edited)
            => StageBoundedPipeConnection(cells, layers, initialize, edited, false);

        // Only settled, device-stable pipe changes. General device construction
        // and retirement need the separate registry/debt boundary at the map.
        internal DuctNetwork StageBoundedPipeConnection(IList<int> cells, IList<byte> layers,
            Func<int, (double Temperature, double Vapor, double Oxygen)?> initialize, HashSet<int> edited, bool general)
        {
            RequireBoundedMigration(BoundedOwnsTransport && !Prepared && cells != null && layers != null && edited != null &&
                cells.Count == layers.Count && cells.Count <= 1024 &&
                (general ? GeneralBoundedHardware() : Fans.Length == 1 &&
                    !HasFanMomentum && FanSpeed[0] == 0 && GrilleOpening.All(value => value == 1) && StoppedComponentCount > 0),
                "invalid pipe connection owner");
            var live = new Dictionary<int, byte>();
            for (int i = 0; i < cells.Count; i++)
            {
                RequireBoundedMigration((uint)cells[i] < (long)Width * Height &&
                    !live.ContainsKey(cells[i]), "invalid or duplicate registered cell");
                live.Add(cells[i], layers[i]);
            }
            var ordered = new List<int>(cells.Count);
            var roles = new List<byte>(cells.Count);
            bool changed = false;
            for (int i = 0; i < NodeCount; i++)
            {
                int cell = NodeCell[i];
                if (!live.TryGetValue(cell, out var layer))
                {
                    RequireBoundedMigration(edited.Contains(cell) && NodeLayer[i] == LayerCommon, "unregistered or device removal");
                    changed = true;
                    continue;
                }
                RequireBoundedMigration(layer == NodeLayer[i], "changed node layer");
                changed |= edited.Contains(cell);
                ordered.Add(cell);
                roles.Add(layer);
                live.Remove(cell);
            }
            foreach (var pair in live)
            {
                RequireBoundedMigration(edited.Contains(pair.Key) && pair.Value == LayerCommon, "unregistered or device addition");
                changed = true;
                ordered.Add(pair.Key);
                roles.Add(pair.Value);
            }
            if (!changed) return this;
            var next = new DuctNetwork(Width, Height, ordered, Grilles, Fans, roles);
            next.RetainDetachedPipes(general);
            StageBoundedNodes(next, edited, initialize, general);
            return next;
        }

        // The map holds exclusive ownership after successful collection and the
        // old FIFO drain. It publishes a fresh graph only while this graph is
        // still current. The read-only initializer samples the Legacy donor.
        internal BoundedMigrationReceipt StageBoundedSingleNodeMigration(DuctNetwork next, int changedCell, bool settled,
            Func<int, (double Temperature, double Vapor, double Oxygen)?> initialize)
        {
            RequireBoundedMigration(settled && next != null && (uint)changedCell < (long)Width * Height &&
                Math.Abs(NodeCount - next.NodeCount) == 1, "requires a single changed node");
            bool removing = NodeCount > next.NodeCount;
            var divided = removing ? next : this;
            var whole = removing ? this : next;
            RequireBoundedMigration(whole.ComponentCount == 1 && divided.ComponentCount == 2 &&
                divided.GrilleComponent.All(c => c == 0 || c == 1) &&
                divided.GrilleComponent.Distinct().Count() == 2, "invalid connection shape");
            int removed = NodeOf(changedCell, false), added = next.NodeOf(changedCell, false);
            RequireBoundedMigration(removing ? removed >= 0 && added < 0 : removed < 0 && added >= 0,
                "wrong changed cell");
            var counts = StageBoundedNodes(next, new HashSet<int> { changedCell }, initialize);
            return new BoundedMigrationReceipt(removing ? new BoundedResetNode(this, removed) : null,
                removing ? null : new BoundedResetNode(next, added), counts.nodes, counts.chains);
        }

        // The caller owns a settled edit boundary, and supplies explicit changed
        // node cells from the registry. A surviving device ID must retain its
        // cell and grid; only a fan's cardinal direction may change in place.
        // New devices do not inherit another device's command,
        // inertia, or withdrawal request. Accepted gives belong to the map.
        internal void StageGeneralDeviceMigration(DuctNetwork next, HashSet<int> edited,
            Func<int, (double Temperature, double Vapor, double Oxygen)?> initialize, bool settled, int maxPorts)
        {
            RequireBoundedMigration(settled && edited != null, "invalid general device edit");
            RequireGeneralDeviceMigrationIdentity(next, maxPorts);
            next.RetainDetachedPipes(true);
            StageBoundedNodes(next, edited, initialize, general: true, deviceEdit: true);
            next.boundedGeneralDeviceEdit = true;
        }

        // The registry identity is independently checkable while the old cut
        // still owns transport. It grants no migration authority.
        internal void RequireGeneralDeviceMigrationIdentity(DuctNetwork next, int maxPorts)
        {
            RequireBoundedMigration(next != null && GeneralActiveHardware(maxPorts) &&
                next.GeneralActiveHardware(maxPorts), "invalid general device edit");
            foreach (var g in Grilles)
            {
                int at = FindGrilleById(next, g.Id);
                RequireBoundedMigration(!next.Fans.Any(f => f.Id == g.Id) &&
                    (at < 0 || g.Equals(next.Grilles[at])), "changed surviving grille identity");
            }
            foreach (var f in Fans)
            {
                int at = Array.FindIndex(next.Fans, item => item.Id == f.Id);
                RequireBoundedMigration(!next.Grilles.Any(g => g.Id == f.Id) &&
                    (at < 0 || f.Cell == next.Fans[at].Cell && f.Hidden == next.Fans[at].Hidden),
                    "changed surviving fan identity");
            }
        }

        // Publication is exclusively via DuctDeliveries.AcceptGeneralDeviceEdit.
        // Its staged balance map has already validated every old give. No
        // fallible operation follows the owner retirement in that coordinator.
        internal void AcceptGeneralDeviceMigrationFrom(DuctNetwork current, bool settled, bool previewOnly = false)
        {
            RequireBoundedMigration(settled && boundedGeneralDeviceEdit && current != null &&
                ReferenceEquals(current, boundedPredecessor) && current.BoundedOwnsTransport &&
                !boundedRetired && !Prepared && !Recorded && !current.Prepared,
                "stale general device migration");
            lock (current.GasLock)
            lock (GasLock)
            {
                RequireBoundedMigration(current.PendingGas.Count == 0 && PendingGas.Count == 0 &&
                    GasGiveCarry.Count == 0 && SameCarries(current.RemapDeviceTakes(this), GasTakeCarry),
                    "changed general device carry or queue");
                if (previewOnly) return;
                current.boundedRetired = true;
                current.GasTakeCarry.Clear();
                current.GasGiveCarry.Clear();
                boundedPredecessor = null;
            }
        }

        private Dictionary<string, double[]> RemapDeviceTakes(DuctNetwork next)
        {
            var old = CopyBoundedCarries(GasTakeCarry, 1);
            var result = new Dictionary<string, double[]>(old.Count);
            foreach (var pair in old)
            {
                var row = new double[next.Grilles.Length];
                for (int g = 0; g < row.Length; g++)
                {
                    int at = FindGrilleById(this, next.Grilles[g].Id);
                    if (at >= 0) row[g] = pair.Value[at];
                }
                result.Add(pair.Key, row);
            }
            return result;
        }

        // Jobs finishing during one worker share a single graph rebuild.
        // A touched cell present on both sides is a replacement.
        private (int nodes, int chains) StageBoundedNodes(DuctNetwork next, HashSet<int> edited,
            Func<int, (double Temperature, double Vapor, double Oxygen)?> initialize, bool general=false, bool deviceEdit=false)
        {
            RequireBoundedMigration(BoundedOwnsTransport && next != null && next.BoundedOwnsTransport && !ReferenceEquals(next, this)
                && !Prepared && !next.Prepared && !next.Recorded && Width == next.Width && Height == next.Height
                && next.GasAmountRef == null && next.GasConc.Count == 0 && next.GasTakeCarry.Count == 0
                && next.GasGiveCarry.Count == 0, "unsettled or nonfresh graph");
            lock (GasLock) RequireBoundedMigration(PendingGas.Count == 0, "old queue");
            lock (next.GasLock) RequireBoundedMigration(next.PendingGas.Count == 0, "candidate queue");
            RequireBoundedMigration((deviceEdit && general ||
                Grilles.SequenceEqual(next.Grilles) && Fans.SequenceEqual(next.Fans) &&
                Grilles.All(g => !edited.Contains(g.Port) && !edited.Contains(g.Duct)) &&
                Fans.All(f => !edited.Contains(f.Cell))) &&
                (general ? GeneralBoundedHardware() && next.GeneralBoundedHardware() &&
                    FanSpeed.All(v => v >= 0f && v <= 1f) && GrilleOpening.All(v => v >= 0f && v <= 1f) :
                    Grilles.Length == 4 && Fans.Length == 1 && Fans[0].Id > 0 && !Fans[0].Hidden &&
                    Skies.Length == 0 && next.Skies.Length == 0 &&
                    Grilles.Select(g => g.Id).Distinct().Count() == Grilles.Length &&
                    Grilles.Select(g => g.Port).Distinct().Count() == Grilles.Length &&
                    Grilles.All(g => g.Id > 0 && g.Id != Fans[0].Id && g.Floor && !g.Hidden) &&
                    GrilleKey.All(k => k >= 0) && next.GrilleKey.All(k => k >= 0) &&
                    FanChain[0] >= 0 && next.FanChain[0] >= 0),
                "changed or unsupported device identity");
            ValidateBoundedMigrationState();
            next.ValidateBoundedMigrationState();
            var prior = new int[next.NodeCount];
            var survivors = new HashSet<int>();
            var seeds = new (double Temperature, double Vapor, double Oxygen)?[next.NodeCount];
            for (int n = 0; n < next.NodeCount; n++)
            {
                if (edited.Contains(next.NodeCell[n]))
                {
                    RequireBoundedMigration((deviceEdit || next.NodeLayer[n] == LayerCommon) && initialize != null,
                        "changed device or missing Legacy initializer");
                    prior[n] = -1;
                    var sample = seeds[n] = initialize(next.NodeCell[n]);
                    if (sample.HasValue)
                        RequireBoundedMigration(double.IsFinite(sample.Value.Temperature)
                            && double.IsFinite(sample.Value.Vapor) && sample.Value.Vapor >= 0
                            && double.IsFinite(sample.Value.Oxygen) && sample.Value.Oxygen >= 0 && sample.Value.Oxygen <= 100,
                            "nonfinite or invalid Legacy sample");
                    continue;
                }
                int old = NodeOf(next.NodeCell[n], false);
                RequireBoundedMigration(old >= 0 && NodeLayer[old] == next.NodeLayer[n]
                    && survivors.Add(old), "changed survivor cell or layer");
                prior[n] = old;
            }
            for (int n = 0; n < NodeCount; n++)
                RequireBoundedMigration(survivors.Contains(n) ||
                    edited.Contains(NodeCell[n]) && (deviceEdit || NodeLayer[n] == LayerCommon), "unexpected removed node");

            // The directed-chain match includes the full FanSpec and FanSign.
            // A rotated fan keeps its rotor spin but cannot retain the old
            // chain's signed flow or throttle in a new direction.
            var chainPrior = new int[next.ChainCount];
            var retainedChains = new HashSet<int>();
            for (int c = 0; c < next.ChainCount; c++)
            {
                chainPrior[c] = FindBoundedSurvivingChain(next, c, prior);
                if (chainPrior[c] >= 0)
                    RequireBoundedMigration(retainedChains.Add(chainPrior[c]), "ambiguous chain identity");
            }

            // Allocate and validate before writing to the detached successor.
            var concentrations = new Dictionary<string, double[]>(GasConc.Count);
            foreach (var species in GasConc)
            {
                var field = new double[next.NodeCount];
                for (int n = 0; n < prior.Length; n++)
                    if (prior[n] >= 0) field[n] = species.Value[prior[n]];
                concentrations.Add(species.Key, field);
            }
            var take = deviceEdit ? RemapDeviceTakes(next) : CopyBoundedCarries(GasTakeCarry, 1);
            var give = CopyBoundedCarries(GasGiveCarry, double.PositiveInfinity);
            if (deviceEdit) give.Clear(); // authoritative gives remain on the old graph until ledger publication
            var amountReference = GasAmountRef == null ? null : new double[next.NodeCount];
            next.boundedPredecessor = this;
            for (int n = 0; n < prior.Length; n++)
            {
                int old = prior[n];
                if (old < 0)
                {
                    var seed = seeds[n];
                    if (seed.HasValue)
                    {
                        next.NodeT[n] = seed.Value.Temperature;
                        next.NodeVapor[n] = seed.Value.Vapor;
                        next.NodeMist[n] = 0;
                        next.NodeOxygen[n] = seed.Value.Oxygen;
                    }
                    if (amountReference != null) amountReference[n] = next.NodeAmount[n];
                    continue;
                }
                next.NodeT[n] = NodeT[old]; next.NodeVapor[n] = NodeVapor[old]; next.NodeMist[n] = NodeMist[old];
                next.NodeOxygen[n] = NodeOxygen[old]; next.NodePressureAbs[n] = NodePressureAbs[old];
                next.NodeAmount[n] = NodeAmount[old];
                if (amountReference != null) amountReference[n] = GasAmountRef[old];
            }
            foreach (var species in concentrations) next.GasConc.Add(species.Key, species.Value);
            foreach (var species in take) next.GasTakeCarry.Add(species.Key, species.Value);
            foreach (var species in give) next.GasGiveCarry.Add(species.Key, species.Value);
            next.GasAmountRef = amountReference;

            // Device edits remap survivors by identity, never by index or cell.
            if (deviceEdit)
            {
                for (int g = 0; g < next.Grilles.Length; g++)
                {
                    int at = FindGrilleById(this, next.Grilles[g].Id);
                    if (at < 0) continue;
                    next.GrilleOpening[g] = GrilleOpening[at];
                    if (GrilleKey[at] < 0 || next.GrilleKey[g] < 0) continue;
                    next.GrilleQ[g] = GrilleQ[at];
                    next.grilleQPrev[g] = grilleQPrev[at];
                    next.grilleThrottle[g] = grilleThrottle[at];
                }
                for (int f = 0; f < next.Fans.Length; f++)
                {
                    int at = Array.FindIndex(Fans, item => item.Id == next.Fans[f].Id);
                    if (at < 0) continue;
                    next.FanSpeed[f] = FanSpeed[at]; next.fanSigma[f] = fanSigma[at];
                }
            }
            else
            {
                // PrepareStep consumes both lagged Q and the prior choke throttle.
                Array.Copy(GrilleQ, next.GrilleQ, Grilles.Length);
                Array.Copy(grilleQPrev, next.grilleQPrev, Grilles.Length);
                Array.Copy(grilleThrottle, next.grilleThrottle, Grilles.Length);
                Array.Copy(fanSigma, next.fanSigma, Fans.Length);
                if (general)
                {
                    Array.Copy(FanSpeed, next.FanSpeed, Fans.Length);
                    Array.Copy(GrilleOpening, next.GrilleOpening, Grilles.Length);
                    for (int g=0;g<Grilles.Length;g++)
                        if (GrilleKey[g]<0 || next.GrilleKey[g]<0)
                        {
                            next.GrilleQ[g]=next.grilleQPrev[g]=0d;
                            next.grilleThrottle[g]=1d;
                        }
                }
            }
            for (int c = 0; c < next.ChainCount; c++)
            {
                int old = chainPrior[c];
                next.ChainQ[c] = old >= 0 ? ChainQ[old] : 0;
                next.chainQPrev[c] = old >= 0 ? chainQPrev[old] : 0;
                next.chainThrottle[c] = old >= 0 ? chainThrottle[old] : 1;
            }
            return (survivors.Count, retainedChains.Count);
        }

        // Stage one same-port receiver replacement without changing the duct
        // geometry. Only the fresh grille identity starts with fresh flow,
        // throttle and take history; all other state follows its native owner.
        internal BoundedMigrationReceipt StageBoundedSingleGrilleReplacement(DuctNetwork next, int port,
            float replacementOpening, bool settled)
        {
            RequireBoundedMigration(settled && BoundedOwnsTransport && next != null && next.BoundedOwnsTransport
                && !ReferenceEquals(next, this) && !Prepared && !next.Prepared && !next.Recorded
                && Width == next.Width && Height == next.Height
                && next.GasAmountRef == null && next.GasConc.Count == 0
                && next.GasTakeCarry.Count == 0 && next.GasGiveCarry.Count == 0,
                "unsettled or nonfresh graph");
            lock (GasLock) RequireBoundedMigration(PendingGas.Count == 0 && GasGiveCarry.Count == 0, "old queue or uncollected give");
            lock (next.GasLock) RequireBoundedMigration(next.PendingGas.Count == 0, "candidate queue");
            RequireBoundedMigration(TryGetBoundedGrilleReplacement(next, port, out int oldGrille, out int newGrille,
                    out int oldId, out int newId), "requires one fresh same-port grille identity");
            RequireBoundedMigration(TryBuildBoundedUnchangedGraphMap(next, out int[] prior, out int[] chainPrior),
                "changed node, layer, component or directed chain identity");

            ValidateBoundedMigrationState();
            next.ValidateBoundedMigrationState();
            RequireBoundedMigration(next.GrilleQ[newGrille] == 0 && next.grilleQPrev[newGrille] == 0
                && next.grilleThrottle[newGrille] == 1, "replacement grille is not fresh");
            RequireBoundedMigration(FanSpeed.All(float.IsFinite) && next.FanSpeed.All(float.IsFinite)
                && GrilleOpening.All(v => float.IsFinite(v) && v >= 0 && v <= 1)
                && next.GrilleOpening.All(v => float.IsFinite(v) && v >= 0 && v <= 1)
                && float.IsFinite(replacementOpening) && replacementOpening >= 0 && replacementOpening <= 1
                && next.GrilleOpening[newGrille] == replacementOpening, "invalid or stale replacement opening");
            foreach (var grille in Grilles.Select((spec, index) => (spec, index)))
                if (grille.index != oldGrille)
                    RequireBoundedMigration(GrilleOpening[grille.index]
                        == next.GrilleOpening[FindGrilleById(next, grille.spec.Id)], "changed surviving grille opening");

            var concentrations = new Dictionary<string, double[]>(GasConc.Count);
            foreach (var species in GasConc)
            {
                var field = new double[next.NodeCount];
                for (int n = 0; n < prior.Length; n++) field[n] = species.Value[prior[n]];
                concentrations.Add(species.Key, field);
            }
            var take = CopyBoundedReplacementTake(next, oldGrille, newGrille);
            var oldTake = GasTakeCarry.ToDictionary(pair => pair.Key, pair => pair.Value[oldGrille]);
            var amountReference = GasAmountRef == null ? null : new double[next.NodeCount];

            for (int n = 0; n < prior.Length; n++)
            {
                int old = prior[n];
                next.NodeT[n] = NodeT[old]; next.NodeVapor[n] = NodeVapor[old];
                next.NodeMist[n] = NodeMist[old]; next.NodeOxygen[n] = NodeOxygen[old];
                next.NodePressureAbs[n] = NodePressureAbs[old]; next.NodeAmount[n] = NodeAmount[old];
                if (amountReference != null) amountReference[n] = GasAmountRef[old];
            }
            foreach (var grille in Grilles.Select((spec, index) => (spec, index)))
            {
                if (grille.index != oldGrille)
                {
                    int survivor = FindGrilleById(next, grille.spec.Id);
                    next.GrilleQ[survivor] = GrilleQ[grille.index];
                    next.grilleQPrev[survivor] = grilleQPrev[grille.index];
                    next.grilleThrottle[survivor] = grilleThrottle[grille.index];
                }
            }
            Array.Copy(FanSpeed, next.FanSpeed, FanSpeed.Length);
            next.fanSigma[0] = fanSigma[0];
            for (int c = 0; c < next.ChainCount; c++)
            {
                int old = chainPrior[c];
                next.ChainQ[c] = ChainQ[old]; next.chainQPrev[c] = chainQPrev[old];
                next.chainThrottle[c] = chainThrottle[old];
            }
            foreach (var species in concentrations) next.GasConc.Add(species.Key, species.Value);
            foreach (var species in take) next.GasTakeCarry.Add(species.Key, species.Value);
            next.GasAmountRef = amountReference;

            next.boundedPredecessor = this;
            next.boundedReceiverReplaced = true;
            next.boundedReplacementPort = port;
            next.boundedReplacementOldId = oldId;
            next.boundedReplacementNewId = newId;
            next.boundedReplacementOldQ = GrilleQ[oldGrille];
            next.boundedReplacementOldQPrev = grilleQPrev[oldGrille];
            next.boundedReplacementOldThrottle = grilleThrottle[oldGrille];
            next.boundedReplacementOldOpening = GrilleOpening[oldGrille];
            next.boundedReplacementNewOpening = replacementOpening;
            next.boundedReplacementOldTake = oldTake;
            return new BoundedMigrationReceipt(null, null, NodeCount, ChainCount);
        }

        private Dictionary<string, double[]> CopyBoundedReplacementTake(DuctNetwork next, int oldGrille, int newGrille)
        {
            var result = new Dictionary<string, double[]>(GasTakeCarry.Count);
            foreach (var species in GasTakeCarry)
            {
                RequireBoundedMigration(!string.IsNullOrEmpty(species.Key) && species.Value != null
                    && species.Value.Length == Grilles.Length
                    && species.Value.All(v => v >= 0 && v <= 1 && double.IsFinite(v)), "invalid grille take carry");
                var field = new double[next.Grilles.Length];
                for (int g = 0; g < Grilles.Length; g++)
                    if (g != oldGrille) field[FindGrilleById(next, Grilles[g].Id)] = species.Value[g];
                RequireBoundedMigration(field[newGrille] == 0, "take carry on fresh receiver identity");
                result.Add(species.Key, field);
            }
            return result;
        }

        private bool BoundedReplacementStillMatches(DuctNetwork next)
        {
            if (!next.boundedReceiverReplaced || next.boundedReplacementOldTake == null
                || !TryGetBoundedGrilleReplacement(next, next.boundedReplacementPort,
                    out int oldGrille, out int newGrille, out int oldId, out int newId)
                || oldId != next.boundedReplacementOldId || newId != next.boundedReplacementNewId
                || GasGiveCarry.Count != 0 || next.GasGiveCarry.Count != 0
                || !TryBuildBoundedUnchangedGraphMap(next, out int[] prior, out int[] chainPrior)) return false;

            ValidateBoundedMigrationState();
            next.ValidateBoundedMigrationState();
            if (GasTakeCarry.Count != next.GasTakeCarry.Count
                || (next.GasAmountRef == null) != (GasAmountRef == null)
                || GasConc.Count != next.GasConc.Count
                || GrilleOpening.Length != next.GrilleOpening.Length
                || FanSpeed.Length != next.FanSpeed.Length
                || GasAmountRef != null && ReferenceEquals(GasAmountRef, next.GasAmountRef)
                || ReferenceEquals(GrilleQ, next.GrilleQ) || ReferenceEquals(grilleQPrev, next.grilleQPrev)
                || ReferenceEquals(grilleThrottle, next.grilleThrottle) || ReferenceEquals(ChainQ, next.ChainQ)
                || ReferenceEquals(chainQPrev, next.chainQPrev) || ReferenceEquals(chainThrottle, next.chainThrottle)
                || ReferenceEquals(fanSigma, next.fanSigma) || ReferenceEquals(FanSpeed, next.FanSpeed)
                || ReferenceEquals(GrilleOpening, next.GrilleOpening)
                || ReferenceEquals(NodeT, next.NodeT) || ReferenceEquals(NodeVapor, next.NodeVapor)
                || ReferenceEquals(NodeMist, next.NodeMist) || ReferenceEquals(NodeOxygen, next.NodeOxygen)
                || ReferenceEquals(NodePressureAbs, next.NodePressureAbs) || ReferenceEquals(NodeAmount, next.NodeAmount)) return false;
            foreach (var species in GasTakeCarry)
            {
                if (!next.GasTakeCarry.TryGetValue(species.Key, out var candidate) || candidate == null
                    || candidate.Length != next.Grilles.Length || species.Value == null
                    || species.Value.Length != Grilles.Length
                    || ReferenceEquals(candidate, species.Value)
                    || !next.boundedReplacementOldTake.TryGetValue(species.Key, out double retiredTake)
                    || retiredTake != species.Value[oldGrille]) return false;
                for (int g = 0; g < Grilles.Length; g++)
                {
                    int target = g == oldGrille ? newGrille : FindGrilleById(next, Grilles[g].Id);
                    double expected = g == oldGrille ? 0 : species.Value[g];
                    if (candidate[target] != expected) return false;
                }
            }
            if (next.boundedReplacementOldTake.Count != GasTakeCarry.Count) return false;

            for (int n = 0; n < next.NodeCount; n++)
            {
                int old = prior[n];
                if (NodeT[old] != next.NodeT[n] || NodeVapor[old] != next.NodeVapor[n]
                    || NodeMist[old] != next.NodeMist[n] || NodeOxygen[old] != next.NodeOxygen[n]
                    || NodePressureAbs[old] != next.NodePressureAbs[n] || NodeAmount[old] != next.NodeAmount[n]
                    || GasAmountRef != null && GasAmountRef[old] != next.GasAmountRef[n]) return false;
            }
            foreach (var species in GasConc)
            {
                if (!next.GasConc.TryGetValue(species.Key, out var candidate) || candidate == null
                    || candidate.Length != next.NodeCount || species.Value == null || species.Value.Length != NodeCount)
                    return false;
                if (ReferenceEquals(species.Value, candidate)) return false;
                for (int n = 0; n < next.NodeCount; n++)
                    if (species.Value[prior[n]] != candidate[n]) return false;
            }
            foreach (var grille in Grilles.Select((spec, index) => (spec, index)))
            {
                int target = FindGrilleByPort(next, grille.spec.Port);
                if (grille.index == oldGrille)
                {
                    if (GrilleOpening[grille.index] != next.boundedReplacementOldOpening
                        || next.GrilleOpening[target] != next.boundedReplacementNewOpening) return false;
                }
                else if (GrilleOpening[grille.index] != next.GrilleOpening[target]) return false;
                if (grille.index == oldGrille)
                {
                    if (GrilleQ[grille.index] != next.boundedReplacementOldQ
                        || grilleQPrev[grille.index] != next.boundedReplacementOldQPrev
                        || grilleThrottle[grille.index] != next.boundedReplacementOldThrottle
                        || next.GrilleQ[newGrille] != 0 || next.grilleQPrev[newGrille] != 0
                        || next.grilleThrottle[newGrille] != 1) return false;
                }
                else
                {
                    int survivor = FindGrilleById(next, grille.spec.Id);
                    if (GrilleQ[grille.index] != next.GrilleQ[survivor]
                        || grilleQPrev[grille.index] != next.grilleQPrev[survivor]
                        || grilleThrottle[grille.index] != next.grilleThrottle[survivor]) return false;
                }
            }
            if (!FanSpeed.SequenceEqual(next.FanSpeed) || fanSigma[0] != next.fanSigma[0]) return false;
            for (int c = 0; c < next.ChainCount; c++)
            {
                int old = chainPrior[c];
                if (ChainQ[old] != next.ChainQ[c] || chainQPrev[old] != next.chainQPrev[c]
                    || chainThrottle[old] != next.chainThrottle[c]) return false;
            }
            return true;
        }

        private bool TryGetBoundedGrilleReplacement(DuctNetwork next, int port, out int oldGrille,
            out int newGrille, out int oldId, out int newId)
        {
            oldGrille = newGrille = oldId = newId = -1;
            if (next == null || port < 0 || (long)port >= (long)Width * Height || Grilles.Length != 4
                || next.Grilles.Length != 4 || Fans.Length != 1 || next.Fans.Length != 1
                || Skies.Length != 0 || next.Skies.Length != 0 || !Fans.SequenceEqual(next.Fans)
                || Fans[0].Id <= 0 || Fans[0].Hidden || !Grilles.All(g => g.Id > 0 && g.Floor && !g.Hidden)
                || !next.Grilles.All(g => g.Id > 0 && g.Floor && !g.Hidden)
                || Grilles.Select(g => g.Id).Distinct().Count() != 4
                || next.Grilles.Select(g => g.Id).Distinct().Count() != 4
                || Grilles.Select(g => g.Port).Distinct().Count() != 4
                || next.Grilles.Select(g => g.Port).Distinct().Count() != 4
                || Grilles.Any(g => g.Id == Fans[0].Id) || next.Grilles.Any(g => g.Id == Fans[0].Id)
                || GrilleKey.Any(k => k < 0) || next.GrilleKey.Any(k => k < 0)
                || FanChain.Length != 1 || next.FanChain.Length != 1
                || FanChain[0] < 0 || next.FanChain[0] < 0) return false;

            int changed = 0;
            for (int g = 0; g < Grilles.Length; g++)
            {
                int target = FindGrilleByPort(next, Grilles[g].Port);
                if (target < 0 || !SameBoundedGrilleGeometry(Grilles[g], next.Grilles[target])) return false;
                if (Grilles[g].Id == next.Grilles[target].Id) continue;
                changed++;
                if (Grilles[g].Port != port || next.Grilles[target].Id <= 0
                    || Grilles.Any(old => old.Id == next.Grilles[target].Id)) return false;
                oldGrille = g; newGrille = target; oldId = Grilles[g].Id; newId = next.Grilles[target].Id;
            }
            return changed == 1 && oldGrille >= 0;
        }

        private bool TryBuildBoundedUnchangedGraphMap(DuctNetwork next, out int[] prior, out int[] chainPrior)
        {
            prior = null; chainPrior = null;
            if (next == null || Width != next.Width || Height != next.Height
                || ComponentCount != next.ComponentCount || NodeCount != next.NodeCount || ChainCount != next.ChainCount) return false;
            prior = new int[next.NodeCount];
            var matchedNodes = new HashSet<int>();
            for (int n = 0; n < next.NodeCount; n++)
            {
                int old = NodeOf(next.NodeCell[n], IsHiddenLayer(next.NodeLayer[n]));
                if (old < 0 || NodeCell[old] != next.NodeCell[n] || NodeLayer[old] != next.NodeLayer[n]
                    || !matchedNodes.Add(old)) return false;
                prior[n] = old;
            }
            if (matchedNodes.Count != NodeCount) return false;

            for (int a = 0; a < Grilles.Length; a++)
            for (int b = 0; b < Grilles.Length; b++)
            {
                int na = FindGrilleByPort(next, Grilles[a].Port), nb = FindGrilleByPort(next, Grilles[b].Port);
                if (na < 0 || nb < 0 || (GrilleComponent[a] == GrilleComponent[b])
                    != (next.GrilleComponent[na] == next.GrilleComponent[nb])) return false;
            }

            chainPrior = new int[next.ChainCount];
            var matchedChains = new HashSet<int>();
            for (int c = 0; c < next.ChainCount; c++)
            {
                int old = FindBoundedSurvivingChain(next, c, prior);
                if (old < 0 || !matchedChains.Add(old)) return false;
                chainPrior[c] = old;
            }
            return matchedChains.Count == ChainCount;
        }

        private static bool SameBoundedGrilleGeometry(GrilleSpec left, GrilleSpec right)
            => left.Port == right.Port && left.Duct == right.Duct && left.NormalX == right.NormalX
                && left.NormalZ == right.NormalZ && left.Floor == right.Floor && left.Hidden == right.Hidden;

        private static int FindGrilleByPort(DuctNetwork network, int port)
        {
            for (int g = 0; g < network.Grilles.Length; g++)
                if (network.Grilles[g].Port == port) return g;
            return -1;
        }

        private static int FindGrilleById(DuctNetwork network, int id)
        {
            for (int g = 0; g < network.Grilles.Length; g++)
                if (network.Grilles[g].Id == id) return g;
            return -1;
        }

        private int FindBoundedSurvivingChain(DuctNetwork next, int chain, int[] prior)
        {
            int match = -1;
            for (int old = 0; old < ChainCount; old++)
            {
                int count = ChainCellCount[old];
                if (count != next.ChainCellCount[chain] || ChainFanCount[old] != next.ChainFanCount[chain]
                    || ChainLength[old] != next.ChainLength[chain] || ChainTurns[old] != next.ChainTurns[chain]
                    || !SameBoundedChainFans(next, old, chain)) continue;
                int k = 0;
                while (k < count && ChainCells[ChainCellStart[old] + k] ==
                    prior[next.ChainCells[next.ChainCellStart[chain] + k]]) k++;
                if (k != count) continue;
                RequireBoundedMigration(match < 0, "ambiguous directed chain");
                match = old;
            }
            return match;
        }

        private bool SameBoundedChainFans(DuctNetwork next,int old,int chain)
        {
            for (int i = 0; i < ChainFanCount[old]; i++)
            {
                int a = chainFanList[chainFanStart[old] + i];
                int b = next.chainFanList[next.chainFanStart[chain] + i];
                if (!Fans[a].Equals(next.Fans[b]) || FanSign[a] != next.FanSign[b]) return false;
            }
            return true;
        }

        private void ValidateBoundedMigrationState()
        {
            for (int n = 0; n < NodeCount; n++)
                RequireBoundedMigration((uint)NodeCell[n] < (long)Width * Height && NodeOf(NodeCell[n], false) == n
                    && (NodeLayer[n] == LayerCommon || NodeLayer[n] == LayerDevice)
                    && double.IsFinite(NodeT[n]) && double.IsFinite(NodeVapor[n]) && double.IsFinite(NodeMist[n])
                    && double.IsFinite(NodeOxygen[n]) && double.IsFinite(NodePressureAbs[n]) && NodePressureAbs[n] >= 0
                    && double.IsFinite(NodeAmount[n]) && NodeAmount[n] > 0, "invalid node state");
            RequireBoundedMigration(GasAmountRef == null || GasAmountRef.Length == NodeCount
                && GasAmountRef.All(v => double.IsFinite(v) && v > 0), "invalid species amount reference");
            var amounts = GasAmountRef ?? NodeAmount;
            foreach (var species in GasConc)
            {
                RequireBoundedMigration(!string.IsNullOrEmpty(species.Key) && species.Value != null
                    && species.Value.Length == NodeCount, "invalid node species shape");
                for (int n = 0; n < NodeCount; n++)
                    RequireBoundedMigration(species.Value[n] >= 0 && double.IsFinite(species.Value[n] * amounts[n]),
                        "invalid node species concentration");
            }
            RequireBoundedMigration(GrilleQ.All(double.IsFinite) && grilleQPrev.All(double.IsFinite)
                && ChainQ.All(double.IsFinite) && chainQPrev.All(double.IsFinite)
                && grilleThrottle.All(v => v > 0 && v <= 1) && chainThrottle.All(v => v > 0 && v <= 1)
                && fanSigma.All(v => v >= 0 && v <= 1), "invalid device history");
        }

        private Dictionary<string, double[]> CopyBoundedCarries(Dictionary<string, double[]> source, double limit)
        {
            var result = new Dictionary<string, double[]>(source.Count);
            foreach (var species in source)
            {
                RequireBoundedMigration(!string.IsNullOrEmpty(species.Key) && species.Value != null
                    && species.Value.Length == Grilles.Length
                    && species.Value.All(v => v >= 0 && v <= limit && double.IsFinite(v)),
                    "invalid grille species carry");
                result.Add(species.Key, (double[])species.Value.Clone());
            }
            return result;
        }

        private static void RequireBoundedMigration(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Bounded duct migration: " + reason);
        }
    }
}
#endif
