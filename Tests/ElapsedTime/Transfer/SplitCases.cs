using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtmosphereOverhaul.Simulation;

internal static class SplitCases
{
    private static void Need(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Bounded split checks: " + message);
    }

    private static DuctNetwork Line(int omitted = -1, bool reverseGrilles = false, bool reverseFan = false,
        bool sky = false, int replacementPort = -1, int replacementId = 0)
    {
        int[] cells = Enumerable.Range(24, 7).Where(cell => cell != omitted).ToArray();
        int[] ports = { 24, 26, 28, 30 };
        var grilles = ports.Select(cell => new DuctNetwork.GrilleSpec
        {
            Port = cell, Duct = cell, Floor = true, Id = cell == replacementPort ? replacementId : cell
        }).ToArray();
        if (reverseGrilles) Array.Reverse(grilles);
        var fans = new[] { new DuctNetwork.FanSpec { Cell = 27, DirX = reverseFan ? -1 : 1, Id = 27 } };
        var skies = sky ? new[] { new DuctNetwork.SkySpec { Duct = 24, Id = 77 } } : null;
        return new DuctNetwork(11, 5, cells, grilles, fans, skies: skies);
    }

    private static void Seed(DuctNetwork network)
    {
        for (int i = 0; i < network.NodeCount; i++)
        {
            network.NodeT[i] = 18.125 + 0.375 * i;
            network.NodeVapor[i] = 0.004 + 0.00025 * i;
            network.NodeMist[i] = 0.001 + 0.000125 * i;
            network.NodeOxygen[i] = 20.75 + 0.0625 * i;
            network.NodePressureAbs[i] = 100900.125 + 0.75 * i;
            network.NodeAmount[i] = 0.48 + 0.0125 * i;
        }

        network.GasAmountRef = new double[network.NodeCount];
        for (int i = 0; i < network.NodeCount; i++)
            network.GasAmountRef[i] = network.NodeAmount[i] + (i + 1) * 1e-11;
        network.GasConc.Add("oxygen", Enumerable.Range(0, network.NodeCount).Select(i => 0.207 + 0.0005 * i).ToArray());
        network.GasConc.Add("water", Enumerable.Range(0, network.NodeCount).Select(i => 0.006 + 0.000125 * i).ToArray());
        network.GasConc.Add("tracer", Enumerable.Range(0, network.NodeCount).Select(i => 0.025 + 0.00125 * i).ToArray());
        network.GasTakeCarry.Add("tracer", new[] { 0.125, 0.25, 0.375, 0.5 });
        network.GasGiveCarry.Add("tracer", new[] { 0.75, 4.504956842734019, 0.5, 0.375 });
        network.GasGiveCarry.Add("water", new[] { 0.0125, 0.025, 0.0375, 0.05 });

        for (int i = 0; i < network.GrilleQ.Length; i++) network.GrilleQ[i] = 0.1875 + 0.0625 * i;
        for (int i = 0; i < network.ChainQ.Length; i++) network.ChainQ[i] = -0.3125 + 0.125 * i;
        SetHistory(network, "grilleQPrev", Enumerable.Range(0, network.Grilles.Length).Select(i => 0.0625 + i * 0.03125).ToArray());
        SetHistory(network, "chainQPrev", Enumerable.Range(0, network.ChainCount).Select(i => -0.25 + i * 0.0625).ToArray());
        SetHistory(network, "grilleThrottle", Enumerable.Range(0, network.Grilles.Length).Select(i => 0.75 + i * 0.03125).ToArray());
        SetHistory(network, "chainThrottle", Enumerable.Range(0, network.ChainCount).Select(i => 0.625 + i * 0.0625).ToArray());
        SetHistory(network, "fanSigma", new[] { 0.625d });
    }

    private static double[] History(DuctNetwork network, string field)
        => (double[])typeof(DuctNetwork).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(network);

    private static void SetHistory(DuctNetwork network, string field, double[] values)
    {
        double[] target = History(network, field);
        Need(target.Length == values.Length, "history field shape " + field);
        Array.Copy(values, target, values.Length);
    }

    private sealed class Snapshot
    {
        internal float[] FanSpeed, GrilleOpening;
        internal int[] NodeCell;
        internal byte[] NodeLayer;
        internal double[] NodeT, NodeVapor, NodeMist, NodeOxygen, NodePressure, NodeAmount, AmountReference;
        internal double[] GrilleQ, ChainQ, SkyQ, GrilleQPrev, ChainQPrev, GrilleThrottle, ChainThrottle, FanSigma;
        internal DuctNetwork.GrilleSpec[] Grilles;
        internal DuctNetwork.FanSpec[] Fans;
        internal DuctNetwork.SkySpec[] Skies;
        internal Dictionary<string, double[]> Species, Take, Give;
        internal DuctGasStep[] Pending;
        internal bool Prepared, Recorded, ReceiverReplaced;

