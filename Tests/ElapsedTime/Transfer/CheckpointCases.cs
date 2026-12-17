using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using AtmosphereOverhaul.Simulation;

partial class BoundaryTransfer
{
    const int CheckpointMap = 7, CheckpointTick = 240;

    static double[] CheckpointPrivateHistory(DuctNetwork graph, string name)
        => (double[])typeof(DuctNetwork).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(graph);

    static IEnumerable<double[]> CheckpointHistoryRows(DuctNetwork graph)
    {
        foreach (var row in Fields(graph)) yield return row;
        yield return graph.GrilleQ;
        yield return graph.ChainQ;
        yield return Spins(graph);
        foreach (string name in new[] { "grilleQPrev", "chainQPrev", "grilleThrottle", "chainThrottle" })
            yield return CheckpointPrivateHistory(graph, name);
        yield return graph.GasAmountRef;
        foreach (var fields in new[] { graph.GasConc, graph.GasTakeCarry, graph.GasGiveCarry })
            foreach (var entry in fields.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                yield return entry.Value;
    }

    static long[] CheckpointBits(double[] row) => row?.Select(BitConverter.DoubleToInt64Bits).ToArray();

    static bool SameCheckpointBits(double[] a, double[] b)
        => a == null ? b == null : b != null && CheckpointBits(a).SequenceEqual(CheckpointBits(b));

    static string[][] CheckpointKeys(DuctNetwork graph)
        => new[] { graph.GasConc, graph.GasTakeCarry, graph.GasGiveCarry }
            .Select(map => map.Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray()).ToArray();

    static Action UnchangedCheckpointReceiver(DuctNetwork graph, string context)
    {
        var rows = CheckpointHistoryRows(graph).ToArray();
        var copies = rows.Select(row => row == null ? null : (double[])row.Clone()).ToArray();
        var keys = CheckpointKeys(graph);
        var nodes = (int[])graph.NodeCell.Clone();
        var layers = (byte[])graph.NodeLayer.Clone();
        var grilles = (DuctNetwork.GrilleSpec[])graph.Grilles.Clone();
        var fans = (DuctNetwork.FanSpec[])graph.Fans.Clone();
        var pending = graph.PendingGas.ToArray();
        var openings = (float[])graph.GrilleOpening.Clone();
        var fanSpeed = (float[])graph.FanSpeed.Clone();
        bool prepared = graph.Prepared, recorded = graph.Recorded;
        return () => {
            var actual = CheckpointHistoryRows(graph).ToArray();
            Need(rows.Length == actual.Length && actual.Select((row, i) => ReferenceEquals(row, rows[i]) &&
                 SameCheckpointBits(copies[i], row)).All(v => v), context + " changed live numeric history");
            Need(keys.Zip(CheckpointKeys(graph), (a, b) => a.SequenceEqual(b)).All(v => v)
                 && nodes.SequenceEqual(graph.NodeCell) && layers.SequenceEqual(graph.NodeLayer)
                 && grilles.SequenceEqual(graph.Grilles) && fans.SequenceEqual(graph.Fans)
                 && pending.SequenceEqual(graph.PendingGas) && openings.SequenceEqual(graph.GrilleOpening)
                 && fanSpeed.SequenceEqual(graph.FanSpeed) && prepared == graph.Prepared && recorded == graph.Recorded,
                 context + " changed live identity or ownership");
        };
    }

    static void RejectCheckpoint(DuctNetwork graph, Action action, string context)
    {
        var unchanged = UnchangedCheckpointReceiver(graph, context);
        bool rejected = false;
        try { action(); }
        catch (InvalidOperationException) { rejected = true; }
        Need(rejected, context + " accepted");
        unchanged();
    }

    static double[] PrepareCheckpointStep(DuctNetwork graph, float fanCommand)
    {
        graph.FanSpeed[0] = fanCommand;
        Array.Copy(new[] { .625f, 1f, .375f, .875f }, graph.GrilleOpening, graph.Grilles.Length);
        var stored = Enumerable.Range(0, 55).Select(i => (i - 25) * 3.625f).ToArray();
        var temperature = Enumerable.Range(0, 55).Select(i => 15f + i * .125f).ToArray();
        var zero = new float[55];
        graph.PrepareStep(stored, 101325, temperature, zero, zero, Enumerable.Repeat(1f, 55).ToArray(), .37, 8, .125);
        Need(graph.Prepared, "checkpoint control prepared");
        var flows = new double[graph.Grilles.Length];
        graph.EvaluateFlows(stored.Select(p => p / 8).ToArray(), flows, null);
        Need(flows.All(double.IsFinite) && flows.Any(q => q != 0), "checkpoint control affine response");
        return flows;
    }

    static DuctNetwork CheckpointSource()
    {
        var graph = Line();
        var flows = PrepareCheckpointStep(graph, .82f);
        graph.Record(flows, new double[graph.Grilles.Length]);
        graph.FinishStep(101325);
        Need(!graph.Prepared && graph.FanSpin(0) > 0, "settled fan history control");

        for (int i = 0; i < graph.NodeCount; i++)
        {
            graph.NodeT[i] = 17.1923 + .067 * i;
            graph.NodeVapor[i] = .004166066 + .00013 * i;
            graph.NodeMist[i] = .0001066 + .00007 * i;
            graph.NodeOxygen[i] = 20.613 + .012 * i;
            graph.NodePressureAbs[i] = 101123.2314 + .14 * i;
            graph.NodeAmount[i] = .4827 + .0123 * i;
        }
        graph.GasAmountRef = graph.NodeAmount.Select(amount => amount + 1e-11).ToArray();
        graph.GasConc.Add("tracer", graph.NodeAmount.Select(amount => (amount - .4) * .9375).ToArray());
        graph.GasConc.Add("vapor", graph.NodeVapor.Select(value => value * .953125).ToArray());
        graph.GasTakeCarry.Add("vapor", new[] { .031, .061, .091, .121 });
        graph.GasTakeCarry.Add("tracer", new[] { .4, 0, .125, .375 });

        // Keep previous/current flow and throttle distinct so the next solve uses retained history.
        for (int i = 0; i < graph.ChainCount; i++) graph.ChainQ[i] = -.36 + i * .019;
        for (int i = 0; i < graph.GrilleQ.Length; i++) graph.GrilleQ[i] = i % 2 == 0 ? .41 : -.41;
        double start = .651;
        foreach (string field in new[] { "grilleQPrev", "chainQPrev", "grilleThrottle", "chainThrottle" })
        {
            var history = CheckpointPrivateHistory(graph, field);
            for (int i = 0; i < history.Length; i++) history[i] = start + .013 * i;
            start += .037;
        }
        return graph;
    }

    static DuctNetwork StoppedSplitCheckpointGraph(bool joined=false, bool seed=false)
    {
        var cells=Enumerable.Range(23,9).Where(c=>joined || c!=26).ToArray();
        var ports=new[]{23,25,27,31};
        var graph=new DuctNetwork(11,5,cells,
            ports.Select(c=>new DuctNetwork.GrilleSpec{Port=c,Duct=c,Floor=true,Id=c}).ToArray(),
            new[]{new DuctNetwork.FanSpec{Cell=29,DirX=1,Id=29}});
        if (!seed) return graph;
        Array.Fill(graph.GrilleOpening,1f);
        graph.FanSpeed[0]=0;
        for(int i=0;i<graph.NodeCount;i++)
        {
            graph.NodeT[i]=18.25+.125*i; graph.NodeVapor[i]=.001+.0001*i;
            graph.NodeMist[i]=.00001*i; graph.NodeOxygen[i]=20.5+.01*i;
            graph.NodePressureAbs[i]=101100+.25*i; graph.NodeAmount[i]=.4+.01*i;
        }
        graph.GasAmountRef=graph.NodeAmount.Select(v=>v+1e-10).ToArray();
        graph.GasConc.Add("tracer",graph.NodeAmount.Select(v=>v*.75).ToArray());
        graph.GasTakeCarry.Add("tracer",new[]{.125,.25,.375,.5});
        for(int i=0;i<graph.GrilleQ.Length;i++) graph.GrilleQ[i]=.125*(i+1);
        for(int i=0;i<graph.ChainQ.Length;i++) graph.ChainQ[i]=-.0625*(i+1);
        return graph;
    }

    static DuctNetwork StoppedPlainIslandGraph(bool staged=false, bool seed=false)
    {
        // Two supported pipe sections occupy row 2. The removed cells 46 and
        // 52 split the fan graph and detach the plain 72-73 pipe island.
        var cells = new List<int>(Enumerable.Range(43, 9).Concat(new[] { 52, 72, 73 })); // x=3..11, z=2
        if (staged) { cells.Remove(46); cells.Remove(52); }
        var ports = new[] { 43, 45, 47, 51 };
        var devices = new HashSet<int>(ports) { 49 };
        var layers = cells.Select(c => (byte)(devices.Contains(c) ? DuctNetwork.LayerDevice : DuctNetwork.LayerCommon)).ToArray();
        var graph = new DuctNetwork(20, 10, cells,
            ports.Select(c => new DuctNetwork.GrilleSpec { Id = c, Port = c, Duct = c, Floor = true }).ToArray(),
            new[] { new DuctNetwork.FanSpec { Id = 49, Cell = 49, DirX = 1 } }, layers);
        if (!seed) return graph;
        Array.Fill(graph.GrilleOpening, 1f);
        for (int i = 0; i < graph.NodeCount; i++)
        {
            graph.NodeT[i] = 18.25 + .125 * i; graph.NodeVapor[i] = .001 + .0001 * i;
            graph.NodeMist[i] = .00001 * i; graph.NodeOxygen[i] = 20.5 + .01 * i;
            graph.NodePressureAbs[i] = 101100 + .25 * i; graph.NodeAmount[i] = .4 + .01 * i;
        }
        graph.GasAmountRef = graph.NodeAmount.Select(v => v + 1e-10).ToArray();
        graph.GasConc.Add("tracer", graph.NodeAmount.Select(v => v * .75).ToArray());
        graph.GasTakeCarry.Add("tracer", new[] { .125, .25, .375, .5 });
        for (int i = 0; i < graph.GrilleQ.Length; i++) graph.GrilleQ[i] = .125 * (i + 1);
        for (int i = 0; i < graph.ChainQ.Length; i++) graph.ChainQ[i] = -.0625 * (i + 1);
        return graph;
    }

    void CheckStoppedPlainIsland()
    {
        var connected = StoppedPlainIslandGraph(seed: true);
        Need(connected.ComponentCount == 1 && connected.NodeOf(72) >= 0 && connected.NodeOf(73) >= 0,
            "plain island starts connected to stopped fan graph");
        var edited = new HashSet<int> { 46, 52 };
        var cells = connected.NodeCell.Where(c => !edited.Contains(c)).ToArray();
        var layers = cells.Select(c => connected.NodeLayer[connected.NodeOf(c)]).ToArray();
        var staged = connected.StageStoppedConnection(cells, layers, null, edited);
        Need(staged.ComponentCount == 3 && staged.NodeOf(72) >= 0 && staged.NodeOf(73) >= 0,
            "stopped Recovery retains a device-free detached pipe component");
        foreach (int cell in staged.NodeCell)
        {
            int old = connected.NodeOf(cell), now = staged.NodeOf(cell);
            Need(staged.NodeT[now] == connected.NodeT[old] && staged.NodeVapor[now] == connected.NodeVapor[old]
                && staged.NodeMist[now] == connected.NodeMist[old] && staged.NodeOxygen[now] == connected.NodeOxygen[old]
                && staged.NodePressureAbs[now] == connected.NodePressureAbs[old]
                && staged.NodeAmount[now] == connected.NodeAmount[old], "surviving plain pipe physical/gas state");
        }
        staged.AcceptBoundedMigrationFrom(connected, true);
        Need(staged.GasConc["tracer"].Length == staged.NodeCount && staged.GasTakeCarry["tracer"].SequenceEqual(new[] { .125, .25, .375, .5 })
            && connected.GasTakeCarry.Count == 0, "staged island retains concentration and exclusive transport state");

        var fields = new[] { (double[])staged.NodeT.Clone(), (double[])staged.NodeOxygen.Clone() };
        var beforeIsland = staged.NodeCell.Where(c => c == 72 || c == 73)
            .Select(c => (Cell: c, T: fields[0][staged.NodeOf(c)], O: fields[1][staged.NodeOf(c)])).ToArray();
        var sources = new[] { new double[staged.Grilles.Length], new double[staged.Grilles.Length] };
        var outputs = new[] { new double[staged.Grilles.Length], new double[staged.Grilles.Length] };
        sources[0][0] = 40; sources[1][0] = 90;
        var advectionFlows = new double[staged.Grilles.Length]; advectionFlows[0] = .01;
        staged.Advect(fields, 2, sources, outputs, new double[staged.ChainCount], advectionFlows,
            staged.NodeAmount, .5, 1);
        Need(beforeIsland.All(row => fields[0][staged.NodeOf(row.Cell)] == row.T &&
                fields[1][staged.NodeOf(row.Cell)] == row.O) &&
            fields[0][staged.NodeOf(43)] != staged.NodeT[staged.NodeOf(43)],
            "partial advection changes connected fields and retains distinct detached pipe fields");

        Array.Fill(staged.GrilleOpening, 1f);
        var pressure = new float[20 * 10]; pressure[43] = 2f;
        var temperature = Enumerable.Repeat(21f, pressure.Length).ToArray();
        var mask = Enumerable.Repeat(1f, pressure.Length).ToArray();
        var zero = new float[pressure.Length];
        staged.PrepareStep(pressure, 101325, temperature, zero, zero, mask, .2, 8, .2);
        var finishFlows = new double[staged.Grilles.Length];
        staged.EvaluateFlows(pressure.Select(p => p / 8).ToArray(), finishFlows, null);
        var detachedPressure = new[] { staged.NodePressureAbs[staged.NodeOf(72)], staged.NodePressureAbs[staged.NodeOf(73)] };
        staged.Record(finishFlows, new double[staged.Grilles.Length]);
        staged.FinishStep(101325);
        Need(!staged.Prepared && staged.NodePressureAbs[staged.NodeOf(72)] == detachedPressure[0]
            && staged.NodePressureAbs[staged.NodeOf(73)] == detachedPressure[1],
            "actual FinishStep preserves detached plain pipe pressure state");

        string payload = staged.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true);
        var cold = StoppedPlainIslandGraph(staged: true);
        var restored = cold.RestoreBoundedHistory(CheckpointMap, CheckpointTick, true, Persist(payload));
        Need(restored.ComponentCount == 3 && restored.NodeOf(72) >= 0 && restored.NodeOf(73) >= 0
            && restored.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true) == payload
            && CheckpointHistoryRows(staged).Zip(CheckpointHistoryRows(restored), SameCheckpointBits).All(v => v),
            "cold checkpoint reload preserves detached plain pipe component and history");

