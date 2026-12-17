#if RW17
using System;
using System.Linq;
using Verse;
using AtmosphereOverhaul.Simulation;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        internal float RecoveryLeak(int cell) => wallLeakVolume?[cell] ?? 0f;
        internal float RecoveryExpansion(int cell) => thermalExpansion?[cell] ?? 0f;

        // Only combined map/duct edits need a detached geometry. Reuse the
        // actual mask builder and opened-cell initialization, not a second
        // approximation of walls, vents, or donor fields. The preview is
        // never a worker, transport owner, or published atmosphere.
        internal LocalAtmosphereEngine PreviewRecoveryEdit(Action<LocalAtmosphereEngine> rebuild)
        {
            var preview = new LocalAtmosphereEngine(Width, Height);
            Array.Copy(Temperature.Read, preview.Temperature.Read, Size);
            Array.Copy(Moisture.Read, preview.Moisture.Read, Size);
            Array.Copy(Mist.Read, preview.Mist.Read, Size);
            Array.Copy(Oxygen.Read, preview.Oxygen.Read, Size);
            // Rebuild reads the previous vent conductances and creates a new
            // VentCells instance. The support predicate only reads choke rows.
            preview.Vents = Vents;
            preview.chokeAny = chokeAny;
            preview.chokeX = chokeX;
            preview.chokeZ = chokeZ;
            preview.chokeSky = chokeSky;
            rebuild(preview);
            preview.ReconcileOpenedCells(ObstacleMask);
            return preview;
        }
    }
}

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        private bool recoveryVentRefresh;
        private readonly System.Collections.Generic.HashSet<int> recoveryPipeCells = new System.Collections.Generic.HashSet<int>();
        private bool recoveryDeviceDirty;
        private bool recoveryConnectionDirty => recoveryDeviceDirty || recoveryPipeCells.Count != 0;

        // Worker inputs and the pending gas batch belong to the previous
        // graph. Only publish a replacement after the original receivers
        // have been paid.
        private void ReconcileRecoveryEdits()
        {
            if (!masksDirty && !recoveryConnectionDirty) return;
            if (recovery.Active || simulationTask != null || boundedDuctCycle != null ||
                gasManager.PendingGasTask != null || gasManager.HasPendingDuctGas ||
                patchSimulationTask != null || boundedLaunchActive ||
                recovery.MainThread != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("Unsettled recovery edit.");

            lock (engineLock)
            {
                // RefreshRecoveryMap stages the connection against its preview
                // before publishing the mask, then commits the staged graph.
                if (masksDirty) RefreshRecoveryMap(false);
                else if (recoveryConnectionDirty) StageRecoveryConnectionEdit(engine, false)();
            }
            SetOverlayDrawersDirty();
        }

        // A detached migration uses the same donor ordering as OpenSampleCell,
        // but samples the prospective mask/air fields rather than the old wall.
        private (double Temperature, double Vapor, double Oxygen)? RecoveryEditDonor(
            LocalAtmosphereEngine geometry, int cell)
        {
            int donor = OpenSampleCell(cell, geometry);
            if (donor < 0) return null;
            return (geometry.Temperature.Read[donor], geometry.Moisture.Read[donor], geometry.Oxygen.Read[donor]);
        }

        // The return value is a publication step, not a second migration.
        // All ordinary deterministic checks run before the live mask changes.
        private Action StageRecoveryConnectionEdit(LocalAtmosphereEngine geometry, bool maskPending)
        {
            if (!recoveryConnectionDirty) throw new InvalidOperationException("Missing recovery connection edit.");
            CheckRecoveryDomain(observing: maskPending);
            var old = ductNetwork;
            bool general = boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct;
            if (recoveryDeviceDirty || general && (old.NodeCount == 0 || ductNodes.Count == 0))
                return StageGeneralDeviceEdit(geometry);
            if (old != gasManager.Ducts || old.Prepared || preparedDucts != null && preparedDucts != old ||
                (!general && (boundedMapKind != AffineCycleAdmission.MapKind.StoppedFan || !StoppedFanCommandsIntact())) ||
                !ductGrilleComps.SequenceEqual(ductGrilles) || !ductFanComps.SequenceEqual(ductFans))
                throw new InvalidOperationException("Changed recovery connection owner.");
            var cells = new int[ductNodes.Count];
            var layers = new byte[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                var node = ductNodes[i];
                var parent = node.parent;
                if (!parent.Spawned || parent.Map != map || !parent.Position.InBounds(map))
                    throw new InvalidOperationException("Invalid registered recovery duct.");
                cells[i] = parent.Position.z * old.Width + parent.Position.x;
                layers[i] = node.Layer;
            }
            var next = old.StageBoundedPipeConnection(cells, layers,
                cell => RecoveryEditDonor(geometry, cell), recoveryPipeCells, general);
            if (next != old)
            {
                if (general && (!next.GeneralActiveHardware(GuardedPortBlock.MaxPorts, requireTransportOwner: false) ||
                    !BoundedHardwareMatches(next)))
                    throw new InvalidOperationException("Unsupported staged general pipe geometry.");
                geometry.RequireBoundedSupportBudget(next, boundedMapKind, settings,
                    general ? (LaunchSample?.Commands ?? CaptureRecoveryDevices()) : null);
                next.AcceptBoundedMigrationFrom(old, BoundedReceiversIntact() && old == gasManager.Ducts, previewOnly: true);
            }
            return () =>
            {
                if (next != old)
                {
                    next.AcceptBoundedMigrationFrom(old, BoundedReceiversIntact() && old == gasManager.Ducts);
                    preparedDucts = null;
                    gasManager.Ducts = ductNetwork = boundedMapGraph = next;
                }
                recoveryPipeCells.Clear();
            };
        }

        private Action StageGeneralDeviceEdit(LocalAtmosphereEngine geometry)
        {
            var old = ductNetwork;
            if (boundedMapKind != AffineCycleAdmission.MapKind.GeneralDuct || admittingSample != null ||
                old != gasManager.Ducts || old.Prepared || preparedDucts != null && preparedDucts != old)
                throw new InvalidOperationException("Changed general device edit owner.");
            var next = BuildRegisteredDuctGraph(out var grilles, out var fans, out var cowls, general: true);
            if (next == null || !next.GeneralActiveHardware(GuardedPortBlock.MaxPorts) || cowls.Length != 0)
                throw new InvalidOperationException("Unsupported general device edit geometry.");
            var nextFans = Array.ConvertAll(next.Fans, f => f.Id);
            var nextGrilles = Array.ConvertAll(next.Grilles, g => g.Id);
            var liveCommands = new AffineCycleAdmission.DeviceCommands(nextFans, Array.ConvertAll(fans,f=>f.EffectiveSpeed),
                nextGrilles, Array.ConvertAll(grilles,g=>g.EffectiveOpening));
            var rebound = recovery.PreviewDeviceRebind(Array.ConvertAll(old.Fans,f=>f.Id),
                Array.ConvertAll(old.Grilles,g=>g.Id), nextFans, nextGrilles);
            old.StageGeneralDeviceMigration(next, recoveryPipeCells, cell => RecoveryEditDonor(geometry, cell),
                BoundedReceiversIntact(), GuardedPortBlock.MaxPorts);
            geometry.RequireBoundedSupportBudget(next, boundedMapKind, settings,
                rebound.Length == 0 ? liveCommands : rebound[0]);
            gasManager.RequireBoundedCheckpointSpecies(next);
            var ledger = boundedDeliveryLedger ?? new DuctDeliveries(map.uniqueID, map.Size.x, map.Size.z);
            ledger.AcceptGeneralDeviceEdit(map.uniqueID, old, next, BoundedReceiversIntact(), previewOnly: true);
            return () =>
            {
                ledger.AcceptGeneralDeviceEdit(map.uniqueID, old, next, BoundedReceiversIntact());
                int i = 0;
                foreach (var sample in recovery.Environment) sample.Commands = rebound[i++];
                ductGrilleComps = grilles;
                ductFanComps = fans;
                ductCowlComps = cowls;
                preparedDucts = null;
                gasManager.Ducts = ductNetwork = boundedMapGraph = next;
                boundedDeliveryLedger = ledger;
                recoveryPipeCells.Clear();
                recoveryDeviceDirty = false;
            };
        }

        // A collecting cut still owns the old graph and its gas queue. Do not
        // migrate it early. Reject unsupported new registry/geometry before
        // the mask is installed; the paid old cut is settled normally, and
        // the next idle boundary stages the transport migration itself.
        private void PreflightCollectingConnectionEdit(LocalAtmosphereEngine geometry)
        {
            if (boundedMapKind != AffineCycleAdmission.MapKind.GeneralDuct) return;
            CheckRecoveryDomain(observing: true);
            var old = ductNetwork;
            var next = BuildRegisteredDuctGraph(out var grilles, out var fans, out var cowls, general: true);
            if (next == null || !next.GeneralActiveHardware(GuardedPortBlock.MaxPorts) || cowls.Length != 0)
                throw new InvalidOperationException("Unsupported collecting general edit geometry.");
            old.RequireGeneralDeviceMigrationIdentity(next, GuardedPortBlock.MaxPorts);
            var oldFans = Array.ConvertAll(old.Fans, f => f.Id);
            var oldGrilles = Array.ConvertAll(old.Grilles, g => g.Id);
            var nextFans = Array.ConvertAll(next.Fans, f => f.Id);
            var nextGrilles = Array.ConvertAll(next.Grilles, g => g.Id);
            var liveCommands = new AffineCycleAdmission.DeviceCommands(nextFans, Array.ConvertAll(fans, f => f.EffectiveSpeed),
                nextGrilles, Array.ConvertAll(grilles, g => g.EffectiveOpening));
            var queued = recovery.Environment.Skip(1)
                .Select(sample => sample.Commands.RebindAfterEdit(oldFans, oldGrilles, nextFans, nextGrilles)).ToArray();
            geometry.RequireBoundedSupportBudget(next, boundedMapKind, settings,
                queued.Length == 0 ? liveCommands : queued[0]);
            gasManager.RequireBoundedCheckpointSpecies(next);
            foreach (int cell in recoveryPipeCells)
            {
                if (next.NodeOf(cell, false) < 0) continue;
                var donor = RecoveryEditDonor(geometry, cell);
                if (donor.HasValue && (!double.IsFinite(donor.Value.Temperature) ||
                    !double.IsFinite(donor.Value.Vapor) || donor.Value.Vapor < 0 ||
                    !double.IsFinite(donor.Value.Oxygen) || donor.Value.Oxygen < 0 || donor.Value.Oxygen > 100))
                    throw new InvalidOperationException("Invalid collecting recovery donor.");
            }
        }
        // A registered general receiver may become solid and later reopen.
        // Its cell identity is unchanged; accepted debt remains at that cell.
        // Historical isolated owners still require fully open receiver cells.
        private static void RequireRecoveryReceiverMasks(DuctNetwork graph,float[] previous,float[] next,bool general)
        {
            if (previous==null || next==null || previous.Length!=next.Length || graph==null)
                throw new InvalidOperationException("Changed original recovery receiver.");
            foreach (var g in graph.Grilles)
            {
                int c=g.Port;
                if ((uint)c>=(uint)next.Length || !float.IsFinite(previous[c]) || !float.IsFinite(next[c]) ||
                    previous[c]<0f || next[c]<0f || (!general && (previous[c]!=1f || next[c]!=1f)))
                    throw new InvalidOperationException("Changed original recovery receiver.");
            }
        }
        private int recoveryDirtyTick = -1;

        // Called only when idle or from collection after a verified worker.
        // A dirty notification need not imply that any fluid cell changed.
        private void RefreshRecoveryMap(bool collecting)
        {
            var r = recovery;
            // Rebuild against the present world. Queued raw offers can follow
            // this change only when all their receiving cells survive.
            int end = r.Committed;
            foreach (var cut in r.Inputs)
            {
                if (cut.Claimed != (collecting && end == r.Committed) || cut.Generation != r.Generation ||
                    cut.End - end != PartialInterval)
                    throw new InvalidOperationException("Invalid recovery input ownership at edit.");
                end = cut.End;
            }
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != r.MainThread ||
                !masksDirty || recoveryVentRefresh || maskBuilder.ServedVents != null || !System.Threading.Monitor.IsEntered(engineLock) ||
                r.Active != collecting || r.Environment.Count != r.Inputs.Count ||
                end != r.Observed || !AffineCycleFence.CanRefreshInputs(r.Committed, r.Observed,
                    r.Inputs.Count, r.Active, r.Inputs.Count > 0 && r.Inputs.Peek().Claimed,
                    r.Inputs.Count > 0 ? r.Inputs.Peek().End : 0, recoveryDirtyTick, CurrentGameTick, PartialInterval) ||
                !BoundedReceiversIntact() || gasManager.Ducts != ductNetwork ||
                gasManager.PendingGasTask != null || gasManager.HasPendingDuctGas != collecting ||
                (boundedDuctCycle != null) != collecting || (simulationTask != null) != collecting ||
                patchSimulationTask != null || apiRegions.Count != 0 ||
                // Hull air held for a pending handoff is seeded by Legacy.
                (pendingShipAir.Count != 0 && recoveryFallback == null) ||
                vacuumSeedPending || legacyLoadSeedPending || staleAirSeedPending)
                throw new InvalidOperationException($"Unsafe refresh at {CurrentGameTick}, first notification {recoveryDirtyTick}, " +
                    $"observed={r.Observed}, active={r.Active}, queued={r.Inputs.Count}, gas={gasManager.PendingGasTask != null}.");
            lock (continuousSourcesLock)
            lock (incomingDeltasLock)
            {
                var history = StageLiveOpeningHistory();
                bool removedOpening = history != ventHistory;
                var limits = ServedOpeningLimits(history);
                var mask = MapObstacleMaskBuilder.PreviewRecoveryMask(map, limits);
                if (mask.Length != engine.Size)
                    throw new InvalidOperationException("Changed original recovery receiver.");
                RequireRecoveryReceiverMasks(ductNetwork,engine.ObstacleMask,mask,
                    boundedMapKind==AffineCycleAdmission.MapKind.GeneralDuct);
                var changed = new System.Collections.Generic.List<int>();
                for (int i = 0; i < mask.Length; i++)
                {
                    if (mask[i] == engine.ObstacleMask[i]) continue;
                    if (ReceivesOffer(i, collecting, additiveOk: true))
                        throw new InvalidOperationException("Changed recovery source cell " + i);
                    changed.Add(i);
                }
                Action publishConnection = null;
                if (recoveryConnectionDirty && (!collecting || boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct))
                {
                    var preview = engine.PreviewRecoveryEdit(candidate =>
                    {
                        var builder = new MapObstacleMaskBuilder { ServedVents = limits };
                        builder.Rebuild(map, candidate);
                    });
                    if (!mask.SequenceEqual(preview.ObstacleMask))
                        throw new InvalidOperationException("Recovery edit preview differs from mask preflight.");
                    if (collecting) PreflightCollectingConnectionEdit(preview);
                    else publishConnection = StageRecoveryConnectionEdit(preview, true);
                }
                var before = changed.Select(ReadRecoveryCell).ToArray();
                var verifyGive = WatchRecoveryCarry(ductNetwork.GasGiveCarry);
                var verifyTake = WatchRecoveryCarry(ductNetwork.GasTakeCarry);
                recoveryVentRefresh = true;
                maskBuilder.ServedVents = limits;
                try { RefreshCachedMapDataUnsafe(); }
                finally { maskBuilder.ServedVents = null; recoveryVentRefresh = false; }
                if (!mask.SequenceEqual(engine.ObstacleMask) || !BoundedReceiversIntact() ||
                    gasManager.Ducts != ductNetwork || masksDirty)
                    throw new InvalidOperationException("Recovery map differs from preflight.");
                verifyGive();
                verifyTake();
                RefreshWallLeak();
                if (changed.Count != 0 || removedOpening)
                {
                    var wall = engine.WallLeak;
                    r.RebindWalls(start =>
                    {
                        if (limits == null) return wall;
                        bool rebuild = false;
                        foreach (var command in history.Changes)
                            if (command.After == start)
                            {
                                limits[command.Id] = command.Limit;
                                rebuild = true;
                            }
                        if (rebuild) wall = WallLeakBuilder.Build(map, engine,
                            MapObstacleMaskBuilder.PreviewRecoveryMask(map, limits));
                        return wall;
                    });
                }
                for (int n = 0; n < changed.Count; n++)
                    RequireFiniteRecoveryReset(changed[n], mask[changed[n]] > 0, before[n]);
                ventHistory = history;
                r.Generation++;
                foreach (var cut in r.Inputs) cut.Generation = r.Generation;
                recoveryDirtyTick = -1;
                publishConnection?.Invoke();
            }
        }

        private void RequireFiniteRecoveryReset(int cell, bool opening,
            (float mask, float p, float t, float v, float mist, byte oxygen,
             float residual, float leak, float expansion) prior)
        {
            var after = ReadRecoveryCell(cell);
            var reset = opening ? after : prior;
            var inactive = opening ? prior : after;
            if (!IsFinite(reset.p) || !IsFinite(reset.t) || !IsFinite(reset.v) || !IsFinite(reset.mist) ||
                !IsFinite(reset.residual) || !IsFinite(reset.leak) || !IsFinite(reset.expansion) ||
                !IsFinite(inactive.p) || !IsFinite(inactive.t) || !IsFinite(inactive.v) || !IsFinite(inactive.mist) ||
                !IsFinite(inactive.residual) || !IsFinite(inactive.leak) || !IsFinite(inactive.expansion))
                throw new InvalidOperationException("Nonfinite recovery vent reset.");
        }

        // additiveOk: a door or vent may change the
        // mask of a cell that only receives additive point inputs
        // (temperature, moisture, additive oxygen, velocity impulses). They
        // stay valid on a blocked cell and are applied there as Legacy does.
        // Releases, mixing, rates, wind, points and sources still pin the cell.
        private bool ReceivesOffer(int cell, bool collecting = false, bool additiveOk = false)
        {
            bool Release((int cell, float heat, float water, float oxygen, float mist, float weight, float mix) v) =>
                v.cell == cell && (!additiveOk || v.mist != 0 || v.weight != 0 || v.mix != 0);
            foreach (var cut in recovery.Inputs)
                if (cut.Claimed != (collecting && cut == recovery.Inputs.Peek()) || cut.Generation != recovery.Generation ||
                    cut.Cells.Any(Release) || cut.Rates.Any(v => v.cell == cell) ||
                    cut.RateOxygen?.Any(v => v.cell == cell) == true ||
                    (!additiveOk && cut.Velocity?.Any(v => v.cell == cell) == true) ||
                    cut.Wind?.Any(v => v.cell == cell) == true ||
                    // The claimed head's oxygen operations were applied at launch.
                    // Its ownership and every unclaimed operation still need checking.
                    (!cut.Claimed && cut.OxygenOperations?.Any(op => op.Cell == cell && (!additiveOk || op.Fraction != 0f)) == true) ||
                    Array.IndexOf(cut.PointCells, cell) >= 0) return true;
            if (incomingOxygenOperations?.Any(op => op.Cell == cell && (!additiveOk || op.Fraction != 0f)) == true ||
                continuousSources.Values.Any(s => s.CellIndex == cell) ||
                pendingPointVolumes.ContainsKey(cell)) return true;
            // Held explosion inputs are Legacy's after the handoff.
            float[] ex = heldExplosion ? null : incomingExplosionVelocityX, ez = heldExplosion ? null : incomingExplosionVelocityZ,
                er = heldExplosion ? null : incomingExplosionPressureResidue;
            foreach (var values in additiveOk
                ? new[] { incomingMistDeltas, incomingMixWeight, incomingMixHeat,
                    incomingPressureDeltas, incomingGroundTemperatureDeltas, ex, ez, er }
                : new[] { incomingTemperatureDeltas, incomingMoistureDeltas,
                    incomingMistDeltas, incomingMixWeight, incomingMixHeat, incomingOxygenDeltas,
                    incomingPressureDeltas, incomingGroundTemperatureDeltas, incomingVelocityXDeltas,
                    incomingVelocityZDeltas, ex, ez, er })
                if (values != null && (values.Length != engine.Size || values[cell] != 0)) return true;
            if (additiveOk)
                foreach (var values in new[] { incomingTemperatureDeltas, incomingMoistureDeltas,
                    incomingOxygenDeltas, incomingVelocityXDeltas, incomingVelocityZDeltas })
                    if (values != null && (values.Length != engine.Size || !IsFinite(values[cell]))) return true;
            return false;
        }

        private (float mask, float p, float t, float v, float mist, byte oxygen,
            float residual, float leak, float expansion) ReadRecoveryCell(int i) =>
            (engine.ObstacleMask[i], engine.StoredPressurePa[i], engine.Temperature.Read[i],
             engine.Moisture.Read[i], engine.Mist.Read[i], engine.Oxygen.Read[i],
             engine.PausedOxygenResidual(i), engine.RecoveryLeak(i), engine.RecoveryExpansion(i));

        private static Action WatchRecoveryCarry(System.Collections.Generic.Dictionary<string, double[]> carry)
        {
            var saved = carry.ToDictionary(pair => pair.Key, pair => (double[])pair.Value.Clone());
            return () =>
            {
                if (carry.Count != saved.Count || saved.Any(p => !carry.TryGetValue(p.Key, out var values) ||
                    !values.SequenceEqual(p.Value) || !Array.TrueForAll(values, double.IsFinite)))
                    throw new InvalidOperationException("Recovery vent changed a gas balance.");
            };
        }

        // Consume only the changes immediately following paid work. Other
        // vents may already have newer commands on the world map.
        private void ServeRecoveryVents()
        {
            lock (continuousSourcesLock)
            lock (incomingDeltasLock)
            {
                CheckRecoveryDomain();
                var r = recovery;
                if (r.Active || simulationTask != null || boundedDuctCycle != null || gasManager.HasPendingDuctGas ||
                    gasManager.PendingGasTask != null || recoveryVentRefresh || apiRegions.Count != 0 ||
                    (pendingShipAir.Count != 0 && recoveryFallback == null) || ventHistory.Changes[0].After != r.Committed)
                    throw new InvalidOperationException("Unsafe recovery vent boundary.");
                var limits = ServedOpeningLimits(ventHistory);
                var edited = new System.Collections.Generic.HashSet<int>();
                foreach (var command in ventHistory.Changes)
                {
                    if (command.After == r.Committed)
                    {
                        if (ductNetwork.Grilles.Any(g => g.Port == command.Cell) || !edited.Add(command.Cell))
                            throw new InvalidOperationException("Changed delivery or duplicate vent cell.");
                        limits[command.Id] = command.Limit;
                    }
                }
                var mask = MapObstacleMaskBuilder.PreviewRecoveryMask(map, limits);
                for (int i = 0; i < mask.Length; i++)
                    if (mask[i] != engine.ObstacleMask[i] && (!edited.Contains(i) || ReceivesOffer(i, additiveOk: true)))
                        throw new InvalidOperationException("Unowned mask change or vent input at " + i);
                var verifyGive = WatchRecoveryCarry(ductNetwork.GasGiveCarry);
                var verifyTake = WatchRecoveryCarry(ductNetwork.GasTakeCarry);
                var before = Enumerable.Range(0, engine.Size).Select(ReadRecoveryCell).ToArray();
                recoveryVentRefresh = true;
                maskBuilder.ServedVents = limits;
                try
                {
                    gasManager.NotifyMapDataDirty();
                    RefreshCachedMapDataUnsafe();
                    RefreshWallLeak();
                    engine.EnsureAirMoverConnectivity();
                }
                finally { maskBuilder.ServedVents = null; recoveryVentRefresh = false; }
                CheckRecoveryDomain();
                verifyGive();
                verifyTake();
                for (int i = 0; i < before.Length; i++)
                {
                    if (engine.ObstacleMask[i] != mask[i])
                        throw new InvalidOperationException("Vent rebuild differed from preview.");
                    if (mask[i] <= 0 || before[i].mask <= 0) continue;
                    if (!before[i].Equals(ReadRecoveryCell(i)))
                        throw new InvalidOperationException("Changed surviving recovery cell " + i);
                }
                foreach (var command in ventHistory.Changes)
                {
                    if (command.After != r.Committed) break;
                    int cell = command.Cell;
                    float served = command.DoorBefore.HasValue ? mask[cell] : ServedLimit(cell, command.X);
                    if (served != command.Limit)
                        throw new InvalidOperationException("Opening command was not installed.");
                    if (before[cell].mask != mask[cell])
                        RequireFiniteRecoveryReset(cell, mask[cell] > 0, before[cell]);
                }
                // Only raw inputs on proven survivors remain. Each wall table
                // already belongs to its own observation and is never retimed.
                r.Generation++;
                foreach (var cut in r.Inputs) cut.Generation = r.Generation;
                ventHistory.Changes.RemoveAll(e => e.After == r.Committed);
                SetOverlayDrawersDirty();
            }
        }
    }
}
#endif
