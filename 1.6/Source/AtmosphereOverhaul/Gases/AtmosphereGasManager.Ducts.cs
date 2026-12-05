using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using UnityEngine;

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

        private void ApplyPendingDuctGas()
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.DuctGasTransport))
            {
            DuctNetwork net = Ducts;
            if (net == null) return;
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
                for (int i = 0; i < gases.Count; i++) MoveDuctGas(net, gases[i], step);
            }
            ductStepsScratch.Clear();
            }
        }

        private void MoveDuctGas(DuctNetwork net, AtmosphereGasState state, DuctGasStep step)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.DuctGasTransfer))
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
                float receiver = ReadGasDensity(state, c);
                double room = Math.Max(0, cap - receiver);
                double give = bridge ? Math.Min(Math.Floor(total), Math.Floor(room)) : Math.Min(total, room);
                giveCarry[g] = total - give;
                if (give > 0) WriteGasDensity(state, c, (float)(receiver + give));
            }
            for (int n = 0; n < conc.Length; n++) if (conc[n] < 0) conc[n] = 0;
            }
        }

        private static double[] Carry(Dictionary<string, double[]> store, string key, int length)
        {
            double[] a;
            if (!store.TryGetValue(key, out a) || a.Length != length) { a = new double[length]; store[key] = a; }
            return a;
        }
    }
}