        // Restore the two bridges one at a time. Only the rebuilt cells
        // may receive room samples, even when physical component IDs change.
        DuctNetwork Add(DuctNetwork old, int cell)
        {
            var next = old.StageStoppedConnection(old.NodeCell.Append(cell).ToArray(),
                old.NodeLayer.Append(DuctNetwork.LayerCommon).ToArray(),
                c => c == cell ? (31.5, .003, 18.0) : throw new Exception("resampled survivor"),
                new HashSet<int> { cell });
            next.AcceptBoundedMigrationFrom(old, true);
            return next;
        }
        var joined = Add(restored, 46);
        Need(joined.ComponentCount == 2 && joined.StoppedComponentCount == 1,
            "one supported component and a separate pipe");
        var reconnected = Add(joined, 52);
        Need(reconnected.ComponentCount == 1, "reconnected the detached branch");
        foreach (int cell in new[] { 72, 73 })
        {
            int a = staged.NodeOf(cell), b = reconnected.NodeOf(cell);
            Need(reconnected.NodePressureAbs[b] == staged.NodePressureAbs[a] &&
                reconnected.NodeT[b] == staged.NodeT[a] && reconnected.NodeVapor[b] == staged.NodeVapor[a] &&
                reconnected.NodeMist[b] == staged.NodeMist[a] && reconnected.NodeOxygen[b] == staged.NodeOxygen[a] &&
                reconnected.NodeAmount[b] == staged.NodeAmount[a] && reconnected.GasAmountRef[b] == staged.GasAmountRef[a] &&
                reconnected.GasConc["tracer"][b] == staged.GasConc["tracer"][a],
                "reconnected branch keeps its saved inventory");
        }
        var built = Add(Add(reconnected, 110), 155);
        Need(built.ComponentCount == 3 && built.StoppedComponentCount == 1 &&
            built.NodeT[built.NodeOf(110)] == 31.5, "construct independent pipes");
        var removed = built.StageStoppedConnection(reconnected.NodeCell, reconnected.NodeLayer, null,
            new HashSet<int> { 110, 155 });
        removed.AcceptBoundedMigrationFrom(built, true);
        Need(removed.ComponentCount == 1 && removed.NodeCell.SequenceEqual(reconnected.NodeCell) &&
            removed.GasTakeCarry["tracer"].SequenceEqual(new[] { .125, .25, .375, .5 }),
            "remove independent pipes without losing receiver debt");

