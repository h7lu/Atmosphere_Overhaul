using System;
using System.Linq;
using System.IO;
using System.Text;
using AtmosphereOverhaul.Simulation;
using Kind = AtmosphereOverhaul.Simulation.AffineCycleAdmission.MapKind;

partial class Cases
{
    static void CheckArchivedPending(string path)
    {
        string Read(string key) => File.ReadAllText(Path.Combine(path, key));
        string interval = Read("aoDuctInterval"), history = Read("aoDuctHistory"), delivery = Read("aoDuctDelivery");
        var parts = interval.Split('|');
        var offers = Convert.FromBase64String(parts[1]);
        var tail = Convert.FromBase64String(parts[2]);
        int tick = BitConverter.ToInt32(tail, 24), anchor = BitConverter.ToInt32(tail, 28);
        Find.TickManager.TicksGame = tick;
        Find.TickManager.Paused = true;
        var template = StoppedBranch(false);
        for (int i = 0; i < 4; i++) template.Grilles[i].Id = 42715 + i;
        template.Fans[0].Id = 42719;
        var graph = template.RestoreBoundedHistory(0, tick, true, history);
        var ledger = DuctDeliveries.Restore(0, 250, 250, delivery);
        var live = new Cases(0, 250, 250) { committedTick = anchor };
        File.ReadAllBytes(Path.Combine(path, "pending-oxygen.bin")).CopyTo(live.engine.Oxygen.Read, 0);
        for (int i = 0; i < live.engine.Size; i++)
            live.engine.ObstacleMask[i] = (offers[32 + i / 8] >> (i % 8)) & 1;
        var record = live.PreviewRestoredInterval(interval, tick, graph, Kind.EndpointFan, 42717, delivery, history);
        Check(record != null && record.State.Inputs.Count > 0 && live.engine.CanReceiveProjection());
        var inferred = live.PreviewRestoredInterval(interval, tick, graph, Kind.Off, null, delivery, history, readOwner: true);
        Check(inferred != null && inferred.Kind == Kind.EndpointFan && inferred.CloseId == 42717 &&
            inferred.State.Observed == anchor);
        Check(live.PreviewRestoredInterval(interval, tick, graph, Kind.Off, null, delivery, history) == null);
        Check(live.PartialRefusal(tick, true, true) == "input shape or count");
        Check(delivery == "1:0:250:250:0" && live.incomingTemperatureDeltas == null && live.incomingMoistureDeltas == null);
        live.incomingTemperatureDeltas = new float[1];
        Check(!live.RestorePendingInputs(record, tick, graph, ledger, delivery, history));
        live.incomingTemperatureDeltas = new float[live.engine.Size];
        live.incomingTemperatureDeltas[2323] = .125f;
        Check(!live.RestorePendingInputs(record, tick, graph, ledger, delivery, history) &&
            live.incomingTemperatureDeltas[2323] == .125f && live.incomingMoistureDeltas == null &&
            live.engine.CanReceiveProjection() && !live.partialRestored);
        // diagnostic: the refusal names the gate that failed.
        Check(live.pendingRestoreRefusal != null && live.pendingRestoreRefusal.StartsWith("partial window restore refused"));
        live.incomingTemperatureDeltas = null;
        Check(live.RestorePendingInputs(record, tick, graph, ledger, delivery, history) && live.pendingRestoreRefusal == null);
        Check(live.CapturePartialWindow(tick, true, true, true, true).SequenceEqual(tail));
        Check(live.PreviewRecoveryInterval(record.State, tick, record.CanopyTick, record.Canopy, record.Wall,
            graph, Kind.EndpointFan, 42717, tail, delivery, history) == interval);
        Console.WriteLine($"PASS original v5 pending at {tick}, {record.State.Inputs.Count} cuts, cold receiver, complete bytes");
    }