        internal static Snapshot Capture(DuctNetwork n) => new Snapshot
        {
            FanSpeed = (float[])n.FanSpeed.Clone(),
            GrilleOpening = (float[])n.GrilleOpening.Clone(),
            NodeCell = (int[])n.NodeCell.Clone(), NodeLayer = (byte[])n.NodeLayer.Clone(),
            NodeT = (double[])n.NodeT.Clone(), NodeVapor = (double[])n.NodeVapor.Clone(),
            NodeMist = (double[])n.NodeMist.Clone(), NodeOxygen = (double[])n.NodeOxygen.Clone(),
            NodePressure = (double[])n.NodePressureAbs.Clone(), NodeAmount = (double[])n.NodeAmount.Clone(),
            AmountReference = Clone(n.GasAmountRef),
            GrilleQ = (double[])n.GrilleQ.Clone(), ChainQ = (double[])n.ChainQ.Clone(), SkyQ = (double[])n.SkyQ.Clone(),
            GrilleQPrev = (double[])History(n, "grilleQPrev").Clone(), ChainQPrev = (double[])History(n, "chainQPrev").Clone(),
            GrilleThrottle = (double[])History(n, "grilleThrottle").Clone(), ChainThrottle = (double[])History(n, "chainThrottle").Clone(),
            FanSigma = (double[])History(n, "fanSigma").Clone(),
            Grilles = (DuctNetwork.GrilleSpec[])n.Grilles.Clone(), Fans = (DuctNetwork.FanSpec[])n.Fans.Clone(),
            Skies = (DuctNetwork.SkySpec[])n.Skies.Clone(), Species = CloneMap(n.GasConc),
            Take = CloneMap(n.GasTakeCarry), Give = CloneMap(n.GasGiveCarry), Pending = n.PendingGas.ToArray(),
            Prepared = n.Prepared, Recorded = n.Recorded, ReceiverReplaced = n.BoundedReceiverReplaced
        };
    }

    private static double[] Clone(double[] value) => value == null ? null : (double[])value.Clone();

    private static Dictionary<string, double[]> CloneMap(Dictionary<string, double[]> source)
        => source.ToDictionary(pair => pair.Key, pair => (double[])pair.Value.Clone());

    private static bool Same(double[] a, double[] b)
        => a == null ? b == null : b != null && a.SequenceEqual(b);