        var active = StoppedPlainIslandGraph(seed: true);
        active.FanSpeed[0] = .25f;
        RejectCheckpoint(active, () => active.StageStoppedConnection(cells, layers, null, edited),
            "active fan split into a detached plain pipe component");
        Console.WriteLine("PASS stopped detached plain pipe component migration and cold reload");
    }

    static DuctNetwork StoppedBranch(bool reverse)
    {
        // Fixed branched layout (formerly the independent regression fixture),
        // placed at the same map offset: ports inside, outside, insideA, insideB.
        int Cell(int x, int z) => x + 66 + 250 * (z + 4);
        var ports = new[] {Cell(7,5), Cell(25,5), Cell(13,15), Cell(7,25)};
        int fan = Cell(24,5);
        var ducts = new List<int>();
        for (int x = 8; x < 24; x++) ducts.Add(Cell(x,5));
        for (int z = 6; z <= 15; z++) ducts.Add(Cell(20,z));
        for (int x = 14; x < 20; x++) ducts.Add(Cell(x,15));
        for (int x = 21; x <= 23; x++) ducts.Add(Cell(x,15));
        for (int z = 16; z <= 25; z++) ducts.Add(Cell(23,z));
        for (int x = 8; x < 23; x++) ducts.Add(Cell(x,25));
        var devices = new HashSet<int>(ports) {fan};
        var cells = ducts.Concat(ports).Append(fan).ToArray();
        var nodes = reverse ? cells.Reverse().ToArray() : cells;
        var order = reverse ? ports.Reverse().ToArray() : ports;
        return new DuctNetwork(250,250,nodes,
            order.Select(p => new DuctNetwork.GrilleSpec {Id=p, Port=p, Duct=p, Floor=true}).ToArray(),
            new[] {new DuctNetwork.FanSpec {Id=fan,Cell=fan,DirX=1}},
            nodes.Select(p => devices.Contains(p) ? DuctNetwork.LayerDevice : DuctNetwork.LayerCommon).ToArray());
    }

    void CheckStoppedBranchHistory()
    {
        var source = StoppedBranch(false);
        var ports = source.Grilles.Select(g => g.Port).ToArray();
        Need(source.ComponentCount == 1 && source.NodeCount == 65, "branched component");
        var pressure = new float[250*250];
        var temp = Enumerable.Repeat(21f,pressure.Length).ToArray();
        var mask = Enumerable.Repeat(1f,pressure.Length).ToArray();
        var zero = new float[pressure.Length];
        pressure[ports[0]] = 2f;
        double[] Response(DuctNetwork g)
        {
            Array.Fill(g.GrilleOpening,1f);
            g.PrepareStep(pressure,101325,temp,zero,zero,mask,.2,12,.2);
            var flow = new double[4];
            g.EvaluateFlows(pressure.Select(p => p / 12).ToArray(), flow, null);
            Need(g.Prepared && !g.HasFanMomentum && flow.All(double.IsFinite) && flow.Any(q => q != 0),
                "stopped fan retains passive response");
            return flow;
        }
        source.Record(Response(source), new double[4]);
        source.FinishStep(101325);
        source.GasAmountRef = (double[])source.NodeAmount.Clone();
        source.GasTakeCarry.Add("AO_BlindSmoke", new double[4]);
        source.GasGiveCarry.Add("AO_BlindSmoke", new double[4]);
        var ledger = new DuctDeliveries(0,250,250);
        Need(ledger.Collect(0,source,true) && ledger.Capture()=="1:0:250:250:0", "unseeded coast ledger");
        string history = source.CaptureBoundedHistory(0,CheckpointTick,true);
        var branch = StoppedBranch(true);
        var restored = branch.RestoreBoundedHistory(0,CheckpointTick,true,Persist(history));
        Need(restored.CaptureBoundedHistory(0,CheckpointTick,true)==history &&
            SameCheckpointBits(Response(source),Response(restored)) && SameCheckpointBits(source.Ys,restored.Ys) &&
            SameCheckpointBits(source.F0s,restored.F0s), "branched restored response");
        Console.WriteLine("PASS stopped branch checkpoint and next flow, nodes=" + source.NodeCount);
    }

    // Use the same history rows, Scribe path and ledger as the old control.
    // General history is explicit; no historical map can silently opt in.
    void CheckGeneralHistoryAndPipeEdits()
    {
        const int w=20,h=10;
        var ports=new[]{43,46,49,83,86,89};
        var cells=Enumerable.Range(43,7).Concat(Enumerable.Range(83,7)).Concat(new[]{63,150,151}).ToArray();
        foreach(bool powered in new[]{false,true})
        {
            var fans=powered?new[]{new DuctNetwork.FanSpec{Id=101,Cell=44,DirX=1},
                new DuctNetwork.FanSpec{Id=102,Cell=88,DirX=1}}:new DuctNetwork.FanSpec[0];
            var devices=new HashSet<int>(ports.Concat(fans.Select(f=>f.Cell)));
            byte Layer(int cell) => devices.Contains(cell)?DuctNetwork.LayerDevice:DuctNetwork.LayerCommon;
            DuctNetwork Graph(bool reverse=false)
            {
                var order=reverse?cells.Reverse().ToArray():cells;
                return new DuctNetwork(w,h,order,(reverse?ports.Reverse():ports).Select(p=>
                    new DuctNetwork.GrilleSpec{Id=p,Port=p,Duct=p,Floor=true}).ToArray(),
                    reverse?fans.Reverse().ToArray():fans,order.Select(Layer).ToArray());
            }
            var source=Graph();
            Need(source.GeneralBoundedHardware() && source.ComponentCount==2,"general graph and plain island");
            Need(source.GeneralActiveHardware(16) && !source.GeneralActiveHardware(5),
                "active general hardware and port budget");
            source.RetainDetachedPipes(true);
            if(powered) { source.FanSpeed[0]=.25f; source.FanSpeed[1]=.75f; }
            source.GrilleOpening[1]=.35f; source.GrilleOpening[4]=0f;
            var stored=new float[w*h]; stored[43]=2;
            var zero=new float[w*h]; var temp=Enumerable.Repeat(21f,w*h).ToArray();
            var mask=Enumerable.Repeat(1f,w*h).ToArray();
            double[] Prepare(DuctNetwork graph)
            {
                graph.PrepareStep(stored,101325,temp,zero,zero,mask,.2,8,.2);
                Need(graph.Prepared,"general checkpoint response prepared");
                var flow=new double[graph.Grilles.Length];
                graph.EvaluateFlows(stored.Select(p=>p/8).ToArray(),flow,null);
                return flow;
            }
            void Finish(DuctNetwork graph,double[] flow)
            {
                graph.Record(flow,new double[graph.Grilles.Length]); graph.FinishStep(101325);
            }
            Finish(source,Prepare(source));
            if(powered) Need(source.FanSpin(1)>source.FanSpin(0) &&
                source.FanSpin(0)>0,"distinct real fan history");
            for(int i=0;i<source.NodeCount;i++)
            {
                source.NodeT[i]=19+.125*i; source.NodeVapor[i]=.001+.0001*i;
                source.NodeMist[i]=.00001*i; source.NodeOxygen[i]=20+.01*i;
                source.NodePressureAbs[i]=101100+.25*i; source.NodeAmount[i]=.4+.01*i;
            }
            source.GasAmountRef=source.NodeAmount.Select(v=>v+1e-10).ToArray();
            source.GasConc.Add("tracer",source.NodeAmount.Select(v=>v*.75).ToArray());
            source.GasTakeCarry.Add("tracer",new[]{.125,.25,.375,.5,.625,.75});
            source.GasGiveCarry.Add("tracer",new[]{0d,.25,0,0,.5,0});
            var ledger=new DuctDeliveries(CheckpointMap,w,h);
            var before=UnchangedCheckpointReceiver(source,"general preview");
            var saved=source.PreviewBoundedCheckpoint(CheckpointMap,CheckpointTick,true,ledger,true);
            before(); Need(ledger.Due(46,"tracer")==0 && BitConverter.ToInt32(Convert.FromBase64String(saved.History),0)==2,
                "counted history and detached give preview");
            Need(DuctNetwork.IsGeneralHistory(saved.History) && !DuctNetwork.IsGeneralHistory("garbage") &&
                !DuctNetwork.IsGeneralHistory(""), "general history version selection");
            var cold=Graph(true);
            RejectCheckpoint(cold,()=>cold.RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,saved.History),
                "general history without explicit owner");
            var wrong=Graph(true); wrong.Grilles[0].Id+=1000;
            RejectCheckpoint(wrong,()=>wrong.RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,saved.History,true),
                "changed general grille");
            if(powered)
            {
                wrong=Graph(true); wrong.Fans[0].Id+=1000;
                RejectCheckpoint(wrong,()=>wrong.RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,saved.History,true),
                    "changed second fan");
            }
            var corrupt=Convert.FromBase64String(saved.History);
            BitConverter.GetBytes(int.MaxValue).CopyTo(corrupt,24+5*source.NodeCount);
            SHA256.HashData(corrupt.AsSpan(0,corrupt.Length-32)).CopyTo(corrupt,corrupt.Length-32);
            RejectCheckpoint(cold,()=>cold.RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,
                Convert.ToBase64String(corrupt),true),"resealed invalid general count");
            var restored=cold.RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,Persist(saved.History),true);
            var debt=DuctDeliveries.Restore(CheckpointMap,w,h,Persist(saved.Delivery));
            Need(restored.NodeCell.SequenceEqual(source.NodeCell) && restored.Grilles.SequenceEqual(source.Grilles) &&
                restored.Fans.SequenceEqual(source.Fans) && restored.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true,true)==saved.History &&
                !debt.ReturnToSurvivors(CheckpointMap,restored,true,saved.History,CheckpointTick) &&
                debt.ReturnToSurvivors(CheckpointMap,restored,true,saved.History,CheckpointTick,true) &&
                debt.Due(46,"tracer")==0 &&
                CheckpointHistoryRows(source).Zip(CheckpointHistoryRows(restored),SameCheckpointBits).All(v=>v) &&
                restored.PreviewBoundedCheckpoint(CheckpointMap,CheckpointTick,true,debt,true)==saved,
                "general cold reload restores all history and original-cell give debt");
            // Commands belong to the map cut, not the physical history.
            Array.Copy(source.FanSpeed,restored.FanSpeed,source.Fans.Length);
            Array.Copy(source.GrilleOpening,restored.GrilleOpening,source.Grilles.Length);
            double oldIsland=source.NodePressureAbs[source.NodeOf(150)];
            var a=Prepare(source); var b=Prepare(restored);
            Need(SameCheckpointBits(a,b) && SameCheckpointBits(source.Ys,restored.Ys) &&
                SameCheckpointBits(source.F0s,restored.F0s),"general next prepared response exact");
            Finish(source,a); Finish(restored,b);
            Need(restored.NodePressureAbs[restored.NodeOf(150)]==oldIsland,"general detached pipe pressure retained");
            // Remove bridge 63 while fans may still spin; stable device IDs and
            // carries survive, with a single exclusive publication.
            var splitCells=restored.NodeCell.Where(cell=>cell!=63).ToArray();
            var split=restored.StageBoundedPipeConnection(splitCells,splitCells.Select(Layer).ToArray(),null,
                new HashSet<int>{63},true);
            Need(split.ComponentCount==3 && !split.BoundedOwnsTransport && restored.BoundedOwnsTransport &&
                SameCheckpointBits(CheckpointPrivateHistory(restored,"fanSigma"),CheckpointPrivateHistory(split,"fanSigma")) &&
                SameCheckpointBits(restored.ChainQ,split.ChainQ) && split.FanSpeed.SequenceEqual(restored.FanSpeed) &&
                split.GrilleOpening.SequenceEqual(restored.GrilleOpening),"general active split retains devices and chain history");
            foreach(int cell in split.NodeCell)
            {
                int i=restored.NodeOf(cell),j=split.NodeOf(cell);
                Need(Fields(restored).Zip(Fields(split),(old,next)=>old[i]==next[j]).All(v=>v) &&
                    restored.GasAmountRef[i]==split.GasAmountRef[j] &&
                    restored.GasConc["tracer"][i]==split.GasConc["tracer"][j],"split surviving cell and species history");
            }
            Need(!split.GeneralActiveHardware(16) && split.GeneralActiveHardware(16, requireTransportOwner: false),
                "staged general geometry is valid without granting transport authority");
            split.AcceptBoundedMigrationFrom(restored,true);
            Need(split.GeneralActiveHardware(16), "published general pipe graph is eligible");
            Need(split.BoundedOwnsTransport && restored.BoundedTransportRetired && restored.GasGiveCarry.Count==0 &&
                restored.GasTakeCarry.Count==0 && split.GasGiveCarry["tracer"][1]==.25 && split.GasGiveCarry["tracer"][4]==.5,
                "general split moves debt exactly once");
            var added=split.NodeCell.Concat(new[]{63,110}).ToArray();
            int seeded=0;
            var joined=split.StageBoundedPipeConnection(added,added.Select(Layer).ToArray(),cell=>
                { Need(cell==63 || cell==110,"unexpected reseed"); seeded++; return (30,.002,18); },
                new HashSet<int>{63,110},true);
            joined.AcceptBoundedMigrationFrom(split,true);
            Need(seeded==2 && joined.ComponentCount==3 && joined.NodeT[joined.NodeOf(110)]==30 &&
                joined.GasConc["tracer"][joined.NodeOf(63)]==0 && joined.GasTakeCarry["tracer"][5]==.75,
                "general reconnect and new plain pipe");
            RejectCheckpoint(joined,()=>joined.StageBoundedPipeConnection(joined.NodeCell,joined.NodeLayer,null,
                new HashSet<int>{43},true),"device change through plain pipe path");
            Console.WriteLine("PASS general counted checkpoint, cold next response and pipe edits, fans="+fans.Length);
        }
        // No port or fan is also a valid physical history, not a solve grant.
        var plain=new DuctNetwork(w,h,new[]{150,151},new DuctNetwork.GrilleSpec[0],new DuctNetwork.FanSpec[0]);
        plain.NodeT[0]=17; plain.NodeT[1]=23;
        var payload=plain.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true,true);
        var only=plain.RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,Persist(payload),true);
        Need(only.NodeT.SequenceEqual(plain.NodeT) && only.Fans.Length==0 && only.Grilles.Length==0,
            "plain-only counted history");
        Need(only.GeneralActiveHardware(16),"plain-only history admits a zero-coupling graph");
        var emptyPorts=new double[0]; var zeroGrid=new float[w*h];
        var warm=Enumerable.Repeat(21f,w*h).ToArray(); var openGrid=Enumerable.Repeat(1f,w*h).ToArray();
        only.RetainDetachedPipes(true);
        only.PrepareStep(zeroGrid,101325,warm,zeroGrid,zeroGrid,openGrid,.2,8,.2);
        Need(only.Prepared && only.Ys.Length==1 && only.Ys[0]==0,"portless plain preparation");
        only.Record(emptyPorts,emptyPorts); only.FinishStep(101325);
        Need(!only.Prepared && only.Recorded && only.NodeT.SequenceEqual(plain.NodeT),"portless plain Finish");
        double[] scratch=null;
        var thermal=new[]{(double[])only.NodeT.Clone()};
        var amount=only.NodeAmount;
        only.AdvectWithScratch(thermal,1,new[]{emptyPorts},new[]{emptyPorts},only.ChainQ,
            only.GrilleQ,amount,.2,1,ref scratch);
        Need(scratch==null && thermal[0].SequenceEqual(only.NodeT),"retained-only advection does not allocate or alter fields");
        var portlessFan=new DuctNetwork(w,h,new[]{150,151,152,175},new DuctNetwork.GrilleSpec[0],
            new[]{new DuctNetwork.FanSpec{Id=801,Cell=151,DirX=1},new DuctNetwork.FanSpec{Id=802,Cell=175,DirX=1}});
        portlessFan.RetainDetachedPipes(true);
        Need(portlessFan.GeneralActiveHardware(16) && portlessFan.FanChain[0]>=0 && portlessFan.FanChain[1]==-1,
            "portless attached and unattached fans");
        portlessFan.FanSpeed[0]=.75f; portlessFan.FanSpeed[1]=.25f;
        portlessFan.PrepareStep(zeroGrid,101325,warm,zeroGrid,zeroGrid,openGrid,.2,8,.2);
        Need(portlessFan.PreparedFanCommandsValid(true,true) && !portlessFan.PreparedFanCommandsValid(true),
            "only general prepared commands permit unattached fan");
        portlessFan.Record(emptyPorts,emptyPorts); portlessFan.FinishStep(101325);
        Need(portlessFan.FanSpin(0)>portlessFan.FanSpin(1) && portlessFan.FanSpin(1)>0,
            "portless fan targets advance while unattached fan has no chain");
        portlessFan.AdvectWithScratch(new[]{(double[])portlessFan.NodeT.Clone()},1,new[]{emptyPorts},new[]{emptyPorts},
            portlessFan.ChainQ,portlessFan.GrilleQ,portlessFan.NodeAmount,.2,1,ref scratch);
        Need(scratch!=null,"portless powered graph still executes advection");
        var portlessHistory=portlessFan.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true,true);
        var portlessCold=new DuctNetwork(w,h,portlessFan.NodeCell,portlessFan.Grilles,portlessFan.Fans)
            .RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,Persist(portlessHistory),true);
        Need(portlessCold.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true,true)==portlessHistory,
            "portless powered graph cold history");
        Console.WriteLine("PASS general plain-only and portless powered history and Finish");
    }

    void CheckGeneralDeviceMigration()
    {
        const int w=20,h=10;
        var old = new DuctNetwork(w,h,new[]{43,44,45,46,47,48,49},
            new[]{new DuctNetwork.GrilleSpec{Id=1,Port=43,Duct=43,Floor=true},
                  new DuctNetwork.GrilleSpec{Id=2,Port=49,Duct=49,Floor=true}},
            new[]{new DuctNetwork.FanSpec{Id=11,Cell=44,DirX=1}});
        old.RetainDetachedPipes(true);
        old.FanSpeed[0]=.75f; old.GrilleOpening[1]=.35f;
        var zero=new float[w*h]; var warm=Enumerable.Repeat(21f,w*h).ToArray();
        var mask=Enumerable.Repeat(1f,w*h).ToArray();
        old.PrepareStep(zero,101325,warm,zero,zero,mask,.2,8,.2);
        old.EvaluateFlows(zero,old.Fs,null); old.Record(old.Fs,new double[2]); old.FinishStep(101325);
        double spin=old.FanSpin(0);
        Need(spin>0,"device edit has live fan history");
        old.NodeT[old.NodeOf(45,false)]=32;
        old.GasConc.Add("tracer",Enumerable.Repeat(.125,old.NodeCount).ToArray());
        old.GasTakeCarry.Add("tracer",new[]{.25,.5});
        old.GasGiveCarry.Add("tracer",new[]{1.25,2.5});
        DuctNetwork Next() => new DuctNetwork(w,h,new[]{49,48,47,46,45,44,43,63},
            new[]{old.Grilles[1],new DuctNetwork.GrilleSpec{Id=3,Port=46,Duct=46,Floor=true}},
            new[]{new DuctNetwork.FanSpec{Id=12,Cell=63,DirX=1},old.Fans[0]});
        var next=Next(); var touched=new HashSet<int>{43,46,63};
        var ledger=new DuctDeliveries(CheckpointMap,w,h);
        var empty=ledger.Capture();
        old.StageGeneralDeviceMigration(next,touched,_=>(18d,.001d,21d),true,16);
        Need(old.BoundedOwnsTransport && !next.BoundedOwnsTransport && ledger.Capture()==empty &&
            old.GasGiveCarry["tracer"][0]==1.25 && next.GasGiveCarry.Count==0,
            "staging must not move accepted deliveries");
        Need(next.NodeT[next.NodeOf(45,false)]==32 && next.NodeT[next.NodeOf(46,false)]==18 &&
            next.GasConc["tracer"][next.NodeOf(45,false)]==.125 &&
            next.GasConc["tracer"][next.NodeOf(46,false)]==0 &&
            next.FanSpin(1)==spin && next.FanSpeed[1]==.75f && next.FanSpin(0)==0 &&
            next.GrilleOpening[0]==.35f && next.GrilleQ[1]==0 &&
            next.GasTakeCarry["tracer"].SequenceEqual(new[]{.5,0d}), "device survivor and new identity history");
        void RejectEdit(Action action)
        {
            bool rejected=false;
            try { action(); } catch(InvalidOperationException) { rejected=true; }
            Need(rejected && old.BoundedOwnsTransport && !next.BoundedOwnsTransport &&
                ledger.Capture()==empty && old.GasGiveCarry["tracer"][0]==1.25,"device edit refusal changed ownership");
        }
        RejectEdit(()=>next.AcceptBoundedMigrationFrom(old,true));
        RejectEdit(()=>ledger.AcceptGeneralDeviceEdit(CheckpointMap+1,old,next,true));
        RejectEdit(()=>ledger.AcceptGeneralDeviceEdit(CheckpointMap,old,next,false));
        old.GasTakeCarry["tracer"][1]=.75;
        RejectEdit(()=>ledger.AcceptGeneralDeviceEdit(CheckpointMap,old,next,true));
        old.GasTakeCarry["tracer"][1]=.5;
        ledger.AcceptGeneralDeviceEdit(CheckpointMap,old,next,true);
        Need(old.BoundedTransportRetired && next.BoundedOwnsTransport && old.GasGiveCarry.Count==0 &&
            old.GasTakeCarry.Count==0 && ledger.Due(43,"tracer")==1.25 && ledger.Due(49,"tracer")==2.5 && ledger.Due(46,"tracer")==0,
            "accepted gives belong to original cells, not new device IDs");
        Need(ledger.CanServiceGeneral(CheckpointMap,next) && !ledger.CanServiceGeneral(CheckpointMap,old) &&
            !ledger.CanServiceGeneral(CheckpointMap+1,next),"general debt and live owner authority");
        var saved=ledger.Capture(); bool duplicate=false;
        try { ledger.AcceptGeneralDeviceEdit(CheckpointMap,old,next,true); }
        catch(InvalidOperationException) { duplicate=true; }
        Need(duplicate && ledger.Capture()==saved,"duplicate general edit");
        var restored=DuctDeliveries.Restore(CheckpointMap,w,h,Persist(saved));
        Need(restored.Due(43,"tracer")==1.25 && restored.Due(49,"tracer")==2.5,"original-cell debt survives ledger serialization");
        // New graph gives and retired-cell debt coexist and reserialize as
        // one canonical original-cell ledger without changing either live store.
        next.GasGiveCarry["tracer"]=new[]{.125d,.25d};
        var checkpoint=next.PreviewBoundedCheckpoint(CheckpointMap,CheckpointTick,true,ledger,true);
        Need(ledger.Capture()==saved && next.GasGiveCarry["tracer"][0]==.125d,"checkpoint is a preview");
        var cold=Next().RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,Persist(checkpoint.History),true);
        var coldDebt=DuctDeliveries.Restore(CheckpointMap,w,h,Persist(checkpoint.Delivery));
        Need(!coldDebt.KeepGeneralDebt(CheckpointMap,cold,true,checkpoint.History,CheckpointTick+1) &&
            coldDebt.KeepGeneralDebt(CheckpointMap,cold,true,checkpoint.History,CheckpointTick) &&
            coldDebt.CanServiceGeneral(CheckpointMap,cold) && cold.GasGiveCarry.Count==0 &&
            coldDebt.Due(43,"tracer")==1.25 && coldDebt.Due(49,"tracer")==2.625 && coldDebt.Due(46,"tracer")==.25 &&
            cold.PreviewBoundedCheckpoint(CheckpointMap,CheckpointTick,true,coldDebt,true)==checkpoint,
            "general cold restore retains retired and surviving original cells");
        float density=0;
        Need(coldDebt.Pay(CheckpointMap,43,"tracer",true,false,255,()=>density,v=>density=v)==1.25 &&
            coldDebt.Pay(CheckpointMap,43,"tracer",true,false,255,()=>density,v=>density=v)==0 && density==1.25f,
            "retired cell paid exactly once after restore");
        Console.WriteLine("PASS general device migration, new identity reset and original-cell delivery handoff");
    }

    void CheckGeneralFanRotation()
    {
        const int w=20,h=10;
        foreach (var direction in new[]{(-1,0),(0,1)})
        {
            var nodes=new[]{43,44,45,46,47,48,49,83,84,85,86,87,88,89};
            var grilles=new[]{new DuctNetwork.GrilleSpec{Id=1,Port=43,Duct=43,Floor=true},
                new DuctNetwork.GrilleSpec{Id=2,Port=49,Duct=49,Floor=true},
                new DuctNetwork.GrilleSpec{Id=3,Port=83,Duct=83,Floor=true},
                new DuctNetwork.GrilleSpec{Id=4,Port=89,Duct=89,Floor=true}};
            var fans=new[]{new DuctNetwork.FanSpec{Id=11,Cell=44,DirX=1},
                new DuctNetwork.FanSpec{Id=12,Cell=84,DirX=1}};
            var old=new DuctNetwork(w,h,nodes,grilles,fans);
            old.RetainDetachedPipes(true);
            old.FanSpeed[0]=.75f; old.FanSpeed[1]=.25f;
            var zero=new float[w*h]; var warm=Enumerable.Repeat(21f,w*h).ToArray();
            var mask=Enumerable.Repeat(1f,w*h).ToArray();
            old.PrepareStep(zero,101325,warm,zero,zero,mask,.2,8,.2);
            old.EvaluateFlows(zero,old.Fs,null); old.Record(old.Fs,new double[4]); old.FinishStep(101325);
            int changed=old.FanChain[0], unchanged=old.FanChain[1];
            Need(changed>=0 && unchanged>=0 && changed!=unchanged && old.FanSpin(0)>0,
                "rotation control has two real powered chains");
            old.ChainQ[changed]=.125; old.ChainQ[unchanged]=-.25;
            CheckpointPrivateHistory(old,"chainQPrev")[changed]=.0625;
            CheckpointPrivateHistory(old,"chainQPrev")[unchanged]=-.125;
            CheckpointPrivateHistory(old,"chainThrottle")[changed]=.5;
            CheckpointPrivateHistory(old,"chainThrottle")[unchanged]=.75;
            old.NodeT[old.NodeOf(44,false)]=32;
            old.GasConc["tracer"]=Enumerable.Repeat(.125,old.NodeCount).ToArray();
            old.GasTakeCarry["tracer"]=new[]{.25,0d,.5,0d};
            old.GasGiveCarry["tracer"]=new[]{0d,1.25,0d,2.5};
            var before=UnchangedCheckpointReceiver(old,"rotation stage");
            DuctNetwork Candidate(int cell,int dx,int dz) => new DuctNetwork(w,h,nodes,grilles,
                new[]{new DuctNetwork.FanSpec{Id=11,Cell=cell,DirX=dx,DirZ=dz},fans[1]});
            bool rejected=false;
            try { old.StageGeneralDeviceMigration(Candidate(45,1,0),new HashSet<int>(),_=>null,true,16); }
            catch(InvalidOperationException) { rejected=true; }
            Need(rejected,"same ID moved fan must still refuse"); before();
            var next=Candidate(44,direction.Item1,direction.Item2);
            old.StageGeneralDeviceMigration(next,new HashSet<int>(),_=>throw new Exception("rotation must not reseed a node"),true,16);
            before();
            int rotated=next.FanChain[0], retained=next.FanChain[1];
            Need((direction.Item1==-1 ? rotated>=0 : rotated==-1) && retained>=0 &&
                next.FanSpin(0)==old.FanSpin(0) && next.FanSpin(1)==old.FanSpin(1) &&
                next.FanSpeed.SequenceEqual(old.FanSpeed) && next.NodeT.SequenceEqual(old.NodeT) &&
                next.GasConc["tracer"].SequenceEqual(old.GasConc["tracer"]) &&
                next.GasTakeCarry["tracer"].SequenceEqual(old.GasTakeCarry["tracer"]),
                "rotation preserves surviving rotor, node and request state");
            if(rotated>=0) Need(next.ChainQ[rotated]==0 && CheckpointPrivateHistory(next,"chainQPrev")[rotated]==0 &&
                CheckpointPrivateHistory(next,"chainThrottle")[rotated]==1,"changed directed chain must reset history");
            Need(next.ChainQ[retained]==-.25 && CheckpointPrivateHistory(next,"chainQPrev")[retained]==-.125 &&
                CheckpointPrivateHistory(next,"chainThrottle")[retained]==.75,"unrelated chain history preserved");
            var ledger=new DuctDeliveries(CheckpointMap,w,h);
            ledger.AcceptGeneralDeviceEdit(CheckpointMap,old,next,true);
            Need(old.BoundedTransportRetired && next.BoundedOwnsTransport && ledger.Due(49,"tracer")==1.25 &&
                ledger.Due(89,"tracer")==2.5,"rotation preserves original-cell delivery");
            string history=next.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true,general:true);
            var restored=Candidate(44,direction.Item1,direction.Item2).RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,Persist(history),true);
            Need(restored.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true,general:true)==history,
                "rotated fan V2 cold graph round trip");
            next.PrepareStep(zero,101325,warm,zero,zero,mask,.2,8,.2);
            Need(next.Prepared,"rotated graph preparation");
            next.EvaluateFlows(zero,next.Fs,null); next.Record(next.Fs,new double[4]); next.FinishStep(101325);
            Need(next.Recorded && !next.Prepared && next.ChainQ.All(double.IsFinite) && next.GrilleQ.All(double.IsFinite),
                "rotated graph terminal receipt");
        }
        Console.WriteLine("PASS general 180/90-degree fan rotation, directed chain reset, independent chain and V2 history");
    }

    void CheckGeneralEmptyHistory()
    {
        const int w=11,h=5;
        var grille=new DuctNetwork.GrilleSpec { Id=10,Port=24,Duct=24,Floor=true };
        var old=new DuctNetwork(w,h,new[]{24},new[]{grille},Array.Empty<DuctNetwork.FanSpec>());
        var ledger=new DuctDeliveries(CheckpointMap,w,h);
        old.GasConc["tracer"]=new[]{.125d};
        old.GasGiveCarry["tracer"]=new[]{1.25d};
        old.GrilleQ[0]=.25d;
        old.GrilleOpening[0]=.35f;
        var touched=new HashSet<int>{24};
        var unbound=new DuctNetwork(w,h,Array.Empty<int>(),new[]{grille},Array.Empty<DuctNetwork.FanSpec>());
        old.StageGeneralDeviceMigration(unbound,touched,_=>null,true,16);
        ledger.AcceptGeneralDeviceEdit(CheckpointMap,old,unbound,true);
        Need(old.BoundedTransportRetired && unbound.GeneralActiveHardware(16) && unbound.NodeCount==0 &&
            unbound.GrilleKey[0]==-1 && unbound.GrilleQ[0]==0 && unbound.GrilleOpening[0]==.35f &&
            ledger.Due(24,"tracer")==1.25,"last pipe preserves original-cell debt and unbound device");
        var empty=new DuctNetwork(w,h,Array.Empty<int>(),Array.Empty<DuctNetwork.GrilleSpec>(),Array.Empty<DuctNetwork.FanSpec>());
        unbound.StageGeneralDeviceMigration(empty,new HashSet<int>(),_=>null,true,16);
        ledger.AcceptGeneralDeviceEdit(CheckpointMap,unbound,empty,true);
        var zero=new float[w*h]; var temp=Enumerable.Repeat(20f,w*h).ToArray();
        var mask=Enumerable.Repeat(1f,w*h).ToArray();
        empty.PrepareStep(zero,101325,temp,zero,zero,mask,.2,8,.125);
        Need(empty.Prepared && empty.KeyCount==0 && empty.ChainCount==0 && empty.Grilles.Length==0,
            "zero-node real preparation");
        empty.EvaluateFlows(zero,empty.Fs,null);
        empty.Record(empty.Fs,Array.Empty<double>());
        empty.FinishStep(101325);
        empty.Advect(new[]{empty.NodeT},1,new[]{Array.Empty<double>()},new[]{Array.Empty<double>()},
            empty.ChainQ,empty.GrilleQ,empty.NodeAmount,.2,1);
        Need(empty.Recorded && !empty.Prepared && empty.NodeAmount.Length==0,"zero-node real finish");
        var saved=empty.PreviewBoundedCheckpoint(CheckpointMap,CheckpointTick,true,ledger,true);
        var cold=new DuctNetwork(w,h,Array.Empty<int>(),Array.Empty<DuctNetwork.GrilleSpec>(),Array.Empty<DuctNetwork.FanSpec>())
            .RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,Persist(saved.History),true);
        var restored=DuctDeliveries.Restore(CheckpointMap,w,h,Persist(saved.Delivery));
        Need(restored.KeepGeneralDebt(CheckpointMap,cold,true,saved.History,CheckpointTick) &&
            restored.Due(24,"tracer")==1.25 && cold.PreviewBoundedCheckpoint(CheckpointMap,CheckpointTick,true,restored,true)==saved,
            "empty V2 and independent debt round trip");
        RejectCheckpoint(cold,()=>cold.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true),"empty historical owner");
        var rebuilt=new DuctNetwork(w,h,new[]{24},new[]{grille},Array.Empty<DuctNetwork.FanSpec>());
        cold.StageGeneralDeviceMigration(rebuilt,touched,_=>(18d,.001d,21d),true,16);
        restored.AcceptGeneralDeviceEdit(CheckpointMap,cold,rebuilt,true);
        Need(cold.BoundedTransportRetired && rebuilt.NodeT[0]==18d && rebuilt.GrilleQ[0]==0 &&
            rebuilt.GasConc["tracer"][0]==0 && restored.Due(24,"tracer")==1.25,
            "new construction starts fresh without resurrecting retired stores");
        Console.WriteLine("PASS zero-node graph Prepare/Record/Finish, empty V2 restore and first construction");
    }

    void CheckBoundedHistory()
    {
        CheckGeneralFanRotation();
        CheckGeneralEmptyHistory();
        CheckGeneralDeviceMigration();
        CheckGeneralHistoryAndPipeEdits();
        CheckStoppedBranchHistory();
        CheckStoppedPlainIsland();
        CheckContinuingCheckpoint();
        var source = CheckpointSource();
        string payload = source.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true);
        string saved = Persist(payload);
        Need(!string.IsNullOrEmpty(payload) && payload == saved, "checkpoint payload string round trip");

        ductSaved = CaptureDuctCells(source);
        ductGrilleFlowSaved = source.Grilles.Select((g, i) => (g.Id, Q: (float)source.GrilleQ[i]))
            .ToDictionary(pair => pair.Id, pair => pair.Q);
        var receiver = Line(reverse: true);
        TransferDuctState(null, receiver);
        receiver.GasAmountRef = (double[])receiver.NodeAmount.Clone();
        Need(!SameLayout(source, receiver) && receiver.GasConc.Count == source.GasConc.Count
             && receiver.GasTakeCarry.Count == 0 && receiver.GasGiveCarry.Count == 0, "reordered Legacy receiver control");
        var unchanged = UnchangedCheckpointReceiver(receiver, "successful detached restore");
        var restored = receiver.RestoreBoundedHistory(CheckpointMap, CheckpointTick, true, saved);
        unchanged();
        Need(!ReferenceEquals(restored, receiver) && !ReferenceEquals(restored, source) && SameLayout(source, restored),
             "restored original graph order as a detached object");
        Need(restored.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true) == payload, "exact checkpoint recapture");
        var before = CheckpointHistoryRows(source).ToArray();
        var after = CheckpointHistoryRows(restored).ToArray();
        Need(before.Length == after.Length && before.Zip(after, (a, b) => !ReferenceEquals(a, b) &&
             SameCheckpointBits(a, b)).All(v => v) && CheckpointKeys(source).Zip(CheckpointKeys(restored),
             (a, b) => a.SequenceEqual(b)).All(v => v), "restored independent lossless history arrays and species");

        CheckCheckpointReturn(payload, source, restored);
        var uninterrupted = PrepareCheckpointStep(source, .375f);
        var resumed = PrepareCheckpointStep(restored, .375f);
        Need(SameCheckpointBits(source.Ys, restored.Ys) && SameCheckpointBits(source.F0s, restored.F0s)
             && SameCheckpointBits(uninterrupted, resumed) && SameCheckpointBits(Spins(source), Spins(restored)),
             "restored next PrepareStep and flow differ from uninterrupted history");

        CheckCheckpointRejections(payload);

        var connected = StoppedSplitCheckpointGraph(joined:true,seed:true);
        var removed = connected.NodeCell.Where(cell => cell != 26).Reverse().ToArray();
        var roles = new byte[removed.Length];
        connected.GasGiveCarry.Add("tracer", new[] { .25, 2.5, 0, .125 });
        RejectCheckpoint(connected, () => connected.StageStoppedConnection(removed.Append(23).ToArray(),
            new byte[roles.Length+1], null, new HashSet<int>{26}), "duplicate registry cell");
        RejectCheckpoint(connected, () => connected.StageStoppedConnection(removed.Skip(1).ToArray(),
            roles.Skip(1).ToArray(), null, new HashSet<int>{26}), "unregistered second removal");
        var staged = connected.StageStoppedConnection(removed, roles, null, new HashSet<int>{26});
        Need(staged.IsStoppedSplit && !staged.BoundedOwnsTransport &&
            connected.GasGiveCarry["tracer"][1] == 2.5, "unchanged old owner during staging");
        staged.AcceptBoundedMigrationFrom(connected,true);
        Need(staged.BoundedOwnsTransport && connected.GasGiveCarry.Count==0 &&
            staged.GasGiveCarry["tracer"][1]==2.5, "exclusive split debt");
        var rebuilt = staged.StageStoppedConnection(connected.NodeCell,connected.NodeLayer,
            c => c == 26 ? (19.125,.0025,20.9) : throw new Exception("wrong new cell"), new HashSet<int>{26});
        rebuilt.AcceptBoundedMigrationFrom(staged,true);
        Need(rebuilt.ComponentCount==1 && rebuilt.NodeT[rebuilt.NodeOf(26)]==19.125 &&
            staged.GasGiveCarry.Count==0 && rebuilt.GasGiveCarry["tracer"][1]==2.5,
            "registry rejoin and exclusive due amount");
        var extended = rebuilt.StageStoppedConnection(rebuilt.NodeCell.Append(12).ToArray(),
            new byte[rebuilt.NodeCount+1], c => null, new HashSet<int>{12});
        extended.AcceptBoundedMigrationFrom(rebuilt,true);
        var contracted = extended.StageStoppedConnection(rebuilt.NodeCell,rebuilt.NodeLayer,null, new HashSet<int>{12});
        contracted.AcceptBoundedMigrationFrom(extended,true);
        Need(contracted.ComponentCount==1 && contracted.GasGiveCarry["tracer"][1]==2.5,
            "connected extension and removal keep receiver debt");
        var replacement = contracted.StageStoppedConnection(contracted.NodeCell, contracted.NodeLayer,
            c => (21.75, .001, 20.8), new HashSet<int>{26});
        replacement.AcceptBoundedMigrationFrom(contracted,true);
        Need(replacement.NodeT[replacement.NodeOf(26)] == 21.75 && contracted.GasGiveCarry.Count == 0 &&
            replacement.GasGiveCarry["tracer"][1] == 2.5, "replacement resets pipe and retains receiver debt");
        var jobs = new HashSet<int>{12,13};
        var enlarged = replacement.StageStoppedConnection(replacement.NodeCell.Concat(jobs).ToArray(),
            new byte[replacement.NodeCount+2], c => (c+10,.001,20.8), jobs);
        enlarged.AcceptBoundedMigrationFrom(replacement,true);
        Need(enlarged.NodeT[enlarged.NodeOf(12)]==22 && enlarged.NodeT[enlarged.NodeOf(13)]==23 &&
            enlarged.NodeT[enlarged.NodeOf(26)]==21.75, "two new pipes and surviving state");
        var smaller = enlarged.StageStoppedConnection(replacement.NodeCell,replacement.NodeLayer,null,jobs);
        smaller.AcceptBoundedMigrationFrom(enlarged,true);
        Need(smaller.NodeCount == replacement.NodeCount && enlarged.GasGiveCarry.Count==0 &&
            smaller.GasGiveCarry["tracer"][1]==2.5, "concurrent removal and exclusive debt");
        Console.WriteLine("PASS registered split, rejoin, construction and removal with outstanding delivery");
        var split=StoppedSplitCheckpointGraph(seed:true);
        Need(split.IsStoppedSplit,"R08 checkpoint fixture is the validated stopped-fan split");
        var closedSplit=StoppedSplitCheckpointGraph();
        closedSplit.GrilleOpening[2]=0;
        RejectCheckpoint(closedSplit,()=>closedSplit.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true),
            "stopped split with a closed grille");
        var poweredSplit=StoppedSplitCheckpointGraph();
        poweredSplit.FanSpeed[0]=.25f;
        RejectCheckpoint(poweredSplit,()=>poweredSplit.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true),
            "powered split fan");
        string splitPayload=split.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true);
        var splitReceiver=StoppedSplitCheckpointGraph();
        var restoredSplit=splitReceiver.RestoreBoundedHistory(CheckpointMap,CheckpointTick,true,splitPayload);
        Need(restoredSplit.IsStoppedSplit && splitPayload==restoredSplit.CaptureBoundedHistory(CheckpointMap,CheckpointTick,true)
             && CheckpointHistoryRows(split).Zip(CheckpointHistoryRows(restoredSplit),SameCheckpointBits).All(v=>v),
             "stopped R08 split checkpoint restores its numeric history exactly");

        var expectedTake = restoredSplit.GasTakeCarry["tracer"].ToArray();
        var rejoined=StoppedSplitCheckpointGraph(joined:true);
        var receipt=restoredSplit.StageBoundedSingleNodeMigration(rejoined,26,true,
            _=>(19.125,.0025,20.9));
        rejoined.AcceptBoundedMigrationFrom(restoredSplit,true);
        Need(rejoined.ComponentCount==1 && receipt.SurvivingNodes==restoredSplit.NodeCount
             && restoredSplit.GasTakeCarry.Count == 0 && rejoined.GasTakeCarry["tracer"].SequenceEqual(expectedTake),
             "paid single-node rejoin retains split-checkpoint state and transport ownership");
        string rejoinedPayload=rejoined.CaptureBoundedHistory(CheckpointMap,CheckpointTick+1,true);
        var rejoinedRestore=StoppedSplitCheckpointGraph(joined:true)
            .RestoreBoundedHistory(CheckpointMap,CheckpointTick+1,true,rejoinedPayload);
        Need(rejoinedPayload==rejoinedRestore.CaptureBoundedHistory(CheckpointMap,CheckpointTick+1,true)
             && CheckpointHistoryRows(rejoined).Zip(CheckpointHistoryRows(rejoinedRestore),SameCheckpointBits).All(v=>v),
             "joined checkpoint after paid rejoin restores exact history");
        Console.WriteLine("PASS settled duct checkpoint ordering, bitwise next response, and detached rejection");
    }

    static void CheckContinuingCheckpoint()
    {
        var source = CheckpointSource();
        string standalone = source.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true);
        int port = source.Grilles[1].Port;
        var tracer = new[] { .125, .25, 0, .75 };
        var vapor = new[] { 0, .0625, .5, 0 };
        source.GasGiveCarry.Add("tracer", tracer);
        source.GasGiveCarry.Add("vapor", vapor);
        source.GasGiveCarry.Add("unused", new double[4]);
        string before = FormattableString.Invariant($"1:{CheckpointMap}:{source.Width}:{source.Height}:1|{port}:tracer:0.5");
        var owner = DuctDeliveries.Restore(CheckpointMap, source.Width, source.Height, before);
        var sameGraph = UnchangedCheckpointReceiver(source, "continuing preview");
        var saved = source.PreviewBoundedCheckpoint(CheckpointMap, CheckpointTick, true, owner);
        Need(saved.History == standalone &&
             source.PreviewBoundedCheckpoint(CheckpointMap, CheckpointTick, true, owner) == saved &&
             owner.Capture() == before, "continuing preview is repeatable without taking ownership");
        sameGraph();
        RejectCheckpoint(source, () => source.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true),
                         "standalone capture with graph-owned gives");

        var receiver = Line(reverse: true);
        var sameReceiver = UnchangedCheckpointReceiver(receiver, "continuing checkpoint receiver");
        var restored = receiver.RestoreBoundedHistory(CheckpointMap, CheckpointTick, true, Persist(saved.History));
        sameReceiver();
        var ledger = DuctDeliveries.Restore(CheckpointMap, source.Width, source.Height, Persist(saved.Delivery));
        Need(SameLayout(source, restored) && ledger.Capture() == saved.Delivery &&
             ledger.Due(port, "tracer") == .75 && restored.GasGiveCarry.Count == 0,
             "continuing checkpoint rebuilt saved order and detached original-cell balances");
        Need(ledger.ReturnToSurvivors(CheckpointMap, restored, true, saved.History, CheckpointTick) &&
             restored.GasGiveCarry.Count == 2 && SameCheckpointBits(restored.GasGiveCarry["tracer"], new[] { .125, .75, 0, .75 }) &&
             SameCheckpointBits(restored.GasGiveCarry["vapor"], vapor), "preview returns graph and map credits exactly once");
        RejectCheckpointReturn(ledger, restored,
            () => ledger.ReturnToSurvivors(CheckpointMap, restored, true, saved.History, CheckpointTick), "duplicate preview return");
        Need(ledger.PendingCells(CheckpointMap, source.Width, source.Height).Length == 0 &&
             restored.PreviewBoundedCheckpoint(CheckpointMap, CheckpointTick, true, ledger) == saved,
             "restored live ownership previews the same payload");
        sameGraph();

        RejectCheckpoint(source, () => source.PreviewBoundedCheckpoint(CheckpointMap, CheckpointTick, false, owner), "unsettled preview");
        RejectCheckpoint(source, () => source.PreviewBoundedCheckpoint(CheckpointMap, -1, true, owner), "bad preview tick");
        RejectCheckpoint(source, () => source.PreviewBoundedCheckpoint(CheckpointMap, CheckpointTick, true, null), "missing preview owner");
        RejectCheckpoint(source, () => source.PreviewBoundedCheckpoint(CheckpointMap + 1, CheckpointTick, true, owner), "foreign preview owner");
        RejectCheckpoint(source, () => source.PreviewBoundedCheckpoint(CheckpointMap, CheckpointTick, true,
                         new DuctDeliveries(CheckpointMap, source.Width + 1, source.Height)), "wrong preview size");
        int orphan = Enumerable.Range(0, source.Width * source.Height).First(i => source.Grilles.All(g => g.Port != i));
        foreach (var (cell, species) in new[] { (orphan, "tracer"), (port, "unbound") })
        {
            var invalid = DuctDeliveries.Restore(CheckpointMap, source.Width, source.Height, FormattableString.Invariant(
                $"1:{CheckpointMap}:{source.Width}:{source.Height}:1|{cell}:{species}:0.5"));
            string prior = invalid.Capture();
            RejectCheckpoint(source, () => source.PreviewBoundedCheckpoint(CheckpointMap, CheckpointTick, true, invalid),
                             "unmatched preview owner cell or species");
            Need(invalid.Capture() == prior, "rejected preview changed pending map credit");
        }
        foreach (var (label, edit) in new (string, Action<DuctNetwork>)[] {
            ("pending preview", graph => graph.PendingGas.Add(new DuctGasStep())),
            ("prepared preview", graph => graph.Prepared = true),
            ("wrong-sized preview give", graph => graph.GasGiveCarry["tracer"] = new double[3]),
            ("null preview give", graph => graph.GasGiveCarry["tracer"] = null),
            ("nonfinite preview give", graph => graph.GasGiveCarry["tracer"][1] = double.NaN),
            ("negative preview give", graph => graph.GasGiveCarry["tracer"][1] = -.125),
            ("bad preview give key", graph => graph.GasGiveCarry.Add("invalid:key", new double[4])),
            ("invalid Unicode preview give key", graph => graph.GasGiveCarry.Add("\ud800", new double[4])),
            ("unknown positive preview give", graph => graph.GasGiveCarry["unused"][1] = .125),
            ("invalid preview history", graph => graph.NodeT[0] = double.NaN),
            ("unrepresentable merged preview amount", graph => graph.GasGiveCarry["tracer"][1] = double.MaxValue),
        })
        {
            var invalid = CheckpointSource();
            invalid.GasGiveCarry.Add("tracer", (double[])tracer.Clone());
            invalid.GasGiveCarry.Add("unused", new double[4]);
            edit(invalid);
            RejectCheckpoint(invalid, () => invalid.PreviewBoundedCheckpoint(CheckpointMap, CheckpointTick, true, owner), label);
            Need(owner.Capture() == before, "rejected preview changed live ledger");
        }
        Console.WriteLine("PASS continuing graph checkpoint preview, exact survivor return, and rejection without mutation");
    }

    static void RejectCheckpointReturn(DuctDeliveries ledger, DuctNetwork graph, Func<bool> attempt, string label)
    {
        string balance = ledger.Capture();
        var unchanged = UnchangedCheckpointReceiver(graph, label);
        Need(!attempt(), label + " accepted");
        Need(ledger.Capture() == balance, label + " changed map delivery balances");
        unchanged();
    }

    static void CheckCheckpointReturn(string history, DuctNetwork source, DuctNetwork restored)
    {
        const double smokeDebt = 4.504956842734019;
        int receiverCell = source.Grilles[1].Port;
        var smoke = new[] { .125, smokeDebt, 0, 0 };
        var vapor = new[] { 0d, .00075342, 0, .25 };
        source.GasGiveCarry.Add("tracer", smoke);
        source.GasGiveCarry.Add("vapor", vapor);
        var original = new DuctDeliveries(CheckpointMap, source.Width, source.Height);
        Need(original.Collect(CheckpointMap, source, true) && source.GasGiveCarry.Count == 0
             && source.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true) == history,
             "checkpoint ledger collected original-cell balances without changing duct history");
        string empty = new DuctDeliveries(CheckpointMap, source.Width, source.Height).Capture();
        var ledger = DuctDeliveries.Restore(CheckpointMap, source.Width, source.Height, Persist(original.Capture()));
        CheckCheckpointReturnRejections(ledger, restored, history);

        float density = 250;
        double paid = ledger.Pay(CheckpointMap, receiverCell, "tracer", true, true, 255, () => density, next => {
            Need(!ledger.ReturnToSurvivors(CheckpointMap, restored, true, history, CheckpointTick)
                 && restored.GasGiveCarry.Count == 0, "checkpoint return entered an in-flight ledger payment");
            density = next;
        });
        smoke[1] = smokeDebt - 4;
        Need(paid == 4 && density == 254 && ledger.Due(receiverCell, "tracer") == smoke[1],
             "checkpoint bridge payment retained the exact original fraction");
        string remaining = ledger.Capture();
        Need(ledger.ReturnToSurvivors(CheckpointMap, restored, true, history, CheckpointTick)
             && ledger.Capture() == empty && restored.GasGiveCarry.Count == 2
             && SameCheckpointBits(smoke, restored.GasGiveCarry["tracer"])
             && SameCheckpointBits(vapor, restored.GasGiveCarry["vapor"]),
             "checkpoint return assigned each surviving give once without rounding");
        RejectCheckpointReturn(ledger, restored,
            () => ledger.ReturnToSurvivors(CheckpointMap, restored, true, history, CheckpointTick), "duplicate checkpoint return");
        Need(ledger.Pay(CheckpointMap, receiverCell, "tracer", true, true, 255, () => density, next => density = next) == 0
             && density == 254 && ledger.Collect(CheckpointMap, restored, true) && ledger.Capture() == remaining
             && restored.GasGiveCarry.Count == 0 && restored.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true) == history,
             "return and recollection after payment preserve one exact owner and the saved history");
        Console.WriteLine("PASS original-cell return after payment, bitwise recollection, and no duplicate ownership");
    }

    static void CheckCheckpointReturnRejections(DuctDeliveries ledger, DuctNetwork restored, string history)
    {
        var invalid = new (string label, int owner, bool settled, string saved, int tick)[] {
            ("wrong return map", CheckpointMap + 1, true, history, CheckpointTick),
            ("wrong return tick", CheckpointMap, true, history, CheckpointTick + 1),
            ("unsettled return", CheckpointMap, false, history, CheckpointTick),
            ("missing saved return history", CheckpointMap, true, null, CheckpointTick),
            ("different saved return history", CheckpointMap, true, history + "?", CheckpointTick),
        };
        foreach (var (label, owner, settled, saved, tick) in invalid)
            RejectCheckpointReturn(ledger, restored, () => ledger.ReturnToSurvivors(owner, restored, settled, saved, tick), label);

        var changed = new (string label, Action<DuctNetwork> edit)[] {
            ("pending return", graph => graph.PendingGas.Add(new DuctGasStep())),
            ("prepared return", graph => graph.Prepared = true),
            ("competing graph give owner", graph => graph.GasGiveCarry.Add("tracer", new[] { 0, .125, 0, 0 })),
            ("replaced original grille on return", graph => graph.Grilles[1].Id += 100),
            ("ambiguous original port on return", graph => graph.Grilles[1].Port = graph.Grilles[0].Port),
        };
        foreach (var (label, edit) in changed)
        {
            var candidate = Line().RestoreBoundedHistory(CheckpointMap, CheckpointTick, true, history);
            edit(candidate);
            RejectCheckpointReturn(ledger, candidate,
                () => ledger.ReturnToSurvivors(CheckpointMap, candidate, true, history, CheckpointTick), label);
        }

        int validCell = restored.Grilles[0].Port;
        foreach (var (cell, species) in new[] { (validCell, "unsupported"), (0, "tracer") })
        {
            string payload = FormattableString.Invariant(
                $"1:{CheckpointMap}:{restored.Width}:{restored.Height}:2|{validCell}:tracer:0.125|{cell}:{species}:0.25");
            var mixed = DuctDeliveries.Restore(CheckpointMap, restored.Width, restored.Height, payload);
            RejectCheckpointReturn(mixed, restored,
                () => mixed.ReturnToSurvivors(CheckpointMap, restored, true, history, CheckpointTick), "unmatched return row");
        }

        var faulted = DuctDeliveries.Restore(CheckpointMap, restored.Width, restored.Height, ledger.Capture());
        int originalCell = restored.Grilles[1].Port;
        double prior = faulted.Due(originalCell, "tracer");
        float density = 250;
        try
        {
            faulted.Pay(CheckpointMap, originalCell, "tracer", true, true, 255, () => density, next => {
                density = next;
                throw new ApplicationException("injected failure after receiver write");
            });
        }
        catch (ApplicationException) { }
        var unchanged = UnchangedCheckpointReceiver(restored, "return after failed payment");
        Need(density == 254 && faulted.Due(originalCell, "tracer") == prior
             && !faulted.ReturnToSurvivors(CheckpointMap, restored, true, history, CheckpointTick),
             "uncertain receiver payment must not return to the graph");
        unchanged();
    }

    static void CheckCheckpointRejections(string payload)
    {
        var receiver = Line();
        RejectCheckpoint(receiver, () => receiver.RestoreBoundedHistory(CheckpointMap+1, CheckpointTick, true, payload), "wrong map");
        RejectCheckpoint(receiver, () => receiver.RestoreBoundedHistory(CheckpointMap, CheckpointTick+1, true, payload), "wrong tick");
        RejectCheckpoint(receiver, () => receiver.RestoreBoundedHistory(CheckpointMap, CheckpointTick, false, payload), "unsettled receiver");

        var data = Convert.FromBase64String(payload);
        var body = data.Take(data.Length - 32 - 3).ToArray();
        string checkedTruncation = Convert.ToBase64String(body.Concat(SHA256.HashData(body)).ToArray());
        data[data.Length - 33] ^= 1;
        string corrupted = Convert.ToBase64String(data);
        foreach (var (label, invalid) in new[] { ("malformed payload", "?"), ("checksum tamper", corrupted),
                                               ("valid checksum over truncated body", checkedTruncation) })
            RejectCheckpoint(receiver, () => receiver.RestoreBoundedHistory(CheckpointMap, CheckpointTick, true, invalid), label);

        var changed = new (string label, Action<DuctNetwork> edit)[] {
            ("replaced grille", g => g.Grilles[0].Id += 100),
            ("replaced fan", g => g.Fans[0].Id += 100),
            ("changed fan direction", g => g.Fans[0].DirX *= -1),
            ("prepared receiver", g => g.Prepared = true),
            ("pending receiver", g => g.PendingGas.Add(new DuctGasStep())),
            ("overlapping receiver takes", g => g.GasTakeCarry.Add("tracer", new[] { .1, 0, 0, 0 })),
            ("overlapping receiver gives", g => g.GasGiveCarry.Add("tracer", new[] { .1, 0, 0, 0 })),
        };
        foreach (var (label, edit) in changed)
        {
            var candidate = Line();
            edit(candidate);
            RejectCheckpoint(candidate, () => candidate.RestoreBoundedHistory(CheckpointMap, CheckpointTick, true, payload), label);
        }
        var split = Line(split: true);
        RejectCheckpoint(split, () => split.RestoreBoundedHistory(CheckpointMap, CheckpointTick, true, payload), "split topology");
        var extended = new DuctNetwork(receiver.Width, receiver.Height, receiver.NodeCell.Concat(new[] {35}).ToArray(),
                                       receiver.Grilles, receiver.Fans);
        Need(extended.ComponentCount == 1, "connected changed topology control");
        RejectCheckpoint(extended, () => extended.RestoreBoundedHistory(CheckpointMap, CheckpointTick, true, payload), "changed connected topology");

        var capture = Line();
        RejectCheckpoint(capture, () => capture.CaptureBoundedHistory(CheckpointMap, CheckpointTick, false), "unsettled capture");
        foreach (var (label, edit) in new (string, Action<DuctNetwork>)[] {
            ("pending capture", g => g.PendingGas.Add(new DuctGasStep())),
            ("prepared capture", g => g.Prepared = true),
            ("give balance still carried at capture", g => g.GasGiveCarry.Add("tracer", new[] { 0d, 0, .25, 0 })),
        })
        {
            capture = Line();
            edit(capture);
            RejectCheckpoint(capture, () => capture.CaptureBoundedHistory(CheckpointMap, CheckpointTick, true), label);
        }
    }
}
