using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
#if RW17
using RimWorld;
using Verse;
#endif

namespace AtmosphereOverhaul.Gases
{
        public sealed partial class AtmosphereGasManager
    {
        internal DuctNetwork Ducts;
        private readonly List<DuctGasStep> ductStepsScratch = new List<DuctGasStep>();
        private double[] ductSrc = new double[0], ductOut = new double[0], ductAcc = new double[0];
        private readonly double[][] ductField = new double[1][], ductSrcField = new double[1][], ductOutField = new double[1][];

        internal bool HasPendingDuctGas
        {
            get
            {
                DuctNetwork net = Ducts;
                if (net == null) return false;
                lock (net.GasLock) return net.PendingGas.Count > 0;
            }
        }

        internal void ApplyPendingDuctGasIfIdle()
        {
            if (scheduledGasTask == null) ApplyPendingDuctGas();
        }

                internal bool VentGasAt(List<int> cells, float share)
        {
            if (scheduledGasTask != null || cells == null || cells.Count == 0 || map == null || map.gasGrid == null) return false;
            share = Mathf.Clamp01(share);
            if (share <= 0f) return true;
            for (int i = 0; i < gases.Count; i++)
            {
                AtmosphereGasState state = gases[i];
                if (state.Def == null) continue;
                bool bridge = state.Def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge;
                if (!bridge && state.Density == null) continue;
                for (int n = 0; n < cells.Count; n++)
                {
                    float d = ReadGasDensity(state, cells[n]);
                    if (d <= 0f) continue;
                    float next = d * (1f - share);
                    if (bridge) next = Mathf.Floor(next);
                    WriteGasDensity(state, cells[n], next);
                }
            }
            return true;
        }

        private void ApplyPendingDuctGas(bool boundedRecovery = false,float[] generalMask = null)
        {
            DuctNetwork net = Ducts;
            if (net == null) return;
#if RW17
            if (!net.BoundedOwnsTransport)
                throw new InvalidOperationException("Cannot drain a staged or retired duct graph.");
#endif
            ductStepsScratch.Clear();
            lock (net.GasLock) { ductStepsScratch.AddRange(net.PendingGas); net.PendingGas.Clear(); }
            if (ductStepsScratch.Count == 0 || map == null || map.gasGrid == null) { ductStepsScratch.Clear(); return; }
            int m = net.Grilles.Length;
            if (ductSrc.Length < m) { ductSrc = new double[Math.Max(1, m)]; ductOut = new double[Math.Max(1, m)]; }
            if (ductAcc.Length < net.NodeCount) ductAcc = new double[net.NodeCount];
            foreach (DuctGasStep step in ductStepsScratch)
            {
                if (net.GasAmountRef != null && net.GasAmountRef.Length == step.Amount.Length)
                    foreach (double[] conc in net.GasConc.Values)
                        for (int n = 0; n < conc.Length; n++) conc[n] *= net.GasAmountRef[n] / step.Amount[n];
                net.GasAmountRef = step.Amount;
                for (int i = 0; i < gases.Count; i++) MoveDuctGas(net, gases[i], step, boundedRecovery, generalMask);
            }
            ductStepsScratch.Clear();
        }

#if RW17
        internal void RequireBoundedCheckpointSpecies(DuctNetwork net)
        {
            var species = new List<(string name, bool bridge)>(gases.Count);
            foreach (var state in gases)
                if (state.Def != null)
                    species.Add((state.Def.defName, state.Def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge));
            net.RequireBoundedCheckpointSpecies(species);
        }