    private static bool SameMap(Dictionary<string, double[]> a, Dictionary<string, double[]> b)
        => a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var values) && pair.Value.SequenceEqual(values));

    private static void Unchanged(Snapshot s, DuctNetwork n, string where, bool retired = false)
    {
        Need(Same(s.NodeT, n.NodeT) && Same(s.NodeVapor, n.NodeVapor) && Same(s.NodeMist, n.NodeMist)
            && Same(s.NodeOxygen, n.NodeOxygen) && Same(s.NodePressure, n.NodePressureAbs)
            && Same(s.NodeAmount, n.NodeAmount) && Same(s.AmountReference, n.GasAmountRef), where + " node state");
        Need(Same(s.GrilleQ, n.GrilleQ) && Same(s.ChainQ, n.ChainQ) && Same(s.SkyQ, n.SkyQ)
            && Same(s.GrilleQPrev, History(n, "grilleQPrev")) && Same(s.ChainQPrev, History(n, "chainQPrev"))
            && Same(s.GrilleThrottle, History(n, "grilleThrottle")) && Same(s.ChainThrottle, History(n, "chainThrottle"))
            && Same(s.FanSigma, History(n, "fanSigma")), where + " device history");
        Need(s.NodeCell.SequenceEqual(n.NodeCell) && s.NodeLayer.SequenceEqual(n.NodeLayer)
            && s.Grilles.SequenceEqual(n.Grilles) && s.Fans.SequenceEqual(n.Fans) && s.Skies.SequenceEqual(n.Skies),
            where + " topology");
        Need(retired ? n.GasTakeCarry.Count == 0 && n.GasGiveCarry.Count == 0
            : SameMap(s.Take, n.GasTakeCarry) && SameMap(s.Give, n.GasGiveCarry), where + " carries");
        Need(s.FanSpeed.SequenceEqual(n.FanSpeed) && s.GrilleOpening.SequenceEqual(n.GrilleOpening)
            && SameMap(s.Species, n.GasConc)
            && s.Pending.SequenceEqual(n.PendingGas) && s.Prepared == n.Prepared && s.Recorded == n.Recorded
            && s.ReceiverReplaced == n.BoundedReceiverReplaced, where + " other state");
    }

    private static double Mass(DuctNetwork network, string species)
        => Enumerable.Range(0, network.NodeCount).Sum(i => network.GasAmountRef[i] * network.GasConc[species][i]);

    private static void CheckReceipt(DuctNetwork.BoundedResetNode node, DuctNetwork source, int sourceIndex, string label)
    {
        Need(node != null && node.Cell == source.NodeCell[sourceIndex] && node.Layer == source.NodeLayer[sourceIndex], label + " identity");
        Need(node.Temperature == source.NodeT[sourceIndex] && node.Vapor == source.NodeVapor[sourceIndex]
            && node.Mist == source.NodeMist[sourceIndex] && node.Oxygen == source.NodeOxygen[sourceIndex]
            && node.PressureAbs == source.NodePressureAbs[sourceIndex] && node.Amount == source.NodeAmount[sourceIndex]
            && node.AmountReference == source.GasAmountRef[sourceIndex], label + " physical state");
        Need(node.SpeciesMass.Count == source.GasConc.Count, label + " species count");
        foreach (var gas in source.GasConc)
            Need(node.SpeciesMass[gas.Key] == source.GasAmountRef[sourceIndex] * gas.Value[sourceIndex],
                label + " species mass " + gas.Key);
    }

    private static void ExpectReject(DuctNetwork source, DuctNetwork candidate, Action action, string label)
    {
        Snapshot oldBefore = Snapshot.Capture(source), nextBefore = Snapshot.Capture(candidate);
        bool rejected = false;
        try { action(); }
        catch (InvalidOperationException) { rejected = true; }
        Need(rejected, label + " accepted");
        Unchanged(oldBefore, source, label + " source");
        Unchanged(nextBefore, candidate, label + " candidate");
    }

    private static void CheckClonedCarries(DuctNetwork source, DuctNetwork candidate, string label)
    {
        Need(SameMap(source.GasTakeCarry, candidate.GasTakeCarry)
            && SameMap(source.GasGiveCarry, candidate.GasGiveCarry)
            && source.GasTakeCarry.All(pair => !ReferenceEquals(pair.Value, candidate.GasTakeCarry[pair.Key]))
            && source.GasGiveCarry.All(pair => !ReferenceEquals(pair.Value, candidate.GasGiveCarry[pair.Key])), label);
    }

    private const int MapId = 7;

    private static void CheckQuarantined(DuctNetwork graph, DuctNetwork destination, DuctDeliveries ledger, string label)
    {
        Snapshot before = Snapshot.Capture(graph);
        string debt = ledger.Capture();
        ExpectReject(graph, destination, () => graph.StageBoundedSingleNodeMigration(destination, 25, true, _ => null),
            label + " migration source");
        ExpectReject(graph, destination, () => new BoundedDuctCycle(graph), label + " cycle owner");
        Need(!ledger.Collect(MapId, graph, true) && ledger.Capture() == debt, label + " debt owner");
        Unchanged(before, graph, label + " rejected collection");
    }

    private static void CheckRejectedAcceptance(DuctNetwork source, DuctNetwork candidate)
    {
        var stale = Line();
        Seed(stale);
        Snapshot sourceBefore = Snapshot.Capture(source);
        ExpectReject(stale, candidate, () => candidate.AcceptBoundedMigrationFrom(stale, true), "stale source identity");
        Unchanged(sourceBefore, source, "stale source leaves actual owner intact");
        ExpectReject(source, candidate, () => candidate.AcceptBoundedMigrationFrom(source, false), "unsettled acceptance");

        candidate.Prepared = true;
        ExpectReject(source, candidate, () => candidate.AcceptBoundedMigrationFrom(source, true), "prepared acceptance target");
        candidate.Prepared = false;
        candidate.PendingGas.Add(new DuctGasStep());
        ExpectReject(source, candidate, () => candidate.AcceptBoundedMigrationFrom(source, true), "queued acceptance target");
        candidate.PendingGas.Clear();

        var give = candidate.GasGiveCarry["tracer"];
        double originalGive = give[1];
        give[1] = 2.25;
        ExpectReject(source, candidate, () => candidate.AcceptBoundedMigrationFrom(source, true), "changed staged give carry");
        give[1] = originalGive;

        var take = source.GasTakeCarry["tracer"];
        double originalTake = take[0];
        take[0] = 0.3125;
        ExpectReject(source, candidate, () => candidate.AcceptBoundedMigrationFrom(source, true), "changed owner take carry");
        take[0] = originalTake;
    }

    internal static void Run()
    {
        var old = Line();
        Seed(old);
        Snapshot oldBefore = Snapshot.Capture(old);
        int removedIndex = old.NodeOf(25, false);
        Need(removedIndex >= 0 && old.NodeCount == 7 && old.ComponentCount == 1 && old.ChainCount == 1,
            "connected source fixture");
        var split = Line(omitted: 25);
        var ledger = new DuctDeliveries(MapId, old.Width, old.Height);
        ExpectReject(old, split, () => split.AcceptBoundedMigrationFrom(old, true), "unstaged acceptance");
        int callbackCount = 0;
        var splitReceipt = old.StageBoundedSingleNodeMigration(split, 25, true, cell => { callbackCount++; return null; });
        Need(splitReceipt.Removed != null && splitReceipt.Added == null && splitReceipt.SurvivingNodes == 6
            && splitReceipt.SurvivingChains == 1 && split.ComponentCount == 2 && split.NodeOf(25, false) < 0,
            "split receipt");
        CheckReceipt(splitReceipt.Removed, old, removedIndex, "removed node");
        Need(callbackCount == 0, "removal invoked Legacy initializer");
        Unchanged(oldBefore, old, "successful split source");
        foreach (int cell in old.NodeCell.Where(cell => cell != 25))
        {
            int from = old.NodeOf(cell, false), to = split.NodeOf(cell, false);
            Need(to >= 0 && split.NodeT[to] == old.NodeT[from] && split.NodeVapor[to] == old.NodeVapor[from]
                && split.NodeMist[to] == old.NodeMist[from] && split.NodeOxygen[to] == old.NodeOxygen[from]
                && split.NodePressureAbs[to] == old.NodePressureAbs[from] && split.NodeAmount[to] == old.NodeAmount[from]
                && split.GasAmountRef[to] == old.GasAmountRef[from], "split survivor precision cell=" + cell);
            foreach (string species in old.GasConc.Keys)
                Need(split.GasConc[species][to] == old.GasConc[species][from], "split survivor species cell=" + cell);
        }
        foreach (string species in old.GasConc.Keys)
            Need(Mass(old, species) == old.NodeCell.Sum(cell =>
            {
                // Sum in original order so the exact check includes no double rounding by subtraction.
                if (cell == 25) return splitReceipt.Removed.SpeciesMass[species];
                int i = split.NodeOf(cell, false);
                return split.GasAmountRef[i] * split.GasConc[species][i];
            }),
                "split mass identity " + species);
        CheckClonedCarries(old, split, "split detached carries");
        Need(split.GrilleQ.SequenceEqual(old.GrilleQ) && split.ChainQ.SequenceEqual(old.ChainQ)
            && split.FanSpin(0) == old.FanSpin(0), "split survivor device history");

        Snapshot splitStaged = Snapshot.Capture(split);
        CheckQuarantined(split, Line(), ledger, "staged split");
        CheckRejectedAcceptance(old, split);
        split.AcceptBoundedMigrationFrom(old, true);
        Unchanged(oldBefore, old, "split retired owner", retired: true);
        Unchanged(splitStaged, split, "split accepted clone");
        _ = new BoundedDuctCycle(split);
        ExpectReject(old, split, () => split.AcceptBoundedMigrationFrom(old, true), "duplicate split acceptance");
        CheckQuarantined(old, Line(omitted: 25), ledger, "retired connected owner");

        var joined = Line();
        Snapshot splitBeforeJoin = Snapshot.Capture(split);
        int addedCalls = 0;
        const double seedT = 19.875, seedVapor = 0.008125, seedOxygen = 20.9375;
        var joinReceipt = split.StageBoundedSingleNodeMigration(joined, 25, true, cell =>
        {
            addedCalls++;
            Need(cell == 25, "initializer cell");
            return (seedT, seedVapor, seedOxygen);
        });
        int addedIndex = joined.NodeOf(25, false), defaultIndex = Line().NodeOf(25, false);
        Need(addedCalls == 1 && joinReceipt.Removed == null && joinReceipt.Added != null
            && joinReceipt.SurvivingNodes == 6 && joinReceipt.SurvivingChains == 1
            && joined.ComponentCount == 1 && addedIndex >= 0, "rejoin receipt");
        var added = joinReceipt.Added;
        Need(added.Cell == 25 && added.Layer == DuctNetwork.LayerCommon && added.Temperature == seedT
            && added.Vapor == seedVapor && added.Mist == 0d && added.Oxygen == seedOxygen
            && added.PressureAbs == Line().NodePressureAbs[defaultIndex]
            && added.Amount == Line().NodeAmount[defaultIndex]
            && added.AmountReference == added.Amount, "added Legacy initialization");
        Need(added.SpeciesMass.Count == split.GasConc.Count && added.SpeciesMass.Values.All(mass => mass == 0d),
            "new node starts with zero species mass");
        Need(joined.GasAmountRef[addedIndex] == added.AmountReference
            && joined.GasConc.Values.All(species => species[addedIndex] == 0d), "added node species backing");
        foreach (string species in split.GasConc.Keys)
            Need(Mass(joined, species) == Mass(split, species), "rejoin mass identity " + species);
        Unchanged(splitBeforeJoin, split, "successful rejoin source");
        foreach (var name in new[] { "grilleQPrev", "grilleThrottle", "chainQPrev", "chainThrottle", "fanSigma" })
            Need(History(split, name).SequenceEqual(History(old, name))
                && History(joined, name).SequenceEqual(History(old, name)), "surviving " + name);
        CheckClonedCarries(split, joined, "rejoin detached carries");
        foreach (int cell in split.NodeCell)
        {
            int from = split.NodeOf(cell, false), to = joined.NodeOf(cell, false);
            Need(to >= 0 && joined.NodeT[to] == split.NodeT[from] && joined.NodeVapor[to] == split.NodeVapor[from]
                && joined.NodeMist[to] == split.NodeMist[from] && joined.NodeOxygen[to] == split.NodeOxygen[from]
                && joined.NodePressureAbs[to] == split.NodePressureAbs[from] && joined.NodeAmount[to] == split.NodeAmount[from]
                && joined.GasAmountRef[to] == split.GasAmountRef[from], "rejoin survivor precision cell=" + cell);
            foreach (string species in split.GasConc.Keys)
                Need(joined.GasConc[species][to] == split.GasConc[species][from], "rejoin survivor species cell=" + cell);
        }

        Snapshot joinedStaged = Snapshot.Capture(joined);
        CheckQuarantined(joined, Line(omitted: 25), ledger, "staged rejoin");
        joined.AcceptBoundedMigrationFrom(split, true);
        Unchanged(splitBeforeJoin, split, "rejoin retired owner", retired: true);
        Unchanged(joinedStaged, joined, "rejoin accepted clone");
        CheckQuarantined(split, Line(), ledger, "retired split owner");
        _ = new BoundedDuctCycle(joined);

        Need(ledger.Collect(MapId, joined, true) && joined.GasGiveCarry.Count == 0
            && SameMap(oldBefore.Take, joined.GasTakeCarry), "only the current owner released give carry");
        foreach (var pair in oldBefore.Give)
            for (int port = 0; port < oldBefore.Grilles.Length; port++)
                Need(ledger.Due(oldBefore.Grilles[port].Port, pair.Key) == pair.Value[port], "exact original-cell debt");
        string collected = ledger.Capture();
        Need(ledger.Collect(MapId, joined, true) && ledger.Capture() == collected, "no duplicate debt from consumed carry");

        var nullSeedSource = Line(omitted: 25);
        Seed(nullSeedSource);
        var nullSeedJoin = Line();
        int nullSeedCalls = 0;
        var nullSeedReceipt = nullSeedSource.StageBoundedSingleNodeMigration(nullSeedJoin, 25, true, cell =>
        {
            nullSeedCalls++;
            Need(cell == 25, "null seed cell");
            return null;
        });
        var constructorDefaults = Line();
        int defaultsIndex = constructorDefaults.NodeOf(25, false);
        Need(nullSeedCalls == 1 && nullSeedReceipt.Added.Temperature == constructorDefaults.NodeT[defaultsIndex]
            && nullSeedReceipt.Added.Vapor == constructorDefaults.NodeVapor[defaultsIndex]
            && nullSeedReceipt.Added.Mist == constructorDefaults.NodeMist[defaultsIndex]
            && nullSeedReceipt.Added.Oxygen == constructorDefaults.NodeOxygen[defaultsIndex],
            "null Legacy sample retains constructor defaults");

        // A retired graph would reject before exercising any of these guards.
        old = Line();
        Seed(old);
        var wrongCell = Line(omitted: 25);
        ExpectReject(old, wrongCell, () => old.StageBoundedSingleNodeMigration(wrongCell, 24, true, null), "stale changed-cell request");
        var wrongGrilles = Line(omitted: 25, reverseGrilles: true);
        ExpectReject(old, wrongGrilles, () => old.StageBoundedSingleNodeMigration(wrongGrilles, 25, true, null), "reordered visible grilles");
        var wrongFan = Line(omitted: 25, reverseFan: true);
        ExpectReject(old, wrongFan, () => old.StageBoundedSingleNodeMigration(wrongFan, 25, true, null), "changed fan orientation");
        var wrongSky = Line(omitted: 25, sky: true);
        ExpectReject(old, wrongSky, () => old.StageBoundedSingleNodeMigration(wrongSky, 25, true, null), "sky topology");
        var uncollected = Line(omitted: 25);
        ExpectReject(old, uncollected, () => old.StageBoundedSingleNodeMigration(uncollected, 25, false, null), "unsettled transition");

        var queued = Line(omitted: 25);
        var queuedStep = new DuctGasStep();
        old.PendingGas.Add(queuedStep);
        try
        {
            ExpectReject(old, queued, () => old.StageBoundedSingleNodeMigration(queued, 25, true, null), "queued gas");
        }
        finally { old.PendingGas.Clear(); }
        Need(old.PendingGas.Count == 0, "test queue cleanup");

        var preparedCandidate = Line(omitted: 25);
        preparedCandidate.Prepared = true;
        ExpectReject(old, preparedCandidate,
            () => old.StageBoundedSingleNodeMigration(preparedCandidate, 25, true, null), "prepared candidate");
        preparedCandidate.Prepared = false;

        split = Line(omitted: 25);
        Seed(split);
        var badSample = Line();
        int badSampleCalls = 0;
        Snapshot beforeBadSample = Snapshot.Capture(split), badCandidateBefore = Snapshot.Capture(badSample);
        bool badRejected = false;
        try
        {
            split.StageBoundedSingleNodeMigration(badSample, 25, true, cell =>
            {
                badSampleCalls++;
                return (double.NaN, 0d, 21d);
            });
        }
        catch (InvalidOperationException) { badRejected = true; }
        Need(badRejected && badSampleCalls == 1, "invalid Legacy sample rejected");
        Unchanged(beforeBadSample, split, "bad sample source");
        Unchanged(badCandidateBefore, badSample, "bad sample candidate");

        CheckGrilleReplacement();
        Console.WriteLine("Bounded split/rejoin and one-grille replacement identity, ownership, and rejection checks passed.");
    }

    private static void CheckGrilleReplacement()
    {
        const int port = 26, freshId = 126;
        const float replacementOpening = .375f;
        var old = Line();
        Seed(old);
        old.GasTakeCarry["tracer"][1] = .307;
        old.FanSpeed[0] = .625f;
        for (int g = 0; g < old.Grilles.Length; g++) old.GrilleOpening[g] = .125f + .125f * g;

        var next = Line(reverseGrilles: true, replacementPort: port, replacementId: freshId);
        SetReplacementOpenings(old, next, port, replacementOpening);
        var ledger = new DuctDeliveries(MapId, old.Width, old.Height);
        ExpectReject(old, next, () => old.StageBoundedSingleGrilleReplacement(next, port,
            replacementOpening, true), "replacement before old gives collected");
        Need(!next.BoundedReceiverReplaced, "rejected precollection candidate not marked");

        var oldGives = CloneMap(old.GasGiveCarry);
        Need(ledger.Collect(MapId, old, true) && old.GasGiveCarry.Count == 0,
            "old gives collected into map ledger before staging");
        foreach (var species in oldGives)
            for (int g = 0; g < old.Grilles.Length; g++)
                Need(ledger.Due(old.Grilles[g].Port, species.Key) == species.Value[g],
                    "old give retained at original port " + species.Key);
        string debtAtStage = ledger.Capture();

        var wrongId = Line(replacementPort: port, replacementId: 24);
        SetReplacementOpenings(old, wrongId, port, replacementOpening);
        ExpectReject(old, wrongId, () => old.StageBoundedSingleGrilleReplacement(wrongId, port,
            replacementOpening, true), "duplicate replacement identity");
        var wrongGeometry = Line(replacementPort: port, replacementId: freshId);
        SetReplacementOpenings(old, wrongGeometry, port, replacementOpening);
        int geometryIndex = FindGrilleByPort(wrongGeometry, port);
        var geometry = wrongGeometry.Grilles[geometryIndex];
        geometry.Duct++;
        wrongGeometry.Grilles[geometryIndex] = geometry;
        ExpectReject(old, wrongGeometry, () => old.StageBoundedSingleGrilleReplacement(wrongGeometry, port,
            replacementOpening, true), "changed physical grille geometry");
        var wrongOpening = Line(replacementPort: port, replacementId: freshId);
        SetReplacementOpenings(old, wrongOpening, port, replacementOpening);
        ExpectReject(old, wrongOpening, () => old.StageBoundedSingleGrilleReplacement(wrongOpening, port,
            replacementOpening + .125f, true), "stale independently sampled opening");
        var wrongThrottle = Line(replacementPort: port, replacementId: freshId);
        SetReplacementOpenings(old, wrongThrottle, port, replacementOpening);
        History(wrongThrottle, "grilleThrottle")[FindGrilleByPort(wrongThrottle, port)] = .5;
        ExpectReject(old, wrongThrottle, () => old.StageBoundedSingleGrilleReplacement(wrongThrottle, port,
            replacementOpening, true), "nonfresh replacement throttle");
        var unsettled = Line(replacementPort: port, replacementId: freshId);
        SetReplacementOpenings(old, unsettled, port, replacementOpening);
        ExpectReject(old, unsettled, () => old.StageBoundedSingleGrilleReplacement(unsettled, port,
            replacementOpening, false), "unsettled receiver replacement");

        var queued = Line(replacementPort: port, replacementId: freshId);
        SetReplacementOpenings(old, queued, port, replacementOpening);
        old.PendingGas.Add(new DuctGasStep());
        try
        {
            ExpectReject(old, queued, () => old.StageBoundedSingleGrilleReplacement(queued, port,
                replacementOpening, true), "queued receiver replacement");
        }
        finally { old.PendingGas.Clear(); }

        Snapshot oldAtStage = Snapshot.Capture(old);
        var receipt = old.StageBoundedSingleGrilleReplacement(next, port, replacementOpening, true);
        int replacedNew = FindGrilleByPort(next, port), replacedOld = FindGrilleByPort(old, port);
        Need(receipt.Removed == null && receipt.Added == null && receipt.SurvivingNodes == old.NodeCount
            && receipt.SurvivingChains == old.ChainCount, "receiver replacement receipt retains graph");
        Need(next.BoundedReceiverReplaced && !next.BoundedOwnsTransport && old.BoundedOwnsTransport,
            "replacement marker identifies staged candidate only");
        Unchanged(oldAtStage, old, "receiver replacement staged source");
        Need(next.GrilleQ[replacedNew] == 0 && History(next, "grilleQPrev")[replacedNew] == 0
            && History(next, "grilleThrottle")[replacedNew] == 1
            && next.GasTakeCarry["tracer"][replacedNew] == 0,
            "fresh receiver has no inherited Q, throttle or take");
        Need(old.GasTakeCarry["tracer"][replacedOld] == .307,
            "old receiver take is preserved until publication");
        Need(next.GrilleOpening[replacedNew] == replacementOpening,
            "new receiver keeps its independently sampled opening");
        Need(next.GrilleOpening[FindGrilleById(next, 24)] == old.GrilleOpening[FindGrilleById(old, 24)]
            && next.GrilleOpening[FindGrilleById(next, 28)] == old.GrilleOpening[FindGrilleById(old, 28)]
            && next.GrilleOpening[FindGrilleById(next, 30)] == old.GrilleOpening[FindGrilleById(old, 30)],
            "surviving receiver openings follow their identities");
        Need(next.Fans.SequenceEqual(old.Fans) && next.FanSpeed.SequenceEqual(old.FanSpeed)
            && History(next, "fanSigma").SequenceEqual(History(old, "fanSigma")),
            "same fan specification and live spin retained");
        Need(next.NodeCell.SequenceEqual(old.NodeCell) && next.NodeLayer.SequenceEqual(old.NodeLayer)
            && next.NodeT.SequenceEqual(old.NodeT) && next.NodeVapor.SequenceEqual(old.NodeVapor)
            && next.NodeMist.SequenceEqual(old.NodeMist) && next.NodeOxygen.SequenceEqual(old.NodeOxygen)
            && next.NodePressureAbs.SequenceEqual(old.NodePressureAbs) && next.NodeAmount.SequenceEqual(old.NodeAmount)
            && next.GasAmountRef.SequenceEqual(old.GasAmountRef), "same node/layer gas state retained");
        Need(!ReferenceEquals(next.GasAmountRef, old.GasAmountRef), "amount reference copied without alias");
        Need(!ReferenceEquals(next.GrilleQ, old.GrilleQ) && !ReferenceEquals(next.ChainQ, old.ChainQ)
            && !ReferenceEquals(next.FanSpeed, old.FanSpeed) && !ReferenceEquals(next.GrilleOpening, old.GrilleOpening)
            && !ReferenceEquals(History(next, "grilleQPrev"), History(old, "grilleQPrev"))
            && !ReferenceEquals(History(next, "grilleThrottle"), History(old, "grilleThrottle"))
            && !ReferenceEquals(History(next, "chainQPrev"), History(old, "chainQPrev"))
            && !ReferenceEquals(History(next, "chainThrottle"), History(old, "chainThrottle")),
            "replacement state arrays do not alias source");
        foreach (string species in old.GasConc.Keys)
            Need(next.GasConc[species].SequenceEqual(old.GasConc[species])
                && !ReferenceEquals(next.GasConc[species], old.GasConc[species]),
                "species copy without alias " + species);
        foreach (string species in old.GasTakeCarry.Keys)
        {
            Need(next.GasTakeCarry.ContainsKey(species)
                && !ReferenceEquals(next.GasTakeCarry[species], old.GasTakeCarry[species]),
                "take carry copied without alias " + species);
            for (int g = 0; g < old.Grilles.Length; g++)
            {
                int mapped = old.Grilles[g].Port == port ? replacedNew : FindGrilleById(next, old.Grilles[g].Id);
                Need(next.GasTakeCarry[species][mapped]
                    == (old.Grilles[g].Port == port ? 0 : old.GasTakeCarry[species][g]),
                    "take carry retained only for surviving identity " + species);
            }
        }
        Need(next.GasGiveCarry.Count == 0 && ledger.Capture() == debtAtStage,
            "replacement does not import old give ledger debt");
        Need(next.ChainQ.SequenceEqual(old.ChainQ)
            && History(next, "chainQPrev").SequenceEqual(History(old, "chainQPrev"))
            && History(next, "chainThrottle").SequenceEqual(History(old, "chainThrottle")),
            "all unchanged chains retain flow history");
        foreach (int id in new[] { 24, 28, 30 })
        {
            int before = FindGrilleById(old, id), after = FindGrilleById(next, id);
            Need(after >= 0 && old.Grilles[before].Port == next.Grilles[after].Port
                && old.GrilleQ[before] == next.GrilleQ[after]
                && History(old, "grilleQPrev")[before] == History(next, "grilleQPrev")[after]
                && History(old, "grilleThrottle")[before] == History(next, "grilleThrottle")[after],
                "surviving grille history by ID " + id);
        }

        var stale = Line();
        Seed(stale);
        ExpectReject(stale, next, () => ledger.AcceptReceiverReplacement(MapId, stale, next, true),
            "replacement from stale source identity");
        Need(old.BoundedOwnsTransport && !next.BoundedOwnsTransport && ledger.Capture() == debtAtStage,
            "stale source cannot publish or alter ledger");

        old.GasTakeCarry["tracer"][replacedOld] = .308;
        ExpectReject(old, next, () => ledger.AcceptReceiverReplacement(MapId, old, next, true),
            "post-stage edit to retired take");
        Need(old.BoundedOwnsTransport && !next.BoundedOwnsTransport && ledger.Capture() == debtAtStage,
            "changed old take cannot publish");
        old.GasTakeCarry["tracer"][replacedOld] = .307;

        ledger.AcceptReceiverReplacement(MapId, old, next, true);
        Need(!old.BoundedOwnsTransport && old.BoundedTransportRetired
            && next.BoundedOwnsTransport && next.BoundedReceiverReplaced,
            "accepted fresh receiver is sole transport owner");
        Unchanged(oldAtStage, old, "retired replacement source", retired: true);
        Need(ledger.Capture() == debtAtStage && ledger.Collect(MapId, next, true)
            && ledger.Capture() == debtAtStage, "only old give debt remains in map ledger");
        _ = new BoundedDuctCycle(next);

        var failedOld = Line();
        Seed(failedOld);
        var failedNext = Line(replacementPort: port, replacementId: freshId);
        failedNext.GrilleOpening[FindGrilleByPort(failedNext, port)] = replacementOpening;
        var failedLedger = new DuctDeliveries(MapId, failedOld.Width, failedOld.Height);
        Need(failedLedger.Collect(MapId, failedOld, true), "failed-publication give collection");
        string failedDebt = failedLedger.Capture();
        failedOld.StageBoundedSingleGrilleReplacement(failedNext, port, replacementOpening, true);
        int changedSurvivor = FindGrilleById(failedNext, 24);
        failedNext.GrilleQ[changedSurvivor] += .25;
        ExpectReject(failedOld, failedNext,
            () => failedLedger.AcceptReceiverReplacement(MapId, failedOld, failedNext, true),
            "changed staged grille history");
        Need(failedOld.BoundedOwnsTransport && !failedNext.BoundedOwnsTransport
            && failedNext.BoundedReceiverReplaced && failedLedger.Capture() == failedDebt,
            "failed publication retains old owner and exact ledger");
    }

    private static int FindGrilleByPort(DuctNetwork network, int port)
    {
        for (int g = 0; g < network.Grilles.Length; g++)
            if (network.Grilles[g].Port == port) return g;
        return -1;
    }

    private static void SetReplacementOpenings(DuctNetwork old, DuctNetwork next, int port, float replacementOpening)
    {
        for (int g = 0; g < next.Grilles.Length; g++)
        {
            int prior = FindGrilleByPort(old, next.Grilles[g].Port);
            next.GrilleOpening[g] = next.Grilles[g].Port == port
                ? replacementOpening : old.GrilleOpening[prior];
        }
    }

    private static int FindGrilleById(DuctNetwork network, int id)
    {
        for (int g = 0; g < network.Grilles.Length; g++)
            if (network.Grilles[g].Id == id) return g;
        return -1;
    }
}
