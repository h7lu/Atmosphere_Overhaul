#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Simulation;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        private RecoveryVentHistory ventHistory;
        private LocalAtmosphereEngine.WallLeakPairs projectedVentWall;
        private bool PendingVents => ventHistory != null && ventHistory.Changes.Count != 0;

        // Observed is the last sealed end. A signal *after* sealing that
        // end on this same game tick belongs to the following interval.
        internal bool RecordRecoveryVent(CompAirVent vent)
        {
            if (recovery == null || recoveryVentRefresh) return false;
            try
            {
                if (recovery.MainThread != Environment.CurrentManagedThreadId || !vent.parent.Spawned ||
                    vent.parent.Map != map || ordinaryCycleFailure != null)
                    throw new InvalidOperationException("Unowned vent command.");
                if (ventHistory == null) ventHistory = new RecoveryVentHistory();
                var parent = vent.parent;
                int cell = map.cellIndices.CellToIndex(parent.Position);
                float limit = vent.IsOpen ? vent.SpeedLimit : 0f;
                ventHistory.Record(CurrentGameTick, recovery.Observed, parent.thingIDNumber, cell,
                    parent.Rotation.FacingCell.x != 0, limit);
                projectedVentWall = null;
            }
            catch (Exception failure) { LatchOrdinaryCycleFailure(failure); }
            return true;
        }

        // A vanilla single-cell door has binary air passability. Do not
        // project custom barriers or ignore arbitrary invalidations.
        private bool OrdinaryDoor(global::RimWorld.Building_Door door, int cell)
        {
            return (uint)cell < map.edificeGrid.InnerArray.Length && door != null &&
                door.GetType() == typeof(global::RimWorld.Building_Door) &&
                door.Spawned && door.Map == map && door.def.size.x == 1 && door.def.size.z == 1 &&
                door.def.Fillage == FillCategory.Full && !door.def.HasComp(typeof(CompAirVent)) &&
                !BuildingAtmosphereExtension.For(door.def).airPassable && map.edificeGrid.InnerArray[cell] == door &&
                map.cellIndices.CellToIndex(door.Position) == cell &&
                MapObstacleMaskBuilder.AirCanMoveThrough(door) == door.Open;
        }

        internal bool RecordRecoveryDoor(global::RimWorld.Building_Door door, bool before)
        {
            if (recovery == null || recoveryVentRefresh) return false;
            try
            {
                if (recovery.MainThread != Environment.CurrentManagedThreadId || ordinaryCycleFailure != null)
                    return false;
                int cell = map.cellIndices.CellToIndex(door.Position);
                if (!OrdinaryDoor(door, cell)) return false;
                if (door.Open == before) return true;
                if (masksDirty)
                {
                    // A replacement's first state belongs to the map refresh.
                    // Only the same door can extend a pending command chain.
                    var pending = PendingVents ? ventHistory.Changes.Find(e => e.Cell == cell) : default;
                    if (pending.Id != 0)
                    {
                        if (pending.Id != door.thingIDNumber || !pending.DoorBefore.HasValue) return false;
                    }
                    else if (engine.ObstacleMask[cell] != (before ? 1f : 0f)) return false;
                }
                if (ventHistory == null) ventHistory = new RecoveryVentHistory();
                ventHistory.Record(CurrentGameTick, recovery.Observed, door.thingIDNumber, cell,
                    false, door.Open ? 1f : 0f, before);
                projectedVentWall = null;
            }
            catch (Exception failure) { LatchOrdinaryCycleFailure(failure); }
            return true;
        }

        private void ValidateLiveOpenings(RecoveryVentHistory history, bool loading = false)
        {
            var owners = MapObstacleMaskBuilder.AllVentCandidates(map)
                .ToDictionary(b => b.thingIDNumber, b => b.GetComp<CompAirVent>());
            void Validate(int id, int cell, bool x, float limit)
            {
                if (!owners.TryGetValue(id, out var vent) || vent == null || !vent.parent.Spawned ||
                    vent.parent.Map != map || map.cellIndices.CellToIndex(vent.parent.Position) != cell ||
                    (vent.parent.Rotation.FacingCell.x != 0) != x || !IsFinite(limit) ||
                    limit < 0 || limit > vent.MaxSpeedLimit)
                    throw new InvalidOperationException("Replaced vent receiver.");
            }
            var last = new Dictionary<int, float>();
            foreach (var s in history.Open)
            {
                Validate(s.Id, s.Cell, s.X, s.Limit);
                last.Add(s.Id, s.Limit);
            }
            var doors = new Dictionary<int, (global::RimWorld.Building_Door door, bool open)>();
            foreach (var e in history.Changes)
            {
                if (e.DoorBefore.HasValue)
                {
                    var door = map.edificeGrid.InnerArray[e.Cell] as global::RimWorld.Building_Door;
                    if (!OrdinaryDoor(door, e.Cell) || door.thingIDNumber != e.Id ||
                        (!loading && !doors.ContainsKey(e.Id) &&
                            engine.ObstacleMask[e.Cell] != (e.DoorBefore.Value ? 1f : 0f)))
                        throw new InvalidOperationException("Changed recovery door owner or baseline.");
                    doors[e.Id] = (door, e.Limit > 0f);
                    continue;
                }
                Validate(e.Id, e.Cell, e.X, e.Limit);
                last[e.Id] = e.Limit;
            }
            foreach (var pair in last)
            {
                var vent = owners[pair.Key];
                if ((vent.IsOpen ? vent.SpeedLimit : 0f) != pair.Value)
                    throw new InvalidOperationException("Changed live vent command.");
            }
            foreach (var pair in doors.Values)
                if (pair.door.Open != pair.open)
                    throw new InvalidOperationException("Changed live door command.");
        }

        private float ServedLimit(int cell, bool x)
        {
            var vents = engine.Vents;
            int index = vents == null ? -1 : Array.IndexOf(vents.Cell, cell);
            if (index < 0) return 0;
            if (vents.AxisX[index] != x) throw new InvalidOperationException("Changed vent axis.");
            return vents.Limit[index];
        }

        // Discard commands whose recipient was removed at the map edit
        // boundary. A vanilla replacement door enters through the live map.
        private RecoveryVentHistory StageLiveOpeningHistory()
        {
            if (!PendingVents) return ventHistory;
            var vents = MapObstacleMaskBuilder.AllVentCandidates(map).Where(b => b.Spawned && b.Map == map).ToArray();
            var ventCells = vents.Select(b => map.cellIndices.CellToIndex(b.Position)).ToHashSet();
            var ventIds = vents.Select(b => b.thingIDNumber).ToHashSet();
            var staged = new RecoveryVentHistory();
            foreach (var command in ventHistory.Changes)
            {
                var edifice = map.edificeGrid.InnerArray[command.Cell];
                if (!ventCells.Contains(command.Cell))
                {
                    if (command.DoorBefore.HasValue)
                    {
                        var door = edifice as global::RimWorld.Building_Door;
                        if (edifice == null || OrdinaryDoor(door, command.Cell) && door.thingIDNumber != command.Id)
                            continue;
                    }
                    else if (!ventIds.Contains(command.Id) && !(edifice is global::RimWorld.Building_Door) &&
                        edifice?.def.HasComp(typeof(CompAirVent)) != true)
                        continue;
                }
                staged.Changes.Add(command);
            }
            if (staged.Changes.Count == ventHistory.Changes.Count) return ventHistory;
            staged.Open.AddRange(ventHistory.Open);
            return staged;
        }

        // Rebuilding for another building must not apply a newer door or
        // vent command before the interval that owns it.
        private Dictionary<int, float> ServedOpeningLimits(RecoveryVentHistory history)
        {
            if (history == null || history.Changes.Count == 0) return null;
            ValidateLiveOpenings(history);
            var limits = new Dictionary<int, float>();
            foreach (var command in history.Changes)
                if (!limits.ContainsKey(command.Id))
                    limits.Add(command.Id, command.DoorBefore.HasValue
                        ? engine.ObstacleMask[command.Cell] : ServedLimit(command.Cell, command.X));
            return limits;
        }

        // Only edits allocate a projected mask. Older sealed wall tables
        // remain immutable even while the live vent has a newer command.
        private LocalAtmosphereEngine.WallLeakPairs WallAtCut()
        {
            // A queued cut can see an edited wall while the worker still owns
            // the served mask. Sample live conductance at this cut, including
            // same-mask edits and the current opening command boundary.
            if (masksDirty)
                return WallLeakBuilder.Build(map, engine, MapObstacleMaskBuilder.PreviewRecoveryMask(map));
            if (!PendingVents) return engine.WallLeak;
            if (projectedVentWall == null)
            {
                var mask = MapObstacleMaskBuilder.PreviewRecoveryMask(map);
                projectedVentWall = WallLeakBuilder.Build(map, engine, mask);
            }
            return projectedVentWall;
        }

        private string WithVentHistory(string interval, int tick)
        {
            var v = engine.Vents;
            if (v == null && !PendingVents) return interval;
            var snapshot = new RecoveryVentHistory();
            if (PendingVents) snapshot.Changes.AddRange(ventHistory.Changes);
            if (v != null)
            {
                var owners = MapObstacleMaskBuilder.AllVentCandidates(map)
                    .ToLookup(b => map.cellIndices.CellToIndex(b.Position));
                for (int i = 0; i < v.Count; i++)
                {
                    var owner = owners[v.Cell[i]].Single();
                    snapshot.Open.Add((owner.thingIDNumber, v.Cell[i], v.AxisX[i], v.Limit[i],
                        v.Conductance[2*i], v.Conductance[2*i+1]));
                }
            }
            ValidateLiveOpenings(snapshot);
            return snapshot.Wrap(interval, engine.Size, tick, recovery.Committed, recovery.Observed);
        }

        // Select the served mask *before* reconciliation or ambient seeding.
        // The live CompAirVent retains the newest player command.
        private void PrepareSavedVents()
        {
            if (!PendingVents && ventHistory.Open.Count == 0) return;
            ValidateLiveOpenings(ventHistory, loading: true);
            var limits = new Dictionary<int, float>();
            foreach (var command in ventHistory.Changes)
                limits.TryAdd(command.Id, command.DoorBefore == true ? 1f : 0f);
            foreach (var open in ventHistory.Open) limits[open.Id] = open.Limit;
            maskBuilder.ServedVents = limits;
        }

        private void RestoreSavedVents()
        {
            var v = engine.Vents;
            // Bare R2 never carried live conductance. Do not silently
            // substitute a new .01 for an unknown evolved pressure face.
            if ((v?.Count ?? 0) != ventHistory.Open.Count)
                throw new InvalidOperationException("Incomplete served vent history.");
            foreach (var s in ventHistory.Open)
            {
                int i = Array.IndexOf(v.Cell, s.Cell);
                if (i < 0 || v.Limit[i] != s.Limit || v.AxisX[i] != s.X)
                    throw new InvalidOperationException("Changed served vent.");
                v.Conductance[2*i] = s.Left;
                v.Conductance[2*i+1] = s.Right;
            }
            ventHistory.Open.Clear();
        }
    }
}
#endif