        // The ordinary collector has already authenticated this one Finish
        // payload. Only the port densities and duct gas stores belong to
        // this transaction. Failure still quarantines the whole cycle.
        internal void ApplyBoundedDuctGas(DuctNetwork net, float[] mask,bool general=false)
        {
            if (net == null || net != Ducts || !net.BoundedOwnsTransport || net.Prepared ||
                scheduledGasTask != null || map == null || map.gasGrid == null ||
                net.Width != map.Size.x || net.Height != map.Size.z || mask?.Length != map.cellIndices.NumGridCells)
                throw new InvalidOperationException("Unsettled bounded drain.");

            lock (net.GasLock)
            {
                if (net.PendingGas.Count != 1 || net.PendingGas[0] == null)
                    throw new InvalidOperationException("Missing exclusive gas step.");
                var grid = map.gasGrid;
                var step = net.PendingGas[0];
                var priorAmount = net.GasAmountRef;
                var concentration = new GasRows(net.GasConc, net.NodeCount);
                var takes = new GasRows(net.GasTakeCarry, net.Grilles.Length);
                var gives = new GasRows(net.GasGiveCarry, net.Grilles.Length);
                int count = net.Grilles.Length;
                var words = new uint[count];
                var scalar = new float[gases.Count * count];
                int revision = ManagedRevision;
                for (int i = 0; i < count; i++)
                {
                    int cell = net.Grilles[i].Port;
                    if ((uint)cell >= (uint)mask.Length || !float.IsFinite(mask[cell]) || mask[cell]<0f ||
                        (!general && !(mask[cell]>0f)))
                        throw new InvalidOperationException("Missing or blocked gas receiver cell.");
                    words[i] = grid.GetDirect(cell);
                    for (int k = 0; k < gases.Count; k++)
                    {
                        var state = gases[k];
                        if (state.Def == null || state.Def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge)
                            continue;
                        if (state.Density?.Length != mask.Length)
                            throw new InvalidOperationException("Missing scalar receiver.");
                        scalar[k * count + i] = state.Density[cell];
                    }
                }
                try
                {
                    ApplyPendingDuctGas(boundedRecovery: true,generalMask:general?mask:null);
                    if (Ducts != net || !ReferenceEquals(grid, map.gasGrid) ||
                        net.PendingGas.Count != 0 || net.GasAmountRef != step.Amount)
                        throw new InvalidOperationException("Lost bounded drain receipt.");
                    RepaySettledGives(net, mask);
                    if (!ReferenceEquals(grid, map.gasGrid)) throw new InvalidOperationException("Gas grid replaced.");
                    // The next gas step initializes a missing request row to zero.
                    foreach (var state in gases)
                    {
                        string key = state.Def?.defName;
                        if (key != null && net.GasTakeCarry.TryGetValue(key, out var row) && Array.TrueForAll(row, v => v == 0))
                            net.GasTakeCarry.Remove(key);
                    }
                }
                catch (Exception failure)
                {
                    // Restore the exact references, including the consumed
                    // queue item. It is evidence, never a retry instruction.
                    ductStepsScratch.Clear();
                    if (net.PendingGas.Count == 0) net.PendingGas.Add(step);
                    net.GasAmountRef = priorAmount;
                    concentration.Restore();
                    takes.Restore();
                    gives.Restore();
                    ManagedRevision = revision;
                    Exception restoreFailure = net.PendingGas.Count == 1 && net.PendingGas[0] == step
                        ? null : new InvalidOperationException("Duct queue changed during recovery.");
                    for (int i = 0; i < count; i++)
                    {
                        int cell = net.Grilles[i].Port;
                        for (int k = 0; k < gases.Count; k++)
                        {
                            var state = gases[k];
                            if (state.Def != null && state.Def.storageMode != AtmosphereGasStorageMode.VanillaGasGridBridge)
                                state.Density[cell] = scalar[k * count + i];
                        }
                        try
                        {
                            if (!ReferenceEquals(grid, map.gasGrid))
                                throw new InvalidOperationException("Gas grid changed during recovery.");
                            if (grid.GetDirect(cell) != words[i]) SetPackedDirect(cell, words[i]);
                            if (!ReferenceEquals(grid, map.gasGrid) || grid.GetDirect(cell) != words[i])
                                throw new InvalidOperationException("Gas grid restoration mismatch.");
                        }
                        catch (Exception error) { restoreFailure = restoreFailure ?? error; }
                    }
                    if (restoreFailure != null) throw new AggregateException(failure, restoreFailure);
                    throw;
                }
            }
        }

        private sealed class GasRows
        {
            private readonly Dictionary<string, double[]> store;
            private readonly (string key, double[] row, double[] before)[] rows;

            internal GasRows(Dictionary<string, double[]> store, int length)
            {
                this.store = store;
                rows = new (string, double[], double[])[store.Count];
                int i = 0;
                foreach (var pair in store)
                {
                    if (pair.Value?.Length != length) throw new InvalidOperationException("Invalid duct gas row.");
                    rows[i++] = (pair.Key, pair.Value, (double[])pair.Value.Clone());
                }
            }

            internal void Restore()
            {
                store.Clear();
                foreach (var item in rows)
                {
                    item.before.CopyTo(item.row, 0);
                    store.Add(item.key, item.row);
                }
            }
        }