    static void CheckGeneralPendingEnvironment()
    {
        const int size = 250 * 250, tick = 613, cell = 2324;
        const string species = "AO_BlindSmoke";
        foreach (int fanCount in new[] { 0, 2, -1 })
        {
            DuctNetwork Graph(bool reverse = false)
            {
                var cells = Enumerable.Range(2323, 5).Concat(Enumerable.Range(2823, 5)).ToArray();
                var ports = fanCount < 0 ? Array.Empty<int>() : new[] {2323,2324,2327,2823,2824,2827};
                var fans = fanCount == 2 ? new[] {2325,2825} : Array.Empty<int>();
                if (reverse) { Array.Reverse(cells); Array.Reverse(ports); Array.Reverse(fans); }
                return new DuctNetwork(250, 250, cells,
                    ports.Select(c => new DuctNetwork.GrilleSpec { Id = c, Port = c, Duct = c, Floor = true }).ToArray(),
                    fans.Select(c => new DuctNetwork.FanSpec { Id = c, Cell = c, DirX = 1 }).ToArray());
            }
            var graph = Graph();
            var fanIds = graph.Fans.Select(f => f.Id).ToArray();
            var ids = graph.Grilles.Select(g => g.Id).ToArray();
            graph.GasConc.Add(species, new double[graph.NodeCount]);
            if (ids.Length != 0) graph.GasGiveCarry.Add(species,
                Enumerable.Range(1, ids.Length).Select(i => .125d * i).ToArray());
            var owner = new Cases(0, 250, 250) { committedTick = 612,
                incomingTemperatureDeltas = new float[size], incomingMoistureDeltas = new float[size] };
            var state = new NormalRecovery { Committed = 600, Observed = 612, Launch = 603, CompletedAt = 608,
                Generation = 1, LastCanopy = 606 };
            owner.recovery = state;
            var canopy = new float[size];
            AffineCycleAdmission.DeviceCommands Commands(bool first) => new AffineCycleAdmission.DeviceCommands(
                // Closed pending cuts can retain a nonzero fan command.
                fanIds, fanIds.Select((id,i) => first ? .25f + .5f*i : .125f + .25f*i).ToArray(),
                ids, ids.Select((id,i) => first ? (i%2 == 0 ? .5f : 1f) : 0f).ToArray());
            Find.TickManager.Paused = false;
            foreach (int end in new[] {606,612})
            {
                bool first = end == 606;
                Find.TickManager.TicksGame = end;
                Check(owner.TryPair(2323, first ? -.125f : .375f, .5f));
                if (!first) owner.QueueOxygenDeltaLocked(cell, 10, size);
                owner.MixReleasedGasCore(cell, .5f, 100, 20);
                Check(owner.ReserveOffers(state.Inputs, NormalRecovery.Limit, end - 6, state.Generation));
                state.Environment.Enqueue(new RecoverySample { Commands = Commands(first),
                    Temperature = 11, Humidity = .7f, Pressure = 90883.65f, Sun = 42,
                    Canopy = first ? new float[size] : null });
            }
            Find.TickManager.TicksGame = tick;
            Find.TickManager.Paused = true;
            Check(owner.TryPair(2323, .03125f, .5f));
            owner.MixReleasedGasCore(cell, .5f, 0, 20);
            // Retired receiver 2350 is not a grille of any fixture. AOE4
            // must keep this independent debt even in the portless case.
            var retiredLedger=DuctDeliveries.Restore(0,250,250,"1:0:250:250:1|2350:AO_BlindSmoke:0.375");
            var preview=state.PreviewDeviceRebind(fanIds,ids,new[]{99991},new[]{99992});
            Check(preview.Length==2 && preview.All(c=>c.SpeedFor(99991)==0f && c.OpeningFor(99992)==0f) &&
                state.Environment.First().Commands.MatchesDevices(fanIds,ids));
            state.Active=true;
            bool refused=false;
            try { state.PreviewDeviceRebind(fanIds,ids,fanIds,ids); }
            catch(InvalidOperationException) { refused=true; }
            state.Active=false;
            Check(refused);
            var snapshot = owner.PreviewSettledRecovery(state, tick, 6, canopy, null, graph,
                Kind.GeneralDuct, null, retiredLedger);
            string interval = snapshot.Interval, delivery = snapshot.Delivery, history = snapshot.History;
            var parts = interval.Split('|');
            var env = Convert.FromBase64String(parts[3]);
            Check(BitConverter.ToInt32(env, 0) == GeneralEnvironmentMagic &&
                BitConverter.ToInt32(Convert.FromBase64String(history), 0) == 2);
            Check(state.Inputs.Count == 2 && state.Inputs.All(c => !c.Claimed));
            // Correct digest but incompatible owner format or device identity.
            string Alter(int offset, int word)
            {
                var body = env.Take(env.Length - DigestBytes).ToArray();
                BitConverter.GetBytes(word).CopyTo(body, offset);
                return string.Join("|", parts.Take(3)) + "|" + Convert.ToBase64String(SealPayload(body));
            }
            var detached = Graph(true).RestoreBoundedHistory(0, tick, true, history, general: true);
            var receiver = new Cases(0, 250, 250) { committedTick = 612,
                incomingTemperatureDeltas = new float[size], incomingMoistureDeltas = new float[size] };
            var ledger = DuctDeliveries.Restore(0, 250, 250, delivery);
            Check(receiver.PreviewRestoredInterval(Alter(0, DeviceEnvironmentMagic), tick, detached,
                Kind.Off, null, delivery, history, readOwner: true) == null);
            // 9 header words + 3 SHA256 digests; then kind, close ID, fan count.
            Check(receiver.PreviewRestoredInterval(Alter(9*4 + 3*DigestBytes + 8, int.MaxValue), tick, detached,
                Kind.Off, null, delivery, history, readOwner: true) == null);
            Check(receiver.PreviewRestoredInterval(interval, tick, detached, Kind.EndpointFan, 2323,
                delivery, history) == null && !receiver.partialRestored && detached.GasGiveCarry.Count == 0);
            var sample = state.Environment.First();
            var original = sample.Commands;
            sample.Commands = new AffineCycleAdmission.DeviceCommands(new[] {99999}, new[] {.5f},
                ids, ids.Select(id => 1f).ToArray());
            var offers = owner.PackPendingOffers(state.Inputs, NormalRecovery.Limit, 600, 612, 1);
            var tail = owner.CapturePartialWindow(tick, true, true, true);
            Check(owner.PackEnvironment(state, tick, 6, canopy, null, graph, Kind.GeneralDuct, null,
                offers, tail, Encoding.UTF8.GetBytes(delivery + "\n" + history)) == null);
            sample.Commands = original;
#if RW17_SCRIBE
            (interval, delivery, history) = RoundTripPending(interval, delivery, history);
#endif
            var record = receiver.PreviewRestoredInterval(interval, tick, detached, Kind.Off, null,
                delivery, history, readOwner: true);
            Check(record != null && record.Kind == Kind.GeneralDuct && record.CloseId == null &&
                !record.State.LegacyDeviceEncoding && record.State.Inputs.Count == 2);
            int index = 0;
            foreach (var command in record.State.Environment)
            {
                var expected = Commands(index++ == 0);
                Check(command.Commands.MatchesDevices(fanIds, ids));
                foreach (int id in fanIds) Check(command.Commands.SpeedFor(id) == expected.SpeedFor(id));
                foreach (int id in ids) Check(command.Commands.OpeningFor(id) == expected.OpeningFor(id));
            }
            Check(receiver.RestorePendingInputs(record, tick, detached, ledger, delivery, history));
            Check(!receiver.RestorePendingInputs(record, tick, detached, ledger, delivery, history));
            Check(ledger.Capture() == delivery && ledger.CanServiceGeneral(0,detached) &&
                ledger.Due(2350,species)==.375d && detached.GasGiveCarry.Count==0 &&
                ids.Select((id,i)=>ledger.Due(id,species)==.125d*(i+1)).All(ok=>ok));
            Check(receiver.PreviewSettledRecovery(record.State, tick, record.CanopyTick, record.Canopy,
                record.Wall, detached, Kind.GeneralDuct, null, ledger) == (delivery, history, interval));
            receiver.committedTick = record.State.Committed;
            receiver.generation = record.State.Generation;
            foreach (var cut in record.State.Inputs) receiver.reserved.Enqueue(cut);
            Find.TickManager.Paused = false;
            foreach (int end in new[] {606,612,618})
            {
                if (end == 618) { Find.TickManager.TicksGame = end; Check(receiver.ReserveInputs()); }
                Check(receiver.StageOldest(0));
                float expected = end == 606 ? 60.5f : end == 612 ? 85.25f : 42.625f;
                Check(receiver.engine.Oxygen.Read[cell] + receiver.engine.PausedOxygenResidual(cell) == expected);
                receiver.Deliver();
                Check(!receiver.TryDeliver() && receiver.committedTick == end);
            }
            Console.WriteLine($"PASS general pending AOE4/V2 owner, {fanIds.Length} fans, {ids.Length} grilles, ordered oxygen and exact original-cell debt");
        }
    }