        // An idle species with no donor can still own accepted gas. Settle
        // the graph's outstanding gives independently of new advection.
        internal void RepaySettledGives(DuctNetwork net,float[] mask)
        {
            if(net==null || net!=Ducts || !net.BoundedOwnsTransport || net.Prepared ||
                scheduledGasTask!=null || net.PendingGas.Count!=0 || map==null || map.gasGrid==null ||
                net.Width!=map.Size.x || net.Height!=map.Size.z || mask?.Length!=map.cellIndices.NumGridCells)
                throw new InvalidOperationException("Unsettled bounded gas receiver.");
            // Validate every balance before the first write, even if its
            // species cannot currently be loaded or paid.
            foreach(var gives in net.GasGiveCarry.Values)
            {
                if(gives==null || gives.Length!=net.Grilles.Length)
                    throw new InvalidOperationException("Invalid bounded receiver storage.");
                for(int g=0;g<gives.Length;g++)
                    if(!double.IsFinite(gives[g]) || gives[g]<0 || (uint)net.Grilles[g].Port>=(uint)mask.Length)
                        throw new InvalidOperationException("Invalid bounded delivery.");
            }
            foreach(var state in gases)
            {
                var def=state.Def;
                if(def==null || !net.GasGiveCarry.TryGetValue(def.defName,out var gives)) continue;
                bool bridge=def.storageMode==AtmosphereGasStorageMode.VanillaGasGridBridge;
                if(!bridge && state.Density?.Length!=mask.Length) continue;
                for(int g=0;g<gives.Length;g++)
                {
                    double due=gives[g];
                    if(due==0 || (bridge && due<1)) continue;
                    int cell=net.Grilles[g].Port;
                    if(!(mask[cell]>0f) || !float.IsFinite(mask[cell])) continue;
                    float before=ReadGasDensity(state,cell);
                    float target=DuctDeliveries.PaymentTarget(due,before,bridge,def.maxDensity);
                    if(!(target>before)) continue;
                    WriteGasDensity(state,cell,target);
                    float after=ReadGasDensity(state,cell);
                    if(after!=target) throw new InvalidOperationException("Bounded payment readback mismatch.");
                    gives[g]=due-((double)after-before);
                }
            }
        }

        // The caller owns the settled map boundary after the old duct drain.
        // The ledger's original cell remains the receiver after hardware removal.
        internal void RepayMapDeliveries(DuctDeliveries ledger,float[] mask,bool general=false)
        {
            if(ledger==null || scheduledGasTask!=null || map==null || map.gasGrid==null ||
                mask==null || mask.Length!=map.cellIndices.NumGridCells || mask.Length!=(long)map.Size.x*map.Size.z)
                throw new InvalidOperationException("Unsettled map gas receiver.");
            var graph=Ducts;
            if(general && graph==null) throw new InvalidOperationException("Missing general duct owner.");
            if(graph!=null)
                lock(graph.GasLock)
                {
                    if((general ? !ledger.CanServiceGeneral(map.uniqueID,graph) :
                            (!graph.BoundedTransportRetired && !ledger.CanServiceAlongside(graph)) || graph.GasGiveCarry.Count!=0) ||
                        graph.Prepared || graph.PendingGas.Count!=0 ||
                        graph.Width!=map.Size.x || graph.Height!=map.Size.z)
                        throw new InvalidOperationException("Conflicting duct gas owner.");
                    if(general) ledger.CoalesceGeneralGives(map.uniqueID,graph);
                }
            PayPendingDeliveries(ledger,mask);
        }

        // Recovery hands a settled map to Legacy. No duct graph
        // receives gas any more (Legacy rebuilds its own), so every owed
        // balance goes into its original open cell at once, like a point
        // input. Only what a cell cannot hold (closed cell, density cap,
        // whole bridge units) stays owed; the caller reports it.
        internal void DepositHandoffDeliveries(DuctDeliveries ledger,float[] mask)
        {
            if(ledger==null || scheduledGasTask!=null || map==null || map.gasGrid==null || HasPendingDuctGas ||
                mask==null || mask.Length!=map.cellIndices.NumGridCells || mask.Length!=(long)map.Size.x*map.Size.z)
                throw new InvalidOperationException("Unsettled map gas receiver at Recovery handoff.");
            PayPendingDeliveries(ledger,mask);
        }

        private void PayPendingDeliveries(DuctDeliveries ledger,float[] mask)
        {
            int owner=map.uniqueID;
            foreach(var entry in ledger.PendingCells(owner,map.Size.x,map.Size.z))
            {
                int cell=entry.cell;
                if((uint)cell>=(uint)mask.Length || !(mask[cell]>0f) || !float.IsFinite(mask[cell])) continue;

                AtmosphereGasState state=null;
                foreach(var candidate in gases)
                {
                    if(!string.Equals(candidate.Def?.defName,entry.species,StringComparison.Ordinal)) continue;
                    if(state!=null) { state=null; break; }
                    state=candidate;
                }
                if(state==null) continue;
                var def=state.Def;
                bool bridge=def.storageMode==AtmosphereGasStorageMode.VanillaGasGridBridge;
                if(bridge)
                {
                    var channel=def.backingVanillaGasType;
                    if(channel!=GasType.BlindSmoke && channel!=GasType.ToxGas &&
                        channel!=GasType.RotStink && channel!=GasType.DeadlifeDust) continue;
                }
                else if(def.storageMode!=AtmosphereGasStorageMode.ManagedScalar || state.Density?.Length!=mask.Length)
                    continue;

                ledger.Pay(owner,cell,entry.species,true,bridge,def.maxDensity,
                    ()=>ReadGasDensity(state,cell),value=>WriteGasDensity(state,cell,value));
            }
        }
#endif

        private void MoveDuctGas(DuctNetwork net, AtmosphereGasState state, DuctGasStep step, bool boundedRecovery = false,
            float[] generalMask = null)
        {
            AtmosphereGasDef def = state.Def;
            if (def == null) return;
            bool bridge = def.storageMode == AtmosphereGasStorageMode.VanillaGasGridBridge;
            float cap = bridge ? Mathf.Min(255f, def.maxDensity) : def.maxDensity;
            int m = net.Grilles.Length, size = state.Density != null ? state.Density.Length : map.Size.x * map.Size.z;
            double[] conc;
            net.GasConc.TryGetValue(def.defName, out conc);
            bool any = false;
            if (conc != null) for (int n = 0; n < conc.Length && !any; n++) if (conc[n] > 0) any = true;
            double[] takeCarry = Carry(net.GasTakeCarry, def.defName, m), giveCarry = Carry(net.GasGiveCarry, def.defName, m);
            for (int g = 0; g < m; g++)
            {
                ductSrc[g] = 0; ductOut[g] = 0;
                double q = step.GrilleQ[g];
                if (q <= 0 || net.GrilleKey[g] < 0) continue;
                int c = net.Grilles[g].Port;
                if ((uint)c >= (uint)size) continue;
                // Collection may follow a world edit. Do not debit a donor
                // that is now solid; no new withdrawal has been accepted.
                if (generalMask!=null && generalMask[c]==0f) continue;
                float density = ReadGasDensity(state, c);
                if (density <= 0f) continue;
                double volume = q * step.Dt;
                double amount = density * volume / DuctNetwork.CellVolume * DuctNetwork.Pstd / Math.Max(1000, step.PortAbs[g]);
                double take;
                if (bridge)
                {
                    double total = amount + takeCarry[g];
                    take = Math.Min(Math.Floor(total), Math.Floor(density));
                    takeCarry[g] = Math.Min(1, total - take);
                }
                else take = Math.Min(amount, density);
                if (take <= 0) continue;
                WriteGasDensity(state, c, (float)(density - take));
                ductSrc[g] = take / volume;
                any = true;
            }
            if (!any) return;
            if (conc == null) { conc = new double[net.NodeCount]; net.GasConc[def.defName] = conc; }
            ductField[0] = conc; ductSrcField[0] = ductSrc; ductOutField[0] = ductOut;
            net.AdvectWithScratch(ductField, 1, ductSrcField, ductOutField, step.ChainQ, step.GrilleQ, step.Amount, step.Dt, step.Substeps, ref ductAcc, step.SkyQ, null);
            for (int g = 0; g < m; g++)
            {
                double total = ductOut[g] + giveCarry[g];
                if (total <= 0) continue;
                int c = net.Grilles[g].Port;
                if ((uint)c >= (uint)size) continue;
                // Already-advected output and previous credit belong to the
                // original cell, even while it cannot receive a write.
                if (generalMask!=null && generalMask[c]==0f)
                {
                    if (!double.IsFinite(total)) throw new InvalidOperationException("Invalid blocked receiver debt.");
                    giveCarry[g]=total;
                    continue;
                }
                float receiver = ReadGasDensity(state, c);
                double room = Math.Max(0, cap - receiver);
                double give;
                float target;
#if RW17
                if (boundedRecovery && !bridge && def.storageMode == AtmosphereGasStorageMode.ManagedScalar)
                {
                    // As for settled credit, debit only a durable, representable increase.
                    target = DuctDeliveries.PaymentTarget(total, receiver, false, cap);
                    give = (double)target - receiver;
                }
                else
#endif
                {
                    give = bridge ? Math.Min(Math.Floor(total), Math.Floor(room)) : Math.Min(total, room);
                    target = (float)(receiver + give);
                }
                giveCarry[g] = total - give;
                if (give > 0) WriteGasDensity(state, c, target);
            }
            for (int n = 0; n < conc.Length; n++) if (conc[n] < 0) conc[n] = 0;
        }

        private static double[] Carry(Dictionary<string, double[]> store, string key, int length)
        {
            double[] a;
            if (!store.TryGetValue(key, out a) || a.Length != length) { a = new double[length]; store[key] = a; }
            return a;
        }
    }
}