    static void CheckPendingEnvironment(bool orderedOxygen = false)
    {
        if (!orderedOxygen) CheckGeneralPendingEnvironment();
        string archived = Environment.GetEnvironmentVariable("AO_SOURCES_PENDING_V5");
        if (!orderedOxygen && !string.IsNullOrEmpty(archived)) CheckArchivedPending(archived);
        const int size = 250 * 250, tick = 613, target = 4829;
        const string species = "AO_BlindSmoke";
        var graph = StoppedBranch(false);
        graph.GasAmountRef = (double[])graph.NodeAmount.Clone();
        graph.GasConc.Add(species, new double[graph.NodeCount]);
        graph.GasTakeCarry.Add(species, new double[4]);
        graph.GasGiveCarry.Add(species, new[] { 1.5, .125, .375, .5 });
        var preview = graph.PreviewBoundedCheckpoint(0, tick, true, new DuctDeliveries(0, 250, 250));
        var graphBytes = Encoding.UTF8.GetBytes(preview.Delivery + "\n" + preview.History);
        var owner = new Cases(0, 250, 250) { committedTick = 612, incomingTemperatureDeltas = new float[size],
            incomingMoistureDeltas = new float[size] };
        owner.engine.ObstacleMask[512] = 0;
        var wallDebt = new float[size];
        var heatDebt = new float[size];
        wallDebt[511] = -9.6e-6f;
        wallDebt[513] = 9.6e-6f;
        heatDebt[512] = -.00003257076f; // An intervening edit closed the original cell.
        owner.engine.InstallPendingProjection((wallDebt, heatDebt));
        var state = new NormalRecovery { Committed = 600, Observed = 612, Launch = 603, CompletedAt = 608,
            Generation = 1, LastCanopy = 606 };
        var active = new float[size];
        active[2323] = .375f;
        var wall = new WallLeakPairs { Count = 1, A = new[] { 511 }, B = new[] { 513 },
            AirConductance = new[] { .125f }, HeatConductance = new[] { .25f } };
        var prior = new WallLeakPairs { Count = 1, A = new[] { 511 }, B = new[] { 513 },
            AirConductance = new[] { .5f }, HeatConductance = new[] { .25f } };
        var ids = graph.Grilles.Select(g => g.Id).ToArray();
        if (orderedOxygen) owner.recovery = state;
        Find.TickManager.Paused = false;
        foreach (int end in new[] { 606, 612 })
        {
            bool first = end == 606;
            Find.TickManager.TicksGame = end;
            Check(owner.TryPair(2323, first ? -.125f : .375f, .5f));
            if (orderedOxygen)
            {
                if (!first) owner.QueueOxygenDeltaLocked(2324, 10, size);
                owner.MixReleasedGasCore(2324, .5f, 100, 20);
            }
            Check(owner.ReserveOffers(state.Inputs, NormalRecovery.Limit, end - 6, state.Generation));
            var sample = new RecoverySample { Pressure = 90883.65f, Sun = 42,
                Wind = new Vector2 { x = first ? -3 : .125f, y = -0f }, Temperature = 11, Humidity = .7f,
                Skin = first ? (float?)null : .25f, Wall = first ? prior : wall,
                Commands = new AffineCycleAdmission.PoweredLayout(graph.Fans[0].Id, ids, first ? 11 : 15)
                    .ToDeviceCommands(first ? 1f : 0f) };
            if (first) { sample.Canopy = new float[size]; sample.Canopy[2323] = .625f; }
            state.Environment.Enqueue(sample);
        }
        Find.TickManager.TicksGame = tick;
        Find.TickManager.Paused = true;
        Check(owner.TryPair(2323, .03125f, .5f));
        if (orderedOxygen) owner.MixReleasedGasCore(2324, .5f, 0, 20);
        Find.TickManager.TicksGame = 612;
        Check(owner.CapturePartialWindow(612, true, true, true) == null);
        var exact = owner.CapturePartialWindow(612, true, true, true, includeBoundary: true);
        var clone = new Cases(0, 250, 250) { committedTick = 612, incomingTemperatureDeltas = new float[size],
            incomingMoistureDeltas = new float[size] };
        clone.engine.ObstacleMask[512] = 0;
        Check(exact != null && !clone.RestorePartialWindow(exact, 612, true) &&
            clone.RestorePartialWindow(exact, 612, true, includeBoundary: true) &&
            clone.incomingTemperatureDeltas[2323] == .03125f);
        Find.TickManager.TicksGame = tick;
        var tail = owner.CapturePartialWindow(tick, true, true, true);
        var offers = owner.PackPendingOffers(state.Inputs, NormalRecovery.Limit, 600, 612, 1);
        Check(tail != null && offers != null);
        byte[] Pack(NormalRecovery queue, float[] canopy, WallLeakPairs current) =>
            owner.PackEnvironment(queue, tick, 6, canopy, current, graph, Kind.EndpointFan, target, offers, tail, graphBytes);
        var bytes = Pack(state, active, wall);
        Check(bytes != null && BitConverter.ToInt32(bytes, 0) == DeviceEnvironmentMagic &&
            graph.GasGiveCarry[species][0] == 1.5);
        var restored = StoppedBranch(true).RestoreBoundedHistory(0, tick, true, preview.History);
        var record = owner.ReadEnvironment(bytes, tick, restored, Kind.EndpointFan, target, offers, tail, graphBytes);
        state.LegacyDeviceEncoding = true;
        var legacy = Pack(state, active, wall);
        Check(legacy != null && BitConverter.ToInt32(legacy, 0) == EnvironmentMagic);
        var legacyRecord = owner.ReadEnvironment(legacy, tick, restored, Kind.EndpointFan, target, offers, tail, graphBytes);
        Check(legacyRecord != null && legacyRecord.State.LegacyDeviceEncoding &&
            Pack(legacyRecord.State, legacyRecord.Canopy, legacyRecord.Wall).SequenceEqual(legacy));
        legacyRecord.State.LegacyDeviceEncoding = false;
        Check(Pack(legacyRecord.State, legacyRecord.Canopy, legacyRecord.Wall).SequenceEqual(bytes));
        state.LegacyDeviceEncoding = false;
        Console.WriteLine("PASS old and device-list environment encodings, same commands and canonical upgrade");
        Check(record != null && record.State.CompletedAt == 608 && record.State.Committed == 600 &&
            record.State.Observed == 612 && record.State.Launch == 603 && record.State.Generation == 1 &&
            record.CanopyTick == 6 && record.Canopy[2323] == .375f && record.State.LastCanopy == 606 &&
            record.State.Environment.First().Canopy[2323] == .625f &&
            record.State.Environment.First().Layout.OpeningFor(target) == 0 &&
            record.State.Environment.Last().Layout.OpeningFor(target) == 1 &&
            record.State.Environment.First().Wall.AirConductance[0] == .5f &&
            record.State.Environment.Last().Wall.AirConductance[0] == .125f &&
            Pack(record.State, record.Canopy, record.Wall).SequenceEqual(bytes));
        string interval = owner.PreviewRecoveryInterval(state, tick, 6, active, wall, graph, Kind.EndpointFan,
            target, tail, preview.Delivery, preview.History);
        Check(interval != null);
        owner.committedTick = 611;
        var stale = owner.CapturePartialWindow(tick, true, true, true);
        Check(stale != null && owner.PreviewRecoveryInterval(state, tick, 6, active, wall, graph,
            Kind.EndpointFan, target, stale, preview.Delivery, preview.History) == null);
        owner.committedTick = 612;
        wall.B[0] = 514;
        Reject(Pack(state, active, wall));
        wall.B[0] = 513;
        // The snapshot cannot rely on the terminal fixture's mutable anchor.
        owner.committedTick = -1;
        var snapshot = owner.PreviewSettledRecovery(state, tick, 6, active, wall, graph, Kind.EndpointFan, target, null);
        Check(snapshot == (preview.Delivery, preview.History, interval) && owner.committedTick == -1 &&
            state.Inputs.Count == 2 && !state.Inputs.Any(c => c.Claimed) && graph.GasGiveCarry[species][0] == 1.5);
        // Opening an ordinary wall invalidates both old tables. Rebind only unlaunched samples.
        owner.engine.ObstacleMask[512] = 1;
        Reject(bytes);
        state.Active = true;
        state.RebindWalls(start => start == 606 ? (WallLeakPairs)null : throw new Exception("wrong wall cut"));
        Check(state.Environment.First().Wall == prior && state.Environment.Last().Wall == null);
        state.Active = false;
        state.RebindWalls(start => null);
        Check(owner.PreviewSettledRecovery(state, tick, 6, active, null, graph,
            Kind.EndpointFan, target, null).Item3 != null);
        owner.engine.ObstacleMask[512] = 0;
        state.Environment.First().Wall = prior;
        state.Environment.Last().Wall = wall;
        var settled = new NormalRecovery { Committed = 612, Observed = 612, Launch = 612, CompletedAt = 613,
            Generation = 1, LastCanopy = 606 };
        foreach (int saveTick in new[] { 613, 617, 618 })
        {
            Find.TickManager.TicksGame = saveTick;
            if (saveTick == 618)
            {
                try
                {
                    owner.PreviewSettledRecovery(settled, saveTick, 606, active, wall, graph, Kind.EndpointFan, target, null);
                    throw new Exception("Accepted a missing full boundary");
                }
                catch (InvalidOperationException) {}
                break;
            }
            var ready = owner.PreviewSettledRecovery(settled, saveTick, 606, active, wall, graph, Kind.EndpointFan, target, null);
            var resumed = new Cases(0, 250, 250) { committedTick = 612 };
            resumed.engine.ObstacleMask[512] = 0;
            var net = StoppedBranch(true).RestoreBoundedHistory(0, saveTick, true, ready.History);
            var debt = DuctDeliveries.Restore(0, 250, 250, ready.Delivery);
            var saved = resumed.PreviewRestoredInterval(ready.Interval, saveTick, net, Kind.Off, null,
                ready.Delivery, ready.History, readOwner: true);
            Check(saved != null && saved.Kind == Kind.EndpointFan && saved.CloseId == target &&
                saved.State.Inputs.Count == 0 && saved.State.CompletedAt == 613 &&
                resumed.RestorePendingInputs(saved, saveTick, net, debt, ready.Delivery, ready.History));
            Check(resumed.incomingTemperatureDeltas[2323] == .03125f && net.GasGiveCarry[species][0] == 1.5 &&
                resumed.PreviewSettledRecovery(saved.State, saveTick, 606, active, wall, net,
                    Kind.EndpointFan, target, debt) == ready);
        }
        Find.TickManager.TicksGame = tick;
        owner.committedTick = 612;
        Console.WriteLine("PASS settled recovery snapshots, pending and empty, exact balances and open tail through five ticks");
        string delivery = preview.Delivery, history = preview.History;
#if RW17_SCRIBE
        (interval, delivery, history) = RoundTripPending(interval, delivery, history);
#endif
        var receiver = new Cases(0, 250, 250) { committedTick = 612, incomingTemperatureDeltas = new float[size],
            incomingMoistureDeltas = new float[size] };
        receiver.engine.ObstacleMask[512] = 0;
        var receipt = receiver.PreviewRestoredInterval(interval, tick, restored, Kind.EndpointFan, target, delivery, history);
        Check(receipt != null && receipt.Tail.SequenceEqual(tail) && receiver.engine.CanReceiveProjection() &&
            receipt.Projection.wall.SequenceEqual(wallDebt) && receipt.Projection.heat.SequenceEqual(heatDebt));
        var ledger = DuctDeliveries.Restore(0, 250, 250, delivery);
        foreach (var bad in new[] { "", interval.Substring(0, interval.Length - 1), "R2|x", "R2|||", "R1|" + interval.Substring(3) })
            Check(receiver.PreviewRestoredInterval(bad, tick, restored, Kind.EndpointFan, target, delivery, history) == null);
        Check(receiver.PreviewRestoredInterval(interval, tick, restored, Kind.EndpointFan, target,
            "1:0:250:250:0", history) == null);
        Check(receiver.PreviewRestoredInterval(interval, tick, restored, Kind.EndpointFan, target,
            delivery, history + "x") == null);
        Check(!receiver.partialRestored && receiver.reserved.Count == 0 && restored.GasGiveCarry.Count == 0);
        // A canonical empty ledger has no payment to return. Require the
        // same graph/history join and reject a stale oxygen grid before install.
        var empty = new DuctDeliveries(0, 250, 250);
        var blank = StoppedBranch(true).RestoreBoundedHistory(0, tick, true, history);
        var quiet = owner.PreviewRecoveryInterval(state, tick, 6, active, wall, blank, Kind.EndpointFan,
            target, tail, empty.Capture(), history);
        var idle = new Cases(0, 250, 250) { committedTick = 612, incomingTemperatureDeltas = new float[size],
            incomingMoistureDeltas = new float[size] };
        idle.engine.ObstacleMask[512] = 0;
        var idleRecord = idle.PreviewRestoredInterval(quiet, tick, blank, Kind.EndpointFan, target, empty.Capture(), history);
        idle.engine.Oxygen.Read[2323]++;
        Check(!idle.RestorePendingInputs(idleRecord, tick, blank, empty, empty.Capture(), history) &&
            !idle.partialRestored && idle.engine.CanReceiveProjection() && idle.incomingTemperatureDeltas[2323] == 0);
        idle.engine.Oxygen.Read[2323]--;
        Check(idle.RestorePendingInputs(idleRecord, tick, blank, empty, empty.Capture(), history) &&
            blank.GasGiveCarry.Count == 0 && idle.incomingTemperatureDeltas[2323] == .03125f);
        receiver.committedTick = 600;
        Check(!receiver.RestorePendingInputs(receipt, tick, restored, ledger, delivery, history));
        receiver.committedTick = 612;
        Check(!receiver.RestorePendingInputs(receipt, tick, restored, new DuctDeliveries(0, 250, 250), delivery, history));
        Check(!receiver.partialRestored && receiver.engine.CanReceiveProjection() && restored.GasGiveCarry.Count == 0);
        Check(receiver.RestorePendingInputs(receipt, tick, restored, ledger, delivery, history));
        Check(!receiver.RestorePendingInputs(receipt, tick, restored, ledger, delivery, history) &&
            !ledger.ReturnToSurvivors(0, restored, true, history, tick));
        Check(!receiver.engine.CanReceiveProjection());
        Check(restored.GasGiveCarry[species][0] == 1.5 && ledger.Capture() == "1:0:250:250:0");
        receiver.committedTick = receipt.State.Committed;
        foreach (var input in receipt.State.Inputs) receiver.reserved.Enqueue(input);
        Check(!receiver.StageOldest(0) && receiver.reserved.Count == 2 && receiver.committedTick == 600);
        receiver.generation = receipt.State.Generation;
        Find.TickManager.Paused = false;
        foreach (int end in new[] { 606, 612, 618 })
        {
            if (end == 618)
            {
                Find.TickManager.TicksGame = end;
                Check(receiver.ReserveInputs());
            }
            Check(receiver.StageOldest(0));
            if (orderedOxygen)
            {
                float expected = end == 606 ? 60.5f : end == 612 ? 85.25f : 42.625f;
                Check(receiver.engine.Oxygen.Read[2324] == Math.Round(expected, MidpointRounding.ToEven) &&
                    receiver.engine.Oxygen.Read[2324] + receiver.engine.PausedOxygenResidual(2324) == expected &&
                    receiver.engine.Oxygen.Read[2323] == 21);
            }
            receiver.Deliver();
            Check(!receiver.TryDeliver() && receiver.committedTick == end);
        }
        Check(receiver.engine.heat[2323] == .28125f && receiver.engine.water[2323] == 1.5f &&
            receiver.reserved.Count == 0);
        var changed = (byte[])tail.Clone();
        changed[0] ^= 1;
        Check(owner.ReadEnvironment(bytes, tick, restored, Kind.EndpointFan, target, offers, changed, graphBytes) == null);
        Check(owner.ReadEnvironment(bytes, tick, restored, Kind.EndpointFan, 2341, offers, tail, graphBytes) == null);
        Check(owner.ReadEnvironment(bytes, tick, restored, Kind.EndpointFan, target, offers, tail, offers) == null);
        Check(owner.ReadEnvironment(bytes, tick + 1, restored, Kind.EndpointFan, target, offers, tail, graphBytes) == null);
        Check(owner.ReadEnvironment(bytes, tick, StoppedBranch(true), Kind.EndpointFan, target, offers, tail, graphBytes) == null);
        void Reject(byte[] payload) => Check(owner.ReadEnvironment(payload, tick, restored, Kind.EndpointFan,
            target, offers, tail, graphBytes) == null);
        Reject(SealPayload(bytes.Take(bytes.Length - DigestBytes - 1).ToArray()));
        state.CompletedAt = 602;
        Reject(Pack(state, active, wall));
        state.CompletedAt = 608;
        var originalCommands = state.Environment.First().Commands;
        state.Environment.First().Commands = state.Environment.First().Layout.ToDeviceCommands(0f);
        Reject(Pack(state, active, wall));
        state.Environment.First().Commands = originalCommands;
        state.Environment.First().Canopy[2323] = float.NaN;
        Reject(Pack(state, active, wall));
        Check(graph.GasGiveCarry[species][0] == 1.5 && state.Inputs.All(c => !c.Claimed));
        Console.WriteLine($"PASS two sampled device and wall histories, canopy turnover, clocks, graph and tail binding ({bytes.Length} bytes)");
    }
}
